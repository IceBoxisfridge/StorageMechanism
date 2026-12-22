using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // D0 atomic transporter (pod & shuttle) loading engine for S32.
    // Enforces strict 100% real original Mass pre-validation, unique-item identity protection,
    // non-merging atomic staging, and verified full-batch rollback on any partial failure.
    public static class SMPodLoaderEngine
    {
        public static bool IsPoolReadyForLogistics(Map map, out MapComponent_StoragePool pool)
        {
            pool = MapComponent_StoragePool.Get(map);
            if (map == null || pool == null) return false;
            if (!pool.HasActiveCore || !pool.AllowsAutoWithdraw) return false;
            if (WorldComponent_SMGlobalGrid.IsGravshipInTransit()) return false;
            return true;
        }

        public static bool IsPoolBoundToMap(MapComponent_StoragePool pool, Map map)
        {
            if (pool == null || map == null) return false;
            return ReferenceEquals(pool, MapComponent_StoragePool.Get(map)) && ReferenceEquals(pool.map, map);
        }

        public static bool TryGetTransporterGroupMassStats(CompTransporter transporter, Map map, out float groupUsage, out float groupCapacity)
        {
            groupUsage = float.PositiveInfinity;
            groupCapacity = 0f;
            if (transporter == null || map == null) return false;
            List<CompTransporter> group = transporter.TransportersInGroup(map);
            double usageSum = 0d;
            double capSum = 0d;
            if (group == null || group.Count == 0)
            {
                if (!SMPodLoaderLogic.IsFiniteNonNegative(transporter.MassUsage) || !SMPodLoaderLogic.IsFiniteNonNegative(transporter.MassCapacity))
                {
                    return false;
                }
                groupUsage = transporter.MassUsage;
                groupCapacity = transporter.MassCapacity;
                return true;
            }
            for (int i = 0; i < group.Count; i++)
            {
                CompTransporter t = group[i];
                if (t == null || t.parent == null || t.parent.Destroyed) continue;
                if (!SMPodLoaderLogic.IsFiniteNonNegative(t.MassUsage) || !SMPodLoaderLogic.IsFiniteNonNegative(t.MassCapacity))
                {
                    return false;
                }
                usageSum += t.MassUsage;
                capSum += t.MassCapacity;
            }
            groupUsage = (float)usageSum;
            groupCapacity = (float)capSum;
            return SMPodLoaderLogic.IsFiniteNonNegative(groupUsage) && SMPodLoaderLogic.IsFiniteNonNegative(groupCapacity);
        }

        public static bool TryGetTransporterRemainingMass(CompTransporter transporter, Map map, out float remainingMassKg)
        {
            remainingMassKg = 0f;
            if (transporter == null || map == null) return false;
            if (!TryGetTransporterGroupMassStats(transporter, map, out float groupUsage, out float groupCap))
            {
                return false;
            }
            return SMPodLoaderLogic.TryComputeEffectiveRemainingCapacity(
                transporter.MassUsage,
                transporter.MassCapacity,
                groupUsage,
                groupCap,
                out remainingMassKg);
        }

        public static SMLoadOutcome AutoFillTransporterManifest(
            MapComponent_StoragePool pool,
            object claimOwner,
            CompTransporter transporter,
            IntVec3 fallbackCell,
            int maxTransfers)
        {
            SMLoadOutcome outcome = default(SMLoadOutcome);
            if (!SMFeatureGate.AllowsTransporter(transporter) || transporter.parent == null || transporter.parent.Destroyed || transporter.Map == null || maxTransfers <= 0)
            {
                return outcome;
            }
            Map map = transporter.Map;
            if (!IsPoolBoundToMap(pool, map) || !IsPoolReadyForLogistics(map, out _))
            {
                return outcome;
            }
            if (!SMPodLoaderLogic.ShouldAutoLoadTransporter(
                transporter.parent.Faction == Faction.OfPlayer,
                transporter.LoadingInProgressOrReadyToLaunch,
                transporter.AnythingLeftToLoad,
                transporter.OverMassCapacity))
            {
                return outcome;
            }

            List<TransferableOneWay> left = transporter.leftToLoad;
            if (left == null || left.Count == 0) return outcome;

            CompShuttle shuttle = transporter.Shuttle;
            for (int i = left.Count - 1; i >= 0 && outcome.TransfersDone < maxTransfers; i--)
            {
                if (i >= left.Count) continue;
                TransferableOneWay tr = left[i];
                if (tr == null || tr.CountToTransfer <= 0 || !tr.HasAnyThing) continue;
                Thing template = tr.AnyThing;
                if (template == null || template is Pawn || template is Corpse) continue;

                int remainingNeed = tr.CountToTransfer;
                List<Thing> candidates = CollectMatchingPoolStacks(pool, claimOwner, template, shuttle);
                if (candidates.Count == 0) continue;

                for (int c = 0; c < candidates.Count && remainingNeed > 0 && outcome.TransfersDone < maxTransfers; c++)
                {
                    Thing cand = candidates[c];
                    if (cand == null || cand.Destroyed || !pool.IsStackUsable(cand, null)) continue;
                    int avail = pool.AvailableToWithdraw(cand, claimOwner);
                    if (avail <= 0) continue;

                    float unitMass = SMPodLoaderLogic.GetRealThingUnitMass(cand);
                    bool capValid = TryGetTransporterRemainingMass(transporter, map, out float remMass);
                    int want = Math.Min(remainingNeed, Math.Min(avail, cand.def.stackLimit));
                    int allowed = SMPodLoaderLogic.ComputeMaxCountByMass(capValid, remMass, unitMass, want);
                    if (allowed <= 0)
                    {
                        outcome.BlockedByMass++;
                        continue;
                    }

                    if (TryTransferStackToTransporter(pool, claimOwner, cand, allowed, transporter, fallbackCell, subtractFromManifest: true, out Thing delivered, out int moved, out float movedMass))
                    {
                        outcome.ItemsLoaded += moved;
                        outcome.MassLoadedKg += movedMass;
                        outcome.TransfersDone++;
                        remainingNeed -= moved;
                    }
                    else
                    {
                        outcome.BlockedByOther++;
                    }
                }
            }
            return outcome;
        }

        public static SMLoadOutcome DirectLoadToTransporter(
            MapComponent_StoragePool pool,
            object claimOwner,
            CompTransporter transporter,
            IReadOnlyList<KeyValuePair<Thing, int>> plan,
            IntVec3 fallbackCell)
        {
            SMLoadOutcome outcome = default(SMLoadOutcome);
            if (!SMFeatureGate.AllowsTransporter(transporter) || transporter.parent == null || transporter.parent.Destroyed || transporter.Map == null || plan == null || plan.Count == 0)
            {
                return outcome;
            }
            Map map = transporter.Map;
            if (!IsPoolBoundToMap(pool, map) || !IsPoolReadyForLogistics(map, out _) || transporter.parent.Faction != Faction.OfPlayer)
            {
                outcome.BlockedByOther++;
                return outcome;
            }

            // Full plan pre-validation before mutating any state.
            CompShuttle shuttle = transporter.Shuttle;
            List<SMMassBatchEntry> batch = new List<SMMassBatchEntry>(plan.Count);
            HashSet<Thing> seenStacks = new HashSet<Thing>();
            for (int i = 0; i < plan.Count; i++)
            {
                Thing s = plan[i].Key;
                int cnt = plan[i].Value;
                if (s == null || s.Destroyed || cnt <= 0) { outcome.BlockedByOther++; return outcome; }
                if (!seenStacks.Add(s)) { outcome.BlockedByOther++; return outcome; }
                if (s is Pawn || s is Corpse || !pool.IsStackUsable(s, null)) { outcome.BlockedByOther++; return outcome; }
                if (shuttle != null && !shuttle.IsAllowedNow(s)) { outcome.BlockedByOther++; return outcome; }
                int avail = pool.AvailableToWithdraw(s, claimOwner);
                if (cnt > avail || cnt > s.def.stackLimit) { outcome.BlockedByOther++; return outcome; }
                if (SMThingLedgerItemOps.IsUniqueInstance(s) && cnt != 1) { outcome.BlockedByOther++; return outcome; }
                batch.Add(new SMMassBatchEntry(SMPodLoaderLogic.GetRealThingUnitMass(s), cnt));
            }
            if (!TryGetTransporterRemainingMass(transporter, map, out float remMass) ||
                !SMPodLoaderLogic.CanFitBatch(0f, remMass, batch, out _))
            {
                outcome.BlockedByMass++;
                return outcome;
            }

            List<Thing> deliveredStacks = new List<Thing>(plan.Count);
            bool failed = false;
            for (int i = 0; i < plan.Count; i++)
            {
                Thing cand = plan[i].Key;
                int want = plan[i].Value;
                if (TryTransferStackToTransporter(pool, claimOwner, cand, want, transporter, fallbackCell, subtractFromManifest: false, out Thing delivered, out int moved, out float movedMass) &&
                    moved == want && delivered != null)
                {
                    deliveredStacks.Add(delivered);
                    outcome.ItemsLoaded += moved;
                    outcome.MassLoadedKg += movedMass;
                    outcome.TransfersDone++;
                }
                else
                {
                    if (delivered != null) deliveredStacks.Add(delivered);
                    outcome.BlockedByOther++;
                    failed = true;
                    break;
                }
            }

            if (failed)
            {
                bool allRecovered = RollbackTransporterDeliveries(pool, transporter, deliveredStacks, fallbackCell);
                outcome.ItemsLoaded = 0;
                outcome.TransfersDone = 0;
                outcome.MassLoadedKg = 0f;
                outcome.RolledBack = true;
                outcome.RollbackIncomplete = !allRecovered;
                return outcome;
            }

            if (transporter.LoadingInProgressOrReadyToLaunch && transporter.AnythingLeftToLoad)
            {
                for (int i = 0; i < deliveredStacks.Count; i++)
                {
                    Thing d = deliveredStacks[i];
                    if (d == null || d.Destroyed) continue;
                    try { transporter.SubtractFromToLoadList(d, d.stackCount, sendMessageOnFinished: true); }
                    catch (Exception ex) { Bootstrap.ReportError("PodLoaderEngine.DirectSubtractManifest", ex); }
                }
            }
            return outcome;
        }

        private static bool TryTransferStackToTransporter(
            MapComponent_StoragePool pool,
            object claimOwner,
            Thing candidate,
            int count,
            CompTransporter transporter,
            IntVec3 fallbackCell,
            bool subtractFromManifest,
            out Thing delivered,
            out int movedCount,
            out float movedMassKg)
        {
            delivered = null;
            movedCount = 0;
            movedMassKg = 0f;
            if (pool == null || candidate == null || candidate.Destroyed || count <= 0 || transporter?.innerContainer == null)
            {
                return false;
            }

            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            int withdrawn = pool.TryWithdrawToContainer(claimOwner, candidate, count, temp, out Thing received);
            if (withdrawn <= 0 || received == null || received.Destroyed || received.stackCount != withdrawn)
            {
                ReturnTempToPool(pool, temp, fallbackCell);
                return false;
            }

            float realUnitMass = SMPodLoaderLogic.GetRealThingUnitMass(received);
            if (!TryGetTransporterRemainingMass(transporter, transporter.Map, out float remMass) ||
                SMPodLoaderLogic.WouldExceedMassCapacity(0f, remMass, realUnitMass, received.stackCount))
            {
                ReturnTempToPool(pool, temp, fallbackCell);
                return false;
            }

            string defName = received.def?.defName;
            int stackCount = received.stackCount;
            bool added = false;
            try
            {
                // Disable stack merging so insertion is strictly all-or-nothing and preserves unique identity.
                added = transporter.innerContainer.TryAddOrTransfer(received, canMergeWithExistingStacks: false);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("PodLoaderEngine.AddToTransporter", ex);
                added = false;
            }

            if (!added || !transporter.innerContainer.Contains(received) || received.stackCount != stackCount)
            {
                if (transporter.innerContainer.Contains(received))
                {
                    pool.TryStoreFromOwner(transporter.innerContainer, received, received.stackCount);
                    if (!received.Destroyed && transporter.innerContainer.Contains(received))
                    {
                        pool.TryRescueOrphan(received, fallbackCell);
                    }
                }
                ReturnTempToPool(pool, temp, fallbackCell);
                return false;
            }

            if (subtractFromManifest && transporter.LoadingInProgressOrReadyToLaunch && transporter.AnythingLeftToLoad)
            {
                try
                {
                    transporter.SubtractFromToLoadList(received, stackCount, sendMessageOnFinished: true);
                }
                catch (Exception ex)
                {
                    Bootstrap.ReportError("PodLoaderEngine.SubtractFromToLoadList", ex);
                }
            }

            delivered = received;
            movedCount = stackCount;
            movedMassKg = realUnitMass * stackCount;
            try
            {
                pool.RecordAudit(SMAuditKind.PodAutoLoad, defName, movedCount, transporter.parent?.LabelShort ?? "Pod");
                pool.map?.resourceCounter?.UpdateResourceCounts();
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("PodLoaderEngine.PostCommitAudit", ex);
            }
            return true;
        }

        private static bool RollbackTransporterDeliveries(
            MapComponent_StoragePool pool,
            CompTransporter transporter,
            List<Thing> deliveredStacks,
            IntVec3 fallbackCell)
        {
            bool allRecovered = true;
            ThingOwner cont = transporter?.innerContainer;
            for (int i = deliveredStacks.Count - 1; i >= 0; i--)
            {
                Thing t = deliveredStacks[i];
                if (t == null || t.Destroyed) continue;
                ThingOwner owner = t.holdingOwner ?? cont;
                if (owner != null && owner.Contains(t))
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
                Bootstrap.ReportError("PodLoaderEngine.RollbackIncomplete", new InvalidOperationException("Some items could not be recovered from transporter during rollback."));
            }
            return allRecovered;
        }

        internal static List<Thing> CollectMatchingPoolStacks(
            MapComponent_StoragePool pool,
            object claimOwner,
            Thing template,
            CompShuttle shuttle)
        {
            List<Thing> result = new List<Thing>();
            if (pool == null || template == null || template.def == null) return result;
            List<Thing> stacks = pool.GetStacksOfDef(template.def);
            if (stacks == null || stacks.Count == 0) return result;
            bool templateUnique = SMThingLedgerItemOps.IsUniqueInstance(template);
            for (int i = 0; i < stacks.Count; i++)
            {
                Thing s = stacks[i];
                if (s == null || s.Destroyed || s is Pawn || s is Corpse) continue;
                if (!pool.IsStackUsable(s, null)) continue;
                if (pool.AvailableToWithdraw(s, claimOwner) <= 0) continue;
                bool candUnique = SMThingLedgerItemOps.IsUniqueInstance(s);
                if (templateUnique || candUnique)
                {
                    if (!ReferenceEquals(s, template) && s.thingIDNumber != template.thingIDNumber) continue;
                }
                else if (!TransferableUtility.TransferAsOne(s, template, TransferAsOneMode.PodsOrCaravanPacking))
                {
                    continue;
                }
                if (shuttle != null && !shuttle.IsAllowedNow(s)) continue;
                result.Add(s);
            }
            return result;
        }

        internal static void ReturnTempToPool(MapComponent_StoragePool pool, ThingOwner<Thing> temp, IntVec3 fallbackCell)
        {
            if (temp == null || temp.Count == 0) return;
            for (int i = temp.Count - 1; i >= 0; i--)
            {
                Thing r = temp[i];
                if (r != null && !r.Destroyed)
                {
                    pool.TryStoreFromOwner(temp, r, r.stackCount);
                }
            }
            if (temp.Count > 0)
            {
                pool.RescueAllFromTempOwner(temp, fallbackCell);
            }
        }
    }
}
