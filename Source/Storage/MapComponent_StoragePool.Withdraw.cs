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
        public long ReservationRevision { get; private set; } = 1;

        public int ReleaseAllOutgoing()
        {
            int count = claims.Count;
            if (count > 0)
            {
                claims.Clear();
                reservedTotals.Clear();
                ReservationRevision++;
            }
            return count;
        }

        public int GetReservedCount(object owner, Thing stack)
        {
            if (owner == null || stack == null || stack.Destroyed || claims.Count == 0)
            {
                return 0;
            }
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            int total = 0;
            for (int i = 0; i < claims.Count; i++)
            {
                OutgoingClaim c = claims[i];
                if (ReferenceEquals(c.Owner, owner) && c.Stack == stack && now < c.ExpiryTick)
                {
                    total += c.Count;
                }
            }
            return total;
        }

        public bool HasActiveReservation(object owner, Thing stack, int minCount = 1)
        {
            return minCount > 0 && GetReservedCount(owner, stack) >= minCount;
        }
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
            if (tick % 120 == 0)
            {
                if (claims.Count > 0)
                {
                    PruneExpiredClaims(tick);
                }
                reabsorbLeases?.PruneExpired(tick);
                TickSupplyShelves();
                if (terminalDemand) TickTerminalDemand();
            }
            if (tick % 30 == 0 && recoveryContainer != null && recoveryContainer.Count > 0)
            {
                FlushRecoveryBatch();
            }
            TickResilienceMaintenance(tick);
            TickAlert(tick);
            OperationsTick(tick);
        }

        // A sealed ship or a crowded colony can have no available drop cells. Bound
        // attempts (including failures) and rotate so blocked items cannot starve others.
        private int recoveryCursor = -1;
        internal static int NextRecoveryIndex(int cursor, int count)
            => count <= 0 ? -1 : (cursor < 0 || cursor >= count ? count - 1 : cursor);

        private void FlushRecoveryBatch()
        {
            int budget = Math.Min(RecoveryDropBatchSize, recoveryContainer.Count);
            while (budget-- > 0 && recoveryContainer.Count > 0)
            {
                int i = NextRecoveryIndex(recoveryCursor, recoveryContainer.Count);
                recoveryCursor = i - 1;
                Thing item = recoveryContainer[i];
                if (item == null || item.Destroyed)
                {
                    if (item == null) recoveryContainer.InnerListForReading.RemoveAt(i);
                    else recoveryContainer.Remove(item);
                    continue;
                }
                if (TryProcessPendingBurn(item)) continue;
                // First try re-absorbing into remaining active units.
                if (TryStoreFromOwner(recoveryContainer, item, item.stackCount) > 0 && (item.Destroyed || !recoveryContainer.Contains(item)))
                {
                    continue;
                }
                IntVec3 preferred = lastEvacuateCell.IsValid && lastEvacuateCell.InBounds(map)
                    ? lastEvacuateCell
                    : GetFallbackDropCell();
                if (SMSafeDropResolver.TryResolveDropCell(map, preferred, item, out IntVec3 safeCell, out _, requireCurrentMap: false))
                {
                    recoveryContainer.TryDrop(item, safeCell, map, ThingPlaceMode.Direct, out _, LeasePlacement);
                }
            }
        }

        // ==================== Two-Phase Reservations & Withdrawal ====================

        internal void LeasePlacement(Thing placed, int amount) => GrantReabsorbLease(placed);

        private static bool IsDiscardedDriver(object owner)
        {
            return (owner is JobDriver_SMTerminalBase || owner is JobDriver_SMFetchForBill)
                && owner is Verse.AI.JobDriver driver && driver.pawn?.jobs?.curDriver != driver;
        }

        public int ReserveOutgoing(object owner, Thing stack, int requestedCount)
        {
            if (owner == null || stack == null || requestedCount <= 0)
            {
                return 0;
            }
            // Queue checks use a cached driver. An opportunistic prefix also replaces
            // the driver without Cleanup, so discard its claims before retrying.
            if (claims.Count > 0 && owner is Verse.AI.JobDriver) PruneExpiredClaims(NowTick());
            int avail = AvailableToWithdraw(stack, owner);
            int grant = Math.Min(requestedCount, avail);
            if (IsDiscardedDriver(owner)) return grant;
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
                ExpiryTick = (int)Math.Min(int.MaxValue, (long)now + ReservationTimeoutTicks)
            });
            AdjustReservedTotal(stack, grant);
            ReservationRevision++;
            return grant;
        }

        public void ReleaseOutgoing(object owner)
        {
            if (owner == null || claims.Count == 0)
            {
                return;
            }
            bool removed = false;
            for (int i = claims.Count - 1; i >= 0; i--)
            {
                OutgoingClaim c = claims[i];
                if (ReferenceEquals(c.Owner, owner))
                {
                    AdjustReservedTotal(c.Stack, -c.Count);
                    claims.RemoveAt(i);
                    removed = true;
                }
            }
            if (removed)
            {
                ReservationRevision++;
            }
        }

        private void ReleaseClaimsForStack(Thing stack)
        {
            if (stack == null || claims.Count == 0)
            {
                return;
            }
            bool removed = false;
            for (int i = claims.Count - 1; i >= 0; i--)
            {
                if (claims[i].Stack == stack)
                {
                    claims.RemoveAt(i);
                    removed = true;
                }
            }
            reservedTotals.Remove(stack);
            if (removed)
            {
                ReservationRevision++;
            }
        }

        private void PruneExpiredClaims(int currentTick)
        {
            bool pruned = false;
            for (int i = claims.Count - 1; i >= 0; i--)
            {
                OutgoingClaim c = claims[i];
                if (c.Stack == null || c.Stack.Destroyed || currentTick >= c.ExpiryTick || IsDiscardedDriver(c.Owner))
                {
                    if (c.Stack != null)
                    {
                        AdjustReservedTotal(c.Stack, -c.Count);
                    }
                    claims.RemoveAt(i);
                    pruned = true;
                }
            }
            if (pruned)
            {
                ReservationRevision++;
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
            if (stack == null || stack.Destroyed || count <= 0 || !IsValidExternalWithdrawDestination(destination))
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
            bool committed = false;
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
                committed = true;
                received = delivered;
                int deliveredCount = delivered.stackCount;
                try
                {
                    ReleaseOwnedClaim(owner, stack);
                    RecordAudit(SMAuditKind.Withdraw, delivered.def?.defName, deliveredCount, Actor(owner, "container"));
                    if (SMTelemetryClassifier.TryClassifyResource(delivered.def, out var metric)) logistics.history.Add(NowTick(), metric, deliveredCount);
                    MarkDirty();
                    map?.resourceCounter?.UpdateResourceCounts();
                }
                catch (Exception postEx)
                {
                    Log.Error("[StorageMechanism] Post-commit bookkeeping failed after container withdraw: " + postEx);
                }
                return deliveredCount;
            }
            catch (Exception ex)
            {
                if (committed)
                {
                    Log.Error("[StorageMechanism] Post-commit exception in container withdraw: " + ex);
                    return received != null ? received.stackCount : 0;
                }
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

        public bool TryWithdrawToGround(Thing stack, int count, IntVec3 dropCell, out Thing dropped,
            object owner = null, ThingPlaceMode placeMode = ThingPlaceMode.Near)
            => DropFromPool(stack, count, dropCell, out dropped, owner, placeMode, 1800, false, out int actual) && actual > 0;

        public bool TryWithdrawToGroundCounted(Thing stack, int count, IntVec3 dropCell, out Thing dropped, out int droppedCount,
            object owner = null, ThingPlaceMode placeMode = ThingPlaceMode.Near)
            => DropFromPool(stack, count, dropCell, out dropped, owner, placeMode, 1800, false, out droppedCount) && droppedCount > 0;

        private bool DropFromPool(Thing stack, int count, IntVec3 dropCell, out Thing dropped,
            object owner, ThingPlaceMode placeMode, int leaseTicks, bool forbidDropped, out int actualDroppedCount)
        {
            dropped = null;
            actualDroppedCount = 0;
            if (stack == null || stack.Destroyed || count <= 0 || !dropCell.IsValid || !dropCell.InBounds(map))
                return false;
            Building_SMStorageUnit unit = stack.holdingOwner?.Owner as Building_SMStorageUnit;
            if (unit == null || !unit.IsActive || unit.Map != map) return false;
            int take = Math.Min(count, AvailableToWithdraw(stack, owner));
            if (take <= 0) return false;
            BeginTxScope();
            Thing staged = null;
            SMTxHandle engineHandle = default(SMTxHandle);
            SMTxHandle journalHandle = default(SMTxHandle);
            bool committed = false;
            int deliveredCount = 0;
            List<Thing> placedStacks = null;
            try
            {
                if (!TryStageWithdraw(unit, stack, take, SMTxKind.WithdrawToGround, "ground",
                        out staged, out engineHandle, out journalHandle))
                    return false;
                // Physically drop BEFORE settling engine+journal; keep placement callback side-effect minimal.
                txStaging.TryDrop(staged, dropCell, map, placeMode, out dropped, (placed, amount) =>
                {
                    if (amount > 0) deliveredCount += amount;
                    if (placed != null && !placed.Destroyed)
                    {
                        if (placedStacks == null) placedStacks = new List<Thing>(2);
                        placedStacks.Add(placed);
                        try { GrantReabsorbLease(placed, leaseTicks); } catch { }
                    }
                });
                return FinalizeGroundDrop(unit, stack, staged, take, owner, forbidDropped, deliveredCount,
                    placedStacks, engineHandle, journalHandle, ref committed, ref dropped, out actualDroppedCount);
            }
            catch (Exception ex)
            {
                if (committed)
                {
                    Log.Error("[StorageMechanism] Post-commit exception in ground withdraw: " + ex);
                    return actualDroppedCount > 0;
                }
                Log.Error("[StorageMechanism] Withdraw-to-ground transaction failed: " + ex);
                return FinalizeGroundDrop(unit, stack, staged, take, owner, forbidDropped, deliveredCount,
                    placedStacks, engineHandle, journalHandle, ref committed, ref dropped, out actualDroppedCount);
            }
            finally
            {
                EndTxScope();
            }
        }

        // Unified settlement for full, partial, and zero ground drops across both normal and exception paths.
        private bool FinalizeGroundDrop(Building_SMStorageUnit unit, Thing stack, Thing staged, int take, object owner,
            bool forbidDropped, int deliveredCount, List<Thing> placedStacks, SMTxHandle engineHandle, SMTxHandle journalHandle,
            ref bool committed, ref Thing dropped, out int actualDroppedCount)
        {
            int stillStaged = (staged != null && !staged.Destroyed && !staged.Spawned && staged.stackCount > 0 &&
                (staged.holdingOwner == null || ReferenceEquals(staged.holdingOwner, txStaging))) ? staged.stackCount : 0;
            actualDroppedCount = Math.Min(take, Math.Max(deliveredCount, Math.Max(0, take - stillStaged)));
            if (actualDroppedCount <= 0)
            {
                dropped = null;
                SettleWithdrawFailure(engineHandle, journalHandle, unit, staged);
                MarkDirty();
                return false;
            }
            if (dropped == null)
                dropped = placedStacks != null && placedStacks.Count > 0 ? placedStacks[0] : (staged != null && staged.Spawned ? staged : null);
            if (stillStaged == 0)
            {
                try { if (engineHandle.IsValid && ledger.PendingCount > 0) ledger.CommitWithdraw(engineHandle, out _); } catch { }
                try { if (journalHandle.IsValid) txJournal.Commit(journalHandle); } catch { }
            }
            else
            {
                SettleWithdrawFailure(engineHandle, journalHandle, unit, staged);
            }
            committed = true;
            try
            {
                if (forbidDropped)
                {
                    if (placedStacks != null)
                        for (int p = 0; p < placedStacks.Count; p++)
                            if (placedStacks[p] != null && !placedStacks[p].Destroyed && placedStacks[p].Spawned)
                                placedStacks[p].SetForbidden(true, false);
                    else if (dropped != null && dropped.Spawned && !dropped.Destroyed)
                        dropped.SetForbidden(true, false);
                }
                ReleaseOwnedClaim(owner, stack);
                RecordAudit(SMAuditKind.Withdraw, dropped?.def?.defName ?? stack.def?.defName, actualDroppedCount, Actor(owner, "ground"));
                if (SMTelemetryClassifier.TryClassifyResource(dropped?.def ?? stack.def, out var metric))
                    logistics.history.Add(NowTick(), metric, actualDroppedCount);
                MarkDirty();
                map?.resourceCounter?.UpdateResourceCounts();
            }
            catch (Exception postEx)
            {
                Log.Error("[StorageMechanism] Post-commit bookkeeping failed after ground withdraw: " + postEx);
            }
            return true;
        }

        // Preserve exact v2.1.0 public 6-argument CLR signature for external mod binary compatibility.
        public int TryDumpToSafeGround(Thing stack, int requestedCount, IntVec3 preferredOrigin,
            out string failReasonKey, int leaseTicks = 1800, bool requireCurrentMap = true)
            => TryDumpToSafeGroundWithOptions(stack, requestedCount, preferredOrigin, out failReasonKey, leaseTicks, requireCurrentMap, false);

        public int TryBatchDumpDef(ThingDef def, int maxTotalCount, IntVec3 preferredOrigin,
            out string failReasonKey, int leaseTicks = 1800)
        {
            failReasonKey = null;
            if (def == null) return 0;
            List<Thing> indexed = GetStacksOfDef(def);
            List<Thing> snapshot = indexed != null ? new List<Thing>(indexed) : new List<Thing>();
            return TryDumpSnapshot(def, snapshot, maxTotalCount, preferredOrigin, out failReasonKey, leaseTicks, null);
        }

        internal int TryDumpSnapshot(ThingDef def, IReadOnlyList<Thing> snapshot, int maxTotalCount, IntVec3 preferredOrigin,
            out string failReasonKey, int leaseTicks, string expectedLabel)
            => TryDumpSnapshotWithOptions(def, snapshot, maxTotalCount, preferredOrigin, out failReasonKey, leaseTicks, expectedLabel, false);

        internal int TryDumpSnapshotWithOptions(ThingDef def, IReadOnlyList<Thing> snapshot, int maxTotalCount, IntVec3 preferredOrigin,
            out string failReasonKey, int leaseTicks, string expectedLabel, bool forbidDropped)
        {
            failReasonKey = null;
            int dumpedTotal = 0;
            for (int i = 0; i < snapshot.Count; i++)
            {
                if (maxTotalCount > 0 && dumpedTotal >= maxTotalCount) break;
                Thing s = snapshot[i];
                if (s == null || s.Destroyed || s.def != def || s.stackCount <= 0 ||
                    (expectedLabel != null && !string.Equals(s.LabelCapNoCount, expectedLabel, StringComparison.Ordinal)))
                    continue;
                int avail = AvailableToWithdraw(s, null);
                if (avail <= 0) continue;
                int want = maxTotalCount > 0 ? Math.Min(avail, maxTotalCount - dumpedTotal) : avail;
                if (want <= 0) break;
                int got = forbidDropped
                    ? TryDumpToSafeGroundWithOptions(s, want, preferredOrigin, out string stepFail, leaseTicks, true, true)
                    : TryDumpToSafeGround(s, want, preferredOrigin, out stepFail, leaseTicks);
                if (got > 0)
                {
                    dumpedTotal = SMCapacityMath.ClampToInt((long)dumpedTotal + got);
                    continue;
                }
                failReasonKey = stepFail ?? "SM_DumpErrNoSafeCell";
                break;
            }
            return dumpedTotal;
        }
    }
}
