using System;
using System.Collections.Generic;
using StorageMechanism;

// Standalone headless conservation test for the D0 ledger engine compiled into
// Assemblies\StorageMechanism.dll. It drives the exact same SMLedgerEngine state
// machine the RimWorld runtime uses, through mock item/unit adapters.
// Prints TEST_D0_PASS (exit 0) or the exact failure (exit 1).
internal static partial class TestD0Ledger
{
    private sealed class AssertFailedException : Exception
    {
        public AssertFailedException(string message) : base(message) { }
    }

    // Stackable supplies (StackLimit > 1) or unique objects such as Altered Carbon 2
    // cortical stacks (StackLimit == 1, never merged, never rebuilt).
    private sealed class MockItem
    {
        public int Id;
        public int Count;
        public int StackLimit;
        public bool Unique;
        public string Tag;
    }

    private sealed class MockUnit
    {
        public string Tag;
        public int Capacity;
        public readonly List<MockItem> Items = new List<MockItem>();
    }

    private sealed class MockItemOps : ISMLedgerItemOps<MockItem>, ISMLedgerStackLimits<MockItem>, ISMLedgerDiscard<MockItem>
    {
        private int nextId = 100;
        public MockItem ThrowOnAbsorbTarget;
        public bool PhantomIncrementBeforeThrow;
        public bool ThrowOnCanStackWith;
        public int DiscardedPhantoms;

        public void ReducePhantomCount(MockItem target, int amount)
        {
            if (target != null && amount > 0)
            {
                int safe = Math.Min(amount, target.Count - 1);
                if (safe > 0) { target.Count -= safe; DiscardedPhantoms += safe; }
            }
        }

        public bool TryTransferCountBack(MockItem fromTarget, MockItem toSource, int amount)
        {
            if (fromTarget == null || toSource == null || amount <= 0 || fromTarget.Count <= amount || toSource.Count <= 0)
                return false;
            if (toSource.StackLimit - toSource.Count < amount) return false;
            fromTarget.Count -= amount;
            toSource.Count += amount;
            return true;
        }

        public int NextId()
        {
            nextId++;
            return nextId;
        }

        public int GetId(MockItem item) { return item != null ? item.Id : 0; }

        public int GetCount(MockItem item) { return item != null ? item.Count : 0; }

        public int GetStackLimit(MockItem item) { return item != null ? Math.Max(1, item.StackLimit) : 0; }

        public bool CanStackWith(MockItem target, MockItem incoming)
        {
            if (ThrowOnCanStackWith) throw new InvalidOperationException("injected CanStackWith fault");
            if (target == null || incoming == null) return false;
            if (ReferenceEquals(target, incoming)) return false;
            if (target.Unique || incoming.Unique) return false;
            if (target.StackLimit <= 1) return false;
            if (target.Count <= 0 || target.Count >= target.StackLimit) return false;
            if (incoming.Count <= 0) return false;
            return target.StackLimit == incoming.StackLimit;
        }

        public bool TryAbsorbStack(MockItem target, MockItem incoming, out int absorbed)
        {
            absorbed = 0;
            if (!CanStackWith(target, incoming)) return false;
            if (ThrowOnAbsorbTarget != null && ReferenceEquals(target, ThrowOnAbsorbTarget))
            {
                if (PhantomIncrementBeforeThrow) target.Count += 1;
                throw new InvalidOperationException("injected absorb fault");
            }
            int space = target.StackLimit - target.Count;
            if (space <= 0) return false;
            absorbed = Math.Min(space, incoming.Count);
            if (absorbed <= 0) return false;
            target.Count += absorbed;
            incoming.Count -= absorbed;
            return true;
        }

        public MockItem SplitOff(MockItem item, int count)
        {
            if (item == null || item.Count <= 0 || count <= 0) return null;
            if (count >= item.Count) return item; // whole stack keeps its exact reference
            MockItem part = new MockItem { Id = NextId(), Count = count, StackLimit = item.StackLimit, Unique = item.Unique, Tag = item.Tag };
            item.Count -= count;
            return part;
        }
    }

    private sealed class MockUnitOps : ISMLedgerUnitOps<MockItem, MockUnit>
    {
        public MockUnit ThrowOnAddUnit;
        public string GetUnitTag(MockUnit unit) { return unit != null ? unit.Tag : "unit#null"; }

        public int GetCapacity(MockUnit unit) { return unit != null ? unit.Capacity : 0; }

