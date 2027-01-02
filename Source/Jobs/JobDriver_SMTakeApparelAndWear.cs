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

        private ThingWithComps TargetItem => job.GetTarget(TargetIndex.B).Thing as ThingWithComps;
        private Apparel TargetApparel => job.GetTarget(TargetIndex.B).Thing as Apparel;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            EnsureFinishAction();
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn?.Map);
            ISMTerminal term = Terminal;
            ThingWithComps item = TargetItem;
            if (pool == null || !pool.AllowsAutoWithdraw || term == null || !term.IsActive || item == null || item.Destroyed)
            {
                return false;
            }
            if (!(item is Apparel) && !(item.def?.IsWeapon == true))
            {
                return false;
            }
            if (pawn.carryTracker == null || pawn.carryTracker.AvailableStackSpace(item.def) < 1)
            {
                return false;
            }
            if (!pool.IsStackUsable(item, pawn))
            {
                return false;
            }
            int granted = pool.ReserveOutgoing(this, item, 1);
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
                ThingWithComps item = job?.GetTarget(TargetIndex.B).Thing as ThingWithComps;
                if (item == null || item.Destroyed)
                {
                    return;
                }
                if (item is Apparel ap && pawn?.apparel != null && pawn.apparel.WornApparel.Contains(ap))
                {
                    return;
                }
                if (!(item is Apparel) && pawn?.equipment != null && pawn.equipment.AllEquipmentListForReading.Contains(item))
                {
                    return;
                }
                if (withdrawn && pawn != null && item is Apparel failedAp)
                {
                    Patch_OptimizeApparelFromPool.NotifyWearFailed(pawn, failedAp);
                }
                MapComponent_StoragePool pool = cleanupPool ?? reservedPool ?? MapComponent_StoragePool.Get(pawn?.Map);
                if (!item.Spawned && item.holdingOwner == null)
                {
                    IntVec3 fallback = (pawn != null && pawn.Position.IsValid) ? pawn.Position : IntVec3.Invalid;
                    if (pool != null)
                    {
                        pool.RescueOrphan(item, fallback);
                    }
                    else
                    {
                        Log.Error("[StorageMechanism] Equipment cleanup could not resolve pool for detached item: " + item.LabelShort);
                        Map m = pawn?.MapHeld;
                        if (m != null && fallback.IsValid && fallback.InBounds(m))
                        {
                            GenPlace.TryPlaceThing(item, fallback, m, ThingPlaceMode.Near);
                        }
                    }
                    return;
                }
                ThingOwner carry = pawn?.carryTracker?.innerContainer;
                if (carry == null || !carry.Contains(item))
                {
                    return;
                }
                // Prefer returning unequipped items straight back into the storage pool so hoppers don't ping-pong them.
                if (pool != null && pool.TryStoreFromOwner(carry, item, item.stackCount) > 0
                    && (item.Destroyed || !carry.Contains(item)))
                {
                    return;
                }
                Map map = pawn.Map;
                if (map != null && pawn.Spawned && pawn.Position.IsValid && pawn.Position.InBounds(map)
                    && carry.TryDrop(item, pawn.Position, map, ThingPlaceMode.Near, out _, (dropped, amount) => pool?.GrantReabsorbLease(dropped)))
                {
                    return;
                }
                if (pool != null && carry.Contains(item))
                {
                    carry.Remove(item);
                    pool.RescueOrphan(item, IntVec3.Invalid);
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
                ThingWithComps item = TargetItem;
                if (pool == null || !pool.AllowsAutoWithdraw || !pool.IsStackUsable(item, pawn) || term == null || !term.IsActive || item == null || item.Destroyed || pawn.carryTracker == null)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (pawn.carryTracker.AvailableStackSpace(item.def) < 1)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (!hasReservation || reservedCount <= 0)
                {
                    int granted = pool.ReserveOutgoing(this, item, 1);
                    if (granted < 1)
                    {
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    hasReservation = true;
                    reservedCount = granted;
                }
                int moved = pool.TryWithdrawToContainer(this, item, 1, pawn.carryTracker.innerContainer, out Thing received);
                cleanupPool = pool;
                hasReservation = false;
                reservedCount = 0;
                if (moved < 1 || !(received is ThingWithComps receivedItem) || receivedItem.Destroyed)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                withdrawn = true;
                job.SetTarget(TargetIndex.B, receivedItem);
            };
            withdraw.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return withdraw;

            if (!(TargetItem is Apparel))
            {
                Toil equip = ToilMaker.MakeToil("EquipWeaponFromTerminal");
                equip.initAction = delegate
                {
                    ThingWithComps weapon = TargetItem;
                    if (weapon == null || weapon.Destroyed || pawn.equipment == null || pawn.equipment.Primary != null ||
                        pawn.carryTracker?.CarriedThing != weapon || !EquipmentUtility.CanEquip(weapon, pawn))
                    {
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    ThingOwner prevOwner = weapon.holdingOwner;
                    if (prevOwner != null && !ReferenceEquals(prevOwner, pawn.equipment.GetDirectlyHeldThings()))
                    {
                        prevOwner.Remove(weapon);
                    }
                    try
                    {
                        pawn.equipment.AddEquipment(weapon);
                    }
                    catch (Exception ex)
                    {
                        Bootstrap.ReportError("EquipWeaponFromTerminal", ex);
                    }
                    if (!weapon.Destroyed && !pawn.equipment.AllEquipmentListForReading.Contains(weapon))
                    {
                        if (!weapon.Spawned && weapon.holdingOwner == null)
                        {
                            ThingOwner carry = pawn.carryTracker?.innerContainer;
                            if (carry == null || !carry.TryAdd(weapon, false))
                            {
                                (cleanupPool ?? reservedPool ?? MapComponent_StoragePool.Get(pawn.Map))?.RescueOrphan(weapon, pawn.Position);
                            }
                        }
                        EndJobWith(JobCondition.Incompletable);
                    }
                };
                equip.defaultCompleteMode = ToilCompleteMode.Instant;
                yield return equip;
                yield break;
            }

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
                if (Patch_OptimizeApparelFromPool.HasProtectedApparelConflict(pawn, apparel))
                {
                    Patch_OptimizeApparelFromPool.NotifyWearFailed(pawn, apparel);
                    EndJobWith(JobCondition.Incompletable);
                    return;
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
