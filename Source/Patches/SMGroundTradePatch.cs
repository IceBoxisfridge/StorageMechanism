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
                if (unit == null || !unit.IsActive || unit.Map != map || unit.Position.Fogged(map) ||
                    unit.IsForbidden(Faction.OfPlayer)) continue;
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
        {
            if (toGive == null || toGive.Destroyed || toGive.Spawned || countToGive <= 0 ||
                !(toGive.holdingOwner?.Owner is Building_SMStorageUnit unit))
            {
                return true;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(unit.Map);
            if (pool == null || !pool.AllowsAutoWithdraw || !pool.IsStackUsable(toGive, null)) return false;
            int want = SMOrbitalTradeLogic.ComputeSellWithdrawCount(
                countToGive, toGive.stackCount, pool.AvailableToWithdraw(toGive, null));
            if (want <= 0) return false;

            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool);
            int got = pool.TryWithdrawToContainer(null, toGive, want, temp, out Thing withdrawn);
            if (got <= 0 || withdrawn == null || withdrawn.Destroyed) return false;
            temp.Remove(withdrawn);
            toGive = withdrawn;
            countToGive = withdrawn.stackCount;
            return true;
        }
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
            else if (staging == null && !bought.Destroyed && !bought.Spawned && bought.holdingOwner == null)
            {
                PlaceRemainder(bought, dropPos, map, ___pawn);
            }
            return false;
        }

        private static void PlaceRemainder(Thing item, IntVec3 pos, Map map, Pawn trader)
        {
            if (GenPlace.TryPlaceThing(item, pos, map, ThingPlaceMode.Near))
            {
                trader?.GetLord()?.extraForbiddenThings.Add(item);
                return;
            }
            MapComponent_StoragePool.Get(map)?.RescueOrphan(item, pos);
        }
    }
}
