using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Hauling WorkGiver for SM_GravPort: crew and lifter mechs carry loose items directly
    // to the port's dedicated interior standing cell and hand them into the D0 void pool
    // without ever dropping items onto the standing spot.
    public sealed class WorkGiver_SMGravPortDeposit : WorkGiver_Scanner
    {
        private static JobDef cachedDepositJobDef;

        private static JobDef DepositJobDef =>
            cachedDepositJobDef ?? (cachedDepositJobDef = DefDatabase<JobDef>.GetNamedSilentFail("SM_DepositToGravPort"));

        public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForGroup(ThingRequestGroup.HaulableEver);

        public override PathEndMode PathEndMode => PathEndMode.ClosestTouch;

        public override bool ShouldSkip(Pawn pawn, bool forced = false)
        {
            if (!SMFeatureGate.Odyssey || pawn?.Map == null || DepositJobDef == null) return true;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.AllowsHopperContactAbsorb || pool.ActiveUnitCount <= 0) return true;
            IReadOnlyList<ISMTerminal> terms = pool.Terminals;
            for (int i = 0; i < terms.Count; i++)
            {
                if (terms[i] is Building_SMGravPort gp && gp.IsActive && gp.IntakeEnabled && gp.IsAccessUsable)
                    return false;
            }
            return true;
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            if (!SMFeatureGate.Odyssey || pawn == null || t == null || pawn.Map == null || DepositJobDef == null) return false;
            if (pawn.carryTracker == null || !t.Spawned || t.Destroyed || t.stackCount <= 0) return false;
            if (!forced && t.IsInAnyStorage()) return false;
            if (t.Position.GetFirstThing<Building_SMHopper>(pawn.Map) != null) return false;
            if (t.IsForbidden(pawn) || t.IsBurning()) return false;
            if (!HaulAIUtility.PawnCanAutomaticallyHaulFast(pawn, t, forced)) return false;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.AllowsHopperContactAbsorb) return false;
            return FindBestPort(pawn, t, pool, forced) != null;
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            if (!HasJobOnThing(pawn, t, forced)) return null;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            Building_SMGravPort port = FindBestPort(pawn, t, pool, forced);
            if (port == null) return null;

            int acceptable = pool.ComputeAcceptableCount(t);
            int maxCarry = pawn.carryTracker.AvailableStackSpace(t.def);
            int take = Math.Min(t.stackCount, Math.Min(acceptable, maxCarry));
            if (take <= 0) return null;

            Job job = JobMaker.MakeJob(DepositJobDef, t, port);
            job.count = take;
            return job;
        }

        private static Building_SMGravPort FindBestPort(Pawn pawn, Thing item, MapComponent_StoragePool pool, bool forced)
        {
            IReadOnlyList<ISMTerminal> terms = pool.Terminals;
            Building_SMGravPort best = null;
            int bestDist = int.MaxValue;
            Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();

            for (int i = 0; i < terms.Count; i++)
            {
                if (!(terms[i] is Building_SMGravPort gp)) continue;
                if (!gp.AllowsDepositItem(item, pool) || gp.IsForbidden(pawn)) continue;
                IntVec3 spot = gp.DropCell;
                if (!spot.IsValid) continue;
                int dist = spot.DistanceToSquared(item.Position);
                if (dist >= bestDist) continue;
                if (!pawn.CanReach(spot, PathEndMode.OnCell, maxDanger)) continue;
                bestDist = dist;
                best = gp;
            }
            return best;
        }
    }

    public sealed class JobDriver_SMDepositToGravPort : JobDriver
    {
        private Thing Item => job.GetTarget(TargetIndex.A).Thing;
        private Building_SMGravPort Port => job.GetTarget(TargetIndex.B).Thing as Building_SMGravPort;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedOrNull(TargetIndex.B);
            this.FailOnForbidden(TargetIndex.B);
            this.FailOn(() => Port == null || !Port.IsActive || !Port.IntakeEnabled || !Port.IsAccessUsable);

            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.ClosestTouch)
                .FailOnDespawnedNullOrForbidden(TargetIndex.A)
                .FailOnSomeonePhysicallyInteracting(TargetIndex.A);

            yield return Toils_Haul.StartCarryThing(TargetIndex.A, putRemainderInQueue: false, subtractNumTakenFromJobCount: false);

            Toil gotoPort = ToilMaker.MakeToil("GotoGravPortStandingSpot");
            gotoPort.initAction = delegate
            {
                IntVec3 spot = Port != null ? Port.DropCell : IntVec3.Invalid;
                if (!spot.IsValid)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                pawn.pather.StartPath(spot, PathEndMode.OnCell);
            };
            gotoPort.defaultCompleteMode = ToilCompleteMode.PatherArrival;
            gotoPort.FailOn(() => Port == null || !Port.IsActive || !Port.IntakeEnabled || !Port.DropCell.IsValid);
            yield return gotoPort;

            Toil deposit = ToilMaker.MakeToil("DepositCarriedIntoGravPort");
            deposit.initAction = delegate
            {
                Thing carried = pawn.carryTracker?.CarriedThing;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (carried == null || carried.Destroyed || pool == null || Port == null || !Port.IsActive || !Port.IntakeEnabled || !Port.IsAccessUsable)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (!pool.AllowsHopperContactAbsorb)
                {
                    pool.GrantReabsorbLease(carried);
                    pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _, pool.LeasePlacement);
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                int stored = pool.TryStoreFromOwner(pawn.carryTracker.innerContainer, carried, carried.stackCount);
                // If any remainder could not fit (pool filled mid-walk), safely drop with lease instead of looping.
                Thing leftover = pawn.carryTracker.CarriedThing;
                if (leftover != null && !leftover.Destroyed && leftover.stackCount > 0)
                {
                    pool.GrantReabsorbLease(leftover);
                    pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _, pool.LeasePlacement);
                }
                if (stored <= 0) EndJobWith(JobCondition.Incompletable);
            };
            deposit.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return deposit;
        }
    }
}
