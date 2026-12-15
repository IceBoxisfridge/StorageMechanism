using RimWorld;
using Verse;

namespace StorageMechanism
{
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
