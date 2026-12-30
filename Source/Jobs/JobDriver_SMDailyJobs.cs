using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed class JobDriver_SMDeliverPrisonerFoodFromPool : JobDriver_SMTerminalBase
    {
        private Pawn Prisoner => job.GetTarget(TargetIndex.B).Thing as Pawn;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (!Patch_WardenDeliverFoodFromPool.CanDeliverTo(pawn, Prisoner) ||
                !pawn.Reserve(job.targetB, job, 1, -1, null, errorOnFailed)) return false;
            return TryReserveVaultStack();
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOnDestroyedOrNull(TargetIndex.B);
            this.FailOn(() => !Patch_WardenDeliverFoodFromPool.CanDeliverTo(pawn, Prisoner));

            yield return GotoTerminalToil(TargetIndex.A);

            Toil take = ToilMaker.MakeToil("WithdrawPrisonerFoodFromPool");
            take.initAction = delegate
            {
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
                if (carried == null || carried != TargetStack || !Patch_WardenDeliverFoodFromPool.CanDeliverTo(pawn, Prisoner))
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
                if (!TryWithdrawAtTerminal(pawn.inventory.innerContainer, job.count, out _))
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
                if (!TryWithdrawAtTerminal(pawn.inventory.innerContainer, job.count, out Thing received) || received == null)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                Job ingest = JobMaker.MakeJob(JobDefOf.Ingest, received);
                ingest.count = 1;
                pawn.jobs.jobQueue.EnqueueFirst(ingest, JobTag.SatisfyingNeeds);
            };
            take.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return take;
        }
    }

    public sealed class JobDriver_SMDeliverFacilityNutritionFromPool : JobDriver_SMTerminalBase
    {
        private Thing Facility => job.GetTarget(TargetIndex.B).Thing;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (Facility == null || !pawn.Reserve(job.targetB, job, 1, -1, null, errorOnFailed)) return false;
            return TryReserveVaultStack();
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOnDestroyedOrNull(TargetIndex.B);
            this.FailOnForbidden(TargetIndex.B);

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
            yield return Toils_Haul.DepositHauledThingInContainer(TargetIndex.B, TargetIndex.None);
        }
    }
}
