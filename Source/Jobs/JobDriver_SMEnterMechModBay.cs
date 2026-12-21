using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Moves a friendly mechanoid onto SM_MechModBay and locks it in docking stance
    // until manually undocked, drafted, downed, or the bay loses power.
    // On any interruption/draft, immediately clears docking state and releases all D0 reservations
    // without re-entering JobTracker.EndCurrentJob.
    public sealed class JobDriver_SMEnterMechModBay : JobDriver
    {
        private Building_SMMechModBay Bay => job.targetA.Thing as Building_SMMechModBay;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            Building_SMMechModBay bay = Bay;
            if (bay == null || !bay.CanAcceptMech(pawn, out _))
            {
                return false;
            }
            return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedNullOrForbidden(TargetIndex.A);
            this.FailOn(delegate
            {
                Building_SMMechModBay bay = Bay;
                if (bay == null || !bay.IsActive) return true;
                if (!SMMechModBayRules.IsEligibleMech(pawn, out _) || pawn.Drafted) return true;
                return bay.HasDockedMech && bay.DockedMech != pawn;
            });

            AddFinishAction(delegate
            {
                Building_SMMechModBay bay = Bay;
                if (bay != null && bay.DockedMech == pawn)
                {
                    // endMechJob=false: we are already inside JobTracker cleanup; never re-enter EndCurrentJob.
                    bay.UndockMech("job_ended", false);
                }
            });

            // 1. Walk onto the 2x2 bay docking cell.
            Toil gotoBay = Toils_Goto.GotoCell(TargetIndex.A, PathEndMode.OnCell);
            yield return gotoBay;

            // 2. Engage docking clamps and hold position until undocked, drafted, or moved off bay.
            Toil dockWait = ToilMaker.MakeToil("SM_MechModBayDockWait");
            dockWait.initAction = delegate
            {
                Building_SMMechModBay bay = Bay;
                if (bay == null || !bay.TryDockMech(pawn))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                pawn.pather?.StopDead();
                pawn.Rotation = Rot4.South;
            };
            dockWait.tickAction = delegate
            {
                Building_SMMechModBay bay = Bay;
                if (bay == null || bay.DockedMech != pawn || !bay.IsDockedMechValidNow(pawn))
                {
                    EndJobWith(JobCondition.InterruptForced);
                    return;
                }
                pawn.Rotation = Rot4.South;
            };
            dockWait.defaultCompleteMode = ToilCompleteMode.Never;
            yield return dockWait;
        }
    }
}
