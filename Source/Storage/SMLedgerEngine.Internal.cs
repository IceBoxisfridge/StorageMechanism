using System;
using System.Collections.Generic;

namespace StorageMechanism
{
    // Internal room computation, merge/split placement and bookkeeping helpers for
    // SMLedgerEngine<TItem, TUnit>. Kept in a partial file so no source file grows
    // past the project's 500-line ceiling.
    public sealed partial class SMLedgerEngine<TItem, TUnit> where TItem : class where TUnit : class
    {
        private void TrackItem(SMInvariantsReport report, HashSet<TItem> seen, Dictionary<int, string> seenIds,
            TItem item, string where, ref int stacks, ref long counted)
        {
            int id = itemOps.GetId(item);
            int count = itemOps.GetCount(item);
            stacks++;
            if (count <= 0) Fail(report, "item " + id + " has non-positive count " + count + " at " + where);
            else counted += count;
            if (!seen.Add(item))
            {
                report.DuplicateHolderErrors++;
                Fail(report, "item " + id + " is held in more than one place (duplicate at " + where + ")");
            }
            if (id <= 0) return;
            string prev;
            if (seenIds.TryGetValue(id, out prev))
            {
                report.DuplicateHolderErrors++;
                Fail(report, "item id " + id + " appears in both " + prev + " and " + where);
            }
            else seenIds[id] = where;
        }

        private long RecountTotal(IReadOnlyList<TUnit> units)
        {
            long total = 0;
            if (units != null)
            {
                for (int u = 0; u < units.Count; u++)
                {
                    if (units[u] == null) continue;
                    IReadOnlyList<TItem> items = unitOps.GetItems(units[u]);
                    if (items == null) continue;
                    for (int i = 0; i < items.Count; i++)
                    {
                        int c = items[i] == null ? 0 : itemOps.GetCount(items[i]);
                        if (c > 0) total += c;
                    }
                }
            }
            for (int i = 0; i < stagingItems.Count; i++)
            {
                int c = stagingItems[i] == null ? 0 : itemOps.GetCount(stagingItems[i]);
                if (c > 0) total += c;
            }
            return total;
        }

        private int ComputeStorableCount(TItem incoming, IReadOnlyList<TUnit> units)
        {
            int budget = itemOps.GetCount(incoming);
            if (budget <= 0 || units == null) return 0;
            bool haveLimits = stackLimits != null;
            int incomingLimit = haveLimits ? LimitOf(incoming) : budget;
            int room = 0;
            for (int u = 0; u < units.Count && room < budget; u++)
            {
                TUnit unit = units[u];
                if (unit == null) continue;
                int freeSlots = unitOps.GetCapacity(unit) - unitOps.GetUsedSlots(unit);
                if (freeSlots > 0)
                {
                    long slotRoom = (long)freeSlots * incomingLimit;
                    room += (int)Math.Min(slotRoom, (long)(budget - room));
                }
                IReadOnlyList<TItem> items = unitOps.GetItems(unit);
                if (items == null || !haveLimits) continue;
                for (int i = 0; i < items.Count && room < budget; i++)
                {
                    TItem existing = items[i];
                    if (existing == null || ReferenceEquals(existing, incoming) || !itemOps.CanStackWith(existing, incoming)) continue;
                    int space = LimitOf(existing) - itemOps.GetCount(existing);
                    if (space > 0) room += Math.Min(space, budget - room);
                }
            }
            return room > budget ? budget : room;
        }

        private void StageWithRecoveryTx(TItem piece, SMTxKind kind, TUnit sourceUnit)
        {
            if (piece == null) return;
            if (FindStaged(piece) < 0) stagingItems.Add(piece);
            if (!IsStagedByPending(piece))
            {
                long recoveryId = AllocateTxId();
                pendingTxs[recoveryId] = new PendingTx
                {
                    txId = recoveryId,
                    kind = kind,
                    state = SMTxState.Prepared,
                    stagedItem = piece,
                    sourceUnit = sourceUnit
                };
            }
        }

