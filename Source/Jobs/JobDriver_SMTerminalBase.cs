using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // ==================== JobDrivers ====================

    public abstract class JobDriver_SMTerminalBase : JobDriver
    {
        private const int CurrentSchemaVersion = 1;

        private int schemaVersion = CurrentSchemaVersion;
        private bool finishRegistered;
        protected bool hasReservation;
        protected int reservedCount;
        protected bool withdrawn;
        protected MapComponent_StoragePool reservedPool;

        protected ISMTerminal Terminal => SMTerminalResolver.Resolve(job.GetTarget(TargetIndex.A).Thing);
        protected Thing TargetStack => job.GetTarget(TargetIndex.C).Thing;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref schemaVersion, "schemaVersion", CurrentSchemaVersion);
            Scribe_Values.Look(ref withdrawn, "withdrawn", false);
        }

        protected void EnsureFinishAction()
        {
            if (finishRegistered)
            {
                return;
            }
            finishRegistered = true;
            AddFinishAction(delegate(JobCondition condition)
            {
                MapComponent_StoragePool pool = reservedPool ?? MapComponent_StoragePool.Get(pawn?.Map);
                pool?.ReleaseOutgoing(this);
                if (withdrawn && pawn?.Spawned == true && pawn.carryTracker?.CarriedThing is Thing carried
                    && carried == TargetStack && pool != null)
                {
                    pool.GrantReabsorbLease(carried);
                    if (condition != JobCondition.Succeeded)
                        pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _, pool.LeasePlacement);
                }
                reservedPool = null;
                hasReservation = false;
                reservedCount = 0;
            });
        }

        protected bool TryReserveVaultStack()
        {
            EnsureFinishAction();
            ISMTerminal term = Terminal;
            Thing stack = TargetStack;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn?.Map);
            if (pool == null || !pool.AllowsAutoWithdraw || term == null || !term.IsActive || stack == null || stack.Destroyed || job.count <= 0)
            {
                return false;
            }
            if (!pool.IsStackUsable(stack, pawn))
            {
                return false;
            }
            int granted = pool.ReserveOutgoing(this, stack, job.count);
            if (granted <= 0)
            {
                return false;
            }
            reservedPool = pool;
            hasReservation = true;
            reservedCount = granted;
            job.count = granted;
            return true;
        }

        protected bool TryWithdrawAtTerminal(ThingOwner dest, int desiredCount, out Thing received)
        {
            received = null;
            EnsureFinishAction();
            ISMTerminal term = Terminal;
            Thing stack = TargetStack;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn?.Map);
            if (pool == null || !pool.AllowsAutoWithdraw || !pool.IsTerminalAccessAllowed(pawn, term) || stack == null || stack.Destroyed || dest == null)
            {
                return false;
            }
            if (!pool.IsStackUsable(stack, pawn))
            {
                return false;
            }
            if (!hasReservation || reservedCount <= 0)
            {
                if (!TryReserveVaultStack())
                {
                    return false;
                }
            }
            int count = Math.Min(desiredCount, reservedCount);
            if (count <= 0)
            {
                return false;
            }
            int moved = pool.TryWithdrawToContainer(this, stack, count, dest, out received);
            hasReservation = false;
            reservedCount = 0;
            if (moved > 0 && received != null && !received.Destroyed)
            {
                withdrawn = true;
                job.SetTarget(TargetIndex.C, received);
                return true;
            }
            return false;
        }

        protected Toil GotoTerminalToil(TargetIndex terminalInd = TargetIndex.A)
        {
            ISMTerminal t = SMTerminalResolver.Resolve(job.GetTarget(terminalInd).Thing);
            Toil gotoToil = (t != null && t.TerminalKind == SMTerminalKind.BulkheadPort && t.AccessCell.IsValid)
                ? Toils_Goto.GotoCell(t.AccessCell, PathEndMode.OnCell)
                : Toils_Goto.GotoThing(terminalInd, t != null ? t.AccessPathMode : PathEndMode.Touch);
            return gotoToil
                .FailOn(() =>
                {
                    ISMTerminal cur = SMTerminalResolver.Resolve(job.GetTarget(terminalInd).Thing);
                    MapComponent_StoragePool p = MapComponent_StoragePool.Get(pawn?.Map);
                    return p == null || !p.AllowsAutoWithdraw || !p.IsTerminalAccessAllowed(pawn, cur);
                });
        }
    }

    public sealed class JobDriver_SMDeliverConstruction : JobDriver_SMTerminalBase
    {
        private bool finalizerRegistered;
        private int neededBeforeDeposit = -1;

        private void EnsureConstructFinalizer()
        {
            if (finalizerRegistered) return;
            finalizerRegistered = true;
            SetFinalizerJob(delegate(JobCondition condition)
            {
                if (condition != JobCondition.Succeeded || !job.playerForced || !withdrawn) return null;
                if (!(job.targetB.Thing is Frame frame) || frame.Destroyed || !frame.Spawned || frame.Map != pawn.Map || frame.IsForbidden(pawn)) return null;
                if (frame.IsCompleted())
                {
                    if (pawn.workSettings != null && pawn.workSettings.WorkIsActive(WorkTypeDefOf.Construction)
                        && GenConstruct.CanConstruct(frame, pawn, true, true))
                    {
                        Job finish = JobMaker.MakeJob(JobDefOf.FinishFrame, frame);
                        finish.playerForced = true;
                        return finish;
                    }
                    return null;
                }
                int remainingNow = SumMissingMaterialCount(frame);
                if (neededBeforeDeposit <= 0 || remainingNow >= neededBeforeDeposit) return null;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw || pawn.carryTracker == null) return null;
                List<ThingDefCountClass> cost = frame.TotalMaterialCost();
                if (cost == null) return null;
                for (int i = 0; i < cost.Count; i++)
                {
                    ThingDefCountClass entry = cost[i];
                    if (entry?.thingDef == null) continue;
                    int need = Patch_GenConstructCanGetResources.GetDeliverableNeed(frame, entry.thingDef, pawn);
                    int space = need > 0 ? pawn.carryTracker.AvailableStackSpace(entry.thingDef) : 0;
                    if (space <= 0) continue;
                    if (pool.TryFindStackOfDef(pawn, entry.thingDef, out ISMTerminal term, out Thing stack, out int avail, Danger.Deadly))
                    {
                        int take = Math.Min(need, Math.Min(space, avail));
                        if (take <= 0) continue;
                        Job next = JobMaker.MakeJob(SMJobDefOf.SM_DeliverConstruction, term.AsBuilding, frame, stack);
                        next.count = take;
                        next.haulMode = HaulMode.ToContainer;
                        next.playerForced = true;
                        return next;
                    }
                }
                return null;
            });
        }

        private static int SumMissingMaterialCount(IConstructible c)
        {
            List<ThingDefCountClass> cost = c?.TotalMaterialCost();
            if (cost == null) return 0;
            int total = 0;
            for (int i = 0; i < cost.Count; i++)
            {
                if (cost[i]?.thingDef != null) total += Math.Max(0, c.ThingCountNeeded(cost[i].thingDef));
            }
            return total;
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            EnsureConstructFinalizer();
            if (!pawn.Reserve(job.targetB, job, 1, -1, null, errorOnFailed))
            {
                return false;
            }
            return TryReserveVaultStack();
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            EnsureFinishAction();
            EnsureConstructFinalizer();
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOnDestroyedNullOrForbidden(TargetIndex.B);

            yield return GotoTerminalToil(TargetIndex.A);

            Toil withdraw = ToilMaker.MakeToil("WithdrawConstructionMaterial");
            withdraw.initAction = delegate
            {
                IConstructible c = job.targetB.Thing as IConstructible;
                Thing stack = TargetStack;
                if (c == null || stack == null || stack.Destroyed)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                int needed = Patch_GenConstructCanGetResources.GetDeliverableNeed(c, stack.def, pawn);
                if (needed <= 0)
                {
                    EndJobWith(JobCondition.Succeeded);
                    return;
                }
                int space = pawn.carryTracker.AvailableStackSpace(stack.def);
                int desired = Math.Min(needed, space);
                if (!TryWithdrawAtTerminal(pawn.carryTracker.innerContainer, desired, out Thing received))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                job.count = received.stackCount;
            };
            withdraw.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return withdraw;

            yield return Toils_Goto.GotoBuild(TargetIndex.B);
            yield return Toils_Goto.MoveOffTargetBlueprint(TargetIndex.B);

            Toil makeFrame = ToilMaker.MakeToil("MakeSolidThingFromBlueprintIfNecessary");
            makeFrame.initAction = delegate
            {
                if (job.targetB.Thing is Blueprint bp)
                {
                    if (bp.TryReplaceWithSolidThing(pawn, out Thing created, out bool ended))
                    {
                        if (ended)
                        {
                            EndJobWith(JobCondition.Succeeded);
                            return;
                        }
                        if (created != null)
                        {
                            job.SetTarget(TargetIndex.B, created);
                            if (!pawn.Reserve(created, job, 1, -1, null, false))
                                EndJobWith(JobCondition.Incompletable);
                        }
                    }
                    else
                    {
                        EndJobWith(JobCondition.Incompletable);
                    }
                }
                if (job.targetB.Thing is IConstructible targetC) neededBeforeDeposit = SumMissingMaterialCount(targetC);
            };
            makeFrame.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return makeFrame;

            yield return Toils_Haul.DepositHauledThingInContainer(TargetIndex.B, TargetIndex.None);
        }
    }

    public sealed class JobDriver_SMTakeMedicineAndTend : JobDriver_SMTerminalBase
    {
        private bool finalizerRegistered;

        private void EnsureFinalizer()
        {
            if (finalizerRegistered)
            {
                return;
            }
            finalizerRegistered = true;
            SetFinalizerJob(delegate(JobCondition condition)
            {
                Pawn patient = job.targetB.Thing as Pawn;
                Thing med = withdrawn ? TargetStack : null;
                if (condition == JobCondition.Succeeded && med != null && !med.Destroyed && patient != null && !patient.Dead && patient.Spawned)
                {
                    return JobMaker.MakeJob(JobDefOf.TendPatient, patient, med);
                }
                return null;
            });
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (!pawn.Reserve(job.targetB, job, 1, -1, null, errorOnFailed))
            {
                return false;
            }
            if (!TryReserveVaultStack())
            {
                return false;
            }
            EnsureFinalizer();
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            EnsureFinishAction();
            EnsureFinalizer();
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOnDestroyedOrNull(TargetIndex.B);

            yield return GotoTerminalToil(TargetIndex.A);

            Toil withdraw = ToilMaker.MakeToil("WithdrawMedicineAtTerminal");
            withdraw.initAction = delegate
            {
                Pawn patient = job.targetB.Thing as Pawn;
                if (patient == null || patient.Dead || patient.Map != pawn.Map || TargetStack?.def == null ||
                    (patient.playerSettings != null && !patient.playerSettings.medCare.AllowsMedicine(TargetStack.def)))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                int needed = Math.Max(1, Medicine.GetMedicineCountToFullyHeal(patient));
                if (!TryWithdrawAtTerminal(pawn.inventory?.innerContainer, needed, out _))
                {
                    EndJobWith(JobCondition.Incompletable);
                }
            };
            withdraw.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return withdraw;
        }
    }

    public sealed class JobDriver_SMTakeFoodAndEat : JobDriver_SMTerminalBase
    {
        private bool finalizerRegistered;

        private void EnsureFinalizer()
        {
            if (finalizerRegistered)
            {
                return;
            }
            finalizerRegistered = true;
            SetFinalizerJob(delegate(JobCondition condition)
            {
                Thing food = withdrawn ? TargetStack : null;
                if (condition == JobCondition.Succeeded && food != null && !food.Destroyed)
                {
                    Job ingest = JobMaker.MakeJob(JobDefOf.Ingest, food);
                    ingest.count = food.stackCount;
                    return ingest;
                }
                return null;
            });
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (!TryReserveVaultStack())
            {
                return false;
            }
            EnsureFinalizer();
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            EnsureFinishAction();
            EnsureFinalizer();
            this.FailOnDestroyedOrNull(TargetIndex.A);

            yield return GotoTerminalToil(TargetIndex.A);

            Toil withdraw = ToilMaker.MakeToil("WithdrawFoodAtTerminal");
            withdraw.initAction = delegate
            {
                if (pawn.needs?.food == null || !SMChipWorkCoordinator.IsFoodStillNeeded(pawn.needs.food.CurLevelPercentage))
                {
                    EndJobWith(JobCondition.Succeeded);
                    return;
                }
                if (TargetStack == null || TargetStack.Destroyed || !TargetStack.IngestibleNow ||
                    !FoodUtility.WillEat(pawn, TargetStack, pawn) ||
                    !TryWithdrawAtTerminal(pawn.inventory?.innerContainer, job.count, out _))
                {
                    EndJobWith(JobCondition.Incompletable);
                }
            };
            withdraw.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return withdraw;
        }
    }

    public sealed class JobDriver_SMDeliverRefuel : JobDriver_SMTerminalBase
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (!pawn.Reserve(job.targetB, job, 1, -1, null, errorOnFailed))
            {
                return false;
            }
            return TryReserveVaultStack();
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            EnsureFinishAction();
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOnDestroyedNullOrForbidden(TargetIndex.B);

            yield return GotoTerminalToil(TargetIndex.A);

            Toil withdraw = ToilMaker.MakeToil("WithdrawFuelAtTerminal");
            withdraw.initAction = delegate
            {
                Thing target = job.targetB.Thing;
                CompRefuelable comp = target != null ? target.TryGetComp<CompRefuelable>() : null;
                Thing stack = TargetStack;
                if (comp == null || comp.IsFull || stack == null || stack.Destroyed)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                int needed = comp.GetFuelCountToFullyRefuel();
                if (needed <= 0)
                {
                    EndJobWith(JobCondition.Succeeded);
                    return;
                }
                int space = pawn.carryTracker.AvailableStackSpace(stack.def);
                int desired = Math.Min(needed, space);
                if (comp.Props.atomicFueling && (desired < needed || job.count < needed ||
                    (hasReservation && reservedCount < needed) ||
                    (MapComponent_StoragePool.Get(pawn.Map)?.AvailableToWithdraw(stack, this) ?? 0) < needed))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (!TryWithdrawAtTerminal(pawn.carryTracker.innerContainer, desired, out Thing received))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (comp.Props.atomicFueling && received.stackCount < needed)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                job.count = received.stackCount;
            };
            withdraw.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return withdraw;

            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch);

            yield return Toils_General.Wait(240)
                .FailOnDestroyedNullOrForbidden(TargetIndex.B)
                .FailOnCannotTouch(TargetIndex.B, PathEndMode.Touch)
                .WithProgressBarToilDelay(TargetIndex.B);

            Toil finalize = ToilMaker.MakeToil("FinalizeVaultRefuel");
            finalize.initAction = delegate
            {
                Thing target = job.targetB.Thing;
                CompRefuelable comp = target != null ? target.TryGetComp<CompRefuelable>() : null;
                Thing carried = pawn.carryTracker?.CarriedThing;
                if (comp == null || carried == null || carried.Destroyed || carried != TargetStack ||
                    comp.IsFull || !comp.Props.fuelFilter.Allows(carried) ||
                    (comp.Props.atomicFueling && carried.stackCount < comp.GetFuelCountToFullyRefuel()))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                comp.Refuel(new List<Thing> { carried });
            };
            finalize.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return finalize;
        }
    }
}
