using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI.Group;

namespace StorageMechanism
{
    // Ground Trade Caravan, Visitor & Imperial Tribute Collector integration with the D0 Void Pool.
    // Respects Silver reserves (keep), item locks, and EmergencySilent readiness gate.
    [HarmonyPatch(typeof(Pawn_TraderTracker), "ColonyThingsWillingToBuy")]
    internal static class SMGroundTradeColonyThingsPatch
    {
        private static void Postfix(Pawn ___pawn, Pawn playerNegotiator, ref IEnumerable<Thing> __result)
        {
            if (StorageMechanismMod.Settings != null && !StorageMechanismMod.Settings.groundTradeVaultAccess) return;
            Map map = ___pawn?.Map ?? playerNegotiator?.Map;
            if (map == null || ___pawn == null) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return;
            __result = AppendVaultItems(__result, map, pool, ___pawn);
        }

        private static IEnumerable<Thing> AppendVaultItems(IEnumerable<Thing> vanilla, Map map, MapComponent_StoragePool pool, Pawn trader)
        {
            HashSet<Thing> yielded = new HashSet<Thing>();
            foreach (Thing t in vanilla)
            {
                if (t != null && yielded.Add(t)) yield return t;
            }
            foreach (Building_SMStorageUnit unit in pool.Units)
            {
                if (!SMOrbitalTradeLogic.CanExposeUnitForTrade(unit, map)) continue;
                foreach (Thing item in unit.InnerContainer)
                {
                    if (!SMOrbitalTradeLogic.CanExposeStack(pool, item)) continue;
                    if (TradeUtility.PlayerSellableNow(item, trader) && yielded.Add(item)) yield return item;
                }
            }
        }
    }

    [HarmonyPatch(typeof(Pawn_TraderTracker), "GiveSoldThingToTrader")]
    internal static class SMGroundTradeSellPatch
    {
        private static bool Prefix(ref Thing toGive, ref int countToGive)
            => SMOrbitalTradeLogic.PrepareSale(ref toGive, ref countToGive);
        private static Exception Finalizer(Exception __exception)
            => SMOrbitalTradeLogic.FinalizeSaleException(__exception);
    }

    [HarmonyPatch(typeof(Pawn_TraderTracker), "GiveSoldThingToPlayer")]
    internal static class SMGroundTradeBuyPatch
    {
        private static bool Prefix(Pawn ___pawn, Thing toGive, int countToGive, Pawn playerNegotiator)
        {
            if (toGive == null || toGive is Pawn || toGive is Corpse || countToGive <= 0) return true;
            if (StorageMechanismMod.Settings != null &&
                (!StorageMechanismMod.Settings.groundTradeVaultAccess || !StorageMechanismMod.Settings.orbitalTradeDirectDeposit))
                return true;
            Map map = toGive.MapHeld ?? ___pawn?.Map ?? playerNegotiator?.Map;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return true;

            IntVec3 dropPos = toGive.PositionHeld.IsValid ? toGive.PositionHeld : (___pawn?.Position ?? map.Center);
            Thing bought = toGive.SplitOff(countToGive);
            if (bought == null || bought.Destroyed) return false;
            bought.PreTraded(TradeAction.PlayerBuys, playerNegotiator, ___pawn);

            ThingOwner<Thing> staging = null;
            try
            {
                int accepted = pool.ComputeAcceptableCount(bought);
                if (accepted > 0 && !bought.Spawned && bought.holdingOwner == null)
                {
                    staging = new ThingOwner<Thing>(pool, false, LookMode.Deep);
                    if (staging.TryAdd(bought, false)) pool.TryStoreFromOwner(staging, bought, accepted);
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("GroundTradeBuyDeposit", ex); }

            // Drop any remainder cleanly at the trader's feet like vanilla.
            if (staging != null && staging.Count > 0)
            {
                for (int i = staging.Count - 1; i >= 0; i--)
                {
                    Thing rem = staging[i];
                    if (staging.Remove(rem) && !rem.Destroyed && rem.stackCount > 0) PlaceRemainder(rem, dropPos, map, ___pawn);
                }
            }
            if (!bought.Destroyed && bought.stackCount > 0 && !bought.Spawned && bought.holdingOwner == null)
            {
                PlaceRemainder(bought, dropPos, map, ___pawn);
            }
            return false;
        }

        private static void PlaceRemainder(Thing item, IntVec3 pos, Map map, Pawn trader)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (GenPlace.TryPlaceThing(item, pos, map, ThingPlaceMode.Near, (placed, _) =>
            {
                if (placed == null || placed.Destroyed) return;
                pool?.GrantReabsorbLease(placed, 2400);
                trader?.GetLord()?.extraForbiddenThings.Add(placed);
            }))
            {
                return;
            }
            pool?.RescueOrphan(item, pos);
        }
    }

