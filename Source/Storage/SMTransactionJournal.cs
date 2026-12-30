using System.Collections.Generic;
using Verse;
using RimWorld;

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

    // Authoritative ownership states from CHARTER.md section 1 (D0): an item is
    // in exactly one of these states at any instant (XOR, never two at once).
    public enum SMItemOwnershipState
    {
        MapSpawned,
        UnitThingOwner,
        CryoVault,
        TxStaging,
        ExternalContainer
    }

    public enum SMTxState
    {
        Prepared,
        Committed,
        RolledBack
    }

    public enum SMTxKind
    {
        Deposit,
        WithdrawToContainer,
        WithdrawToGround,
        DumpUI,
        TransferBetweenUnits,
        Rescue
    }

    // Lightweight value handle for a prepared transaction (TxId == 0 means invalid).
    public readonly struct SMTxHandle
    {
        public readonly long TxId;
        public readonly SMTxKind Kind;

        public SMTxHandle(long txId, SMTxKind kind)
        {
            TxId = txId;
            Kind = kind;
        }

        public bool IsValid => TxId > 0;

        public override string ToString()
        {
            return "tx#" + TxId + "/" + Kind;
        }
    }

    // Persisted description of one in-flight transaction. The pending recovery table
    // built from these records is physically separate from any UI audit log.
    public sealed class SMTransactionRecord : IExposable
    {
        public long txId;
        public SMTxKind kind;
        public SMTxState state;
        public int createdTick;
        public int thingId;
        public int count;
        public string sourceTag;
        public string destTag;

        public void ExposeData()
        {
            Scribe_Values.Look(ref txId, "txId", 0L);
            Scribe_Values.Look(ref kind, "kind", SMTxKind.Deposit);
            Scribe_Values.Look(ref state, "state", SMTxState.Prepared);
            Scribe_Values.Look(ref createdTick, "createdTick", 0);
            Scribe_Values.Look(ref thingId, "thingId", 0);
            Scribe_Values.Look(ref count, "count", 0);
            Scribe_Values.Look(ref sourceTag, "sourceTag", string.Empty);
            Scribe_Values.Look(ref destTag, "destTag", string.Empty);
            if (sourceTag == null)
            {
                sourceTag = string.Empty;
            }
            if (destTag == null)
            {
                destTag = string.Empty;
            }
        }
    }

    // Result of SMLedgerEngine.VerifyInvariants (one-holder-per-item and totals).
    public sealed class SMInvariantsReport
    {
        public bool Ok;
        public int TotalTrackedStacks;
        public long TotalItemCount;
        public int DuplicateHolderErrors;
        public int OrphanStagingErrors;
        public string FirstError;
    }
}
