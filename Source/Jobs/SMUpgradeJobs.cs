using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed class WorkGiver_SMUpgradeDeliver : WorkGiver_Scanner
    {
        public override PathEndMode PathEndMode => PathEndMode.Touch;
        public override Danger MaxPathDanger(Pawn pawn) => Danger.Deadly;

        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn != null ? pawn.Map : null);
            if (pool == null || pool.Units == null) return new List<Thing>();
            return pool.Units;
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            Building_SMStorageUnit unit = t as Building_SMStorageUnit;
            if (pawn == null || pawn.Map == null || unit == null) return false;
            if (!unit.Spawned || unit.Destroyed || unit.Faction != pawn.Faction) return false;
            if (!forced && unit.IsForbidden(pawn)) return false;
            CompSMUpgradeInProgress comp = unit.GetComp<CompSMUpgradeInProgress>();
            if (comp == null || !comp.IsUpgrading || !comp.HasMissingMaterials()) return false;
            if (!pawn.CanReserve(unit, 1, -1, null, forced)) return false;
            Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
            if (!pawn.CanReach(unit, PathEndMode.Touch, maxDanger)) return false;
            return CanFindAnyMaterial(pawn, comp, forced, maxDanger);
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            Building_SMStorageUnit unit = t as Building_SMStorageUnit;
            if (pawn == null || pawn.Map == null || unit == null) return null;
            CompSMUpgradeInProgress comp = unit.GetComp<CompSMUpgradeInProgress>();
            if (comp == null || !comp.IsUpgrading) return null;
            IReadOnlyList<ThingDefCountClass> costs = comp.GetRequiredCosts();
            if (costs == null) return null;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            for (int i = 0; i < costs.Count; i++)
            {
                ThingDefCountClass req = costs[i];
                if (req == null || req.thingDef == null) continue;
                int missing = comp.GetMissingCount(req.thingDef);
                if (missing <= 0) continue;
                int space = pawn.carryTracker != null ? pawn.carryTracker.AvailableStackSpace(req.thingDef) : 0;
                if (space <= 0) continue;

                Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
                Thing found = FindGroundStack(pawn, req.thingDef, forced, maxDanger);
                if (found != null)
                {
                    int count = Math.Min(missing, Math.Min(found.stackCount, space));
                    if (count <= 0) continue;
                    Job groundJob = JobMaker.MakeJob(SMJobDefOf.SM_DeliverUpgradeMaterial, found, unit);
                    groundJob.count = count;
                    return groundJob;
                }
                if (pool != null && pool.AllowsAutoWithdraw && pool.TryFindStackOfDef(pawn, req.thingDef, out ISMTerminal terminal, out Thing stack, out int avail, maxDanger)
                    && terminal != null && terminal.AsBuilding != null && stack != null && avail > 0)
                {
                    int count = Math.Min(missing, Math.Min(avail, space));
                    if (count <= 0) continue;
                    Job poolJob = JobMaker.MakeJob(SMJobDefOf.SM_DeliverUpgradeFromPool, terminal.AsBuilding, unit, stack);
                    poolJob.count = count;
                    return poolJob;
                }
            }
            return null;
        }

        private static bool CanFindAnyMaterial(Pawn pawn, CompSMUpgradeInProgress comp, bool forced, Danger maxDanger)
        {
            IReadOnlyList<ThingDefCountClass> costs = comp.GetRequiredCosts();
            if (costs == null || pawn == null || pawn.Map == null) return false;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            for (int i = 0; i < costs.Count; i++)
            {
                ThingDefCountClass req = costs[i];
                if (req == null || req.thingDef == null) continue;
                if (comp.GetMissingCount(req.thingDef) <= 0) continue;
                int space = pawn.carryTracker != null ? pawn.carryTracker.AvailableStackSpace(req.thingDef) : 0;
                if (space <= 0) continue;
                if (FindGroundStack(pawn, req.thingDef, forced, maxDanger) != null) return true;
                if (pool != null && pool.AllowsAutoWithdraw && pool.TryFindStackOfDef(pawn, req.thingDef, out ISMTerminal terminal, out Thing stack, out int avail, maxDanger)
                    && terminal != null && stack != null && avail > 0) return true;
            }
            return false;
        }

        private static Thing FindGroundStack(Pawn pawn, ThingDef def, bool forced, Danger maxDanger)
        {
            if (pawn == null || pawn.Map == null || def == null) return null;
            return GenClosest.ClosestThingReachable(pawn.Position, pawn.Map, ThingRequest.ForDef(def),
                PathEndMode.ClosestTouch, TraverseParms.For(pawn, maxDanger), 9999f,
                x => x != null && !x.Destroyed && !x.IsForbidden(pawn) && pawn.CanReserve(x, 1, -1, null, forced));
        }
    }

    public sealed class WorkGiver_SMUpgradeBuild : WorkGiver_Scanner
    {
        public override PathEndMode PathEndMode => PathEndMode.Touch;
        public override Danger MaxPathDanger(Pawn pawn) => Danger.Deadly;

        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn != null ? pawn.Map : null);
            if (pool == null || pool.Units == null) return new List<Thing>();
            return pool.Units;
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            Building_SMStorageUnit unit = t as Building_SMStorageUnit;
            if (pawn == null || pawn.Map == null || unit == null) return false;
            if (!unit.Spawned || unit.Destroyed || unit.Faction != pawn.Faction) return false;
            if (!forced && unit.IsForbidden(pawn)) return false;
            CompSMUpgradeInProgress comp = unit.GetComp<CompSMUpgradeInProgress>();
            if (comp == null || !comp.IsUpgrading || comp.HasMissingMaterials()) return false;
            if (!pawn.CanReserve(unit, 1, -1, null, forced)) return false;
            Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
            return pawn.CanReach(unit, PathEndMode.Touch, maxDanger);
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            return JobMaker.MakeJob(SMJobDefOf.SM_DoUpgradeWork, t);
        }
    }

    public sealed class JobDriver_SMDeliverUpgradeMaterial : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (!pawn.Reserve(job.targetB, job, 1, -1, null, errorOnFailed)) return false;
            return pawn.Reserve(job.targetA, job, 1, job.count, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            AddFinishAction(delegate
            {
                if (pawn.Spawned && pawn.carryTracker?.CarriedThing is Thing carried && carried == job.targetA.Thing)
                    DropCarried(pawn.carryTracker);
            });
            this.FailOnDestroyedNullOrForbidden(TargetIndex.B);
            this.FailOn(() => !IsTargetStillUpgrading());
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.ClosestTouch).FailOnDestroyedNullOrForbidden(TargetIndex.A);
            yield return Toils_Haul.StartCarryThing(TargetIndex.A, false, true);
            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch);

            Toil deposit = ToilMaker.MakeToil("SMDepositUpgradeMaterial");
            deposit.initAction = delegate
            {
                CompSMUpgradeInProgress comp = TargetB.Thing != null ? TargetB.Thing.TryGetComp<CompSMUpgradeInProgress>() : null;
                Pawn_CarryTracker carry = pawn.carryTracker;
                Thing carried = carry != null ? carry.CarriedThing : null;
                if (comp == null || !comp.IsUpgrading || carried == null || carried.Destroyed)
                {
                    DropCarried(carry);
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                comp.ReceiveDeliveredThing(carried, carry.innerContainer);
                DropCarried(carry);
            };
            deposit.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return deposit;
        }

        private bool IsTargetStillUpgrading()
        {
            CompSMUpgradeInProgress c = TargetB.Thing != null ? TargetB.Thing.TryGetComp<CompSMUpgradeInProgress>() : null;
            return c != null && c.IsUpgrading;
        }

        private void DropCarried(Pawn_CarryTracker carry)
        {
            Thing still = carry != null ? carry.CarriedThing : null;
            if (still != null && !still.Destroyed && still.stackCount > 0)
                carry.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _,
                    (dropped, amount) => MapComponent_StoragePool.Get(pawn.Map)?.GrantReabsorbLease(dropped));
        }
    }

    public sealed class JobDriver_SMDeliverUpgradeFromPool : JobDriver_SMTerminalBase
    {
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
            this.FailOn(() => !IsTargetStillUpgrading());
            yield return GotoTerminalToil(TargetIndex.A);

            Toil withdraw = ToilMaker.MakeToil("SMWithdrawUpgradeMaterialFromPool");
            withdraw.initAction = delegate
            {
                CompSMUpgradeInProgress comp = TargetB.Thing != null ? TargetB.Thing.TryGetComp<CompSMUpgradeInProgress>() : null;
                Thing stack = TargetStack;
                if (comp == null || !comp.IsUpgrading || stack == null || stack.Destroyed)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                int missing = comp.GetMissingCount(stack.def);
                if (missing <= 0)
                {
                    EndJobWith(JobCondition.Succeeded);
                    return;
                }
                int space = pawn.carryTracker != null ? pawn.carryTracker.AvailableStackSpace(stack.def) : 0;
                int desired = Math.Min(missing, space);
                if (desired <= 0 || !TryWithdrawAtTerminal(pawn.carryTracker.innerContainer, desired, out Thing received) || received == null)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                job.count = received.stackCount;
            };
            withdraw.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return withdraw;

            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch);

            Toil deposit = ToilMaker.MakeToil("SMDeliverUpgradeMaterialFromPool");
            deposit.initAction = delegate
            {
                CompSMUpgradeInProgress comp = TargetB.Thing != null ? TargetB.Thing.TryGetComp<CompSMUpgradeInProgress>() : null;
                Pawn_CarryTracker carry = pawn.carryTracker;
                Thing carried = carry != null ? carry.CarriedThing : null;
                if (comp == null || !comp.IsUpgrading || carried == null || carried.Destroyed)
                {
                    ReturnSurplusToPool(carry);
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                comp.ReceiveDeliveredThing(carried, carry.innerContainer);
                ReturnSurplusToPool(carry);
            };
            deposit.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return deposit;
        }

        private bool IsTargetStillUpgrading()
        {
            CompSMUpgradeInProgress c = TargetB.Thing != null ? TargetB.Thing.TryGetComp<CompSMUpgradeInProgress>() : null;
            return c != null && c.IsUpgrading;
        }

        private void ReturnSurplusToPool(Pawn_CarryTracker carry)
        {
            Thing still = carry != null ? carry.CarriedThing : null;
            if (still == null || still.Destroyed || still.stackCount <= 0) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            pool?.TryStoreFromOwner(carry.innerContainer, still, still.stackCount);
            if (carry.CarriedThing == still && !still.Destroyed && still.stackCount > 0)
                carry.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _,
                    (dropped, amount) => pool?.GrantReabsorbLease(dropped));
        }
    }

    public sealed class JobDriver_SMDoUpgradeWork : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedNullOrForbidden(TargetIndex.A);
            this.FailOn(() =>
            {
                CompSMUpgradeInProgress c = TargetA.Thing != null ? TargetA.Thing.TryGetComp<CompSMUpgradeInProgress>() : null;
                return c == null || !c.IsUpgrading || c.HasMissingMaterials();
            });
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);

            Toil work = ToilMaker.MakeToil("DoSMUpgradeWork");
            work.tickAction = delegate
            {
                Pawn actor = work.actor;
                CompSMUpgradeInProgress comp = TargetA.Thing != null ? TargetA.Thing.TryGetComp<CompSMUpgradeInProgress>() : null;
                if (comp == null || !comp.IsUpgrading || comp.HasMissingMaterials())
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                float speed = actor.GetStatValue(StatDefOf.ConstructionSpeed) * 1.7f;
                actor.skills?.Learn(SkillDefOf.Construction, 0.25f);
                if (comp.DoUpgradeWork(speed, actor)) ReadyForNextToil();
            };
            work.defaultCompleteMode = ToilCompleteMode.Never;
            work.WithProgressBar(TargetIndex.A, () =>
            {
                CompSMUpgradeInProgress c = TargetA.Thing != null ? TargetA.Thing.TryGetComp<CompSMUpgradeInProgress>() : null;
                return c != null ? c.ProgressFraction : 0f;
            });
            work.WithEffect(EffecterDefOf.ConstructMetal, TargetIndex.A);
            work.activeSkill = () => SkillDefOf.Construction;
            yield return work;
        }
    }
}