        private int MergeIntoUnitsTracked(TItem incoming, IReadOnlyList<TUnit> units,
            ref List<MergedRecord> mergedRecords)
        {
            int stored = 0;
            for (int u = 0; u < units.Count && itemOps.GetCount(incoming) > 0; u++)
            {
                TUnit unit = units[u];
                if (unit == null) continue;
                IReadOnlyList<TItem> items = unitOps.GetItems(unit);
                if (items == null) continue;
                for (int i = 0; i < items.Count && itemOps.GetCount(incoming) > 0; i++)
                {
                    TItem existing = items[i];
                    if (existing == null || ReferenceEquals(existing, incoming) || !itemOps.CanStackWith(existing, incoming)) continue;
                    int before = itemOps.GetCount(incoming);
                    int beforeExisting = itemOps.GetCount(existing);
                    int absorbed;
                    bool ok;
                    try
                    {
                        ok = itemOps.TryAbsorbStack(existing, incoming, out absorbed);
                    }
                    catch
                    {
                        // Track source decrement and target increment separately so rollback undoes target excess
                        // without duplicating un-decremented items back onto incoming.
                        int incDelta = Math.Max(0, before - itemOps.GetCount(incoming));
                        int tgtDelta = Math.Max(0, itemOps.GetCount(existing) - beforeExisting);
                        int revertToSource = Math.Min(incDelta, tgtDelta);
                        int phantomExcess = Math.Max(0, tgtDelta - incDelta);
                        if (revertToSource > 0 || phantomExcess > 0)
                        {
                            if (mergedRecords == null) mergedRecords = new List<MergedRecord>(4);
                            mergedRecords.Add(new MergedRecord
                            {
                                Target = existing,
                                RevertToSource = revertToSource,
                                DiscardPhantom = phantomExcess
                            });
                        }
                        throw;
                    }
                    if (!ok || absorbed <= 0) continue;
                    int delta = DeltaOf(before, itemOps.GetCount(incoming), absorbed);
                    if (delta > 0)
                    {
                        if (mergedRecords == null) mergedRecords = new List<MergedRecord>(4);
                        mergedRecords.Add(new MergedRecord { Target = existing, RevertToSource = delta, DiscardPhantom = 0 });
                        stored += delta;
                    }
                }
            }
            return stored;
        }

        private int AddToFreeSlotsTracked(TItem incoming, IReadOnlyList<TUnit> units,
            ref List<TUnit> addedUnits, ref List<TItem> addedPieces)
        {
            int stored = 0;
            for (int u = 0; u < units.Count; u++)
            {
                TUnit unit = units[u];
                if (unit == null) continue;
                int cap = unitOps.GetCapacity(unit);
                while (unitOps.GetUsedSlots(unit) < cap)
                {
                    int countNow = itemOps.GetCount(incoming);
                    if (countNow <= 0) return stored;
                    bool unique = (itemOps is ISMLedgerUniqueCheck<TItem> uniq && uniq.IsUniqueInstance(incoming)) || LimitOf(incoming) <= 1;
                    int take = unique ? countNow : Math.Min(LimitOf(incoming), countNow);
                    TItem piece = itemOps.SplitOff(incoming, take);
                    if (piece == null) return stored;
                    bool isSplit = !ReferenceEquals(piece, incoming);
                    if (isSplit) stagingItems.Add(piece);
                    bool added = false;
                    try
                    {
                        added = unitOps.TryAddItem(unit, piece);
                    }
                    catch
                    {
                        ParkPiece(piece, incoming);
                        throw;
                    }
                    if (!added)
                    {
                        ParkPiece(piece, incoming);
                        return stored;
                    }
                    if (isSplit) RemoveStaged(piece);
                    if (addedUnits == null) { addedUnits = new List<TUnit>(4); addedPieces = new List<TItem>(4); }
                    addedUnits.Add(unit);
                    addedPieces.Add(piece);
                    stored += take;
                    // Whole-stack placement keeps the original reference: the item is stored.
                    if (ReferenceEquals(piece, incoming)) return stored;
                }
            }
            return stored;
        }

        // Unwinds every partial merge and slot addition from a throwing CommitDeposit.
        // Any record that cannot be undone immediately is persisted on PendingTx.unrevertedMerges
        // so RollbackDeposit / RecoverAllPending can verify and finish reconciliation.
        private void RevertPartialDeposit(PendingTx tx, TItem incoming, List<MergedRecord> mergedRecords,
            List<TUnit> addedUnits, List<TItem> addedPieces)
        {
            if (addedPieces != null && addedUnits != null)
            {
                for (int i = addedPieces.Count - 1; i >= 0; i--)
                {
                    TUnit u = addedUnits[i];
                    TItem piece = addedPieces[i];
                    if (u == null || piece == null) continue;
                    bool removed = false;
                    try { removed = unitOps.RemoveItem(u, piece); } catch { removed = false; }
                    if (!removed) continue;
                    if (itemOps.GetCount(piece) > 0 && FindStaged(piece) < 0) stagingItems.Add(piece);
                    try { ParkPiece(piece, incoming); } catch { }
                }
            }
            if (mergedRecords != null && mergedRecords.Count > 0)
            {
                if (tx != null) tx.unrevertedMerges = new List<MergedRecord>(mergedRecords);
                RetryUnrevertedMerges(tx, incoming);
            }
        }

