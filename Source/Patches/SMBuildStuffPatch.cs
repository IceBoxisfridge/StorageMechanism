using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public static class SMBuildStuffLogic
    {
        public static int ComputeEffectiveStuffCount(bool isStuff, int vanillaCount, long poolCount)
        {
            if (!isStuff || vanillaCount > 0 || poolCount <= 0L) return vanillaCount;
            return poolCount > int.MaxValue ? int.MaxValue : (int)poolCount;
        }
    }

    [HarmonyPatch(typeof(ResourceCounter), "GetCount", new[] { typeof(ThingDef) })]
    internal static class Patch_BuildStuffFromPool
    {
        private static void Postfix(Map ___map, ThingDef rDef, ref int __result)
        {
            if (___map == null || rDef == null || !rDef.IsStuff || __result > 0) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(___map);
            if (pool == null || pool.ActiveUnitCount <= 0) return;
            List<Thing> stacks = pool.GetStacksOfDef(rDef);
            if (stacks == null || stacks.Count == 0) return;
            long visibleCount = 0L;
            for (int i = 0; i < stacks.Count; i++)
            {
                Thing s = stacks[i];
                if (s == null || s.Destroyed || s.stackCount <= 0) continue;
                Building_SMStorageUnit u = s.holdingOwner?.Owner as Building_SMStorageUnit;
                if (u == null || !u.IsActive || u.Position.Fogged(___map)) continue;
                if (RottableUtility.GetRotStage(s) != RotStage.Fresh) continue;
                visibleCount += s.stackCount;
            }
            __result = SMBuildStuffLogic.ComputeEffectiveStuffCount(rDef.IsStuff, __result, visibleCount);
        }
    }
}
