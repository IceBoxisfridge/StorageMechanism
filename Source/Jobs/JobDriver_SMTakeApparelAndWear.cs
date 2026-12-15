using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed class JobDriver_SMTakeApparelAndWear : JobDriver_SMTerminalBase
    {
        private Apparel TargetApparel => job.GetTarget(TargetIndex.B).Thing as Apparel;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            EnsureFinishAction();
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn?.Map);
            Building_SMTerminal term = Terminal;
            Apparel apparel = TargetApparel;
            if (pool == null || term == null || !term.IsActive || apparel == null || apparel.Destroyed)
            {
                return false;
            }
            if (pawn.carryTracker == null || pawn.carryTracker.AvailableStackSpace(apparel.def) < 1)
            {
                return false;
            }
            if (!pool.IsStackUsable(apparel, pawn))
            {
                return false;
            }
            int granted = pool.ReserveOutgoing(this, apparel, 1);
            if (granted < 1)
            {
                return false;
            }
            reservedPool = pool;
            hasReservation = true;
            reservedCount = granted;
            job.count = granted;
            return true;
        }

        private void AddCarryCleanup()
        {
            AddFinishAction(delegate
            {
                Apparel apparel = job?.GetTarget(TargetIndex.B).Thing as Apparel;
                if (apparel == null || apparel.Destroyed)
                {
                    return;
                }
                if (pawn != null && pawn.apparel != null && pawn.apparel.WornApparel.Contains(apparel))
                {
                    return;
                }
                MapComponent_StoragePool pool = reservedPool ?? MapComponent_StoragePool.Get(pawn?.Map);
                if (!apparel.Spawned && apparel.holdingOwner == null)
                {
                    IntVec3 fallback = (pawn != null && pawn.Position.IsValid) ? pawn.Position : IntVec3.Invalid;
                    pool?.RescueOrphan(apparel, fallback);
                    return;
                }
                ThingOwner carry = pawn?.carryTracker?.innerContainer;
                if (carry == null || !carry.Contains(apparel))
                {
                    return;
                }
                Map map = pawn.Map;
                if (map != null && pawn.Spawned && pawn.Position.IsValid && pawn.Position.InBounds(map)
                    && carry.TryDrop(apparel, pawn.Position, map, ThingPlaceMode.Near, out _))
                {
                    return;
                }
                if (pool != null)
                {
                    int restored = pool.TryStoreFromOwner(carry, apparel, apparel.stackCount);
                    if (restored <= 0 && carry.Contains(apparel))
                    {
                        carry.Remove(apparel);
                        pool.RescueOrphan(apparel, IntVec3.Invalid);
                    }
                }
            });
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            EnsureFinishAction();
            AddCarryCleanup();
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOnDestroyedOrNull(TargetIndex.B);

            yield return GotoTerminalToil(TargetIndex.A);

            Toil withdraw = ToilMaker.MakeToil("WithdrawApparelAtTerminal");
            withdraw.initAction = delegate
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn?.Map);
                Building_SMTerminal term = Terminal;
                Apparel apparel = TargetApparel;
                if (pool == null || term == null || !term.IsActive || apparel == null || apparel.Destroyed || pawn.carryTracker == null)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (pawn.carryTracker.AvailableStackSpace(apparel.def) < 1)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (!hasReservation || reservedCount <= 0)
                {
                    if (!pool.IsStackUsable(apparel, pawn))
                    {
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    int granted = pool.ReserveOutgoing(this, apparel, 1);
                    if (granted < 1)
                    {
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    hasReservation = true;
                    reservedCount = granted;
                }
                int moved = pool.TryWithdrawToContainer(this, apparel, 1, pawn.carryTracker.innerContainer, out Thing received);
                hasReservation = false;
                reservedCount = 0;
                if (moved < 1 || !(received is Apparel wornApparel) || wornApparel.Destroyed)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                withdrawn = true;
                job.SetTarget(TargetIndex.B, wornApparel);
            };
            withdraw.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return withdraw;

            Apparel delayApparel = TargetApparel;
            int wearTicks = 60;
            if (delayApparel != null && !delayApparel.Destroyed)
            {
                wearTicks = Mathf.Max(1, Mathf.RoundToInt(delayApparel.GetStatValue(StatDefOf.EquipDelay) * 60f));
            }

            Toil wearWait = Toils_General.Wait(wearTicks)
                .WithProgressBarToilDelay(TargetIndex.A)
                .FailOn(() =>
                {
                    Apparel current = TargetApparel;
                    return pawn.apparel == null
                        || current == null
                        || current.Destroyed
                        || pawn.carryTracker == null
                        || pawn.carryTracker.CarriedThing != current;
                });
            yield return wearWait;

            Toil wear = ToilMaker.MakeToil("WearApparelFromTerminal");
            wear.initAction = delegate
            {
                Apparel apparel = TargetApparel;
                if (apparel == null || apparel.Destroyed || pawn.apparel == null)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (!ApparelUtility.HasPartsToWear(pawn, apparel.def) || !EquipmentUtility.CanEquip(apparel, pawn))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                foreach (Apparel wornApparel in pawn.apparel.WornApparel)
                {
                    if (wornApparel == null || wornApparel == apparel)
                    {
                        continue;
                    }
                    if (pawn.apparel.IsLocked(wornApparel)
                        && !ApparelUtility.CanWearTogether(apparel.def, wornApparel.def, pawn.RaceProps.body))
                    {
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                }
                try
                {
                    pawn.apparel.Wear(apparel, dropReplacedApparel: true);
                }
                catch (Exception ex)
                {
                    Bootstrap.ReportError("WearApparel", ex);
                }
                if (!apparel.Destroyed && !pawn.apparel.WornApparel.Contains(apparel)
                    && !apparel.Spawned && apparel.holdingOwner == null)
                {
                    MapComponent_StoragePool pool = reservedPool ?? MapComponent_StoragePool.Get(pawn.Map);
                    pool?.RescueOrphan(apparel, pawn.Position);
                }
            };
            wear.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return wear;
        }
    }
}
