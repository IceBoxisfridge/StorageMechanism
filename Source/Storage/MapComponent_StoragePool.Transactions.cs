using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // D0 two-phase transaction plumbing for the map-wide storage pool: staging scope,
    // deposit pipeline, withdraw staging/abort helpers and crash recovery flush.
    public sealed partial class MapComponent_StoragePool
    {
        private readonly List<SMAuditEntry> deferredAuditEvents = new List<SMAuditEntry>(8);

        internal void DispatchOrDeferAuditEvent(int tick, SMAuditKind kind, string defName, int count, string detail)
        {
            if (txActiveDepth > 0)
            {
                if (deferredAuditEvents.Count < 64)
                {
                    deferredAuditEvents.Add(new SMAuditEntry { tick = tick, kind = kind, itemDefName = defName, count = count, detail = detail });
                }
                return;
            }
            StorageMechanismAPI.NotifyAuditRecorded(map, tick, kind, defName, count, detail);
        }

        private void FlushDeferredAuditEvents()
        {
            if (txActiveDepth > 0 || deferredAuditEvents.Count == 0) return;
            List<SMAuditEntry> batch = new List<SMAuditEntry>(deferredAuditEvents);
            deferredAuditEvents.Clear();
            for (int i = 0; i < batch.Count; i++)
            {
                SMAuditEntry e = batch[i];
                StorageMechanismAPI.NotifyAuditRecorded(map, e.tick, e.kind, e.itemDefName, e.count, e.detail);
            }
        }

        private void BeginTxScope()
        {
            txActiveDepth++;
        }

        private void EndTxScope()
        {
            txActiveDepth--;
            if (txActiveDepth < 0)
            {
                Log.Error("[StorageMechanism] Unbalanced EndTxScope call detected (txActiveDepth < 0).");
                txActiveDepth = 0;
            }
            if (txActiveDepth == 0)
            {
                FlushStagingIfIdle();
                FlushDeferredAuditEvents();
            }
        }

        // Recovers anything still sitting in txStaging or engine pending state outside an
        // active synchronous transaction (for example a save captured mid-transaction).
        private void FlushStagingIfIdle()
        {
            if (txActiveDepth > 0)
            {
                return;
            }
            bool changed = false;
            if (ledger != null && (ledger.PendingCount > 0 || ledger.StagingCount > 0))
            {
                IntVec3 fallback = GetFallbackDropCell();
                if (ledger.RecoverAllPending(CollectActiveUnits(), orphan => RescueOrphan(orphan, fallback)) > 0)
                    changed = true;
            }
            if (txStaging != null && txStaging.Count > 0)
            {
                IntVec3 fallback = GetFallbackDropCell();
                for (int i = txStaging.Count - 1; i >= 0; i--)
                {
                    Thing t = txStaging[i];
                    if (ledger != null && ledger.IsItemStagedByPending(t)) continue;
                    RescueOrphan(t, fallback);
                    changed = true;
                }
            }
            if (txJournal != null && txJournal.PendingCount > 0 && (ledger == null || ledger.PendingCount == 0))
            {
                txJournal.ClearPending();
                changed = true;
            }
            if (changed)
            {
                MarkDirty();
                map?.resourceCounter?.UpdateResourceCounts();
            }
        }

        private int NowTick()
        {
            return Find.TickManager != null ? Find.TickManager.TicksGame : 0;
        }

        private string UnitTag(Building_SMStorageUnit unit)
        {
            return unit != null ? "unit#" + unit.thingIDNumber : "unit#null";
        }

        private List<Building_SMStorageUnit> CollectActiveUnits()
        {
            List<Building_SMStorageUnit> list = new List<Building_SMStorageUnit>(units.Count);
            for (int i = 0; i < units.Count; i++)
            {
                Building_SMStorageUnit u = units[i];
                if (u != null && u.IsActive && u.InnerContainer != null && !u.IsForbidden(Faction.OfPlayer))
                {
                    list.Add(u);
                }
            }
            return list;
        }

        // Releases `item` from staging (if present) and returns it to the world exactly
        // once: items already inside a unit or already spawned are left untouched.
        // A valid cell puts the Thing back on the map (previous behaviour); otherwise it
        // goes through the recovery container so nothing can ever be lost.
        private void ReturnStagedToWorld(Thing item, IntVec3 cell)
        {
            if (item == null)
            {
                return;
            }
            bool inStaging = txStaging != null && txStaging.Contains(item);
            if (item.Destroyed || item.stackCount <= 0)
            {
                if (inStaging)
                {
                    txStaging.Remove(item);
                }
                return;
            }
            ThingOwner holder = item.holdingOwner;
            if (holder != null && holder.Owner is Building_SMStorageUnit)
            {
                return;
            }
            if (holder != null)
            {
                holder.Remove(item);
            }
            if (item.Spawned)
            {
                return;
            }
            if (cell.IsValid && map != null && cell.InBounds(map))
            {
                if (SMSafeDropResolver.TryResolveDropCell(map, cell, item, out IntVec3 safeCell, out _, requireCurrentMap: false))
                {
                    GenPlace.TryPlaceThing(item, safeCell, map, ThingPlaceMode.Direct, LeasePlacement);
                    if (item.Spawned || item.Destroyed || item.stackCount <= 0)
                    {
                        return;
                    }
                }
            }
            RescueOrphan(item, cell);
        }

        private void ReturnStagedToOwnerOrWorld(Thing item, ThingOwner returnOwner, IntVec3 fallbackCell, Action<Thing> fallbackRescue = null)
        {
            if (item == null)
            {
                return;
            }
            bool inStaging = txStaging != null && txStaging.Contains(item);
            if (item.Destroyed || item.stackCount <= 0)
            {
                if (inStaging)
                {
                    txStaging.Remove(item);
                }
                return;
            }
            ThingOwner holder = item.holdingOwner;
            if (holder != null && holder.Owner is Building_SMStorageUnit)
            {
                return;
            }
            bool returned = false;
            try
            {
                if (returnOwner != null && !ReferenceEquals(returnOwner, txStaging))
                {
                    if (holder != null) holder.Remove(item);
                    if (returnOwner.TryAdd(item, true)) { returned = true; return; }
                }
                if (fallbackRescue != null) { fallbackRescue(item); returned = true; return; }
                ReturnStagedToWorld(item, fallbackCell);
                returned = true;
            }
            catch (Exception ex)
            {
                Log.Error("[StorageMechanism] ReturnStagedToOwnerOrWorld failed: " + ex);
            }
            finally
            {
                if (!returned && !item.Destroyed && item.stackCount > 0 && !item.Spawned &&
                    (item.holdingOwner == null || ReferenceEquals(item.holdingOwner, txStaging)))
                {
                    try { RescueOrphan(item, fallbackCell); }
                    catch (Exception rescueEx) { Log.Error("[StorageMechanism] Final orphan rescue failed: " + rescueEx); }
                }
            }
        }

        // ==================== Deposit pipeline ====================

        // Two-phase deposit of a stack that is already rooted inside txStaging.
        // Returns the number of items actually stored into units; any remainder is
        // returned to `returnRemainderOwner` (if provided) or to the world at `fallbackCell`.
        private int ExecuteStagedDeposit(Thing staged, List<Building_SMStorageUnit> active, string sourceTag, IntVec3 fallbackCell, ThingOwner returnRemainderOwner = null, Action<Thing> fallbackRescue = null)
        {
            if (staged == null || staged.Destroyed || staged.stackCount <= 0 || active == null || active.Count == 0)
            {
                ReturnStagedToOwnerOrWorld(staged, returnRemainderOwner, fallbackCell, fallbackRescue);
                return 0;
            }
            SMTxHandle journalHandle = txJournal.Begin(SMTxKind.Deposit, NowTick(), staged.thingIDNumber, staged.stackCount, sourceTag, "pool");
            SMTxHandle engineHandle = default(SMTxHandle);
            BeginTxScope();
            try
            {
                engineHandle = ledger.BeginDeposit(staged, active, out _);
                if (!engineHandle.IsValid)
                {
                    // Already held somewhere else: never store the same item twice.
                    txJournal.Rollback(journalHandle);
                    ReturnStagedToOwnerOrWorld(staged, returnRemainderOwner, fallbackCell, fallbackRescue);
                    return 0;
                }
                if (!ledger.CommitDeposit(engineHandle, active, out int stored, out _))
                {
                    ledger.RollbackDeposit(engineHandle, out _);
                    txJournal.Rollback(journalHandle);
                    ReturnStagedToOwnerOrWorld(staged, returnRemainderOwner, fallbackCell, fallbackRescue);
                    return 0;
                }
                txJournal.Commit(journalHandle);
                // Post-commit housekeeping must never throw into the rollback catch block after items are committed.
                try
                {
                    if (stored > 0) RecordAudit(SMAuditKind.Deposit, staged?.def?.defName, stored, sourceTag);
                    ReturnStagedToOwnerOrWorld(staged, returnRemainderOwner, fallbackCell, fallbackRescue);
                    if (stored > 0)
                    {
                        MarkDirty();
                        map?.resourceCounter?.UpdateResourceCounts();
                    }
                }
                catch (Exception postEx)
                {
                    Log.Error("[StorageMechanism] Post-commit deposit refresh failed: " + postEx);
                }
                return stored;
            }
            catch (Exception ex)
            {
                Log.Error("[StorageMechanism] Deposit transaction failed: " + ex);
                SafeAbortDeposit(engineHandle, journalHandle, staged, fallbackCell, returnRemainderOwner, fallbackRescue);
                return 0;
            }
            finally
            {
                EndTxScope();
            }
        }

        private void SafeAbortDeposit(SMTxHandle engineHandle, SMTxHandle journalHandle, Thing staged, IntVec3 fallbackCell, ThingOwner returnRemainderOwner = null, Action<Thing> fallbackRescue = null)
        {
            bool ledgerRolledBack = true;
            try
            {
                if (engineHandle.IsValid && ledger.PendingCount > 0)
                {
                    ledgerRolledBack = ledger.RollbackDeposit(engineHandle, out _);
                }
            }
            catch (Exception inner)
            {
                ledgerRolledBack = false;
                Log.Error("[StorageMechanism] Deposit rollback failed: " + inner);
            }
            if (!ledgerRolledBack)
            {
                // Keep transaction pending and item staged until FlushStagingIfIdle completes merge reconciliation.
                MarkDirty();
                return;
            }
            try
            {
                if (journalHandle.IsValid)
                {
                    txJournal.Rollback(journalHandle);
                }
            }
            catch (Exception inner)
            {
                Log.Error("[StorageMechanism] Journal rollback failed: " + inner);
            }
            try
            {
                ReturnStagedToOwnerOrWorld(staged, returnRemainderOwner, fallbackCell, fallbackRescue);
                if (txActiveDepth <= 1 && txStaging != null && txStaging.Count > 0)
                {
                    for (int i = txStaging.Count - 1; i >= 0; i--)
                    {
                        Thing t = txStaging[i];
                        ReturnStagedToOwnerOrWorld(t, returnRemainderOwner, fallbackCell, fallbackRescue);
                    }
                }
                if (staged != null && !staged.Destroyed && staged.stackCount > 0
                    && staged.holdingOwner == null && !staged.Spawned)
                {
                    if (fallbackRescue != null) fallbackRescue(staged);
                    else RescueOrphan(staged, fallbackCell);
                }
            }
            catch (Exception inner)
            {
                Log.Error("[StorageMechanism] Staging rescue failed: " + inner);
            }
            MarkDirty();
        }

        // Rejects withdrawing directly into any storage unit's backing InnerContainer or
        // internal staging/recovery containers, which would bypass D0 ledger accounting.
        private bool IsValidExternalWithdrawDestination(ThingOwner destination)
        {
            if (destination == null || ReferenceEquals(destination, txStaging) || ReferenceEquals(destination, recoveryContainer))
                return false;
            IThingHolder owner = destination.Owner;
            if (owner is Building_SMStorageUnit destUnit && ReferenceEquals(destination, destUnit.InnerContainer))
                return false;
            if (owner is MapComponent_StoragePool destPool &&
                (ReferenceEquals(destination, destPool.txStaging) || ReferenceEquals(destination, destPool.recoveryContainer)))
                return false;
            return true;
        }

        private static bool IsForbidSafeDropCell(Map map, IntVec3 c, Thing sample)
        {
            if (sample == null || map == null) return true;
            List<Thing> things = c.GetThingList(map);
            if (things == null) return true;
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t != null && t.def != null && t.def.category == ThingCategory.Item &&
                    t.CanStackWith(sample) && !t.IsForbidden(Faction.OfPlayer))
                    return false;
            }
            return true;
        }

        internal int TryDumpToSafeGroundWithOptions(Thing stack, int requestedCount, IntVec3 preferredOrigin,
            out string failReasonKey, int leaseTicks, bool requireCurrentMap, bool forbidDropped)
        {
            failReasonKey = null;
            if (stack == null || stack.Destroyed || requestedCount <= 0) return 0;
            int avail = AvailableToWithdraw(stack, null);
            if (avail <= 0) { failReasonKey = "SM_DumpErrReserved"; return 0; }
            Predicate<IntVec3> cellRule = forbidDropped ? c => IsForbidSafeDropCell(map, c, stack) : (Predicate<IntVec3>)null;
            if (!SMSafeDropResolver.TryResolveDropCell(map, preferredOrigin, stack, out IntVec3 safeCell, out failReasonKey, requireCurrentMap, cellRule))
                return 0;
            int want = Math.Min(requestedCount, avail);
            if (DropFromPool(stack, want, safeCell, out Thing dropped, null, ThingPlaceMode.Direct, leaseTicks, forbidDropped, out int actualDropped)
                && actualDropped > 0)
            {
                RecordAudit(SMAuditKind.Dump, dropped?.def?.defName ?? stack.def?.defName, actualDropped, "safe ground");
                failReasonKey = null;
                return actualDropped;
            }
            failReasonKey = "SM_DumpErrNoSafeCell";
            return 0;
        }

        // ==================== Withdraw pipeline ====================

        // Atomically moves `count` of `stack` out of `unit` into txStaging as a Prepared
        // withdraw transaction. Returns false (and leaves nothing staged) when rejected.
        private bool TryStageWithdraw(Building_SMStorageUnit unit, Thing stack, int count, SMTxKind kind, string destTag,
            out Thing staged, out SMTxHandle engineHandle, out SMTxHandle journalHandle)
        {
            staged = null;
            engineHandle = default(SMTxHandle);
            journalHandle = default(SMTxHandle);
            if (unit == null || stack == null || count <= 0)
            {
                return false;
            }
            journalHandle = txJournal.Begin(kind, NowTick(), stack.thingIDNumber, count, UnitTag(unit), destTag);
            engineHandle = ledger.BeginWithdraw(unit, stack, count, kind, out staged);
            if (!engineHandle.IsValid || staged == null || staged.Destroyed || staged.stackCount <= 0)
            {
                SettleWithdrawFailure(engineHandle, journalHandle, unit, staged);
                journalHandle = default(SMTxHandle);
                engineHandle = default(SMTxHandle);
                staged = null;
                return false;
            }
            if (txStaging == null || !txStaging.TryAdd(staged, false))
            {
                SettleWithdrawFailure(engineHandle, journalHandle, unit, staged);
                journalHandle = default(SMTxHandle);
                engineHandle = default(SMTxHandle);
                staged = null;
                return false;
            }
            return true;
        }

        // Rolls a Prepared withdraw back: the piece goes home to its unit (or the nearest
        // active unit), the journal row is marked rolled back, and any overflow is rescued.
        private void SettleWithdrawFailure(SMTxHandle engineHandle, SMTxHandle journalHandle, Building_SMStorageUnit unit, Thing staged)
        {
            // Never push an already-delivered, spawned, destroyed, or externally owned item back into a unit.
            if (staged != null && (staged.Spawned || staged.Destroyed || staged.stackCount <= 0 ||
                (staged.holdingOwner != null && !ReferenceEquals(staged.holdingOwner, txStaging))))
            {
                try { if (engineHandle.IsValid && ledger.PendingCount > 0) ledger.CommitWithdraw(engineHandle, out _); } catch { }
                try { if (journalHandle.IsValid) txJournal.Commit(journalHandle); } catch { }
                MarkDirty();
                return;
            }
            IntVec3 cell = unit != null && unit.Spawned ? unit.Position : GetFallbackDropCell();
            bool stagedHandled = false;
            try
            {
                if (engineHandle.IsValid && ledger.PendingCount > 0)
                {
                    if (ledger.RollbackWithdraw(engineHandle, CollectActiveUnits(), out Thing overflow) && overflow != null)
                    {
                        ReturnStagedToWorld(overflow, cell);
                        stagedHandled = ReferenceEquals(overflow, staged);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("[StorageMechanism] Withdraw rollback failed: " + ex);
            }
            try
            {
                if (journalHandle.IsValid)
                {
                    txJournal.Rollback(journalHandle);
                }
            }
            catch (Exception ex)
            {
                Log.Error("[StorageMechanism] Journal rollback failed: " + ex);
            }
            if (!stagedHandled)
            {
                ReturnStagedToWorld(staged, cell);
            }
            MarkDirty();
        }

        private void ReleaseOwnedClaim(object owner, Thing stack)
        {
            if (owner == null || stack == null || claims.Count == 0)
            {
                return;
            }
            bool removed = false;
            for (int i = claims.Count - 1; i >= 0; i--)
            {
                OutgoingClaim c = claims[i];
                if (ReferenceEquals(c.Owner, owner) && c.Stack == stack)
                {
                    AdjustReservedTotal(stack, -c.Count);
                    claims.RemoveAt(i);
                    removed = true;
                }
            }
            if (removed)
            {
                ReservationRevision++;
            }
        }
    }
}