    // Coordinates deal-wide vault reservations and shortfall reporting across TradeDeal.TryExecute.
    internal static class SMTradeDealCoordinator
    {
        [ThreadStatic] internal static object ActiveDealToken;
        [ThreadStatic] private static List<MapComponent_StoragePool> reservedPools;
        [ThreadStatic] private static bool dealHadShortfall;

        internal static bool BeginDeal(TradeDeal deal, ref bool actuallyTraded, ref bool __result, out bool entered)
        {
            entered = false;
            if (deal == null || !SMOrbitalTradeLogic.IsSupportedTrader(TradeSession.trader)) return true;
            List<Tradeable> list = deal.AllTradeables;
            if (list == null) return true;

            var plannedByStack = new Dictionary<Thing, int>(16);
            var plan = new List<KeyValuePair<Thing, int>>(8);
            bool anyPool = false;

            for (int i = 0; i < list.Count; i++)
            {
                Tradeable tr = list[i];
                if (tr == null || tr.ActionToDo != TradeAction.PlayerSells) continue;
                int needed = tr.CountToTransferToDestination;
                if (needed <= 0 || tr.thingsColony == null) continue;
                plan.Clear();
                bool feasible = SMOrbitalTradeLogic.TryBuildSalePlan(tr.thingsColony, needed, plan, out bool touchesPool, out _);
                if (touchesPool && !feasible)
                {
                    actuallyTraded = false;
                    __result = false;
                    return false;
                }
                if (!touchesPool) continue;
                anyPool = true;
                for (int p = 0; p < plan.Count; p++)
                {
                    Thing t = plan[p].Key;
                    if (t == null || t.Spawned || !(t.holdingOwner?.Owner is Building_SMStorageUnit)) continue;
                    plannedByStack.TryGetValue(t, out int prev);
                    plannedByStack[t] = prev + plan[p].Value;
                }
            }

            if (!anyPool) return true;
            object token = new object();
            var pools = new List<MapComponent_StoragePool>(2);
            try
            {
                foreach (KeyValuePair<Thing, int> kv in plannedByStack)
                {
                    Building_SMStorageUnit unit = kv.Key.holdingOwner?.Owner as Building_SMStorageUnit;
                    MapComponent_StoragePool pool = unit != null ? MapComponent_StoragePool.Get(unit.Map) : null;
                    // ReserveOutgoing can record a partial claim or throw after recording it.
                    if (pool != null && !pools.Contains(pool)) pools.Add(pool);
                    if (pool == null || pool.ReserveOutgoing(token, kv.Key, kv.Value) < kv.Value)
                    {
                        actuallyTraded = false;
                        __result = false;
                        return false;
                    }
                }

                ActiveDealToken = token;
                reservedPools = pools;
                dealHadShortfall = false;
                entered = true;
                return true;
            }
            finally
            {
                if (!entered)
                {
                    for (int i = 0; i < pools.Count; i++) pools[i].ReleaseOutgoing(token);
                }
            }
        }

        internal static void ReportShortfall(Tradeable tr, int actualDelivered, int initialNeeded)
        {
            dealHadShortfall = true;
            if (tr != null)
            {
                try { tr.ForceTo(-Math.Max(0, actualDelivered)); } catch { }
            }
            Log.Error("[StorageMechanism] Trade sell shortfall: delivered=" + actualDelivered + "/" + initialNeeded + " for " + tr?.ThingDef?.defName);
        }

        internal static void EndDealPostfix(bool entered, ref bool __result)
        {
            if (entered && dealHadShortfall) __result = false;
        }

        internal static Exception EndDealFinalizer(bool entered, Exception ex)
        {
            if (entered)
            {
                object token = ActiveDealToken;
                List<MapComponent_StoragePool> pools = reservedPools;
                ActiveDealToken = null;
                reservedPools = null;
                dealHadShortfall = false;
                if (token != null && pools != null)
                {
                    for (int i = 0; i < pools.Count; i++) pools[i]?.ReleaseOutgoing(token);
                }
            }
            return ex;
        }
    }
}
