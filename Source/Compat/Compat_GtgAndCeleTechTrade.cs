using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // Zero-hard-dependency soft-reflection trade bridges:
    // 1. GTG Trader Core (GTGTC_Recycler_Scanner.GetColonyThingsWillingToBuy):
    //    When GTG's scan scope is HomeArea / FullMap, GTG bypasses TradeUtility.AllLaunchableThingsForTrade.
    //    Appending vault stacks with HashSet deduplication restores Silver & item visibility in all scopes.
    // 2. CeleTech Arsenal MKIII (Landed_CMCTS.GiveSoldThingToPlayer_Tracked):
    //    Routes TradeUtility.SpawnDropPod fallback calls to SMOrbitalBuyPatch.DeliverPurchased.
    internal static class Compat_GtgAndCeleTechTrade
    {
        private static FastInvokeHandler gtgIsRecycleModeInvoke;
        private static FastInvokeHandler gtgGetActiveFilterInvoke;

        internal static void TryApply(Harmony harmony)
        {
            if (harmony == null) return;
            int applied = 0;
            applied += TryPatchGtgRecyclerScanner(harmony);
            applied += TryPatchCeleTechShuttleBuy(harmony);
            if (applied > 0)
            {
                Log.Message("[StorageMechanism] Third-party orbital trade bridges enabled: " + applied);
            }
        }

        private static int TryPatchGtgRecyclerScanner(Harmony harmony)
        {
            try
            {
                Type scannerType = AccessTools.TypeByName("GTGTraderCore.GTGTC_Recycler_Scanner");
                if (scannerType == null) return 0;
                MethodInfo method = AccessTools.Method(scannerType, "GetColonyThingsWillingToBuy",
                    new[] { typeof(TradeShip), typeof(Pawn) });
                if (method == null) return 0;

                Type sessionType = AccessTools.TypeByName("GTGTraderCore.GTGTC_Recycler_SessionState");
                if (sessionType != null)
                {
                    gtgIsRecycleModeInvoke = SMFastReflect.CompileMethod(
                        AccessTools.Method(sessionType, "IsRecycleModeFor", new[] { typeof(ITrader) }));
                }
                Type filterType = AccessTools.TypeByName("GTGTraderCore.GTGTC_Recycler_FilterService");
                if (filterType != null)
                {
                    gtgGetActiveFilterInvoke = SMFastReflect.CompileMethod(
                        AccessTools.Method(filterType, "GetActiveFilter", new[] { typeof(TraderKindDef) }));
                }

                harmony.Patch(method, postfix: new HarmonyMethod(typeof(Compat_GtgAndCeleTechTrade), nameof(GtgColonyThings_Postfix)));
                return 1;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CompatTrade.GTG", ex);
                return 0;
            }
        }

        private static void GtgColonyThings_Postfix(TradeShip tradeShip, Pawn playerNegotiator, ref IEnumerable<Thing> __result)
        {
            if (__result == null || tradeShip == null) return;
            Map map = (tradeShip.ParentHolder as Map) ?? playerNegotiator?.MapHeld;
            if (map == null) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return;
            __result = AppendVaultItemsForGtg(__result, map, pool, tradeShip);
        }

        private static IEnumerable<Thing> AppendVaultItemsForGtg(
            IEnumerable<Thing> existing,
            Map map,
            MapComponent_StoragePool pool,
            TradeShip tradeShip)
        {
            HashSet<Thing> yielded = new HashSet<Thing>();
            foreach (Thing item in existing)
            {
                if (item != null && yielded.Add(item))
                {
                    yield return item;
                }
            }

            bool recycleMode = false;
            ThingFilter activeFilter = null;
            try
            {
                if (gtgIsRecycleModeInvoke != null && gtgIsRecycleModeInvoke(null, tradeShip) is bool rm)
                {
                    recycleMode = rm;
                }
                if (recycleMode && gtgGetActiveFilterInvoke != null && tradeShip.def != null)
                {
                    activeFilter = gtgGetActiveFilterInvoke(null, tradeShip.def) as ThingFilter;
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CompatTrade.GTGFilter", ex);
            }

            foreach (Building_SMStorageUnit unit in pool.Units)
            {
                if (!SMOrbitalTradeLogic.CanExposeUnitForTrade(unit, map)) continue;
                foreach (Thing item in unit.InnerContainer)
                {
                    if (!SMOrbitalTradeLogic.CanExposeStack(pool, item)) continue;
                    if (!TradeUtility.PlayerSellableNow(item, tradeShip)) continue;
                    if (recycleMode && item.def != ThingDefOf.Silver && (activeFilter == null || !activeFilter.Allows(item)))
                    {
                        continue;
                    }
                    if (yielded.Add(item))
                    {
                        yield return item;
                    }
                }
            }
        }

        private static int TryPatchCeleTechShuttleBuy(Harmony harmony)
        {
            try
            {
                if (!SMFeatureGate.CeleTech) return 0;
                Type shuttleType = AccessTools.TypeByName("CeleTech.Base.Landed_CMCTS");
                if (shuttleType == null) return 0;
                MethodInfo method = AccessTools.Method(shuttleType, "GiveSoldThingToPlayer_Tracked",
                    new[] { typeof(Thing), typeof(int), typeof(Pawn) });
                if (method == null) return 0;
                harmony.Patch(method, transpiler: new HarmonyMethod(typeof(Compat_GtgAndCeleTechTrade), nameof(CeleTechBuy_Transpiler)));
                return 1;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CompatTrade.CeleTech", ex);
                return 0;
            }
        }

        private static IEnumerable<CodeInstruction> CeleTechBuy_Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo spawnDropPod = AccessTools.Method(typeof(TradeUtility), nameof(TradeUtility.SpawnDropPod),
                new[] { typeof(IntVec3), typeof(Map), typeof(Thing) });
            MethodInfo deliverPurchased = AccessTools.Method(typeof(SMOrbitalBuyPatch), nameof(SMOrbitalBuyPatch.DeliverPurchased));
            foreach (CodeInstruction op in instructions)
            {
                if (spawnDropPod != null && deliverPurchased != null && op.Calls(spawnDropPod))
                {
                    op.operand = deliverPurchased;
                }
                yield return op;
            }
        }
    }
}
