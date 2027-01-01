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
            return TryPlanForUnit(pawn, t as Building_SMStorageUnit, forced, out _);
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            Building_SMStorageUnit unit = t as Building_SMStorageUnit;
            if (!TryPlanForUnit(pawn, unit, forced, out var plan)) return null;
            Job job = plan.Source == SMUpgradeMaterialSource.Ground
                ? JobMaker.MakeJob(SMJobDefOf.SM_DeliverUpgradeMaterial, plan.Ground, unit)
                : JobMaker.MakeJob(SMJobDefOf.SM_DeliverUpgradeFromPool, plan.Terminal.AsBuilding, unit, plan.Stack);
            job.count = plan.Count;
            return job;
        }

        private static bool TryPlanForUnit(Pawn pawn, Building_SMStorageUnit unit, bool forced,
            out SMUpgradeDeliverySelection<Thing, ISMTerminal, Thing> plan)
        {
            plan = default;
            if (pawn == null || pawn.Map == null || unit == null) return false;
            if (!unit.Spawned || unit.Destroyed || unit.Map != pawn.Map || unit.Faction != pawn.Faction) return false;
            if (!forced && unit.IsForbidden(pawn)) return false;
            CompSMUpgradeInProgress comp = unit.GetComp<CompSMUpgradeInProgress>();
            if (comp == null || !comp.IsUpgrading || !comp.HasMissingMaterials()) return false;
            if (!pawn.CanReserve(unit, 1, -1, null, forced)) return false;
            Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
            if (!pawn.CanReach(unit, PathEndMode.Touch, maxDanger)) return false;
            return TryPlanDelivery(pawn, comp, forced, maxDanger, out plan);
        }

        private static bool TryPlanDelivery(Pawn pawn, CompSMUpgradeInProgress comp, bool forced, Danger maxDanger,
            out SMUpgradeDeliverySelection<Thing, ISMTerminal, Thing> plan)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            return SMUpgradeMath.TrySelectDeliveryCandidate<ThingDefCountClass, Thing, ISMTerminal, Thing>(
                comp.GetRequiredCosts(),
                req => comp.GetMissingCount(req.thingDef),
                req => pawn.carryTracker?.AvailableStackSpace(req.thingDef) ?? 0,
                req =>
                {
                    if (pool == null || !pool.AllowsAutoWithdraw ||
                        !pool.TryFindStackOfDef(pawn, req.thingDef, out ISMTerminal terminal, out Thing poolStack,
                            out int poolAvail, maxDanger) ||
                        terminal == null || terminal.AsBuilding == null || poolStack == null || poolAvail <= 0)
                        return default;

                    // The unit being upgraded can itself be the nearest terminal.
                    IntVec3 termCell = terminal.AccessCell;
                    if (!termCell.IsValid) termCell = terminal.AsBuilding.Position;
                    return (terminal, poolStack, poolAvail, pawn.Position.DistanceToSquared(termCell));
                },
                (req, hasPool, termDistSq) =>
                {
                    Thing ground = FindGroundStack(pawn, req.thingDef, forced, maxDanger, hasPool, termDistSq);
                    if (ground == null) return default;
                    return (ground, ground.stackCount, pawn.Position.DistanceToSquared(ground.Position));
                }, out plan);
        }

        private static Thing FindGroundStack(Pawn pawn, ThingDef def, bool forced, Danger maxDanger,
            bool hasPool, int termDistSq)
        {
            if (pawn == null || pawn.Map == null || def == null) return null;
            // Keep ties in range. Only suppress SMShelfClosestMiss when direct pickup is possible.
            // Otherwise even a preflight miss may record the usual demand hint without reserving stock.
            float maxDistance = hasPool ? (float)Math.Sqrt(termDistSq) + 0.5f : 9999f;
            return GenClosest.ClosestThingReachable(pawn.Position, pawn.Map, ThingRequest.ForDef(def),
                PathEndMode.ClosestTouch, TraverseParms.For(pawn, maxDanger), maxDistance,
                x => x != null && !x.Destroyed && x.Spawned && x.Map == pawn.Map && !x.Position.Fogged(pawn.Map)
                    && !x.IsForbidden(pawn) && pawn.CanReserve(x, 1, -1, null, forced),
                customGlobalSearchSet: hasPool ? pawn.Map.listerThings.ThingsOfDef(def) : null);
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
            this.FailOnDestroyedOrNull(TargetIndex.B);
            this.FailOn(() => !job.playerForced && TargetB.Thing.IsForbidden(pawn));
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
            this.FailOnDestroyedOrNull(TargetIndex.B);
            this.FailOn(() => !job.playerForced && TargetB.Thing.IsForbidden(pawn));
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
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOn(() => !job.playerForced && TargetA.Thing.IsForbidden(pawn));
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