        private bool RetryUnrevertedMerges(PendingTx tx, TItem incoming)
        {
            List<MergedRecord> pending = tx?.unrevertedMerges;
            if (pending == null || pending.Count == 0) return true;
            ISMLedgerDiscard<TItem> discardOps = itemOps as ISMLedgerDiscard<TItem>;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                MergedRecord rec = pending[i];
                if (rec.Target == null) { pending.RemoveAt(i); continue; }
                if (rec.DiscardPhantom > 0)
                {
                    int excess = Math.Min(rec.DiscardPhantom, itemOps.GetCount(rec.Target) - 1);
                    if (excess > 0)
                    {
                        if (discardOps != null) { discardOps.ReducePhantomCount(rec.Target, excess); rec.DiscardPhantom = 0; }
                        else { try { itemOps.SplitOff(rec.Target, excess); rec.DiscardPhantom = 0; } catch { } }
                    }
                    else rec.DiscardPhantom = 0;
                }
                if (rec.RevertToSource > 0)
                {
                    int take = Math.Min(rec.RevertToSource, itemOps.GetCount(rec.Target) - 1);
                    if (take <= 0) { rec.RevertToSource = 0; }
                    else if (discardOps != null && incoming != null && discardOps.TryTransferCountBack(rec.Target, incoming, take))
                    {
                        rec.RevertToSource = 0;
                    }
                    else
                    {
                        TItem back = null;
                        try { back = itemOps.SplitOff(rec.Target, take); } catch { back = null; }
                        if (back != null && !ReferenceEquals(back, rec.Target))
                        {
                            rec.RevertToSource = 0;
                            if (itemOps.GetCount(back) > 0 && FindStaged(back) < 0) stagingItems.Add(back);
                            try { ParkPiece(back, incoming); } catch { }
                        }
                    }
                }
                if (rec.DiscardPhantom <= 0 && rec.RevertToSource <= 0) pending.RemoveAt(i);
                else pending[i] = rec;
            }
            if (pending.Count == 0) tx.unrevertedMerges = null;
            return pending.Count == 0;
        }

        private void RestoreIntoUnit(TUnit unit, TItem item, ref int remaining)
        {
            if (unit == null || item == null || remaining <= 0) return;
            remaining = Math.Min(remaining, itemOps.GetCount(item));
            if (remaining <= 0) { remaining = 0; return; }
            // 1) Merge back into existing mergeable stacks (restores a pre-split stack intact).
            IReadOnlyList<TItem> items = unitOps.GetItems(unit);
            if (items != null)
            {
                for (int i = 0; i < items.Count && remaining > 0; i++)
                {
                    TItem existing = items[i];
                    if (existing == null || ReferenceEquals(existing, item) || !itemOps.CanStackWith(existing, item)) continue;
                    int before = itemOps.GetCount(item);
                    int absorbed;
                    if (!itemOps.TryAbsorbStack(existing, item, out absorbed) || absorbed <= 0) continue;
                    remaining -= DeltaOf(before, itemOps.GetCount(item), absorbed);
                }
            }
            if (remaining <= 0) { remaining = 0; return; }
            // 2) Whole reference into a free slot when it fits (keeps identity for unique items).
            if (remaining <= LimitOf(item) && unitOps.GetUsedSlots(unit) < unitOps.GetCapacity(unit)
                && !unitOps.ContainsItem(unit, item) && unitOps.TryAddItem(unit, item))
            {
                remaining = 0;
                return;
            }
            // 3) Free slots with splitting.
            int cap = unitOps.GetCapacity(unit);
            while (remaining > 0 && unitOps.GetUsedSlots(unit) < cap)
            {
                int take = Math.Min(LimitOf(item), remaining);
                TItem piece = itemOps.SplitOff(item, take);
                if (piece == null) break;
                if (!unitOps.TryAddItem(unit, piece))
                {
                    ParkPiece(piece, item);
                    break;
                }
                remaining -= take;
                if (ReferenceEquals(piece, item))
                {
                    remaining = 0; // the whole reference now lives inside the unit
                    break;
                }
            }
            if (remaining < 0) remaining = 0;
        }

