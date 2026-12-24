using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI.Group;

namespace StorageMechanism
{
    // D0 atomic caravan inventory loading and instant-dispatch engine for S32.
    // Strictly enforces 100% real original Mass pre-validation per carrier and per caravan,
    // Fail-Closed mass stats, explicit dispatch status, and verified atomic rollback on failure.
    public static class SMCaravanDispatchEngine
    {
        public static List<Pawn> CollectEligibleCaravanPawns(Map map)
        {
            List<Pawn> result = new List<Pawn>();
            if (map == null) return result;
            List<Pawn> sendable = Dialog_FormCaravan.AllSendablePawns(map, reform: false);
            if (sendable == null) return result;
            for (int i = 0; i < sendable.Count; i++)
            {
                Pawn p = sendable[i];
                if (p == null || p.Dead || p.Destroyed || !p.Spawned || p.Map != map || p.Downed) continue;
                if (p.Faction != Faction.OfPlayer || p.IsQuestLodger()) continue;
                if (p.InMentalState || p.inventory?.innerContainer == null) continue;
                if (p.GetLord() != null) continue;
                if (!MassUtility.CanEverCarryAnything(p)) continue;
                result.Add(p);
            }
            return result;
        }

        public static List<Lord> CollectFormingCaravanLords(Map map)
        {
            List<Lord> result = new List<Lord>();
            List<Lord> lords = map?.lordManager?.lords;
            if (lords == null) return result;
            for (int i = 0; i < lords.Count; i++)
            {
                Lord l = lords[i];
                if (l != null && l.Map == map && l.faction == Faction.OfPlayer &&
                    l.LordJob is LordJob_FormAndSendCaravan && l.ownedPawns != null && l.ownedPawns.Count > 0)
                {
                    result.Add(l);
                }
            }
            return result;
        }

