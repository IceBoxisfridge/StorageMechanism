using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public static class SMOrbitalTradeLogic
    {
        internal static bool CanExposeUnitForTrade(Building_SMStorageUnit unit, Map map) =>
            unit != null && unit.IsActive && unit.Map == map && !unit.Position.Fogged(map) &&
            !unit.IsForbidden(Faction.OfPlayer);

        public static bool CanExposePoolItemForTrade(
            bool allowsAutoWithdraw, bool unitActive, bool unitFogged,
            bool isPawnOrCorpse, bool isForbidden, int stackCount, int availToWithdraw)
        {
            if (!allowsAutoWithdraw || !unitActive || unitFogged || isPawnOrCorpse || isForbidden)
            {
                return false;
            }
            return stackCount > 0 && availToWithdraw > 0;
        }

        public static int ComputeColonyHeldAdjustment(int rawStackCount, int availToWithdraw)
        {
            if (rawStackCount <= 0) return 0;
            int clampedAvail = Math.Max(0, Math.Min(rawStackCount, availToWithdraw));
            return rawStackCount - clampedAvail;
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

        internal static bool PrepareSale(ref Thing toGive, ref int countToGive)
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

        public static int ComputeSellWithdrawCount(int countToGive, int stackCount, int availToWithdraw)
        {
            if (countToGive <= 0 || stackCount <= 0 || availToWithdraw <= 0)
            {
                return 0;
            }
            return Math.Min(Math.Min(countToGive, stackCount), availToWithdraw);
        }

        internal static bool IsSupportedTrader(ITrader trader)
        {
            if (trader is TradeShip) return true;
            return trader is Pawn && (StorageMechanismMod.Settings == null || StorageMechanismMod.Settings.groundTradeVaultAccess);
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
                if (!SMOrbitalTradeLogic.CanExposeUnitForTrade(unit, map))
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
                !SMOrbitalTradeLogic.IsSupportedTrader(TradeSession.trader) ||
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
            if (__instance == null || !SMOrbitalTradeLogic.IsSupportedTrader(TradeSession.trader))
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

    // Cap Tradeable colony-held counts for vault stacks by AvailableToWithdraw so
    // Silver reserves (keep) and active claims are honored accurately in the trade UI.
    [HarmonyPatch(typeof(Tradeable), "CountHeldBy")]
    internal static class SMOrbitalCountHeldPatch
    {
        private static void Postfix(Tradeable __instance, Transactor trans, ref int __result)
        {
            if (__result <= 0 || trans != Transactor.Colony || __instance?.thingsColony == null ||
                !SMOrbitalTradeLogic.IsSupportedTrader(TradeSession.trader)) return;
            List<Thing> things = __instance.thingsColony;
            int deduction = 0;
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t == null || t.Destroyed || t.Spawned ||
                    !(t.holdingOwner?.Owner is Building_SMStorageUnit unit)) continue;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(unit.Map);
                int avail = pool != null && pool.AllowsAutoWithdraw && pool.IsStackUsable(t, null)
                    ? pool.AvailableToWithdraw(t, null) : 0;
                deduction = SMCapacityMath.ClampToInt((long)deduction +
                    SMOrbitalTradeLogic.ComputeColonyHeldAdjustment(t.stackCount, avail));
            }
            if (deduction > 0) __result = Math.Max(0, __result - deduction);
        }
    }

    // When selling/paying from vault stacks with partial availability (e.g. Silver reserve),
    // vanilla TransferNoSplit reads raw stackCount and can under-deliver. Walk exact available counts.
    [HarmonyPatch(typeof(Tradeable), "ResolveTrade")]
    internal static class SMOrbitalResolveTradePatch
    {
        private static bool Prefix(Tradeable __instance)
        {
            if (__instance == null || __instance.ActionToDo != TradeAction.PlayerSells ||
                !SMOrbitalTradeLogic.IsSupportedTrader(TradeSession.trader) || __instance.thingsColony == null) return true;
            int remaining = __instance.CountToTransferToDestination;
            if (remaining <= 0) return true;
            bool hasPartialVault = false;
            List<Thing> snap = new List<Thing>(__instance.thingsColony);
            for (int i = 0; i < snap.Count; i++)
            {
                Thing t = snap[i];
                if (t == null || t.Destroyed || t.Spawned ||
                    !(t.holdingOwner?.Owner is Building_SMStorageUnit unit)) continue;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(unit.Map);
                if (pool == null || !pool.AllowsAutoWithdraw || !pool.IsStackUsable(t, null) ||
                    pool.AvailableToWithdraw(t, null) < t.stackCount)
                {
                    hasPartialVault = true;
                    break;
                }
            }
            if (!hasPartialVault) return true;
            for (int i = 0; i < snap.Count && remaining > 0; i++)
            {
                Thing t = snap[i];
                if (t == null || t.Destroyed || t.stackCount <= 0) continue;
                int cap = t.stackCount;
                if (!t.Spawned && t.holdingOwner?.Owner is Building_SMStorageUnit unit)
                {
                    MapComponent_StoragePool pool = MapComponent_StoragePool.Get(unit.Map);
                    if (pool == null || !pool.AllowsAutoWithdraw || !pool.IsStackUsable(t, null)) continue;
                    cap = Math.Min(cap, pool.AvailableToWithdraw(t, null));
                }
                int take = Math.Min(remaining, cap);
                if (take <= 0) continue;
                TradeSession.trader.GiveSoldThingToTrader(t, take, TradeSession.playerNegotiator);
                remaining -= take;
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(TradeShip), "GiveSoldThingToTrader")]
    internal static class SMOrbitalSellPatch
    {
        private static bool Prefix(ref Thing toGive, ref int countToGive)
            => SMOrbitalTradeLogic.PrepareSale(ref toGive, ref countToGive);
    }

    [HarmonyPatch(typeof(TradeShip), "GiveSoldThingToPlayer")]
    internal static class SMOrbitalBuyPatch
    {
        // Route the already purchased piece, after vanilla SplitOff and PreTraded.
        // A prefix on the whole sale skips PrePreTraded on item components and can
        // accidentally send a replacement stack from the ship when storage is full.
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var original = AccessTools.Method(typeof(TradeUtility), nameof(TradeUtility.SpawnDropPod),
                new[] { typeof(IntVec3), typeof(Map), typeof(Thing) });
            var replacement = AccessTools.Method(typeof(SMOrbitalBuyPatch), nameof(DeliverPurchased));
            bool routed = false;
            foreach (var op in instructions)
            {
                if (original != null && op.Calls(original))
                {
                    op.operand = replacement;
                    routed = true;
                }
                yield return op;
            }
            if (!routed)
                Log.WarningOnce("[StorageMechanism] Trade delivery hook unavailable, using normal drop pods.", 8821072);
        }

        private static void DeliverPurchased(IntVec3 dropSpot, Map map, Thing item)
            => DeliverToPool(dropSpot, map, item, MapComponent_StoragePool.Get(map));

        private static void DeliverToPool(IntVec3 dropSpot, Map map, Thing item, MapComponent_StoragePool pool)
        {
            if (item == null || item.Destroyed || item.stackCount <= 0) return;
            ThingOwner<Thing> pending = null;
            try
            {
                if (pool != null && pool.AllowsAutoWithdraw && !(item is Pawn) && !(item is Corpse)
                    && StorageMechanismMod.Settings?.orbitalTradeDirectDeposit != false
                    && !item.Spawned && item.holdingOwner == null)
                {
                    int accepted = pool.ComputeAcceptableCount(item);
                    if (accepted > 0)
                    {
                        pending = new ThingOwner<Thing>(pool, false, LookMode.Deep);
                        if (pending.TryAdd(item, false)) pool.TryStoreFromOwner(pending, item, accepted);
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("Orbital delivery", ex);
            }

            // Ownership, rather than an estimated count, decides what still needs a pod.
            if (pending == null)
            {
                TradeUtility.SpawnDropPod(dropSpot, map, item);
                return;
            }
            if (pending.Count != 0)
            {
                for (int i = pending.Count - 1; i >= 0; i--)
                {
                    Thing remainder = pending[i];
                    if (pending.Remove(remainder) && !remainder.Destroyed && remainder.stackCount > 0)
                        TradeUtility.SpawnDropPod(dropSpot, map, remainder);
                }
            }
            else if (!item.Destroyed && item.stackCount > 0 && !item.Spawned && item.holdingOwner == null)
            {
                TradeUtility.SpawnDropPod(dropSpot, map, item);
            }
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
