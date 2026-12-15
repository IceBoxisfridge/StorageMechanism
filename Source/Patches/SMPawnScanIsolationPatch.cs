using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace StorageMechanism
{
    // 1. Isolate StorageMechanism virtual containers from MapPawns.AllPawnsUnspawned recursive scans.
    internal static class PawnScanIsolationPatch
    {
        private struct QueryScope
        {
            public bool Active;
            public Map Previous;
        }

        [ThreadStatic]
        private static Map activePawnScanMap;

        private static readonly string poolNamespace = typeof(PawnScanIsolationPatch).Namespace;
        private static readonly Predicate<IThingHolder> filterHolder = IsNonPoolHolder;

        public static void Apply(Harmony harmony)
        {
            MethodInfo allUnspawnedGetter = AccessTools.PropertyGetter(typeof(MapPawns), "AllPawnsUnspawned");
            MethodInfo mapChildHolders = AccessTools.Method(typeof(Map), "GetChildHolders");
            MethodInfo getAllRecursive = AccessTools.Method(
                typeof(ThingOwnerUtility),
                "GetAllThingsRecursively",
                new Type[] { typeof(IThingHolder), typeof(List<Thing>), typeof(bool), typeof(Predicate<IThingHolder>) });

            if (allUnspawnedGetter == null || mapChildHolders == null || getAllRecursive == null)
            {
                return;
            }

            harmony.Patch(
                allUnspawnedGetter,
                prefix: new HarmonyMethod(typeof(PawnScanIsolationPatch), nameof(BeginPawnScan)),
                finalizer: new HarmonyMethod(typeof(PawnScanIsolationPatch), nameof(EndPawnScan)));
            harmony.Patch(
                mapChildHolders,
                postfix: new HarmonyMethod(typeof(PawnScanIsolationPatch), nameof(FilterMapHolders)));
            harmony.Patch(
                getAllRecursive,
                prefix: new HarmonyMethod(typeof(PawnScanIsolationPatch), nameof(WrapHolderPredicate)));
        }

        private static bool IsNonPoolHolder(IThingHolder holder)
        {
            return holder == null || holder.GetType().Namespace != poolNamespace;
        }

        private static void BeginPawnScan(Map ___map, out QueryScope __state)
        {
            __state = new QueryScope { Active = true, Previous = activePawnScanMap };
            activePawnScanMap = ___map;
        }

        private static Exception EndPawnScan(QueryScope __state, Exception __exception)
        {
            if (__state.Active)
            {
                activePawnScanMap = __state.Previous;
            }
            return __exception;
        }

        private static void FilterMapHolders(Map __instance, List<IThingHolder> outChildren)
        {
            if (activePawnScanMap == null || __instance != activePawnScanMap || outChildren == null)
            {
                return;
            }
            for (int i = outChildren.Count - 1; i >= 0; i--)
            {
                if (!IsNonPoolHolder(outChildren[i]))
                {
                    outChildren.RemoveAt(i);
                }
            }
        }

        private static void WrapHolderPredicate(ref Predicate<IThingHolder> passCheck)
        {
            if (activePawnScanMap == null)
            {
                return;
            }
            if (passCheck == null)
            {
                passCheck = filterHolder;
            }
            else
            {
                Predicate<IThingHolder> prev = passCheck;
                passCheck = h => IsNonPoolHolder(h) && prev(h);
            }
        }
    }
}
