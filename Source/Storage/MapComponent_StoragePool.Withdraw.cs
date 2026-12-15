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
            if ((txStaging != null && txStaging.Count > 0) ||
                (txJournal != null && txJournal.PendingCount > 0) ||
                (ledger != null && (ledger.PendingCount > 0 || ledger.StagingCount > 0)))
            {
                // Items or records left in staging outside a transaction come from an interrupted save.
                FlushStagingIfIdle();
            }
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
            BeginTxScope();
            Thing staged = null;
            SMTxHandle engineHandle = default(SMTxHandle);
            SMTxHandle journalHandle = default(SMTxHandle);
            try
            {
                if (!TryStageWithdraw(unit, stack, take, SMTxKind.WithdrawToContainer, "external",
                        out staged, out engineHandle, out journalHandle))
                {
                    return 0;
                }
                // Hand the exact same Thing instance to the destination container.
                txStaging.Remove(staged);
                if (!destination.TryAdd(staged, false))
                {
                    SettleWithdrawFailure(engineHandle, journalHandle, unit, staged);
                    return 0;
                }
                if (!ledger.CommitWithdraw(engineHandle, out Thing delivered) || delivered == null)
                {
                    if (destination.Contains(staged))
                    {
                        destination.Remove(staged);
                    }
                    SettleWithdrawFailure(engineHandle, journalHandle, unit, staged);
                    return 0;
                }
                txJournal.Commit(journalHandle);
                ReleaseOwnedClaim(owner, stack);
                received = delivered;
                MarkDirty();
                map?.resourceCounter?.UpdateResourceCounts();
                return delivered.stackCount;
            }
            catch (Exception ex)
            {
                Log.Error("[StorageMechanism] Withdraw transaction failed: " + ex);
                if (staged != null && destination.Contains(staged))
                {
                    destination.Remove(staged);
                }
                SettleWithdrawFailure(engineHandle, journalHandle, unit, staged);
                return 0;
            }
            finally
            {
                EndTxScope();
            }
        }

        public bool TryWithdrawToGround(Thing stack, int count, IntVec3 dropCell, out Thing dropped, object owner = null)
        {
            dropped = null;
            if (stack == null || stack.Destroyed || count <= 0 || !dropCell.IsValid || !dropCell.InBounds(map))
            {
                return false;
            }
            Building_SMStorageUnit unit = stack.holdingOwner?.Owner as Building_SMStorageUnit;
            if (unit == null || !unit.IsActive || unit.Map != map)
            {
                return false;
            }
            int take = Math.Min(count, AvailableToWithdraw(stack, owner));
            if (take <= 0)
            {
                return false;
            }
            BeginTxScope();
            Thing staged = null;
            SMTxHandle engineHandle = default(SMTxHandle);
            SMTxHandle journalHandle = default(SMTxHandle);
            try
            {
                if (!TryStageWithdraw(unit, stack, take, SMTxKind.WithdrawToGround, "ground",
                        out staged, out engineHandle, out journalHandle))
                {
                    return false;
                }
                // Physically drop BEFORE committing engine+journal so failure rolls back atomically.
                if (txStaging.TryDrop(staged, dropCell, map, ThingPlaceMode.Near, out dropped) && dropped != null)
                {
                    ledger.CommitWithdraw(engineHandle, out _);
                    txJournal.Commit(journalHandle);
                    ReleaseOwnedClaim(owner, stack);
                    MarkDirty();
                    map?.resourceCounter?.UpdateResourceCounts();
                    return true;
                }
                dropped = null;
                SettleWithdrawFailure(engineHandle, journalHandle, unit, staged);
                MarkDirty();
                return false;
            }
            catch (Exception ex)
            {
                Log.Error("[StorageMechanism] Withdraw-to-ground transaction failed: " + ex);
                SettleWithdrawFailure(engineHandle, journalHandle, unit, staged);
                dropped = null;
                return false;
            }
            finally
            {
                EndTxScope();
            }
        }
    }
}