        // Number of units really moved by an absorb call (count delta wins over the reported value).
        private static int DeltaOf(int before, int after, int reported)
        {
            if (after < before) return before - after;
            return reported < before ? reported : before;
        }

        // Keeps a rejected piece alive in staging so no path can ever lose items.
        private void ParkPiece(TItem piece, TItem primary)
        {
            if (piece == null) return;
            if (!ReferenceEquals(piece, primary) && primary != null && itemOps.GetCount(primary) > 0)
            {
                int absorbed;
                if (itemOps.CanStackWith(primary, piece) && itemOps.TryAbsorbStack(primary, piece, out absorbed)
                    && itemOps.GetCount(piece) <= 0)
                {
                    RemoveStaged(piece);
                    return;
                }
            }
            if (itemOps.GetCount(piece) > 0 && FindStaged(piece) < 0) stagingItems.Add(piece);
        }

        // True when the exact instance (or its id) is already held by a unit or by staging.
        private bool IsHeldAnywhere(TItem item, IReadOnlyList<TUnit> units)
        {
            int incomingId = itemOps.GetId(item);
            if (units != null)
            {
                for (int u = 0; u < units.Count; u++)
                {
                    if (units[u] == null) continue;
                    IReadOnlyList<TItem> items = unitOps.GetItems(units[u]);
                    if (items == null) continue;
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (SameItem(items[i], item, incomingId)) return true;
                    }
                }
            }
            for (int i = 0; i < stagingItems.Count; i++)
            {
                if (SameItem(stagingItems[i], item, incomingId)) return true;
            }
            return false;
        }

        private bool IsHeldByUnits(TItem item, IReadOnlyList<TUnit> units)
        {
            if (item == null || units == null) return false;
            for (int u = 0; u < units.Count; u++)
            {
                if (units[u] != null && unitOps.ContainsItem(units[u], item)) return true;
            }
            return false;
        }

        private bool SameItem(TItem other, TItem item, int incomingId)
        {
            if (other == null) return false;
            if (ReferenceEquals(other, item)) return true;
            return incomingId > 0 && itemOps.GetId(other) == incomingId;
        }

        private bool IsStagedByPending(TItem item)
        {
            foreach (KeyValuePair<long, PendingTx> kv in pendingTxs)
            {
                if (kv.Value != null && ReferenceEquals(kv.Value.stagedItem, item)) return true;
            }
            return false;
        }

        private int FindStaged(TItem item)
        {
            for (int i = 0; i < stagingItems.Count; i++)
            {
                if (ReferenceEquals(stagingItems[i], item)) return i;
            }
            return -1;
        }

        private void RemoveStaged(TItem item)
        {
            int index = FindStaged(item);
            if (index >= 0) stagingItems.RemoveAt(index);
        }

        private bool TryGetPending(SMTxHandle handle, bool deposit, out PendingTx tx)
        {
            tx = null;
            if (!handle.IsValid || !pendingTxs.TryGetValue(handle.TxId, out tx)) return false;
            if (tx == null || tx.state != SMTxState.Prepared || deposit != IsDepositKind(tx.kind))
            {
                tx = null;
                return false;
            }
            return true;
        }

        private void Finish(PendingTx tx, SMTxState state)
        {
            tx.state = state;
            pendingTxs.Remove(tx.txId);
            if (state == SMTxState.Committed) CommittedCount++;
            else RolledBackCount++;
        }

        private long AllocateTxId()
        {
            long id = nextTxId;
            nextTxId = nextTxId >= long.MaxValue ? 1L : nextTxId + 1L;
            return id;
        }

        private int LimitOf(TItem item)
        {
            if (stackLimits != null)
            {
                int limit = stackLimits.GetStackLimit(item);
                if (limit > 0) return limit;
            }
            int count = itemOps.GetCount(item);
            return count > 0 ? count : 1;
        }

        private string UnitTag(TUnit unit, int index)
        {
            string tag = unitOps.GetUnitTag(unit);
            return string.IsNullOrEmpty(tag) ? "unit#" + index : tag;
        }

        private static bool IsDepositKind(SMTxKind kind)
        {
            return kind == SMTxKind.Deposit || kind == SMTxKind.Rescue;
        }

        private static void Fail(SMInvariantsReport report, string message)
        {
            if (string.IsNullOrEmpty(report.FirstError)) report.FirstError = message;
            report.Ok = false;
        }
    }
}
