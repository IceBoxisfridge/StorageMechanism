using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public static class SMOrbitalTradeLogic
    {
        public static bool CanExposePoolItemForTrade(
            bool allowsAutoWithdraw, bool unitActive, bool unitFogged,
            bool isPawnOrCorpse, bool isForbidden, int stackCount, int availToWithdraw)
        {
            if (!allowsAutoWithdraw || !unitActive || unitFogged || isPawnOrCorpse || isForbidden)
            {
                return false;
            }
            return stackCount > 0 && availToWithdraw >= stackCount;
        }

        public static void ComputeDirectDepositSplit(
            bool isPawnOrCorpse, bool directDepositEnabled, bool allowsAutoWithdraw,
            int countToGive, int poolAcceptable, out int directCount, out int dropPodRemainder)
        {
            if (countToGive <= 0)
            {
                directCount = 0;
                dropPodRemainder = 0;
                return;
            }
            if (isPawnOrCorpse || !directDepositEnabled || !allowsAutoWithdraw || poolAcceptable <= 0)
            {
                directCount = 0;
                dropPodRemainder = countToGive;
                return;
            }
            directCount = Math.Min(countToGive, poolAcceptable);
            dropPodRemainder = countToGive - directCount;
        }

        public static int ComputeSellWithdrawCount(int countToGive, int stackCount, int availToWithdraw)
        {
            if (countToGive <= 0 || stackCount <= 0 || availToWithdraw <= 0)
            {
                return 0;
            }
            return Math.Min(Math.Min(countToGive, stackCount), availToWithdraw);
        }

        internal static bool CanExposeStack(MapComponent_StoragePool pool, Thing item)
        {
            return pool.IsStackUsable(item, null) && CanExposePoolItemForTrade(
                pool.AllowsAutoWithdraw, true, false, item is Pawn || item is Corpse,
                false, item.stackCount, pool.AvailableToWithdraw(item, null));
        }
    }

    [HarmonyPatch(typeof(TradeUtility), "AllLaunchableThingsForTrade")]
    internal static class SMOrbitalLaunchableThingsPatch
    {
        [ThreadStatic]
        internal static bool SuppressPoolItems;

        private static void Postfix(Map map, ITrader trader, ref IEnumerable<Thing> __result)
        {
            if (SuppressPoolItems)
            {
                return;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0)
            {
                return;
            }
            __result = AppendPoolTradeThings(__result, map, pool, trader);
        }

        private static IEnumerable<Thing> AppendPoolTradeThings(
            IEnumerable<Thing> vanilla, Map map, MapComponent_StoragePool pool, ITrader trader)
        {
            HashSet<Thing> yielded = new HashSet<Thing>();
            foreach (Thing item in vanilla)
            {
                if (item != null && yielded.Add(item))
                {
                    yield return item;
                }
            }
            foreach (Building_SMStorageUnit unit in pool.Units)
            {
                if (unit == null || !unit.IsActive || unit.Map != map || unit.Position.Fogged(map) ||
                    unit.IsForbidden(Faction.OfPlayer))
                {
                    continue;
                }
                foreach (Thing item in unit.InnerContainer)
                {
                    if (!SMOrbitalTradeLogic.CanExposeStack(pool, item))
                    {
                        continue;
                    }
                    bool sellable = trader == null
                        ? TradeUtility.EverPlayerSellable(item.GetInnerIfMinified().def)
                        : TradeUtility.PlayerSellableNow(item, trader);
                    if (sellable && yielded.Add(item))
                    {
                        yield return item;
                    }
                }
            }
        }
    }

    [HarmonyPatch(typeof(TradeDeal), "InSellablePosition")]
    internal static class SMOrbitalSellablePositionPatch
    {
        private static void Postfix(Thing t, ref string reason, ref bool __result)
        {
            if (__result || t == null || t.Destroyed || t.Spawned ||
                !(TradeSession.trader is TradeShip) ||
                !(t.holdingOwner?.Owner is Building_SMStorageUnit unit))
            {
                return;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(unit.Map);
            if (pool != null && SMOrbitalTradeLogic.CanExposeStack(pool, t))
            {
                reason = null;
                __result = true;
            }
        }
    }

    // Pre-commit validation: abort the entire TradeDeal BEFORE any item or silver moves
    // if any pool-backed sell cannot be fully fulfilled (e.g. EmergencySilent toggled mid-dialog).
    [HarmonyPatch(typeof(TradeDeal), "TryExecute")]
    internal static class SMOrbitalDealPreValidatePatch
    {
        private static bool Prefix(TradeDeal __instance, ref bool actuallyTraded, ref bool __result)
        {
            if (__instance == null || !(TradeSession.trader is TradeShip))
            {
                return true;
            }
            List<Tradeable> list = __instance.AllTradeables;
            if (list == null)
            {
                return true;
            }
            for (int i = 0; i < list.Count; i++)
            {
                Tradeable tr = list[i];
                if (tr == null || tr.ActionToDo != TradeAction.PlayerSells)
                {
                    continue;
                }
                int needed = tr.CountToTransferToDestination;
                if (needed <= 0)
                {
                    continue;
                }
                List<Thing> colonyThings = tr.thingsColony;
                if (colonyThings == null)
                {
                    continue;
                }
                bool touchesPool = false;
                long deliverable = 0L;
                for (int j = 0; j < colonyThings.Count; j++)
                {
                    Thing t = colonyThings[j];
                    if (t == null || t.Destroyed || t.stackCount <= 0) continue;
                    if (!t.Spawned && t.holdingOwner?.Owner is Building_SMStorageUnit unit)
                    {
                        touchesPool = true;
                        MapComponent_StoragePool pool = MapComponent_StoragePool.Get(unit.Map);
                        if (pool != null && pool.AllowsAutoWithdraw && pool.IsStackUsable(t, null))
                        {
                            deliverable += Math.Min(t.stackCount, pool.AvailableToWithdraw(t, null));
                        }
                    }
                    else
                    {
                        deliverable += t.stackCount;
                    }
                }
                if (touchesPool && deliverable < needed)
                {
                    actuallyTraded = false;
                    __result = false;
                    return false;
                }
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(TradeShip), "GiveSoldThingToTrader")]
    internal static class SMOrbitalSellPatch
    {
        private static bool Prefix(ref Thing toGive, ref int countToGive)
        {
            if (toGive == null || toGive.Destroyed || toGive.Spawned || countToGive <= 0 ||
                !(toGive.holdingOwner?.Owner is Building_SMStorageUnit unit))
            {
                return true;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(unit.Map);
            if (pool == null || !pool.AllowsAutoWithdraw || !pool.IsStackUsable(toGive, null))
            {
                return false;
            }
            int want = SMOrbitalTradeLogic.ComputeSellWithdrawCount(
                countToGive, toGive.stackCount, pool.AvailableToWithdraw(toGive, null));
            if (want <= 0)
            {
                return false;
            }
            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool);
            int got = pool.TryWithdrawToContainer(null, toGive, want, temp, out Thing withdrawn);
            if (got <= 0 || withdrawn == null || withdrawn.Destroyed)
            {
                return false;
            }
            temp.Remove(withdrawn);
            toGive = withdrawn;
            countToGive = withdrawn.stackCount;
            return true;
        }
    }

    [HarmonyPatch(typeof(TradeShip), "GiveSoldThingToPlayer")]
    internal static class SMOrbitalBuyPatch
    {
        private static bool Prefix(TradeShip __instance, Thing toGive, ref int countToGive, Pawn playerNegotiator)
        {
            if (toGive == null || toGive.Destroyed || countToGive <= 0 || playerNegotiator?.Map == null)
            {
                return true;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(playerNegotiator.Map);
            bool enabled = StorageMechanismMod.Settings == null || StorageMechanismMod.Settings.orbitalTradeDirectDeposit;
            int acceptable = pool != null && enabled && pool.AllowsAutoWithdraw ? pool.ComputeAcceptableCount(toGive) : 0;
            SMOrbitalTradeLogic.ComputeDirectDepositSplit(toGive is Pawn || toGive is Corpse, enabled,
                pool != null && pool.AllowsAutoWithdraw, countToGive, acceptable, out int directCount, out _);
            if (directCount <= 0)
            {
                return true;
            }
            ThingOwner shipOwner = __instance.GetDirectlyHeldThings();
            if (shipOwner == null || !shipOwner.Contains(toGive))
            {
                return true;
            }
            int stored = pool.TryStoreFromOwner(shipOwner, toGive, directCount);
            if (stored > 0)
            {
                countToGive -= stored;
            }
            if (countToGive <= 0 || toGive.Destroyed || !shipOwner.Contains(toGive))
            {
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(TradeUtility), "LaunchThingsOfType")]
    internal static class SMOrbitalLaunchResourcePatch
    {
        private static bool Prefix(ThingDef resDef, ref int debt, Map map, TradeShip trader, out bool __state)
        {
            __state = SMOrbitalLaunchableThingsPatch.SuppressPoolItems;
            if (resDef == null || debt <= 0 || map == null)
            {
                return true;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null || !pool.AllowsAutoWithdraw)
            {
                return true;
            }

            // Use RimWorld's exact launchable filter with pool suppressed to count ground-only stock,
            // and keep pool suppressed during vanilla's remainder pass so vanilla never bypasses D0.
            int groundTotal = 0;
            SMOrbitalLaunchableThingsPatch.SuppressPoolItems = true;
            foreach (Thing item in TradeUtility.AllLaunchableThingsForTrade(map, trader))
            {
                if (item != null && item.def == resDef)
                {
                        groundTotal = SMCapacityMath.ClampToInt((long)groundTotal + item.stackCount);
                }
            }

            int shortage = debt - groundTotal;
            if (shortage <= 0)
            {
                return true;
            }

            List<Thing> stacks = pool.GetStacksOfDef(resDef);
            if (stacks == null || stacks.Count == 0)
            {
                return true;
            }
            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool);
            foreach (Thing stack in new List<Thing>(stacks))
            {
                if (!SMOrbitalTradeLogic.CanExposeStack(pool, stack))
                {
                    continue;
                }
                int want = SMOrbitalTradeLogic.ComputeSellWithdrawCount(
                    shortage, stack.stackCount, pool.AvailableToWithdraw(stack, null));
                int got = pool.TryWithdrawToContainer(null, stack, want, temp, out Thing taken);
                if (got <= 0 || taken == null || taken.Destroyed)
                {
                    continue;
                }
                temp.Remove(taken);
                if (trader == null)
                {
                    taken.Destroy(DestroyMode.Vanish);
                }
                else
                {
                    trader.GiveSoldThingToTrader(taken, got, TradeSession.playerNegotiator);
                }
                debt -= got;
                shortage -= got;
                if (shortage <= 0)
                {
                    break;
                }
            }
            return debt > 0;
        }

        private static Exception Finalizer(bool __state, Exception __exception)
        {
            SMOrbitalLaunchableThingsPatch.SuppressPoolItems = __state;
            return __exception;
        }
    }
}
