using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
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

        private bool IsTargetUnavailable()
        {
            Thing target = job.targetB.Thing;
            if (target == null || target.Destroyed || !target.Spawned || target.Map != pawn.Map) return true;
            if (!job.playerForced && target.IsForbidden(pawn)) return true;
            if (target.TryGetComp<CompRefuelable>() != null) return false;
            return !Compat_VehicleRefuel.IsValidRefuelTarget(target);
        }

        private static bool TryReadTargetFuelState(
            Thing target,
            out bool isFull,
            out bool atomic,
            out int needed,
            out ThingFilter vanillaFilter,
            out ThingDef vehicleFuelDef)
        {
            isFull = true;
            atomic = false;
            needed = 0;
            vanillaFilter = null;
            vehicleFuelDef = null;
            if (target == null || target.Destroyed) return false;

            CompRefuelable comp = target.TryGetComp<CompRefuelable>();
            if (comp != null)
            {
                isFull = comp.IsFull;
                atomic = comp.Props.atomicFueling;
                needed = comp.GetFuelCountToFullyRefuel();
                vanillaFilter = comp.Props.fuelFilter;
                return vanillaFilter != null;
            }
            return Compat_VehicleRefuel.TryReadVehicleFuelState(target, out isFull, out needed, out vehicleFuelDef);
        }

        private static bool FuelMatchesTarget(Thing item, ThingFilter vanillaFilter, ThingDef vehicleFuelDef)
        {
            if (item == null || item.Destroyed || item.stackCount <= 0) return false;
            if (vanillaFilter != null) return vanillaFilter.Allows(item);
            return vehicleFuelDef != null && item.def == vehicleFuelDef;
        }

        private int CollectValidPlacedFuel(Thing target, ThingFilter vanillaFilter, ThingDef vehicleFuelDef, List<Thing> output)
        {
            if (job.placedThings == null || job.placedThings.Count == 0) return 0;
            HashSet<Thing> seen = new HashSet<Thing>();
            int total = 0;
            for (int i = job.placedThings.Count - 1; i >= 0; i--)
            {
                Thing t = job.placedThings[i]?.thing;
                if (t == null || t.Destroyed || !t.Spawned || t.Map != pawn.Map ||
                    !FuelMatchesTarget(t, vanillaFilter, vehicleFuelDef))
                {
                    job.placedThings.RemoveAt(i);
                    continue;
                }
                if (seen.Add(t))
                {
                    total += t.stackCount;
                    output?.Add(t);
                }
            }
            return total;
        }

        private ThingDef ResolveFuelDef(ThingFilter vanillaFilter, ThingDef vehicleFuelDef)
        {
            Thing stack = TargetStack;
            if (stack != null && !stack.Destroyed && stack.def != null) return stack.def;
            Thing carried = pawn.carryTracker?.CarriedThing;
            if (carried != null && !carried.Destroyed && carried.def != null) return carried.def;
            if (job.placedThings != null)
            {
                for (int i = 0; i < job.placedThings.Count; i++)
                {
                    Thing t = job.placedThings[i]?.thing;
                    if (t != null && !t.Destroyed && t.def != null && FuelMatchesTarget(t, vanillaFilter, vehicleFuelDef))
                        return t.def;
                }
            }
            return vehicleFuelDef;
        }

        private bool WithdrawBatchAtTerminal(
            MapComponent_StoragePool pool,
            ThingDef fuelDef,
            ThingFilter vanillaFilter,
            ThingDef vehicleFuelDef,
            int desiredBatch,
            out Thing carried)
        {
            carried = null;
            if (pool == null || fuelDef == null || desiredBatch <= 0 || pawn.carryTracker == null) return false;
            ISMTerminal term = Terminal;
            if (!pool.AllowsAutoWithdraw || !pool.IsTerminalAccessAllowed(pawn, term)) return false;

            Thing initial = TargetStack;
            bool initialInVault = initial != null && !initial.Destroyed && !initial.Spawned &&
                initial.holdingOwner?.Owner is Building_SMStorageUnit;

            if (initialInVault)
            {
                int firstWant = hasReservation && reservedCount > 0
                    ? Math.Min(desiredBatch, reservedCount)
                    : Math.Min(desiredBatch, pool.AvailableToWithdraw(initial, this));
                if (firstWant > 0 && TryWithdrawAtTerminal(pawn.carryTracker.innerContainer, firstWant, out Thing firstRecv))
                {
                    carried = firstRecv;
                }
            }

            int stillNeed = desiredBatch - (carried?.stackCount ?? 0);
            if (stillNeed > 0)
            {
                List<Thing> stacks = pool.GetStacksOfDef(fuelDef);
                if (stacks != null && stacks.Count > 0)
                {
                    List<Thing> snap = new List<Thing>(stacks);
                    ThingOwner<Thing> temp = new ThingOwner<Thing>(pool);
                    for (int i = 0; i < snap.Count && stillNeed > 0; i++)
                    {
                        Thing s = snap[i];
                        if (s == null || s.Destroyed || !pool.IsStackUsable(s, pawn) ||
                            !FuelMatchesTarget(s, vanillaFilter, vehicleFuelDef)) continue;
                        int avail = pool.AvailableToWithdraw(s, this);
                        int take = Math.Min(stillNeed, avail);
                        if (take <= 0) continue;

                        if (carried == null)
                        {
                            int got = pool.TryWithdrawToContainer(this, s, take, pawn.carryTracker.innerContainer, out Thing recv);
                            if (got > 0 && recv != null && !recv.Destroyed)
                            {
                                carried = recv;
                                stillNeed -= got;
                            }
                        }
                        else
                        {
                            int got = pool.TryWithdrawToContainer(this, s, take, temp, out Thing recv);
                            if (got > 0 && recv != null && !recv.Destroyed)
                            {
                                temp.Remove(recv);
                                int before = carried.stackCount;
                                if (carried.CanStackWith(recv))
                                {
                                    carried.TryAbsorbStack(recv, true);
                                    stillNeed -= Math.Max(0, carried.stackCount - before);
                                }
                                if (!recv.Destroyed && recv.stackCount > 0)
                                {
                                    if (temp.TryAdd(recv, false)) pool.TryStoreFromOwner(temp, recv, recv.stackCount);
                                    if (!recv.Destroyed && recv.stackCount > 0 && !recv.Spawned) pool.RescueOrphan(recv, pawn.Position);
                                }
                            }
                        }
                    }
                    if (temp.Count > 0) pool.RescueAllFromTempOwner(temp, pawn.Position);
                }
            }

            if (carried != null && !carried.Destroyed && carried.stackCount > 0)
            {
                withdrawn = true;
                job.SetTarget(TargetIndex.C, carried);
                job.count = carried.stackCount;
                return true;
            }
            return false;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            EnsureFinishAction();
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOn(IsTargetUnavailable);

            Toil loopStart = Toils_General.Label();
            yield return loopStart;

            yield return GotoTerminalToil(TargetIndex.A);

            Toil withdraw = ToilMaker.MakeToil("WithdrawFuelAtTerminal");
            withdraw.initAction = delegate
            {
                Thing target = job.targetB.Thing;
                if (!TryReadTargetFuelState(target, out bool isFull, out bool atomic, out int needed,
                    out ThingFilter vanillaFilter, out ThingDef vehicleFuelDef))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (isFull || needed <= 0)
                {
                    EndJobWith(JobCondition.Succeeded);
                    return;
                }
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                ThingDef fuelDef = ResolveFuelDef(vanillaFilter, vehicleFuelDef);
                if (pool == null || fuelDef == null)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                int alreadyPlaced = CollectValidPlacedFuel(target, vanillaFilter, vehicleFuelDef, null);
                int remaining = needed - alreadyPlaced;
                if (remaining <= 0)
                {
                    return;
                }
                if (atomic)
                {
                    long poolAvail = VaultRefuelHelper.CountUsableDefInPool(pool, pawn, fuelDef, vanillaFilter, this, remaining);
                    if (poolAvail < remaining)
                    {
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                }
                int carrySpace = pawn.carryTracker.AvailableStackSpace(fuelDef);
                int desired = Math.Min(remaining, carrySpace);
                if (desired <= 0 || !WithdrawBatchAtTerminal(pool, fuelDef, vanillaFilter, vehicleFuelDef, desired, out _))
                {
                    EndJobWith(JobCondition.Incompletable);
                }
            };
            withdraw.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return withdraw;

            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch);

            Toil checkAtomicTrips = ToilMaker.MakeToil("CheckAtomicFuelTrips");
            checkAtomicTrips.initAction = delegate
            {
                Thing target = job.targetB.Thing;
                if (!TryReadTargetFuelState(target, out bool isFull, out bool atomic, out int needed,
                    out ThingFilter vanillaFilter, out ThingDef vehicleFuelDef) || isFull)
                {
                    return;
                }
                if (!atomic) return;
                Thing carried = pawn.carryTracker?.CarriedThing;
                int placed = CollectValidPlacedFuel(target, vanillaFilter, vehicleFuelDef, null);
                int have = placed + (carried != null && !carried.Destroyed ? carried.stackCount : 0);
                if (have >= needed) return;

                if (carried == null || carried.Destroyed)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                Action<Thing, int> lease = (p, _) => { if (p != null && !p.Destroyed) pool?.GrantReabsorbLease(p, 2400); };
                if (!pawn.carryTracker.TryDropCarriedThing(target.Position, ThingPlaceMode.Near, out Thing dropped, lease) &&
                    !pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out dropped, lease))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (dropped != null && !dropped.Destroyed)
                {
                    if (job.placedThings == null) job.placedThings = new List<ThingCountClass>();
                    bool exists = false;
                    for (int i = 0; i < job.placedThings.Count; i++)
                    {
                        if (job.placedThings[i]?.thing == dropped) { exists = true; break; }
                    }
                    if (!exists) job.placedThings.Add(new ThingCountClass(dropped, dropped.stackCount));
                }
                withdrawn = false;
                JumpToToil(loopStart);
            };
            checkAtomicTrips.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return checkAtomicTrips;

            yield return Toils_General.Wait(240)
                .FailOn(IsTargetUnavailable)
                .FailOnCannotTouch(TargetIndex.B, PathEndMode.Touch)
                .WithProgressBarToilDelay(TargetIndex.B);

            Toil finalize = ToilMaker.MakeToil("FinalizeVaultRefuel");
            finalize.initAction = delegate
            {
                Thing target = job.targetB.Thing;
                if (!TryReadTargetFuelState(target, out bool isFull, out bool atomic, out int needed,
                    out ThingFilter vanillaFilter, out ThingDef vehicleFuelDef) || isFull)
                {
                    EndJobWith(isFull ? JobCondition.Succeeded : JobCondition.Incompletable);
                    return;
                }
                List<Thing> fuelThings = new List<Thing>(4);
                int total = CollectValidPlacedFuel(target, vanillaFilter, vehicleFuelDef, fuelThings);
                Thing carried = pawn.carryTracker?.CarriedThing;
                if (carried != null && !carried.Destroyed && FuelMatchesTarget(carried, vanillaFilter, vehicleFuelDef) &&
                    !fuelThings.Contains(carried))
                {
                    total += carried.stackCount;
                    fuelThings.Add(carried);
                }
                if (fuelThings.Count == 0 || (atomic && total < needed))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                CompRefuelable comp = target.TryGetComp<CompRefuelable>();
                if (comp != null)
                {
                    comp.Refuel(fuelThings);
                }
                else if (!Compat_VehicleRefuel.RefuelVehicle(target, fuelThings))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                Thing leftover = pawn.carryTracker?.CarriedThing;
                if (leftover != null && !leftover.Destroyed && leftover.stackCount > 0)
                {
                    MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                    Action<Thing, int> lease = (p, _) => { if (p != null && !p.Destroyed) pool?.GrantReabsorbLease(p, 1800); };
                    pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _, lease);
                }
            };
            finalize.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return finalize;
        }
    }
}
