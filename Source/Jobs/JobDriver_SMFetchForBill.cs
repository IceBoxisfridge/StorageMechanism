using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed class JobDriver_SMFetchForBill : JobDriver
    {
        private const int CurrentSchemaVersion = 1;

        private int schemaVersion = CurrentSchemaVersion;
        private bool finishRegistered;
        private bool finalizerRegistered;
        private bool fetched;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref schemaVersion, "schemaVersion", CurrentSchemaVersion);
            Scribe_Values.Look(ref fetched, "fetched", false);
        }

        private void EnsureHooks()
        {
            if (!finishRegistered)
            {
                finishRegistered = true;
                AddFinishAction(delegate
                {
                    MapComponent_StoragePool.Get(pawn?.Map)?.ReleaseOutgoing(this);
                });
            }
            if (!finalizerRegistered)
            {
                finalizerRegistered = true;
                SetFinalizerJob(delegate(JobCondition cond)
                {
                    if (cond != JobCondition.Succeeded || !fetched || job.bill == null || job.bill.DeletedOrDereferenced)
                    {
                        return null;
                    }
                    Thing giver = job.targetA.Thing;
                    if (giver == null || giver.Destroyed || !giver.Spawned)
                    {
                        return null;
                    }
                    Job doBill = JobMaker.MakeJob(JobDefOf.DoBill, giver);
                    doBill.bill = job.bill;
                    doBill.haulMode = job.haulMode != HaulMode.Undefined ? job.haulMode : HaulMode.ToCellNonStorage;
                    doBill.targetQueueB = new List<LocalTargetInfo>(job.targetQueueB);
                    doBill.countQueue = new List<int>(job.countQueue);
                    return doBill;
                });
            }
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            EnsureHooks();
            if (!pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed))
            {
                return false;
            }
            if (job.targetQueueB == null || job.countQueue == null || job.targetQueueB.Count != job.countQueue.Count)
            {
                return false;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            ISMTerminal term = SMTerminalResolver.Resolve(job.targetB.Thing);
            if (pool == null || term == null || !term.IsActive)
            {
                return false;
            }

            for (int i = 0; i < job.targetQueueB.Count; i++)
            {
                Thing item = job.targetQueueB[i].Thing;
                int count = job.countQueue[i];
                if (item == null || item.Destroyed || count <= 0)
                {
                    pool.ReleaseOutgoing(this);
                    return false;
                }
                if (SMDoBillPatches.IsVaultStoredThing(item))
                {
                    if (!pool.IsStackUsable(item, pawn) || pool.ReserveOutgoing(this, item, count) < count)
                    {
                        pool.ReleaseOutgoing(this);
                        return false;
                    }
                }
                else
                {
                    if (!pawn.Reserve(item, job, 1, count, null, errorOnFailed))
                    {
                        pool.ReleaseOutgoing(this);
                        return false;
                    }
                }
            }
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            EnsureHooks();
            this.FailOnDestroyedNullOrForbidden(TargetIndex.A);
            this.FailOnDestroyedNullOrForbidden(TargetIndex.B);

            ISMTerminal termInit = SMTerminalResolver.Resolve(job.targetB.Thing);
            Toil gotoTerm = (termInit != null && termInit.TerminalKind == SMTerminalKind.BulkheadPort && termInit.AccessCell.IsValid)
                ? Toils_Goto.GotoCell(termInit.AccessCell, PathEndMode.OnCell)
                : Toils_Goto.GotoThing(TargetIndex.B, termInit != null ? termInit.AccessPathMode : PathEndMode.Touch);

            yield return gotoTerm
                .FailOn(() =>
                {
                    ISMTerminal cur = SMTerminalResolver.Resolve(job.targetB.Thing);
                    return cur == null || cur.AsBuilding == null || !cur.IsActive || !cur.IsAccessUsable || cur.AsBuilding.IsForbidden(pawn) || job.bill == null || job.bill.DeletedOrDereferenced;
                });

            Toil dispense = ToilMaker.MakeToil("DispenseBillIngredientsAtTerminal");
            dispense.initAction = delegate
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                ISMTerminal term = SMTerminalResolver.Resolve(job.targetB.Thing);
                if (pool == null || !pool.AllowsAutoWithdraw || term == null || term.AsBuilding == null || !term.IsActive || !term.IsAccessUsable || term.AsBuilding.IsForbidden(pawn) || job.bill == null || job.bill.DeletedOrDereferenced)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }

                // Stage all withdrawals into a temp container first so partial failure or exception never loses items!
                ThingOwner<Thing> staging = new ThingOwner<Thing>(pool);
                List<int> vaultIndices = new List<int>(job.targetQueueB.Count);
                List<Thing> stagedItems = new List<Thing>(job.targetQueueB.Count);
                List<Thing> droppedList = new List<Thing>(job.targetQueueB.Count);
                IntVec3 preferredDrop = term.DropCell;
                bool succeeded = false;
                try
                {
                    for (int i = 0; i < job.targetQueueB.Count; i++)
                    {
                        Thing item = job.targetQueueB[i].Thing;
                        int count = job.countQueue[i];
                        if (!SMDoBillPatches.IsVaultStoredThing(item)) continue;
                        if (!pool.IsStackUsable(item, pawn)) { EndJobWith(JobCondition.Incompletable); return; }
                        int got = pool.TryWithdrawToContainer(this, item, count, staging, out Thing recv);
                        if (got < count || recv == null) { EndJobWith(JobCondition.Incompletable); return; }
                        vaultIndices.Add(i);
                        stagedItems.Add(recv);
                    }

                    if (pawn.Spawned && pawn.Position.InBounds(pawn.Map) && pawn.Position.Standable(pawn.Map) && !SMSafeDropResolver.IsCellInVacuum(pawn.Map, pawn.Position))
                    {
                        preferredDrop = pawn.Position;
                    }
                    for (int k = 0; k < stagedItems.Count; k++)
                    {
                        Thing sItem = stagedItems[k];
                        if (!SMSafeDropResolver.TryResolveDropCell(pawn.Map, preferredDrop, sItem, out IntVec3 safeCell, out _, requireCurrentMap: false)
                            || !staging.TryDrop(sItem, safeCell, pawn.Map, ThingPlaceMode.Direct, out Thing dropped) || dropped == null)
                        {
                            EndJobWith(JobCondition.Incompletable);
                            return;
                        }
                        pool.GrantReabsorbLease(dropped, SMDirectLinkLogic.DirectBillReabsorbLeaseTicks);
                        droppedList.Add(dropped);
                        job.targetQueueB[vaultIndices[k]] = dropped;
                    }

                    CoalesceDuplicateTargets(job.targetQueueB, job.countQueue);
                    succeeded = true;
                    fetched = true;
                }
                catch (System.Exception ex)
                {
                    Bootstrap.ReportError("JobDriver_SMFetchForBill.Dispense", ex);
                    EndJobWith(JobCondition.Incompletable);
                }
                finally
                {
                    if (!succeeded)
                    {
                        for (int r = 0; r < droppedList.Count; r++)
                        {
                            if (droppedList[r] != null && droppedList[r].Spawned) pool.TryStoreSpawned(droppedList[r]);
                        }
                    }
                    if (staging.Count > 0) RefundStagedToVault(pool, staging, preferredDrop);
                }
            };
            dispense.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return dispense;
        }

        internal static void CoalesceDuplicateTargets(List<LocalTargetInfo> targets, List<int> counts)
        {
            if (targets == null || counts == null) return;
            for (int i = targets.Count - 1; i >= 0; i--)
            {
                Thing cur = targets[i].Thing;
                if (cur == null || cur.Destroyed) continue;
                int dupIdx = -1;
                for (int j = 0; j < i; j++)
                {
                    if (targets[j].Thing == cur)
                    {
                        dupIdx = j;
                        break;
                    }
                }
                if (dupIdx >= 0 && dupIdx < counts.Count && i < counts.Count)
                {
                    counts[dupIdx] = System.Math.Min(cur.stackCount, counts[dupIdx] + counts[i]);
                    targets.RemoveAt(i);
                    counts.RemoveAt(i);
                }
                else if (i < counts.Count && counts[i] > cur.stackCount)
                {
                    counts[i] = cur.stackCount;
                }
            }
        }

        private void RefundStagedToVault(MapComponent_StoragePool pool, ThingOwner<Thing> staging, IntVec3 fallbackCell)
        {
            if (pool == null || staging == null)
            {
                return;
            }
            for (int i = staging.Count - 1; i >= 0; i--)
            {
                Thing t = staging[i];
                if (t != null && !t.Destroyed)
                {
                    pool.TryStoreFromOwner(staging, t, t.stackCount);
                }
            }
            if (staging.Count > 0)
            {
                pool.RescueAllFromTempOwner(staging, fallbackCell);
            }
        }
    }
}
