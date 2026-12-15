using System.Collections.Generic;
using Verse;

namespace StorageMechanism
{
    // RimWorld-facing transaction coordinator attached to MapComponent_StoragePool.
    // Persists only the still-unfinished (Prepared) records; this table is physically
    // separate from any future 500-entry read-only UI audit log, so log eviction can
    // never destroy crash-recovery data.
    public sealed class SMTransactionJournal : IExposable
    {
        private long nextTxId = 1;
        private int committedCount;
        private int rolledBackCount;
        private List<SMTransactionRecord> pendingRecords = new List<SMTransactionRecord>();

        public int PendingCount { get { return pendingRecords.Count; } }
        public int CommittedCount { get { return committedCount; } }
        public int RolledBackCount { get { return rolledBackCount; } }
        public long NextTxId { get { return nextTxId; } }
        public IReadOnlyList<SMTransactionRecord> PendingRecords { get { return pendingRecords; } }

        public SMTxHandle Begin(SMTxKind kind, int tick, int thingId, int count, string src, string dst)
        {
            long id = nextTxId;
            nextTxId = nextTxId >= long.MaxValue ? 1L : nextTxId + 1L;
            SMTransactionRecord record = new SMTransactionRecord
            {
                txId = id,
                kind = kind,
                state = SMTxState.Prepared,
                createdTick = tick,
                thingId = thingId,
                count = count,
                sourceTag = src ?? string.Empty,
                destTag = dst ?? string.Empty
            };
            pendingRecords.Add(record);
            return new SMTxHandle(id, kind);
        }

        public bool Commit(SMTxHandle handle)
        {
            SMTransactionRecord record = FindPending(handle.TxId);
            if (record == null)
            {
                return false;
            }
            record.state = SMTxState.Committed;
            pendingRecords.Remove(record);
            committedCount++;
            return true;
        }

        public bool Rollback(SMTxHandle handle)
        {
            SMTransactionRecord record = FindPending(handle.TxId);
            if (record == null)
            {
                return false;
            }
            record.state = SMTxState.RolledBack;
            pendingRecords.Remove(record);
            rolledBackCount++;
            return true;
        }

        // Drops every still-prepared record (used after crash/load recovery flushed the
        // staging container). Each dropped record counts as rolled back, never committed.
        public void ClearPending()
        {
            if (pendingRecords.Count == 0)
            {
                return;
            }
            rolledBackCount += pendingRecords.Count;
            pendingRecords.Clear();
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref nextTxId, "nextTxId", 1L);
            Scribe_Values.Look(ref committedCount, "committedCount", 0);
            Scribe_Values.Look(ref rolledBackCount, "rolledBackCount", 0);
            Scribe_Collections.Look(ref pendingRecords, "pendingRecords", LookMode.Deep);
            if (pendingRecords == null)
            {
                pendingRecords = new List<SMTransactionRecord>();
            }
            if (nextTxId < 1)
            {
                nextTxId = 1;
            }
            if (committedCount < 0)
            {
                committedCount = 0;
            }
            if (rolledBackCount < 0)
            {
                rolledBackCount = 0;
            }
        }

        private SMTransactionRecord FindPending(long txId)
        {
            if (txId <= 0)
            {
                return null;
            }
            for (int i = pendingRecords.Count - 1; i >= 0; i--)
            {
                SMTransactionRecord record = pendingRecords[i];
                if (record != null && record.txId == txId)
                {
                    return record;
                }
            }
            return null;
        }
    }
}
