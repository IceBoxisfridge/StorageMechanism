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
        private MapComponent_StoragePool cleanupPool;
        private bool carryCleanupRegistered;

        private Apparel TargetApparel => job.GetTarget(TargetIndex.B).Thing as Apparel;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            EnsureFinishAction();
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn?.Map);
            ISMTerminal term = Terminal;
            Apparel apparel = TargetApparel;
            if (pool == null || !pool.AllowsAutoWithdraw || term == null || !term.IsActive || apparel == null || apparel.Destroyed)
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
            if (carryCleanupRegistered)
            {
                return;
            }
            carryCleanupRegistered = true;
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
                if (withdrawn && pawn != null)
                {
                    Patch_OptimizeApparelFromPool.NotifyWearFailed(pawn, apparel);
                }
                MapComponent_StoragePool pool = cleanupPool ?? reservedPool ?? MapComponent_StoragePool.Get(pawn?.Map);
                if (!apparel.Spawned && apparel.holdingOwner == null)
                {
                    IntVec3 fallback = (pawn != null && pawn.Position.IsValid) ? pawn.Position : IntVec3.Invalid;
                    if (pool != null)
                    {
                        pool.RescueOrphan(apparel, fallback);
                    }
                    else
                    {
                        Log.Error("[StorageMechanism] Apparel wear cleanup could not resolve pool for detached item: " + apparel.LabelShort);
                        Map m = pawn?.MapHeld;
                        if (m != null && fallback.IsValid && fallback.InBounds(m))
                        {
                            GenPlace.TryPlaceThing(apparel, fallback, m, ThingPlaceMode.Near);
                        }
                    }
                    return;
                }
                ThingOwner carry = pawn?.carryTracker?.innerContainer;
                if (carry == null || !carry.Contains(apparel))
                {
                    return;
                }
                // Prefer returning unworn apparel straight back into the storage pool so hoppers don't ping-pong it.
                if (pool != null && pool.TryStoreFromOwner(carry, apparel, apparel.stackCount) > 0
                    && (apparel.Destroyed || !carry.Contains(apparel)))
                {
                    return;
                }
                Map map = pawn.Map;
                if (map != null && pawn.Spawned && pawn.Position.IsValid && pawn.Position.InBounds(map)
                    && carry.TryDrop(apparel, pawn.Position, map, ThingPlaceMode.Near, out _, (dropped, amount) => pool?.GrantReabsorbLease(dropped)))
                {
                    return;
                }
                if (pool != null && carry.Contains(apparel))
                {
                    carry.Remove(apparel);
                    pool.RescueOrphan(apparel, IntVec3.Invalid);
                }
            });
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            cleanupPool = MapComponent_StoragePool.Get(pawn?.Map) ?? reservedPool;
            EnsureFinishAction();
            AddCarryCleanup();
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOnDestroyedOrNull(TargetIndex.B);

            yield return GotoTerminalToil(TargetIndex.A);

            Toil withdraw = ToilMaker.MakeToil("WithdrawApparelAtTerminal");
            withdraw.initAction = delegate
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn?.Map);
                ISMTerminal term = Terminal;
                Apparel apparel = TargetApparel;
                if (pool == null || !pool.AllowsAutoWithdraw || !pool.IsStackUsable(apparel, pawn) || term == null || !term.IsActive || apparel == null || apparel.Destroyed || pawn.carryTracker == null)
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
                cleanupPool = pool;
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
                if (!ApparelUtility.HasPartsToWear(pawn, apparel.def)
                    || !EquipmentUtility.CanEquip(apparel, pawn)
                    || !apparel.PawnCanWear(pawn, ignoreGender: true))
                {
                    Patch_OptimizeApparelFromPool.NotifyWearFailed(pawn, apparel);
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                var curPolicy = pawn.outfits?.CurrentApparelPolicy;
                if (curPolicy != null && curPolicy.filter != null && !curPolicy.filter.Allows(apparel))
                {
                    Patch_OptimizeApparelFromPool.NotifyWearFailed(pawn, apparel);
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                List<Apparel> wornList = pawn.apparel.WornApparel;
                for (int i = 0; i < wornList.Count; i++)
                {
                    Apparel wornApparel = wornList[i];
                    if (wornApparel == null || wornApparel == apparel)
                    {
                        continue;
                    }
                    bool protectedWorn = pawn.apparel.IsLocked(wornApparel)
                        || (pawn.outfits?.forcedHandler != null && !pawn.outfits.forcedHandler.AllowedToAutomaticallyDrop(wornApparel));
                    if (protectedWorn && !ApparelUtility.CanWearTogether(apparel.def, wornApparel.def, pawn.RaceProps.body))
                    {
                        Patch_OptimizeApparelFromPool.NotifyWearFailed(pawn, apparel);
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                }
                // Pawn_ApparelTracker.Wear calls wornApparel.TryAdd (not TryAddOrTransfer),
                // so the apparel must be detached from carryTracker before wearing.
                ThingOwner prevOwner = apparel.holdingOwner;
                if (prevOwner != null && !ReferenceEquals(prevOwner, pawn.apparel.GetDirectlyHeldThings()))
                {
                    prevOwner.Remove(apparel);
                }
                try
                {
                    pawn.apparel.Wear(apparel, dropReplacedApparel: true);
                }
                catch (Exception ex)
                {
                    Bootstrap.ReportError("WearApparel", ex);
                }
                if (!apparel.Destroyed && !pawn.apparel.WornApparel.Contains(apparel))
                {
                    Patch_OptimizeApparelFromPool.NotifyWearFailed(pawn, apparel);
                    if (!apparel.Spawned && apparel.holdingOwner == null)
                    {
                        ThingOwner carry = pawn.carryTracker?.innerContainer;
                        if (carry == null || !carry.TryAdd(apparel, false))
                        {
                            MapComponent_StoragePool pool = cleanupPool ?? reservedPool ?? MapComponent_StoragePool.Get(pawn.Map);
                            pool?.RescueOrphan(apparel, pawn.Position);
                        }
                    }
                    EndJobWith(JobCondition.Incompletable);
                }
            };
            wear.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return wear;
        }
    }
}
