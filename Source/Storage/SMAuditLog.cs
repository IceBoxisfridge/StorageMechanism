using System.Collections.Generic;
using Verse;

namespace StorageMechanism
{
    public enum SMAuditKind { Deposit = 0, Withdraw, Dump, FreezeCryo, ThawCryo, SelfHeal, ReadinessChange, UpgradeSwap, Migration, GravshipTransit, BlackboxPod, AmmoSupply, EmpOffline, EmShieldCoated, SupercapActive, VoidOverload, ChipDose, ChipCombatAid, ChipPreventive, ChipNutrition, ChipDirectLink, AutoBillWakeup, MechModBay, CrossMapTransfer, SupplyCrateResupply, PodAutoLoad, CaravanInstantLoad, BlackMarketTrade, BlackMarketTrace, BatchEject, EndpointSupply }

    public sealed class SMAuditEntry : IExposable
    {
        public int tick;
        public SMAuditKind kind;
        public string itemDefName;
        public int count;
        public string detail;

        public void ExposeData()
        {
            Scribe_Values.Look(ref tick, "tick", 0);
            Scribe_Values.Look(ref kind, "kind", SMAuditKind.Deposit);
            Scribe_Values.Look(ref itemDefName, "itemDefName");
            Scribe_Values.Look(ref count, "count", 0);
            Scribe_Values.Look(ref detail, "detail");
        }
    }

    public sealed class SMAuditLog : IExposable
    {
        public const int MaxEntries = 500;
        private List<SMAuditEntry> entries = new List<SMAuditEntry>(64);
        private long totalRecorded;
        public int Count => entries.Count;
        public long TotalRecorded => totalRecorded;
        public IReadOnlyList<SMAuditEntry> Entries => entries;

        public void Record(int tick, SMAuditKind kind, string itemDefName, int count, string detail)
        {
            entries.Add(new SMAuditEntry { tick = tick, kind = kind, itemDefName = itemDefName, count = count, detail = detail });
            totalRecorded++;
            while (entries.Count > MaxEntries) entries.RemoveAt(0);
        }

        public void Clear() => entries.Clear();

        public void ExposeData()
        {
            Scribe_Values.Look(ref totalRecorded, "totalRecorded", 0L);
            Scribe_Collections.Look(ref entries, "entries", LookMode.Deep);
            if (entries == null) entries = new List<SMAuditEntry>(64);
            while (entries.Count > MaxEntries) entries.RemoveAt(0);
        }
    }
}
