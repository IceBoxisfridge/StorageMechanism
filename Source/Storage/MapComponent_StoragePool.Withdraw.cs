using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // Write-side of the storage pool: periodic tick maintenance (claim expiry,
    // recovery flush), two-phase reservations, withdrawal and drop helpers.
    public sealed partial class MapComponent_StoragePool
    {
        public override void MapComponentTick()
        {
            int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (tick % 120 == 0 && claims.Count > 0)
            {
                PruneExpiredClaims(tick);
            }
            if (tick % 30 == 0 && recoveryContainer != null && recoveryContainer.Count > 0)
            {
                FlushRecoveryBatch();
            }
        }

        private void FlushRecoveryBatch()
        {
            int processed = 0;
            for (int i = recoveryContainer.Count - 1; i >= 0 && processed < RecoveryDropBatchSize; i--)
            {
                Thing item = recoveryContainer[i];
                if (item == null || item.Destroyed)
                {
                    recoveryContainer.Remove(item);
                    continue;
                }
                // First try re-absorbing into remaining active units.
                if (TryStoreFromOwner(recoveryContainer, item, item.stackCount) > 0 && (item.Destroyed || !recoveryContainer.Contains(item)))
                {
                    processed++;
                    continue;
                }
                IntVec3 cell = lastEvacuateCell.IsValid && lastEvacuateCell.InBounds(map)
                    ? lastEvacuateCell
                    : GetFallbackDropCell();
                if (cell.IsValid && cell.InBounds(map))
                {
                    recoveryContainer.TryDrop(item, cell, map, ThingPlaceMode.Near, out _);
                    processed++;
                }
            }
        }

        // ==================== Two-Phase Reservations & Withdrawal ====================

        public int ReserveOutgoing(object owner, Thing stack, int requestedCount)
        {
            if (owner == null || stack == null || requestedCount <= 0)
            {
                return 0;
            }
            int avail = AvailableToWithdraw(stack, owner);
            int grant = Math.Min(requestedCount, avail);
            if (grant <= 0)
            {
                return 0;
            }

            // Replace existing claim for (owner, stack) if present.
            for (int i = claims.Count - 1; i >= 0; i--)
            {
                OutgoingClaim existing = claims[i];
                if (ReferenceEquals(existing.Owner, owner) && existing.Stack == stack)
                {
                    AdjustReservedTotal(stack, -existing.Count);
                    claims.RemoveAt(i);
                }
            }

            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            claims.Add(new OutgoingClaim
            {
                Owner = owner,
                Stack = stack,
                Count = grant,
                ExpiryTick = now + ReservationTimeoutTicks
            });
            AdjustReservedTotal(stack, grant);
            return grant;
        }

        public void ReleaseOutgoing(object owner)
        {
            if (owner == null || claims.Count == 0)
            {
                return;
            }
            for (int i = claims.Count - 1; i >= 0; i--)
            {
                OutgoingClaim c = claims[i];
                if (ReferenceEquals(c.Owner, owner))
                {
                    AdjustReservedTotal(c.Stack, -c.Count);
                    claims.RemoveAt(i);
                }
            }
        }

        private void ReleaseClaimsForStack(Thing stack)
        {
            if (stack == null || claims.Count == 0)
            {
                return;
            }
            for (int i = claims.Count - 1; i >= 0; i--)
            {
                if (claims[i].Stack == stack)
                {
                    claims.RemoveAt(i);
                }
            }
            reservedTotals.Remove(stack);
        }

        private void PruneExpiredClaims(int currentTick)
        {
            for (int i = claims.Count - 1; i >= 0; i--)
            {
                OutgoingClaim c = claims[i];
                if (c.Stack == null || c.Stack.Destroyed || currentTick >= c.ExpiryTick)
                {
                    if (c.Stack != null)
                    {
                        AdjustReservedTotal(c.Stack, -c.Count);
                    }
                    claims.RemoveAt(i);
                }
            }
        }

        private void AdjustReservedTotal(Thing stack, int delta)
        {
            if (stack == null)
            {
                return;
            }
            reservedTotals.TryGetValue(stack, out int cur);
            int next = cur + delta;
            if (next <= 0)
            {
                reservedTotals.Remove(stack);
            }
            else
            {
                reservedTotals[stack] = next;
            }
        }

        public int TryWithdrawToContainer(object owner, Thing stack, int count, ThingOwner destination, out Thing received)
        {
            received = null;
            if (stack == null || stack.Destroyed || count <= 0 || destination == null)
            {
                return 0;
            }
            Building_SMStorageUnit unit = stack.holdingOwner?.Owner as Building_SMStorageUnit;
            if (unit == null || !unit.IsActive || unit.Map != map)
            {
                return 0;
            }
            int avail = AvailableToWithdraw(stack, owner);
            int take = Math.Min(count, avail);
            if (take <= 0)
            {
                return 0;
            }
            if (owner != null)
            {
                for (int i = claims.Count - 1; i >= 0; i--)
                {
                    OutgoingClaim c = claims[i];
                    if (ReferenceEquals(c.Owner, owner) && c.Stack == stack)
                    {
                        AdjustReservedTotal(stack, -c.Count);
                        claims.RemoveAt(i);
                    }
                }
            }

            Thing part = unit.InnerContainer.Take(stack, take);
            if (part == null)
            {
                return 0;
            }
            if (destination.TryAdd(part, false))
            {
                received = part;
                MarkDirty();
                map?.resourceCounter?.UpdateResourceCounts();
                return part.stackCount;
            }
            // Rollback back into unit if destination rejected it.
            if (!unit.InnerContainer.TryAdd(part, true))
            {
                RescueOrphan(part, unit.Position);
            }
            MarkDirty();
            return 0;
        }

        public bool TryWithdrawToGround(Thing stack, int count, IntVec3 dropCell, out Thing dropped)
        {
            dropped = null;
            if (stack == null || stack.Destroyed || count <= 0 || !dropCell.IsValid || !dropCell.InBounds(map))
            {
                return false;
            }
            ThingOwner<Thing> temp = new ThingOwner<Thing>(this);
            int moved = TryWithdrawToContainer(null, stack, count, temp, out Thing item);
            if (moved <= 0 || item == null)
            {
                return false;
            }
            if (temp.TryDrop(item, dropCell, map, ThingPlaceMode.Near, out dropped))
            {
                return dropped != null;
            }
            TryStoreFromOwner(temp, item, item.stackCount);
            if (temp.Count > 0)
            {
                RescueAllFromTempOwner(temp, dropCell);
            }
            return false;
        }
    }
}
