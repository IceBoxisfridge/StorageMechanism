using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed class JobDriver_SMDeliverPrisonerFoodFromPool : JobDriver_SMTerminalBase
    {
        private Pawn Prisoner => job.GetTarget(TargetIndex.B).Thing as Pawn;

        private bool IsHemogenDelivery => TargetStack?.def != null && TargetStack.def == ThingDefOf.HemogenPack;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (!Patch_WardenDeliverFoodFromPool.CanDeliverTo(pawn, Prisoner, IsHemogenDelivery) ||
                !pawn.Reserve(job.targetB, job, 1, -1, null, errorOnFailed)) return false;
            return TryReserveVaultStack();
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOnDestroyedOrNull(TargetIndex.B);
            this.FailOn(() => !Patch_WardenDeliverFoodFromPool.CanDeliverTo(pawn, Prisoner, IsHemogenDelivery));

            yield return GotoTerminalToil(TargetIndex.A);

            Toil take = ToilMaker.MakeToil("WithdrawPrisonerFoodFromPool");
            take.initAction = delegate
            {
                Pawn prisoner = Prisoner;
                Need_Food foodNeed = prisoner?.needs?.food;
                if (TargetStack?.def != ThingDefOf.HemogenPack &&
                    (foodNeed == null || !SMChipWorkCoordinator.IsFoodStillNeeded(foodNeed.CurLevelPercentage)))
                {
                    EndJobWith(JobCondition.Succeeded);
                    return;
                }
                if (pawn.carryTracker == null || pawn.carryTracker.CarriedThing != null ||
                    !TryWithdrawAtTerminal(pawn.carryTracker.innerContainer, job.count, out Thing received) ||
                    pawn.carryTracker.CarriedThing != received)
                {
                    EndJobWith(JobCondition.Incompletable);
                }
            };
            take.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return take;

            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.ClosestTouch);

            Toil drop = ToilMaker.MakeToil("DropFoodForPrisoner");
            drop.initAction = delegate
            {
                Thing carried = pawn.carryTracker?.CarriedThing;
                if (carried == null || carried != TargetStack || !Patch_WardenDeliverFoodFromPool.CanDeliverTo(pawn, Prisoner, IsHemogenDelivery))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                IntVec3 cell = Prisoner.Position;
                if (pawn.carryTracker.TryDropCarriedThing(cell, ThingPlaceMode.Near, out Thing dropped, pool != null ? pool.LeasePlacement : null))
                {
                    pool?.GrantReabsorbLease(dropped, 3600);
                }
                else
                {
                    EndJobWith(JobCondition.Incompletable);
                }
            };
            drop.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return drop;
        }
    }

    public sealed class JobDriver_SMTakeAnimalFoodFromPool : JobDriver_SMTerminalBase
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => TryReserveVaultStack();

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedOrNull(TargetIndex.A);
            yield return GotoTerminalToil(TargetIndex.A);

            Toil take = ToilMaker.MakeToil("WithdrawAnimalFoodToInventory");
            take.initAction = delegate
            {
                int withdrawCount = job.targetB.IsValid
                    ? job.count
                    : SMInventoryWithdrawValidator.ComputeAllowedWithdrawCount(pawn, TargetStack, job.count);
                if (withdrawCount <= 0 || !TryWithdrawAtTerminal(pawn.inventory.innerContainer, withdrawCount, out _))
                {
                    EndJobWith(JobCondition.Incompletable);
                }
            };
            take.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return take;
        }
    }

    public sealed class JobDriver_SMTakeDrugFromPool : JobDriver_SMTerminalBase
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => TryReserveVaultStack();

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedOrNull(TargetIndex.A);
            yield return GotoTerminalToil(TargetIndex.A);

            Toil take = ToilMaker.MakeToil("WithdrawDrugAndIngest");
            take.initAction = delegate
            {
                if (!SMDrugAndJoyEligibility.CanWithdrawAndIngestNow(pawn, TargetStack) ||
                    !TryWithdrawAtTerminal(pawn.inventory.innerContainer, job.count, out Thing received) || received == null)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                Job ingest = JobMaker.MakeJob(JobDefOf.Ingest, received);
                ingest.count = System.Math.Min(received.stackCount, System.Math.Max(1, job.count));
                pawn.jobs.jobQueue.EnqueueFirst(ingest, JobTag.SatisfyingNeeds);
            };
            take.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return take;
        }
    }

    public sealed class JobDriver_SMDeliverFacilityNutritionFromPool : JobDriver_SMTerminalBase
    {
        private Thing Facility => job.GetTarget(TargetIndex.B).Thing;

        private static bool AllowsSharedLoading(Thing dest)
            => dest is MapPortal || dest?.TryGetComp<CompTransporter>() != null;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            Thing dest = Facility;
            if (dest == null) return false;
            if (!AllowsSharedLoading(dest) && !pawn.Reserve(job.targetB, job, 1, -1, null, errorOnFailed))
                return false;
            return TryReserveVaultStack();
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            EnsureFinishAction();
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOnDestroyedOrNull(TargetIndex.B);
            this.FailOnForbidden(TargetIndex.B);
            this.FailOn(() =>
            {
                Thing dest = job.targetB.Thing;
                return dest == null || EnterPortalUtility.WasLoadingCanceled(dest) || TransporterUtility.WasLoadingCanceled(dest);
            });

            yield return GotoTerminalToil(TargetIndex.A);

            Toil take = ToilMaker.MakeToil("WithdrawFacilityNutrition");
            take.initAction = delegate
            {
                if (!TryWithdrawAtTerminal(pawn.carryTracker.innerContainer, job.count, out Thing received) ||
                    received == null || pawn.carryTracker.CarriedThing != received)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
            };
            take.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return take;

            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch);

            if (job.targetB.Thing is Building_FermentingBarrel)
            {
                yield return Toils_General.Wait(200)
                    .FailOnDestroyedNullOrForbidden(TargetIndex.B)
                    .FailOnBurningImmobile(TargetIndex.B)
                    .FailOnCannotTouch(TargetIndex.B, PathEndMode.Touch)
                    .FailOn(() => !(job.targetB.Thing is Building_FermentingBarrel b) || b.Fermented || b.SpaceLeftForWort <= 0)
                    .WithProgressBarToilDelay(TargetIndex.B);

                Toil addWort = ToilMaker.MakeToil("AddWortFromPool");
                addWort.initAction = delegate
                {
                    Building_FermentingBarrel barrel = job.targetB.Thing as Building_FermentingBarrel;
                    Thing carried = pawn.carryTracker?.CarriedThing;
                    if (barrel == null || barrel.Destroyed || barrel.Fermented || barrel.SpaceLeftForWort <= 0 ||
                        carried == null || carried.Destroyed || carried.def != ThingDefOf.Wort)
                    {
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    barrel.AddWort(carried);
                    if (!carried.Destroyed && carried.stackCount > 0 && pawn.carryTracker?.CarriedThing == carried)
                    {
                        MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                        pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _, pool != null ? pool.LeasePlacement : null);
                    }
                };
                addWort.defaultCompleteMode = ToilCompleteMode.Instant;
                yield return addWort;
                yield break;
            }

            yield return Toils_Haul.DepositHauledThingInContainer(TargetIndex.B, TargetIndex.None);
        }
    }
}
