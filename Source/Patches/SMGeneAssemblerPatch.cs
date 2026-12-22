using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // Pure helpers for Biotech Building_GeneAssembler void-pool integration.
    public static class SMGeneAssemblerLogic
    {
        public static bool ShouldExposePoolGenepacks(bool biotechActive, bool includePowered, bool poolAllowsWithdraw, bool hasActiveTerminal)
        {
            return biotechActive && includePowered && poolAllowsWithdraw && hasActiveTerminal;
        }

        public static bool IsAllPacksValid(int totalPacks, int validVanillaOrPoolPacks)
        {
            return totalPacks > 0 && validVanillaOrPoolPacks == totalPacks;
        }
    }

    internal static class SMGeneAssemblerValidation
    {
        private static readonly MethodInfo resetMethod = AccessTools.Method(typeof(Building_GeneAssembler), "Reset");

        public static bool ValidateSelection(Building_GeneAssembler assembler, List<Genepack> packs, out bool anyFromPool)
        {
            anyFromPool = false;
            if (!SMFeatureGate.Biotech || assembler == null || !assembler.Spawned || assembler.Map == null)
            {
                return false;
            }
            if (packs == null || packs.Count == 0)
            {
                return false;
            }

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(assembler.Map);
            HashSet<Genepack> distinct = new HashSet<Genepack>();
            int validCount = 0;

            for (int i = 0; i < packs.Count; i++)
            {
                Genepack gp = packs[i];
                if (gp == null || gp.Destroyed || !distinct.Add(gp))
                {
                    return false; // Fail-Closed: null, destroyed, or duplicate genepack reference
                }
                if (gp.holdingOwner?.Owner is Building_SMStorageUnit unit)
                {
                    anyFromPool = true;
                    bool unitOk = pool != null
                        && pool.AllowsAutoWithdraw
                        && pool.HasAnyActiveTerminal
                        && unit.IsActive
                        && unit.Map == assembler.Map
                        && pool.IsStackUsable(gp, null)
                        && pool.AvailableToWithdraw(gp, null) > 0;
                    if (!unitOk)
                    {
                        return false;
                    }
                    validCount++;
                }
                else
                {
                    CompGenepackContainer bank = assembler.GetGeneBankHoldingPack(gp);
                    if (bank == null)
                    {
                        return false;
                    }
                    validCount++;
                }
            }

            return SMGeneAssemblerLogic.IsAllPacksValid(packs.Count, validCount);
        }

        public static void InvokeReset(Building_GeneAssembler assembler)
        {
            if (assembler == null || resetMethod == null) return;
            try
            {
                resetMethod.Invoke(assembler, null);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("GeneAssembler.Reset", ex);
            }
        }
    }

    // Allows Biotech Building_GeneAssembler to see and safely use Genepacks stored
    // inside active StorageMechanism units without duplication or premature Reset().
    [HarmonyPatch(typeof(Building_GeneAssembler), nameof(Building_GeneAssembler.GetGenepacks))]
    internal static class Patch_GeneAssemblerGetGenepacks
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Building_GeneAssembler __instance, bool includePowered, ref List<Genepack> __result)
        {
            if (__instance == null || !__instance.Spawned || __instance.Map == null || __result == null)
            {
                return;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(__instance.Map);
            if (pool == null || !SMGeneAssemblerLogic.ShouldExposePoolGenepacks(
                    SMFeatureGate.Biotech, includePowered, pool.AllowsAutoWithdraw, pool.HasAnyActiveTerminal))
            {
                return;
            }

            try
            {
                HashSet<Genepack> seen = new HashSet<Genepack>(__result);
                IReadOnlyDictionary<ThingDef, List<Thing>> index = pool.GetIndexedStacks();
                foreach (KeyValuePair<ThingDef, List<Thing>> kv in index)
                {
                    if (kv.Key == null || kv.Key.thingClass == null || !typeof(Genepack).IsAssignableFrom(kv.Key.thingClass))
                    {
                        continue;
                    }
                    List<Thing> bucket = kv.Value;
                    for (int i = 0; i < bucket.Count; i++)
                    {
                        if (bucket[i] is Genepack gp && !gp.Destroyed && pool.IsStackUsable(gp, null) && pool.AvailableToWithdraw(gp, null) > 0)
                        {
                            if (seen.Add(gp))
                            {
                                __result.Add(gp);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("GeneAssembler.GetGenepacks", ex);
            }
        }
    }

    [HarmonyPatch(typeof(Building_GeneAssembler), "CheckAllContainersValid")]
    internal static class Patch_GeneAssemblerCheckContainersValid
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static bool Prefix(Building_GeneAssembler __instance, List<Genepack> ___genepacksToRecombine)
        {
            if (!SMFeatureGate.Biotech || __instance == null || !__instance.Spawned || __instance.Map == null)
            {
                return true;
            }
            if (___genepacksToRecombine == null || ___genepacksToRecombine.Count == 0)
            {
                return true;
            }

            bool allValid = SMGeneAssemblerValidation.ValidateSelection(__instance, ___genepacksToRecombine, out bool anyFromPool);
            // Only suppress vanilla's bank-only validation when at least one selected pack is validly held in our pool.
            return !(anyFromPool && allValid);
        }
    }

    [HarmonyPatch(typeof(Building_GeneAssembler), "Finish")]
    internal static class Patch_GeneAssemblerFinishGuard
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static bool Prefix(Building_GeneAssembler __instance, List<Genepack> ___genepacksToRecombine)
        {
            if (!SMFeatureGate.Biotech || __instance == null || !__instance.Spawned || __instance.Map == null)
            {
                return true;
            }
            if (___genepacksToRecombine == null || ___genepacksToRecombine.Count == 0)
            {
                return true;
            }

            bool allValid = SMGeneAssemblerValidation.ValidateSelection(__instance, ___genepacksToRecombine, out bool anyFromPool);
            if (!anyFromPool || allValid)
            {
                return true;
            }

            // Fail-Closed: a void-pool genepack went offline/reserved/destroyed since the last 180-tick check.
            SMGeneAssemblerValidation.InvokeReset(__instance);
            return false;
        }
    }
}