        public int GetUsedSlots(MockUnit unit) { return unit != null ? unit.Items.Count : 0; }

        public IReadOnlyList<MockItem> GetItems(MockUnit unit)
        {
            if (unit == null) return new List<MockItem>(0);
            return new List<MockItem>(unit.Items);
        }

        public bool TryAddItem(MockUnit unit, MockItem item)
        {
            if (unit == null || item == null || item.Count <= 0) return false;
            if (ThrowOnAddUnit != null && ReferenceEquals(unit, ThrowOnAddUnit))
                throw new InvalidOperationException("injected add fault");
            if (unit.Items.Count >= unit.Capacity) return false;
            for (int i = 0; i < unit.Items.Count; i++)
            {
                if (ReferenceEquals(unit.Items[i], item) || unit.Items[i].Id == item.Id) return false;
            }
            unit.Items.Add(item);
            return true;
        }

        public bool RemoveItem(MockUnit unit, MockItem item)
        {
            if (unit == null || item == null) return false;
            for (int i = 0; i < unit.Items.Count; i++)
            {
                if (ReferenceEquals(unit.Items[i], item))
                {
                    unit.Items.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        public bool ContainsItem(MockUnit unit, MockItem item)
        {
            if (unit == null || item == null) return false;
            for (int i = 0; i < unit.Items.Count; i++)
            {
                if (ReferenceEquals(unit.Items[i], item)) return true;
            }
            return false;
        }
    }

    // Test world: units (pool) + external holdings + the ledger engine under test.
    private sealed class World
    {
        public readonly MockItemOps ItemOps = new MockItemOps();
        public readonly MockUnitOps UnitOps = new MockUnitOps();
        public readonly SMLedgerEngine<MockItem, MockUnit> Engine;
        public readonly MockUnit[] Units;
        public readonly List<MockItem> External = new List<MockItem>();
        public long TrackedTotal;

        public World(int[] capacities)
        {
            Engine = new SMLedgerEngine<MockItem, MockUnit>(ItemOps, UnitOps);
            Units = new MockUnit[capacities.Length];
            for (int i = 0; i < capacities.Length; i++)
            {
                Units[i] = new MockUnit { Tag = "unit" + i, Capacity = capacities[i] };
            }
        }

        public MockItem SpawnStack(int count, int limit)
        {
            int safeLimit = Math.Max(1, limit);
            int safeCount = Math.Max(1, Math.Min(count, safeLimit));
            MockItem item = new MockItem
            {
                Id = ItemOps.NextId(),
                Count = safeCount,
                StackLimit = safeLimit,
                Unique = safeLimit <= 1,
                Tag = safeLimit <= 1 ? "unique" : "stack"
            };
            External.Add(item);
            TrackedTotal += safeCount;
            return item;
        }

        public void AddExternal(MockItem item)
        {
            if (item == null || item.Count <= 0) return;
            for (int i = 0; i < External.Count; i++)
            {
                if (ReferenceEquals(External[i], item)) return;
            }
            External.Add(item);
        }

        public void RemoveExternal(MockItem item)
        {
            for (int i = External.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(External[i], item)) External.RemoveAt(i);
            }
        }

        public bool IsInUnits(MockItem item)
        {
            if (item == null) return false;
            for (int i = 0; i < Units.Length; i++)
            {
                for (int k = 0; k < Units[i].Items.Count; k++)
                {
                    if (ReferenceEquals(Units[i].Items[k], item)) return true;
                }
            }
            return false;
        }

        public long UnitTotal(MockUnit unit)
        {
            if (unit == null) return 0;
            long total = 0;
            for (int i = 0; i < unit.Items.Count; i++)
            {
                MockItem it = unit.Items[i];
                if (it != null && it.Count > 0) total += it.Count;
            }
            return total;
        }

        public long PoolTotal()
        {
            long total = 0;
            for (int i = 0; i < Units.Length; i++) total += UnitTotal(Units[i]);
            return total;
        }

        public long StagingTotal()
        {
            long total = 0;
            IReadOnlyList<MockItem> staged = Engine.StagingItems;
            for (int i = 0; i < staged.Count; i++)
            {
                MockItem it = staged[i];
                if (it == null || it.Count <= 0) continue;
                bool dup = false;
                for (int k = 0; k < i; k++)
                {
                    if (ReferenceEquals(staged[k], it)) { dup = true; break; }
                }
                if (!dup) total += it.Count;
            }
            return total;
        }

        public long ExternalTotal()
        {
            long total = 0;
            for (int i = 0; i < External.Count; i++)
            {
                MockItem it = External[i];
                if (it == null || it.Count <= 0) continue;
                bool dup = false;
                for (int k = 0; k < i; k++)
                {
                    if (ReferenceEquals(External[k], it)) { dup = true; break; }
                }
                if (!dup) total += it.Count;
            }
            return total;
        }

        public void CheckConservation(string where, bool expectSettled)
        {
            long pool = PoolTotal();
            long staging = StagingTotal();
            long external = ExternalTotal();
            Require(pool + staging + external == TrackedTotal,
                where + ": conservation broken (pool=" + pool + " staging=" + staging + " external=" + external + " expected=" + TrackedTotal + ")");
            if (expectSettled)
            {
                Require(Engine.PendingCount == 0, where + ": PendingCount=" + Engine.PendingCount + ", expected 0");
                Require(Engine.StagingCount == 0, where + ": StagingCount=" + Engine.StagingCount + ", expected 0");
            }
            SMInvariantsReport report = Engine.VerifyInvariants(Units);
            Require(report.Ok, where + ": invariants failed: " + (report.FirstError ?? "<none>")
                + " (duplicateHolder=" + report.DuplicateHolderErrors + ", orphanStaging=" + report.OrphanStagingErrors + ")");
            Require(report.TotalItemCount == pool + staging,
                where + ": report total " + report.TotalItemCount + " != pool+staging " + (pool + staging));
        }

        public void FillAllSlots()
        {
            for (int i = 0; i < Units.Length; i++)
            {
                MockUnit u = Units[i];
                while (u.Items.Count < u.Capacity)
                {
                    MockItem filler = new MockItem { Id = ItemOps.NextId(), Count = 1, StackLimit = 1, Unique = true, Tag = "filler" };
                    u.Items.Add(filler);
                    TrackedTotal += 1;
                }
            }
        }

        public void FreeFillers(MockUnit unit)
        {
            if (unit == null) return;
            for (int i = unit.Items.Count - 1; i >= 0; i--)
            {
                MockItem it = unit.Items[i];
                if (it != null && it.Tag == "filler")
                {
                    unit.Items.RemoveAt(i);
                    AddExternal(it);
                }
            }
        }
    }

    private static int RunSuite(string name, Action body)
    {
        try
        {
            body();
            Console.WriteLine("PASS " + name);
            return 0;
        }
        catch (AssertFailedException ex)
        {
            Console.WriteLine("FAIL " + name + ": " + ex.Message);
            return 1;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL " + name + ": unexpected " + ex.GetType().Name + ": " + ex.Message);
            Console.WriteLine(ex.StackTrace);
            return 1;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new AssertFailedException(message);
    }

    // ==================== Suite 5: P0-1 fault-injection partial deposit rollback ====================

    private static void Test5FaultInjectionRollback()
    {
        // Case A: exception on 2nd stack merge must unwind 1st stack merge with exact conservation.
        World wa = new World(new[] { 2 });
        MockItem e1 = wa.SpawnStack(6, 10);
        MockItem e2 = wa.SpawnStack(5, 10);
        wa.RemoveExternal(e1);
        wa.RemoveExternal(e2);
        wa.Units[0].Items.Add(e1);
        wa.Units[0].Items.Add(e2);
        MockItem incA = wa.SpawnStack(8, 10);
        wa.RemoveExternal(incA);
        wa.ItemOps.ThrowOnAbsorbTarget = e2;

        SMTxHandle ha = wa.Engine.BeginDeposit(incA, wa.Units, out _);
        Require(ha.IsValid, "fault case A: BeginDeposit invalid");
        bool threwA = false;
        try { wa.Engine.CommitDeposit(ha, wa.Units, out _, out _); }
        catch (InvalidOperationException) { threwA = true; }
        wa.ItemOps.ThrowOnAbsorbTarget = null;
        Require(threwA, "fault case A: expected injected absorb exception");
        Require(e1.Count == 6 && e2.Count == 5, "fault case A: partial merge into e1 was not reverted (e1=" + e1.Count + ")");
        Require(incA.Count == 8, "fault case A: incoming stack count not restored (count=" + incA.Count + ")");
        Require(wa.Engine.RollbackDeposit(ha, out MockItem retA) && ReferenceEquals(retA, incA),
            "fault case A: RollbackDeposit failed");
        wa.AddExternal(retA);
        wa.CheckConservation("test5 fault case A", true);

        // Case B: merge + split-slot add + throwing 2nd unit add must revert all prior mutations.
        World wb = new World(new[] { 1, 1, 1 });
        MockItem baseStack = wb.SpawnStack(2, 4);
        wb.RemoveExternal(baseStack);
        wb.Units[0].Items.Add(baseStack);
        MockItem incB = new MockItem { Id = wb.ItemOps.NextId(), Count = 10, StackLimit = 4, Unique = false };
        wb.TrackedTotal += 10;
        wb.UnitOps.ThrowOnAddUnit = wb.Units[2];

        SMTxHandle hb = wb.Engine.BeginDeposit(incB, wb.Units, out _);
        Require(hb.IsValid, "fault case B: BeginDeposit invalid");
        bool threwB = false;
        try { wb.Engine.CommitDeposit(hb, wb.Units, out _, out _); }
        catch (InvalidOperationException) { threwB = true; }
        wb.UnitOps.ThrowOnAddUnit = null;
        Require(threwB, "fault case B: expected injected add exception");
        Require(baseStack.Count == 2, "fault case B: baseStack merge not reverted (count=" + baseStack.Count + ")");
        Require(wb.Units[1].Items.Count == 0, "fault case B: unit1 added piece not removed");
        Require(wb.Units[2].Items.Count == 0, "fault case B: unit2 should remain empty");
        int rec = wb.Engine.RecoverAllPending(wb.Units, item => wb.AddExternal(item));
        Require(rec == 1, "fault case B: RecoverAllPending expected 1, got " + rec);
        wb.CheckConservation("test5 fault case B", true);

        // Case C (P0-02): exception during BeginDeposit ComputeStorableCount leaves zero orphan staging.
        World wc = new World(new[] { 1 });
        MockItem existingC = wc.SpawnStack(3, 10);
        wc.RemoveExternal(existingC);
        wc.Units[0].Items.Add(existingC);
        MockItem incC = wc.SpawnStack(4, 10);
        wc.ItemOps.ThrowOnCanStackWith = true;
        bool threwC = false;
        try { wc.Engine.BeginDeposit(incC, wc.Units, out _); }
        catch (InvalidOperationException) { threwC = true; }
        wc.ItemOps.ThrowOnCanStackWith = false;
        Require(threwC, "fault case C: expected CanStackWith exception");
        Require(wc.Engine.StagingCount == 0 && wc.Engine.PendingCount == 0,
            "fault case C: BeginDeposit leaked staging/pending on exception");
        wc.CheckConservation("test5 fault case C", true);

        // Case D (P0-01 phantom excess): throwing TryAbsorbStack that increments target without decrementing source
        // must undo the target increment via DiscardPhantom without duplicating items onto incoming.
        World wd = new World(new[] { 1 });
        MockItem tgtD = wd.SpawnStack(4, 10);
        wd.RemoveExternal(tgtD);
        wd.Units[0].Items.Add(tgtD);
        MockItem incD = wd.SpawnStack(5, 10);
        wd.RemoveExternal(incD);
        wd.ItemOps.ThrowOnAbsorbTarget = tgtD;
        wd.ItemOps.PhantomIncrementBeforeThrow = true;
        SMTxHandle hd = wd.Engine.BeginDeposit(incD, wd.Units, out _);
        bool threwD = false;
        try { wd.Engine.CommitDeposit(hd, wd.Units, out _, out _); }
        catch (InvalidOperationException) { threwD = true; }
        wd.ItemOps.ThrowOnAbsorbTarget = null;
        wd.ItemOps.PhantomIncrementBeforeThrow = false;
        Require(threwD, "fault case D: expected phantom absorb exception");
        Require(tgtD.Count == 4 && incD.Count == 5 && wd.ItemOps.DiscardedPhantoms == 1,
            "fault case D: phantom excess not undone (tgt=" + tgtD.Count + " inc=" + incD.Count + " disc=" + wd.ItemOps.DiscardedPhantoms + ")");
        Require(wd.Engine.RollbackDeposit(hd, out MockItem retD) && ReferenceEquals(retD, incD), "fault case D: rollback failed");
        wd.AddExternal(retD);
        wd.CheckConservation("test5 fault case D", true);
    }
}
