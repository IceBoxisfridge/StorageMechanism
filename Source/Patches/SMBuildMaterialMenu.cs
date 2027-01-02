using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // Only change the read operations inside the 1.7 material pickers (vanilla Designator_Build
    // and optional Replace Stuff Designator_ReplaceStuff).
    // Never expose unspawned stacks to ListerThings or reserve items while browsing.
    internal static class SMBuildMaterialMenu
    {
        internal static void TryApply(Harmony harmony)
        {
            try
            {
                MethodInfo target = AccessTools.DeclaredMethod(typeof(Designator_Build), nameof(Designator_Build.ProcessInput));
                if (target == null) throw new MissingMethodException("Designator_Build.ProcessInput");
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(SMBuildMaterialMenu), nameof(Transpiler)));
            }
            catch (Exception ex) { Bootstrap.ReportError("Patch.BuildMaterialMenu", ex); }

            TryApplyReplaceStuff(harmony);
        }

        private static void TryApplyReplaceStuff(Harmony harmony)
        {
            try
            {
                Type rsType = AccessTools.TypeByName("Replace_Stuff.Designator_ReplaceStuff");
                if (rsType == null) return;
                MethodInfo rsTarget = AccessTools.DeclaredMethod(rsType, "ProcessInput", new[] { typeof(Event) });
                if (rsTarget == null) return;
                harmony.Patch(rsTarget, transpiler: new HarmonyMethod(typeof(SMBuildMaterialMenu), nameof(ReplaceStuffTranspiler)));
                Log.Message("[StorageMechanism] Replace Stuff material menu bridge enabled.");
            }
            catch (Exception ex) { Bootstrap.ReportError("Patch.ReplaceStuffMaterialMenu", ex); }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            if (!TryRewrite(code))
                Log.Warning("[StorageMechanism] Build material menu changed. Leaving Designator_Build.ProcessInput unchanged. Stored materials may be hidden.");
            return code;
        }

        private static IEnumerable<CodeInstruction> ReplaceStuffTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            if (!TryRewritePresenceOnly(code))
                Log.Warning("[StorageMechanism] Replace Stuff material menu changed. Leaving Designator_ReplaceStuff.ProcessInput unchanged.");
            return code;
        }

        // Safe IL rewrite for material pickers that iterate Dictionary.KeyCollection directly
        // (struct enumerator) and only need ListerThings.ThingsOfDef(def).Count replaced.
        internal static bool TryRewritePresenceOnly(List<CodeInstruction> code)
        {
            if (code == null || code.Count < 2) return false;
            var lookup = AccessTools.Method(typeof(ListerThings), nameof(ListerThings.ThingsOfDef), new[] { typeof(ThingDef) });
            var count = AccessTools.PropertyGetter(typeof(List<Thing>), "Count");
            var presence = AccessTools.Method(typeof(SMBuildMaterialMenu), nameof(PresenceCount));
            if (lookup == null || count == null || presence == null) return false;

            int lookupIndex = -1;
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].Calls(lookup))
                {
                    if (lookupIndex >= 0 || i + 1 >= code.Count || !code[i + 1].Calls(count)) return false;
                    lookupIndex = i;
                }
            }
            if (lookupIndex < 0) return false;
            CodeInstruction size = code[lookupIndex + 1];
            if (size.labels.Count != 0 || size.blocks.Count != 0) return false;

            code[lookupIndex].opcode = OpCodes.Call;
            code[lookupIndex].operand = presence;
            size.opcode = OpCodes.Nop;
            size.operand = null;
            return true;
        }

        internal static bool TryRewrite(List<CodeInstruction> code)
        {
            var amounts = AccessTools.PropertyGetter(typeof(ResourceCounter), nameof(ResourceCounter.AllCountedAmounts));
            var keys = AccessTools.PropertyGetter(typeof(Dictionary<ThingDef, int>), "Keys");
            var lookup = AccessTools.Method(typeof(ListerThings), nameof(ListerThings.ThingsOfDef), new[] { typeof(ThingDef) });
            var count = AccessTools.PropertyGetter(typeof(List<Thing>), "Count");
            if (amounts == null || keys == null || lookup == null || count == null) return false;

            int keyIndex = -1, lookupIndex = -1;
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].Calls(keys))
                {
                    if (keyIndex >= 0 || i == 0 || !code[i - 1].Calls(amounts)) return false;
                    keyIndex = i;
                }
                if (code[i].Calls(lookup))
                {
                    if (lookupIndex >= 0 || i + 1 >= code.Count || !code[i + 1].Calls(count)) return false;
                    lookupIndex = i;
                }
            }
            if (keyIndex < 0 || lookupIndex <= keyIndex) return false;
            CodeInstruction size = code[lookupIndex + 1];
            if (size.labels.Count != 0 || size.blocks.Count != 0) return false;

            // The replacement returns IEnumerable rather than Dictionary.KeyCollection.
            // Only accept the vanilla ordering consumer, not a concrete collection access.
            bool ordered = false;
            for (int i = keyIndex + 1; i < lookupIndex; i++)
            {
                if (!(code[i].operand is MethodInfo method)) continue;
                if (method.DeclaringType == typeof(Dictionary<ThingDef, int>.KeyCollection)) return false;
                if (method.DeclaringType == typeof(Enumerable) && method.Name == nameof(Enumerable.OrderByDescending))
                {
                    ordered = true;
                    break;
                }
            }
            if (!ordered) return false;
            var candidates = AccessTools.Method(typeof(SMBuildMaterialMenu), nameof(Candidates));
            var presence = AccessTools.Method(typeof(SMBuildMaterialMenu), nameof(PresenceCount));
            if (candidates == null || presence == null) return false;
            // Mutate in place after validation so labels and exception regions survive.
            code[keyIndex].opcode = OpCodes.Call;
            code[keyIndex].operand = candidates;
            code[lookupIndex].opcode = OpCodes.Call;
            code[lookupIndex].operand = presence;
            size.opcode = OpCodes.Nop;
            size.operand = null;
            return true;
        }

        private static IEnumerable<ThingDef> Candidates(Dictionary<ThingDef, int> counts)
        {
            Map map = Find.CurrentMap;
            if (map == null || map.resourceCounter?.AllCountedAmounts != counts) return counts.Keys;
            var pool = MapComponent_StoragePool.Get(map);
            if (pool == null) return counts.Keys;
            // Most materials already have a key, even at zero. Only append uncounted
            // materials to this menu, never to the map's resource dictionary.
            List<ThingDef> extra = null;
            foreach (var def in pool.GetIndexedStacks().Keys)
            {
                if (!def.IsStuff || counts.ContainsKey(def)) continue;
                if (SMBuildStuffLogic.VisibleCount(map, pool, def, 1) == 0) continue;
                if (extra == null) extra = new List<ThingDef>();
                extra.Add(def);
            }
            if (extra == null) return counts.Keys;
            return counts.Keys.Concat(extra);
        }

        private static int PresenceCount(ListerThings lister, ThingDef def)
        {
            int count = lister.ThingsOfDef(def).Count;
            if (count > 0) return count;
            Map map = Find.CurrentMap;
            if (map == null || map.listerThings != lister) return 0;
            return SMBuildStuffLogic.VisibleCount(map, MapComponent_StoragePool.Get(map), def, 1) > 0 ? 1 : 0;
        }
    }
}
