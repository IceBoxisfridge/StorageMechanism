using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace StorageMechanism
{
    // Adapter contracts so the RimWorld runtime and the headless tools/TestD0Ledger
    // harness drive the exact same compiled two-phase state machine.
    public interface ISMLedgerItemOps<TItem> where TItem : class
    {
        int GetId(TItem item);
        int GetCount(TItem item);
        bool CanStackWith(TItem target, TItem incoming);
        bool TryAbsorbStack(TItem target, TItem incoming, out int absorbed);
        TItem SplitOff(TItem item, int count);
    }

    // Optional capability: lets the ledger compute the exact storable room of a deposit.
    public interface ISMLedgerStackLimits<TItem> where TItem : class
    {
        int GetStackLimit(TItem item);
    }

    // Optional capability: lets the ledger reject partial splits of unique instances.
    public interface ISMLedgerUniqueCheck<TItem> where TItem : class
    {
        bool IsUniqueInstance(TItem item);
    }

    // Optional capability: lets the ledger undo phantom excess or restore merged count without SplitOff.
    public interface ISMLedgerDiscard<TItem> where TItem : class
    {
        void ReducePhantomCount(TItem target, int amount);
        bool TryTransferCountBack(TItem fromTarget, TItem toSource, int amount);
    }

    public interface ISMLedgerUnitOps<TItem, TUnit> where TItem : class where TUnit : class
    {
        string GetUnitTag(TUnit unit);
        int GetCapacity(TUnit unit);
        int GetUsedSlots(TUnit unit);
        IReadOnlyList<TItem> GetItems(TUnit unit);
        bool TryAddItem(TUnit unit, TItem item);
        bool RemoveItem(TUnit unit, TItem item);
        bool ContainsItem(TUnit unit, TItem item);
    }

    // D0 ledger: one authoritative holder per item, two-phase atomic transactions.
    // Invariants and internal room/restore helpers live in SMLedgerEngine.Internal.cs.
    public sealed partial class SMLedgerEngine<TItem, TUnit> where TItem : class where TUnit : class
    {
        private struct MergedRecord
        {
            public TItem Target;
            public int RevertToSource;
            public int DiscardPhantom;
        }

        private sealed class PendingTx
        {
            public long txId;
            public SMTxKind kind;
            public SMTxState state;
            public TItem stagedItem;
            public TUnit sourceUnit;
            public List<MergedRecord> unrevertedMerges;
        }

        private sealed class RefComparer : IEqualityComparer<TItem>
        {
            public bool Equals(TItem x, TItem y) { return ReferenceEquals(x, y); }
            public int GetHashCode(TItem obj) { return obj == null ? 0 : RuntimeHelpers.GetHashCode(obj); }
        }

        private readonly ISMLedgerItemOps<TItem> itemOps;
        private readonly ISMLedgerUnitOps<TItem, TUnit> unitOps;
        private readonly ISMLedgerStackLimits<TItem> stackLimits;
        private readonly Dictionary<long, PendingTx> pendingTxs = new Dictionary<long, PendingTx>();
        private readonly List<TItem> stagingItems = new List<TItem>();
        private long nextTxId = 1;

        public SMLedgerEngine(ISMLedgerItemOps<TItem> itemOps, ISMLedgerUnitOps<TItem, TUnit> unitOps)
        {
            this.itemOps = itemOps ?? throw new ArgumentNullException(nameof(itemOps));
            this.unitOps = unitOps ?? throw new ArgumentNullException(nameof(unitOps));
            stackLimits = itemOps as ISMLedgerStackLimits<TItem>;
        }

        public long NextTxId { get { return nextTxId; } set { nextTxId = value < 1 ? 1 : value; } }
        public int CommittedCount { get; private set; }
        public int RolledBackCount { get; private set; }
        public int PendingCount { get { return pendingTxs.Count; } }
        public int StagingCount { get { return stagingItems.Count; } }
        public IReadOnlyList<TItem> StagingItems { get { return stagingItems; } }
        public bool IsItemStagedByPending(TItem item) { return IsStagedByPending(item); }

        // ==================== Deposit ====================

        public SMTxHandle BeginDeposit(TItem incoming, IReadOnlyList<TUnit> units, out int plannedCount)
        {
            plannedCount = 0;
            if (incoming == null) return default(SMTxHandle);
            if (itemOps.GetCount(incoming) <= 0 || IsHeldAnywhere(incoming, units)) return default(SMTxHandle);
            // Compute planned count BEFORE mutating stagingItems so any exception leaves zero orphan staging.
            int planned = ComputeStorableCount(incoming, units);
            stagingItems.Add(incoming);
            plannedCount = planned;
            long id = AllocateTxId();
            pendingTxs[id] = new PendingTx { txId = id, kind = SMTxKind.Deposit, state = SMTxState.Prepared, stagedItem = incoming };
            return new SMTxHandle(id, SMTxKind.Deposit);
        }

        public bool CommitDeposit(SMTxHandle handle, IReadOnlyList<TUnit> units, out int storedCount, out TItem remainder)
        {
            storedCount = 0;
            remainder = null;
            PendingTx tx;
            if (!TryGetPending(handle, true, out tx)) return false;
            TItem item = tx.stagedItem;
            int stored = 0;
            if (item != null && itemOps.GetCount(item) > 0 && units != null)
            {
                List<MergedRecord> mergedRecords = null;
                List<TUnit> addedUnits = null;
                List<TItem> addedPieces = null;
                try
                {
                    stored += MergeIntoUnitsTracked(item, units, ref mergedRecords);
                    stored += AddToFreeSlotsTracked(item, units, ref addedUnits, ref addedPieces);
                }
                catch
                {
                    RevertPartialDeposit(tx, item, mergedRecords, addedUnits, addedPieces);
                    throw;
                }
            }
            RemoveStaged(item);
            Finish(tx, SMTxState.Committed);
            storedCount = stored;
            // A whole stack placed in a slot keeps its count but is no longer a remainder.
            remainder = item != null && itemOps.GetCount(item) > 0 && !IsHeldByUnits(item, units) ? item : null;
            return true;
        }

        public bool RollbackDeposit(SMTxHandle handle, out TItem returnedItem)
        {
            returnedItem = null;
            PendingTx tx;
            if (!TryGetPending(handle, true, out tx)) return false;
            TItem item = tx.stagedItem;
            if (tx.unrevertedMerges != null && tx.unrevertedMerges.Count > 0 && !RetryUnrevertedMerges(tx, item))
                return false;
            RemoveStaged(item);
            Finish(tx, SMTxState.RolledBack);
            returnedItem = item != null && itemOps.GetCount(item) > 0 ? item : null;
            return true;
        }

        // ==================== Withdraw ====================

        public SMTxHandle BeginWithdraw(TUnit sourceUnit, TItem stack, int count, out TItem stagedPiece)
        {
            return BeginWithdraw(sourceUnit, stack, count, SMTxKind.WithdrawToContainer, out stagedPiece);
        }

        public SMTxHandle BeginWithdraw(TUnit sourceUnit, TItem stack, int count, SMTxKind kind, out TItem stagedPiece)
        {
            stagedPiece = null;
            if (sourceUnit == null || stack == null || count <= 0) return default(SMTxHandle);
            if (IsDepositKind(kind)) kind = SMTxKind.WithdrawToContainer;
            if (itemOps.GetCount(stack) < count) return default(SMTxHandle);
            if (((itemOps is ISMLedgerUniqueCheck<TItem> uniq && uniq.IsUniqueInstance(stack)) || LimitOf(stack) <= 1) && count != itemOps.GetCount(stack)) return default(SMTxHandle);
            if (!unitOps.ContainsItem(sourceUnit, stack) || FindStaged(stack) >= 0) return default(SMTxHandle);
            TItem piece = null;
            try
            {
                piece = itemOps.SplitOff(stack, count);
                if (piece == null) return default(SMTxHandle);
                if (ReferenceEquals(piece, stack))
                {
                    if (!unitOps.RemoveItem(sourceUnit, stack)) return default(SMTxHandle);
                }
                else if (!unitOps.ContainsItem(sourceUnit, stack) && !unitOps.TryAddItem(sourceUnit, stack))
                {
                    int undone;
                    itemOps.TryAbsorbStack(stack, piece, out undone);
                    if (itemOps.GetCount(piece) > 0 && FindStaged(piece) < 0) stagingItems.Add(piece);
                    return default(SMTxHandle);
                }
                stagingItems.Add(piece);
                long id = AllocateTxId();
                pendingTxs[id] = new PendingTx { txId = id, kind = kind, state = SMTxState.Prepared, stagedItem = piece, sourceUnit = sourceUnit };
                stagedPiece = piece;
                return new SMTxHandle(id, kind);
            }
            catch
            {
                // Always inspect actual unit containment so an exception thrown after removal still secures the piece.
                if (piece != null)
                {
                    if (ReferenceEquals(piece, stack))
                    {
                        bool inUnit = false;
                        try { inUnit = unitOps.ContainsItem(sourceUnit, piece) || unitOps.TryAddItem(sourceUnit, piece); }
                        catch { inUnit = false; }
                        if (!inUnit) StageWithRecoveryTx(piece, kind, sourceUnit);
                    }
                    else
                    {
                        try { int undone; itemOps.TryAbsorbStack(stack, piece, out undone); } catch { }
                        if (itemOps.GetCount(piece) > 0) StageWithRecoveryTx(piece, kind, sourceUnit);
                    }
                }
                throw;
            }
        }

        public bool CommitWithdraw(SMTxHandle handle, out TItem delivered)
        {
            delivered = null;
            PendingTx tx;
            if (!TryGetPending(handle, false, out tx)) return false;
            TItem piece = tx.stagedItem;
            RemoveStaged(piece);
            Finish(tx, SMTxState.Committed);
            delivered = piece;
            return true;
        }

        public bool RollbackWithdraw(SMTxHandle handle, IReadOnlyList<TUnit> fallbackUnits, out TItem overflowOrNull)
        {
            overflowOrNull = null;
            PendingTx tx;
            if (!TryGetPending(handle, false, out tx)) return false;
            TItem piece = tx.stagedItem;
            int remaining = piece != null ? itemOps.GetCount(piece) : 0;
            if (remaining > 0)
            {
                RestoreIntoUnit(tx.sourceUnit, piece, ref remaining);
                for (int i = 0; fallbackUnits != null && i < fallbackUnits.Count && remaining > 0; i++)
                {
                    if (fallbackUnits[i] != null && !ReferenceEquals(fallbackUnits[i], tx.sourceUnit))
                        RestoreIntoUnit(fallbackUnits[i], piece, ref remaining);
                }
            }
            RemoveStaged(piece);
            Finish(tx, SMTxState.RolledBack);
            if (remaining > 0 && piece != null && itemOps.GetCount(piece) > 0) overflowOrNull = piece;
            return true;
        }

        // ==================== Crash recovery ====================

        // Rolls back every still-Prepared transaction (mid-save / crash recovery),
        // returning the number of settled transactions with 100% item conservation.
        public int RecoverAllPending(IReadOnlyList<TUnit> units, Action<TItem> onOverflow)
        {
            int recovered = 0;
            List<long> ids = new List<long>(pendingTxs.Keys);
            ids.Sort();
            for (int i = 0; i < ids.Count; i++)
            {
                PendingTx tx;
                if (!pendingTxs.TryGetValue(ids[i], out tx) || tx == null) continue;
                TItem item = tx.stagedItem;
                int remaining = item != null ? itemOps.GetCount(item) : 0;
                if (IsDepositKind(tx.kind))
                {
                    if (tx.unrevertedMerges != null && tx.unrevertedMerges.Count > 0 && !RetryUnrevertedMerges(tx, item))
                        continue;
                    RemoveStaged(item);
                    remaining = item != null ? itemOps.GetCount(item) : 0;
                    if (remaining > 0 && onOverflow != null) onOverflow(item);
                }
                else
                {
                    if (remaining > 0)
                    {
                        RestoreIntoUnit(tx.sourceUnit, item, ref remaining);
                        for (int u = 0; units != null && u < units.Count && remaining > 0; u++)
                        {
                            if (units[u] != null && !ReferenceEquals(units[u], tx.sourceUnit))
                                RestoreIntoUnit(units[u], item, ref remaining);
                        }
                    }
                    RemoveStaged(item);
                    if (remaining > 0 && item != null && itemOps.GetCount(item) > 0 && onOverflow != null) onOverflow(item);
                }
                Finish(tx, SMTxState.RolledBack);
                recovered++;
            }
            if (stagingItems.Count > 0)
            {
                // Only rescue stranded entries not owned by an active still-pending transaction.
                for (int i = stagingItems.Count - 1; i >= 0; i--)
                {
                    TItem stranded = stagingItems[i];
                    if (stranded != null && IsStagedByPending(stranded)) continue;
                    stagingItems.RemoveAt(i);
                    if (stranded != null && onOverflow != null) onOverflow(stranded);
                }
            }
            return recovered;
        }

        // ==================== Invariants ====================

        public SMInvariantsReport VerifyInvariants(IReadOnlyList<TUnit> units)
        {
            SMInvariantsReport report = new SMInvariantsReport { Ok = true };
            HashSet<TItem> seen = new HashSet<TItem>(new RefComparer());
            Dictionary<int, string> seenIds = new Dictionary<int, string>();
            int stacks = 0;
            long counted = 0;
            if (units != null)
            {
                for (int u = 0; u < units.Count; u++)
                {
                    TUnit unit = units[u];
                    if (unit == null) continue;
                    IReadOnlyList<TItem> items = unitOps.GetItems(unit);
                    if (items == null) continue;
                    string tag = UnitTag(unit, u);
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (items[i] == null) { Fail(report, "null item reference in " + tag); continue; }
                        TrackItem(report, seen, seenIds, items[i], tag + "[" + i + "]", ref stacks, ref counted);
                    }
                }
            }
            for (int i = 0; i < stagingItems.Count; i++)
            {
                TItem item = stagingItems[i];
                if (item == null) { Fail(report, "null item reference in staging"); continue; }
                TrackItem(report, seen, seenIds, item, "staging[" + i + "]", ref stacks, ref counted);
                if (!IsStagedByPending(item))
                {
                    report.OrphanStagingErrors++;
                    Fail(report, "staged item " + itemOps.GetId(item) + " has no pending transaction");
                }
            }
            if (pendingTxs.Count == 0 && stagingItems.Count > 0)
            {
                if (report.OrphanStagingErrors == 0) report.OrphanStagingErrors = stagingItems.Count;
                Fail(report, "staging holds " + stagingItems.Count + " item(s) with zero pending transactions");
            }
            foreach (KeyValuePair<long, PendingTx> kv in pendingTxs)
            {
                if (kv.Value == null || kv.Value.stagedItem == null || FindStaged(kv.Value.stagedItem) < 0)
                {
                    report.OrphanStagingErrors++;
                    Fail(report, "pending tx " + kv.Key + " has no staged item in the staging list");
                }
            }
            long recount = RecountTotal(units);
            if (recount != counted) Fail(report, "totals mismatch: tracked " + counted + " vs recount " + recount);
            report.TotalTrackedStacks = stacks;
            report.TotalItemCount = counted;
            report.Ok = string.IsNullOrEmpty(report.FirstError);
            return report;
        }
    }
}
