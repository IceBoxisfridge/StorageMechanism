using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // S27 WorkGiver: lets idle crafters/smiths automatically service any SM_MechModBay
    // with a docked mechanoid and pending D0-reserved modification orders.
    public sealed class WorkGiver_SMMechModBay : WorkGiver_Scanner
    {
        public override PathEndMode PathEndMode => PathEndMode.InteractionCell;

        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            if (pawn == null || pawn.Map == null)
            {
                return new List<Thing>();
            }
            return pawn.Map.listerBuildings.AllBuildingsColonistOfClass<Building_SMMechModBay>();
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            Building_SMMechModBay bay = t as Building_SMMechModBay;
            if (pawn == null || pawn.Map == null || bay == null) return false;
            if (!bay.CanWorkerServiceBay(pawn, forced, out _)) return false;
            if (!pawn.CanReserve(bay, 1, -1, null, forced)) return false;
            return pawn.CanReach(bay.WorkCell, PathEndMode.OnCell, forced ? Danger.Deadly : Danger.Some);
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            Building_SMMechModBay bay = t as Building_SMMechModBay;
            if (bay == null) return null;
            JobDef jobDef = DefDatabase<JobDef>.GetNamedSilentFail("SM_DoMechModWork");
            if (jobDef == null) return null;
            return JobMaker.MakeJob(jobDef, bay);
        }
    }

    // S27 JobDriver: worker stands at bay.WorkCell, progresses SMMechModOrder.workDone
    // while holding only D0 reservations (zero ground clutter), and triggers atomic swap
    // on the exact completion frame.
    public sealed class JobDriver_SMDoMechModWork : JobDriver
    {
        private Building_SMMechModBay Bay => job.targetA.Thing as Building_SMMechModBay;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            Building_SMMechModBay bay = Bay;
            if (bay == null || !bay.CanWorkerServiceBay(pawn, true, out _)) return false;
            return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedNullOrForbidden(TargetIndex.A);
            this.FailOn(delegate
            {
                Building_SMMechModBay bay = Bay;
                return bay == null || !bay.CanWorkerServiceBay(pawn, true, out _);
            });

            AddFinishAction(delegate
            {
                Building_SMMechModBay bay = Bay;
                bay?.PauseInProgressOrder();
            });

            // 1. Walk to the bay's servicing interaction cell (WorkCell).
            Toil gotoWorkCell = ToilMaker.MakeToil("SM_GotoMechModWorkCell");
            gotoWorkCell.initAction = delegate
            {
                Building_SMMechModBay bay = Bay;
                if (bay == null || !bay.WorkCell.IsValid || !bay.WorkCell.InBounds(pawn.Map))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                pawn.pather.StartPath(bay.WorkCell, PathEndMode.OnCell);
            };
            gotoWorkCell.defaultCompleteMode = ToilCompleteMode.PatherArrival;
            yield return gotoWorkCell;

            // 2. Perform modification work; continuously verify worker eligibility & WorkCell position.
            Toil work = ToilMaker.MakeToil("SM_DoMechModWork");
            work.tickAction = delegate
            {
                Pawn actor = work.actor;
                Building_SMMechModBay bay = Bay;
                if (bay == null || !bay.CanWorkerServiceBay(actor, true, out _) || actor.Position != bay.WorkCell)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                actor.rotationTracker.FaceTarget(bay);
                float speed = Math.Max(0.25f, actor.GetStatValue(StatDefOf.GeneralLaborSpeed));
                actor.skills?.Learn(SkillDefOf.Crafting, 0.25f);

                if (bay.AdvanceOrderWork(speed, actor, out SMMechModSwapResult res))
                {
                    if (res.Outcome == SMMechModSwapOutcome.Success && bay.HasWorkableOrder)
                    {
                        return;
                    }
                    if (!bay.HasWorkableOrder)
                    {
                        ReadyForNextToil();
                    }
                }
            };
            work.defaultCompleteMode = ToilCompleteMode.Never;
            work.WithProgressBar(TargetIndex.A, delegate
            {
                Building_SMMechModBay bay = Bay;
                return bay != null ? bay.CurrentWorkProgress : 0f;
            });
            work.WithEffect(EffecterDefOf.ConstructMetal, TargetIndex.A);
            work.activeSkill = () => SkillDefOf.Crafting;
            yield return work;
        }
    }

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
            // Reserve the docking cell instead of the bay building so a crafting worker can
            // exclusively reserve the bay itself during S27 servicing without reservation conflict.
            return pawn.Reserve(bay.DockCell, job, 1, -1, null, errorOnFailed);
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

            // 1. Walk explicitly onto the reserved docking cell.
            Toil gotoBay = ToilMaker.MakeToil("SM_GotoMechModDockCell");
            gotoBay.initAction = delegate
            {
                Building_SMMechModBay bay = Bay;
                if (bay == null || !bay.DockCell.IsValid || !bay.DockCell.InBounds(pawn.Map))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                pawn.pather.StartPath(bay.DockCell, PathEndMode.OnCell);
            };
            gotoBay.defaultCompleteMode = ToilCompleteMode.PatherArrival;
            yield return gotoBay;

            // 2. Engage docking clamps and hold position until undocked, drafted, or moved off bay.
            Toil dockWait = ToilMaker.MakeToil("SM_MechModBayDockWait");
            dockWait.initAction = delegate
            {
                Building_SMMechModBay bay = Bay;
                if (bay == null || !bay.TryDockMech(pawn, job.count == 1))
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