        // Fail-Closed: returns false if ANY participating pawn has NaN/Inf/negative mass or capacity.
        public static bool TryComputePawnGroupMassStats(IReadOnlyList<Pawn> pawns, out float currentMassKg, out float totalCapacityKg)
        {
            currentMassKg = 0f;
            totalCapacityKg = 0f;
            if (pawns == null) return false;
            double usedSum = 0d;
            double capSum = 0d;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p.Dead || p.Destroyed) continue;
                float cap = MassUtility.Capacity(p);
                float used = MassUtility.GearAndInventoryMass(p);
                if (!SMPodLoaderLogic.IsFiniteNonNegative(cap) || !SMPodLoaderLogic.IsFiniteNonNegative(used))
                {
                    currentMassKg = float.PositiveInfinity;
                    totalCapacityKg = 0f;
                    return false;
                }
                capSum += cap;
                usedSum += used;
            }
            currentMassKg = (float)usedSum;
            totalCapacityKg = (float)capSum;
            return SMPodLoaderLogic.IsFiniteNonNegative(currentMassKg) && SMPodLoaderLogic.IsFiniteNonNegative(totalCapacityKg);
        }

        public static SMLoadOutcome LoadItemsIntoCaravanPawns(
            MapComponent_StoragePool pool,
            object claimOwner,
            IReadOnlyList<Pawn> pawns,
            IReadOnlyList<KeyValuePair<Thing, int>> plan,
            IntVec3 fallbackCell,
            bool departImmediately,
            Map map)
        {
            SMLoadOutcome outcome = default(SMLoadOutcome);
            if (map == null || pawns == null || pawns.Count == 0 ||
                !SMPodLoaderEngine.IsPoolBoundToMap(pool, map) ||
                !SMPodLoaderEngine.IsPoolReadyForLogistics(map, out _))
            {
                outcome.BlockedByOther++;
                return outcome;
            }
            if (departImmediately && (Find.World == null || !map.Tile.Valid))
            {
                outcome.BlockedByOther++;
                return outcome;
            }

            List<Pawn> validPawns = new List<Pawn>(pawns.Count);
            HashSet<Pawn> seenPawns = new HashSet<Pawn>();
            int capableColonists = 0;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || !seenPawns.Add(p)) continue;
                if (p.Dead || p.Destroyed || !p.Spawned || p.Map != map || p.Downed) continue;
                if (p.Faction != Faction.OfPlayer || p.IsQuestLodger() || p.inventory?.innerContainer == null) continue;
                if (departImmediately && p.GetLord() != null) continue;
                validPawns.Add(p);
                if (p.IsFreeColonist && !p.InMentalState) capableColonists++;
            }
            if (validPawns.Count == 0 || (departImmediately && capableColonists <= 0))
            {
                outcome.BlockedByOther++;
                return outcome;
            }

            if (!TryComputePawnGroupMassStats(validPawns, out float currentMass, out float totalCap))
            {
                outcome.BlockedByMass++;
                return outcome;
            }

            List<SMMassBatchEntry> batch = new List<SMMassBatchEntry>();
            HashSet<Thing> seenPlan = new HashSet<Thing>();
            if (plan != null)
            {
                for (int i = 0; i < plan.Count; i++)
                {
                    Thing s = plan[i].Key;
                    int cnt = plan[i].Value;
                    if (s == null || s.Destroyed || cnt <= 0 || !seenPlan.Add(s)) { outcome.BlockedByOther++; return outcome; }
                    if (s is Pawn || s is Corpse || !pool.IsStackUsable(s, null)) { outcome.BlockedByOther++; return outcome; }
                    if (cnt > pool.AvailableToWithdraw(s, claimOwner)) { outcome.BlockedByOther++; return outcome; }
                    if (SMThingLedgerItemOps.IsUniqueInstance(s) && cnt != 1) { outcome.BlockedByOther++; return outcome; }
                    batch.Add(new SMMassBatchEntry(SMPodLoaderLogic.GetRealThingUnitMass(s), cnt));
                }
            }
            if (!SMPodLoaderLogic.TryComputeBatchTotalMass(batch, out float batchMass) ||
                !SMPodLoaderLogic.CanFitBatch(currentMass, totalCap, batch, out _))
            {
                outcome.BlockedByMass++;
                return outcome;
            }
            if (departImmediately && !SMPodLoaderLogic.CanInstantDispatchCaravan(
                pool.HasActiveCore, pool.AllowsAutoWithdraw, WorldComponent_SMGlobalGrid.IsGravshipInTransit(),
                capableColonists, currentMass, batchMass, totalCap))
            {
                outcome.BlockedByMass++;
                return outcome;
            }

            List<KeyValuePair<Pawn, Thing>> delivered = new List<KeyValuePair<Pawn, Thing>>();
            List<float> freeSpaces = new List<float>(validPawns.Count);
            for (int i = 0; i < validPawns.Count; i++)
            {
                float fs = MassUtility.FreeSpace(validPawns[i]);
                freeSpaces.Add(SMPodLoaderLogic.IsFiniteNonNegative(fs) ? fs : 0f);
            }

            bool failed = false;
            if (plan != null)
            {
                for (int i = 0; i < plan.Count; i++)
                {
                    Thing cand = plan[i].Key;
                    int want = plan[i].Value;
                    if (cand == null || cand.Destroyed || want <= 0 || !pool.IsStackUsable(cand, null))
                    {
                        outcome.BlockedByOther++;
                        failed = true;
                        break;
                    }

                    float unitMass = SMPodLoaderLogic.GetRealThingUnitMass(cand);
                    int remaining = want;
                    while (remaining > 0)
                    {
                        int chunk = Math.Min(remaining, cand.def.stackLimit);
                        int carrierIdx = SMPodLoaderLogic.SelectBestCarrierIndex(freeSpaces, unitMass);
                        if (carrierIdx < 0) { outcome.BlockedByMass++; failed = true; break; }
                        int fitOnCarrier = SMPodLoaderLogic.ComputeMaxCountByMass(true, freeSpaces[carrierIdx], unitMass, chunk);
                        if (fitOnCarrier <= 0) { outcome.BlockedByMass++; failed = true; break; }

                        ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
                        int moved = pool.TryWithdrawToContainer(claimOwner, cand, fitOnCarrier, temp, out Thing received);
                        if (moved <= 0 || received == null || received.Destroyed || received.stackCount != moved)
                        {
                            SMPodLoaderEngine.ReturnTempToPool(pool, temp, fallbackCell);
                            failed = true;
                            break;
                        }

                        Pawn carrier = validPawns[carrierIdx];
                        if (MassUtility.WillBeOverEncumberedAfterPickingUp(carrier, received, received.stackCount))
                        {
                            SMPodLoaderEngine.ReturnTempToPool(pool, temp, fallbackCell);
                            outcome.BlockedByMass++;
                            failed = true;
                            break;
                        }

                        int countNow = received.stackCount;
                        bool added;
                        try
                        {
                            added = carrier.inventory.innerContainer.TryAddOrTransfer(received, canMergeWithExistingStacks: false);
                        }
                        catch (Exception ex)
                        {
                            Bootstrap.ReportError("CaravanDispatchEngine.AddToPawnInventory", ex);
                            added = carrier.inventory.innerContainer.Contains(received);
                        }

                        if (!added || !carrier.inventory.innerContainer.Contains(received))
                        {
                            SMPodLoaderEngine.ReturnTempToPool(pool, temp, fallbackCell);
                            failed = true;
                            break;
                        }

                        delivered.Add(new KeyValuePair<Pawn, Thing>(carrier, received));
                        float realMass = SMPodLoaderLogic.GetRealThingUnitMass(received) * countNow;
                        freeSpaces[carrierIdx] = Math.Max(0f, freeSpaces[carrierIdx] - realMass);
                        outcome.ItemsLoaded = SMCapacityMath.ClampToInt((long)outcome.ItemsLoaded + countNow);
                        outcome.MassLoadedKg += realMass;
                        outcome.TransfersDone++;
                        remaining -= countNow;
                    }
                    if (failed) break;
                }
            }

            if (failed)
            {
                bool allRecovered = RollbackDeliveredToPool(pool, delivered, map, fallbackCell);
                outcome.ItemsLoaded = 0;
                outcome.TransfersDone = 0;
                outcome.MassLoadedKg = 0f;
                outcome.RolledBack = true;
                outcome.RollbackIncomplete = !allRecovered;
                return outcome;
            }

            if (departImmediately)
            {
                try
                {
                    PlanetTile tile = map.Tile;
                    CaravanFormingUtility.FormAndCreateCaravan(validPawns, Faction.OfPlayer, tile, tile, PlanetTile.Invalid);
                    outcome.Dispatched = true;
                }
                catch (Exception ex)
                {
                    Bootstrap.ReportError("CaravanDispatchEngine.FormAndCreateCaravan", ex);
                    bool allRecovered = RollbackDeliveredToPool(pool, delivered, map, fallbackCell);
                    outcome.ItemsLoaded = 0;
                    outcome.TransfersDone = 0;
                    outcome.MassLoadedKg = 0f;
                    outcome.Dispatched = false;
                    outcome.RolledBack = true;
                    outcome.RollbackIncomplete = !allRecovered;
                    return outcome;
                }
            }

            try
            {
                pool.RecordAudit(SMAuditKind.CaravanInstantLoad, null, outcome.ItemsLoaded, departImmediately ? "InstantDepart" : "LoadPacks");
                map.resourceCounter?.UpdateResourceCounts();
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CaravanDispatchEngine.CaravanAudit", ex);
            }
            return outcome;
        }

        public static SMLoadOutcome FillFormingCaravanManifest(
            MapComponent_StoragePool pool,
            object claimOwner,
            Lord lord,
            IntVec3 fallbackCell)
        {
            SMLoadOutcome outcome = default(SMLoadOutcome);
            if (lord == null || !(lord.LordJob is LordJob_FormAndSendCaravan job) || lord.Map == null)
            {
                return outcome;
            }
            Map map = lord.Map;
            if (!SMPodLoaderEngine.IsPoolBoundToMap(pool, map) || !SMPodLoaderEngine.IsPoolReadyForLogistics(map, out _)) return outcome;
            if (job.transferables == null || job.transferables.Count == 0) return outcome;

            List<Pawn> pawns = lord.ownedPawns;
            if (pawns == null || pawns.Count == 0) return outcome;

            for (int i = 0; i < job.transferables.Count; i++)
            {
                TransferableOneWay tr = job.transferables[i];
                if (tr == null || tr.CountToTransfer <= 0 || !tr.HasAnyThing) continue;
                Thing template = tr.AnyThing;
                if (template == null || template is Pawn || template is Corpse) continue;

                // Account for matching items already packed in caravan pawns' inventories.
                int alreadyInPacks = CountMatchingInPawnInventories(pawns, template);
                int need = Math.Max(0, tr.CountToTransfer - alreadyInPacks);
                if (need <= 0) continue;

                List<Thing> candidates = SMPodLoaderEngine.CollectMatchingPoolStacks(pool, claimOwner, template, null);
                for (int c = 0; c < candidates.Count && need > 0; c++)
                {
                    Thing cand = candidates[c];
                    int avail = pool.AvailableToWithdraw(cand, claimOwner);
                    int ask = Math.Min(need, Math.Min(avail, cand.def.stackLimit));
                    if (ask <= 0) continue;

                    var single = new List<KeyValuePair<Thing, int>>(1) { new KeyValuePair<Thing, int>(cand, ask) };
                    SMLoadOutcome step = LoadItemsIntoCaravanPawns(pool, claimOwner, pawns, single, fallbackCell, departImmediately: false, map: map);
                    if (step.ItemsLoaded > 0)
                    {
                        outcome.ItemsLoaded = SMCapacityMath.ClampToInt((long)outcome.ItemsLoaded + step.ItemsLoaded);
                        outcome.MassLoadedKg += step.MassLoadedKg;
                        outcome.TransfersDone += step.TransfersDone;
                        need -= step.ItemsLoaded;
                    }
                    else
                    {
                        outcome.BlockedByMass += step.BlockedByMass;
                        outcome.BlockedByOther += step.BlockedByOther;
                        outcome.RollbackIncomplete |= step.RollbackIncomplete;
                    }
                }
            }
            return outcome;
        }

        private static int CountMatchingInPawnInventories(IReadOnlyList<Pawn> pawns, Thing template)
        {
            if (pawns == null || template == null) return 0;
            bool unique = SMThingLedgerItemOps.IsUniqueInstance(template);
            long total = 0;
            for (int i = 0; i < pawns.Count; i++)
            {
                ThingOwner inv = pawns[i]?.inventory?.innerContainer;
                if (inv == null) continue;
                for (int j = 0; j < inv.Count; j++)
                {
                    Thing item = inv[j];
                    if (item == null || item.Destroyed || item.def != template.def) continue;
                    if (unique)
                    {
                        if (ReferenceEquals(item, template) || item.thingIDNumber == template.thingIDNumber) total += item.stackCount;
                    }
                    else if (TransferableUtility.TransferAsOne(item, template, TransferAsOneMode.PodsOrCaravanPacking))
                    {
                        total += item.stackCount;
                    }
                }
            }
            return SMCapacityMath.ClampToInt(total);
        }

        private static bool RollbackDeliveredToPool(
            MapComponent_StoragePool pool,
            List<KeyValuePair<Pawn, Thing>> delivered,
            Map map,
            IntVec3 fallbackCell)
        {
            bool allRecovered = true;
            for (int i = delivered.Count - 1; i >= 0; i--)
            {
                Pawn p = delivered[i].Key;
                Thing t = delivered[i].Value;
                if (t == null || t.Destroyed) continue;
                // Only pull items back from pawns that are still on this map (never strip an already-departed world caravan).
                if (p != null && (!p.Spawned || p.Map != map))
                {
                    allRecovered = false;
                    continue;
                }
                ThingOwner owner = p?.inventory?.innerContainer;
                if (owner == null || !owner.Contains(t)) allRecovered = false;
                else
                {
                    pool.TryStoreFromOwner(owner, t, t.stackCount);
                    if (!t.Destroyed && owner.Contains(t))
                    {
                        pool.TryRescueOrphan(t, fallbackCell);
                    }
                    if (!t.Destroyed && owner.Contains(t))
                    {
                        allRecovered = false;
                    }
                }
            }
            if (!allRecovered)
            {
                Bootstrap.ReportError("CaravanDispatchEngine.RollbackIncomplete", new InvalidOperationException("Some items could not be recovered during caravan rollback."));
            }
            return allRecovered;
        }
    }
}
