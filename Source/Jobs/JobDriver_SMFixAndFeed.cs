using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed class JobDriver_SMFixBrokenDownFromPool : JobDriver_SMTerminalBase
    {
        private bool IsStillBrokenDown()
        {
            return job.targetB.Thing is Building b && !b.Destroyed && b.Spawned
                && b.TryGetComp<CompBreakdownable>()?.BrokenDown == true;
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (!pawn.Reserve(job.targetB, job, 1, -1, null, errorOnFailed)) return false;
            return TryReserveVaultStack();
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            EnsureFinishAction();
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOnDestroyedNullOrForbidden(TargetIndex.B);
            this.FailOn(() => !IsStillBrokenDown());
            yield return GotoTerminalToil(TargetIndex.A);

            Toil withdraw = ToilMaker.MakeToil("WithdrawRepairComponent");
            withdraw.initAction = delegate
            {
                if (TargetStack?.def != ThingDefOf.ComponentIndustrial
                    || !TryWithdrawAtTerminal(pawn.carryTracker?.innerContainer, 1, out Thing received)
                    || received == null || received.def != ThingDefOf.ComponentIndustrial || received.stackCount < 1)
                {
                    EndJobWith(JobCondition.Incompletable);
                }
            };
            withdraw.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return withdraw;

            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch);
            yield return Toils_General.Wait(1000)
                .FailOnCannotTouch(TargetIndex.B, PathEndMode.Touch)
                .WithProgressBarToilDelay(TargetIndex.B);

            Toil repair = ToilMaker.MakeToil("RepairFromPool");
            repair.initAction = delegate
            {
                Building b = job.targetB.Thing as Building;
                CompBreakdownable comp = b?.TryGetComp<CompBreakdownable>();
                Thing carried = pawn.carryTracker?.CarriedThing;
                if (!SMFixAndFeedLogic.CanConsumeRepairComponent(comp?.BrokenDown == true,
                    withdrawn && carried != null && !carried.Destroyed && ReferenceEquals(carried, TargetStack)
                        && carried.def == ThingDefOf.ComponentIndustrial,
                    carried?.stackCount ?? 0))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                Thing used = carried.SplitOff(1);
                used.Destroy(DestroyMode.Vanish);
                comp.Notify_Repaired();
            };
            repair.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return repair;
        }
    }

    public abstract class JobDriver_SMFeedFromPoolBase : JobDriver_SMTerminalBase
    {
        private bool finalizerRegistered;

        protected abstract Job MakeFeedJob(Pawn recipient, Thing food);

        private bool IsValidFeedPatientNow(Pawn recipient, Thing food)
        {
            if (recipient == null || recipient.Dead || !recipient.Spawned || recipient.Map != pawn.Map ||
                food == null || food.Destroyed)
            {
                return false;
            }
            if (recipient.IsPrisonerOfColony)
            {
                if (recipient.guest == null || !recipient.guest.PrisonerIsSecure ||
                    recipient.InAggroMentalState || recipient.IsFormingCaravan())
                {
                    return false;
                }
            }
            if (food.def == ThingDefOf.HemogenPack)
            {
                return SMCoreFacilitiesCareHelper.CanAdministerHemogenNow(recipient, job.playerForced);
            }
            if (!FeedPatientUtility.IsHungry(recipient)) return false;
            return recipient.IsPrisonerOfColony
                ? WardenFeedUtility.ShouldBeFed(recipient)
                : FeedPatientUtility.ShouldBeFed(recipient);
        }

        private void EnsureFinalizer()
        {
            if (finalizerRegistered) return;
            finalizerRegistered = true;
            SetFinalizerJob(delegate(JobCondition condition)
            {
                Pawn recipient = job.targetB.Thing as Pawn;
                Thing food = withdrawn ? TargetStack : null;
                if (condition == JobCondition.Succeeded && food != null && !food.Destroyed
                    && recipient != null && !recipient.Dead && recipient.Spawned && recipient.Map == pawn.Map
                    && (!(this is JobDriver_SMFeedPatientFromPool) || IsValidFeedPatientNow(recipient, food)))
                {
                    return MakeFeedJob(recipient, food);
                }
                return null;
            });
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (!pawn.Reserve(job.targetB, job, 1, -1, null, errorOnFailed)) return false;
            if (!TryReserveVaultStack()) return false;
            EnsureFinalizer();
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            EnsureFinishAction();
            EnsureFinalizer();
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOnDestroyedNullOrForbidden(TargetIndex.B);
            this.FailOn(() => pawn.Drafted);
            yield return GotoTerminalToil(TargetIndex.A);

            Toil withdraw = ToilMaker.MakeToil("WithdrawFoodForRecipient");
            withdraw.initAction = delegate
            {
                Pawn recipient = job.targetB.Pawn;
                Thing food = TargetStack;
                bool isHemogen = food?.def != null && food.def == ThingDefOf.HemogenPack;
                bool recipientOk = recipient != null && !recipient.Dead && recipient.Map == pawn.Map &&
                    (!(this is JobDriver_SMFeedPatientFromPool) || IsValidFeedPatientNow(recipient, food));
                if (!recipientOk || food == null || food.Destroyed ||
                    (!isHemogen && (!food.IngestibleNow || !FoodUtility.WillEat(recipient, food, pawn))) ||
                    !TryWithdrawAtTerminal(pawn.inventory?.innerContainer, job.count, out _))
                {
                    EndJobWith(JobCondition.Incompletable);
                }
            };
            withdraw.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return withdraw;
        }
    }

    public sealed class JobDriver_SMFeedPatientFromPool : JobDriver_SMFeedFromPoolBase
    {
        protected override Job MakeFeedJob(Pawn recipient, Thing food)
        {
            Job feed = JobMaker.MakeJob(JobDefOf.FeedPatient, food, recipient);
            feed.count = food.stackCount;
            return feed;
        }
    }

    public sealed class JobDriver_SMBottleFeedBabyFromPool : JobDriver_SMFeedFromPoolBase
    {
        protected override Job MakeFeedJob(Pawn recipient, Thing food)
        {
            return ChildcareUtility.MakeBottlefeedJob(recipient, food);
        }
    }
}
