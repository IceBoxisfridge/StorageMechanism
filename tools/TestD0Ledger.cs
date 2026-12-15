using System;
using System.Collections.Generic;
using StorageMechanism;

// Standalone headless conservation test for the D0 ledger engine compiled into
// Assemblies\StorageMechanism.dll. It drives the exact same SMLedgerEngine state
// machine the RimWorld runtime uses, through mock item/unit adapters.
// Prints TEST_D0_PASS (exit 0) or the exact failure (exit 1).
internal static class TestD0Ledger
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

    private sealed class MockItemOps : ISMLedgerItemOps<MockItem>, ISMLedgerStackLimits<MockItem>
    {
        private int nextId = 100;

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

    public static int Main(string[] args)
    {
        int failed = 0;
        failed += RunSuite("suite1-conservation-stress", Test1RandomizedConservation);
        failed += RunSuite("suite2-forced-rollbacks", Test2ForcedRollbacks);
        failed += RunSuite("suite3-crash-recovery", Test3CrashRecovery);
        failed += RunSuite("suite4-unique-identity", Test4UniqueReferenceIdentity);
        if (failed > 0)
        {
            Console.WriteLine("TEST_D0_FAIL: " + failed + " suite(s) failed");
            return 1;
        }
        Console.WriteLine("TEST_D0_PASS");
        return 0;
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

    // ==================== Suite 1: 120 randomized ops ====================

    // Mixture of deposit, stack merge, partial split withdraw, full withdraw and
    // capacity-full partial deposits; conservation + invariants checked after every op.
    private static void Test1RandomizedConservation()
    {
        World w = new World(new[] { 4, 3, 5 });
        Random rng = new Random(20261215);
        w.SpawnStack(7, 10);
        w.SpawnStack(9, 10);
        w.SpawnStack(3, 10);
        for (int i = 0; i < 4; i++) w.SpawnStack(1, 1);

        // Deterministic prelude: every operation type is exercised at least once.
        MockItem pre1 = w.SpawnStack(5, 10);
        w.RemoveExternal(pre1);
        SMTxHandle ph = w.Engine.BeginDeposit(pre1, w.Units, out int prePlanned);
        Require(ph.IsValid && prePlanned == 5, "prelude deposit planning failed (planned=" + prePlanned + ")");
        Require(w.Engine.CommitDeposit(ph, w.Units, out int preStored, out MockItem preRem) && preStored == 5 && preRem == null,
            "prelude deposit failed");
        w.CheckConservation("test1 prelude deposit", true);

        MockItem pre2 = w.SpawnStack(3, 10);
        w.RemoveExternal(pre2);
        ph = w.Engine.BeginDeposit(pre2, w.Units, out prePlanned);
        Require(ph.IsValid && prePlanned == 3, "prelude merge planning failed (planned=" + prePlanned + ")");
        Require(w.Engine.CommitDeposit(ph, w.Units, out preStored, out preRem) && preStored == 3 && preRem == null,
            "prelude merge deposit failed");
        Require(w.Units[0].Items.Count == 1 && w.Units[0].Items[0].Count == 8, "prelude stack merge did not merge into the existing stack");
        w.CheckConservation("test1 prelude merge", true);

        MockItem preStack = w.Units[0].Items[0];
        ph = w.Engine.BeginWithdraw(w.Units[0], preStack, 3, out MockItem prePiece);
        Require(ph.IsValid && prePiece != null && prePiece.Count == 3, "prelude partial split withdraw failed");
        Require(w.Engine.CommitWithdraw(ph, out MockItem preDelivered) && ReferenceEquals(preDelivered, prePiece),
            "prelude partial withdraw commit failed");
        w.AddExternal(preDelivered);
        w.CheckConservation("test1 prelude partial withdraw", true);

        ph = w.Engine.BeginWithdraw(w.Units[0], preStack, preStack.Count, out MockItem preWhole);
        Require(ph.IsValid && ReferenceEquals(preWhole, preStack), "prelude full withdraw identity changed");
        Require(w.Engine.CommitWithdraw(ph, out MockItem preWholeOut) && ReferenceEquals(preWholeOut, preStack),
            "prelude full withdraw commit failed");
        w.AddExternal(preWholeOut);
        w.CheckConservation("test1 prelude full withdraw", true);

        MockItem preUnique = w.SpawnStack(1, 1);
        w.FillAllSlots();
        w.RemoveExternal(preUnique);
        ph = w.Engine.BeginDeposit(preUnique, w.Units, out prePlanned);
        Require(ph.IsValid && prePlanned == 0, "prelude full-pool planning should be 0, got " + prePlanned);
        Require(w.Engine.CommitDeposit(ph, w.Units, out preStored, out preRem) && preStored == 0 && ReferenceEquals(preRem, preUnique),
            "prelude full-pool deposit failed");
        w.AddExternal(preRem);
        w.CheckConservation("test1 prelude full pool", true);
        w.FreeFillers(w.Units[0]);
        w.CheckConservation("test1 prelude cleanup", true);

        int ops = 120;
        int deposits = 0, partialWithdraws = 0, fullWithdraws = 0, mergedDeposits = 0, fullPoolOps = 0, rollbacks = 0;

        for (int op = 0; op < ops; op++)
        {
            int roll = rng.Next(100);
            if (roll < 12)
            {
                // Fresh stock enters the world.
                bool unique = rng.Next(100) < 25;
                w.SpawnStack(unique ? 1 : rng.Next(1, 11), unique ? 1 : 10);
            }
            else if (roll < 56)
            {
                // Deposit (merges into partial stacks first, then free slots).
                MockItem pick = PickExternal(rng, w, false);
                if (pick != null)
                {
                    Require(!w.IsInUnits(pick), "test1 setup: picked an item already inside a unit");
                    int before = pick.Count;
                    bool mergeRoom = HasMergeRoom(w, pick);
                    w.RemoveExternal(pick);
                    SMTxHandle handle = w.Engine.BeginDeposit(pick, w.Units, out int planned);
                    Require(handle.IsValid, "op " + op + ": BeginDeposit returned invalid handle for a free item");
                    Require(planned >= 0 && planned <= before, "op " + op + ": plannedCount " + planned + " out of range 0.." + before);
                    if (rng.Next(100) < 15)
                    {
                        Require(w.Engine.RollbackDeposit(handle, out MockItem returned), "op " + op + ": RollbackDeposit failed");
                        Require(ReferenceEquals(returned, pick), "op " + op + ": RollbackDeposit changed the object identity");
                        Require(pick.Count == before, "op " + op + ": RollbackDeposit changed the stack count");
                        w.AddExternal(pick);
                        rollbacks++;
                    }
                    else
                    {
                        Require(w.Engine.CommitDeposit(handle, w.Units, out int stored, out MockItem remainder), "op " + op + ": CommitDeposit failed");
                        Require(stored == planned, "op " + op + ": stored " + stored + " != planned " + planned);
                        int left = remainder != null ? remainder.Count : 0;
                        Require(stored + left == before, "op " + op + ": deposit count mismatch (" + stored + " + " + left + " != " + before + ")");
                        if (planned > 0) Require(stored > 0, "op " + op + ": planned " + planned + " but nothing stored");
                        if (stored == 0) Require(ReferenceEquals(remainder, pick), "op " + op + ": zero-stored deposit must return the original reference");
                        w.AddExternal(remainder);
                        deposits++;
                        if (mergeRoom && stored > 0) mergedDeposits++;
                    }
                }
            }
            else if (roll < 78)
            {
                // Partial split withdraw (sometimes rolled back).
                MockUnit unit;
                MockItem stack = PickStack(rng, w, true, out unit);
                if (stack != null)
                {
                    int before = stack.Count;
                    long unitBefore = w.UnitTotal(unit);
                    int takeCount = rng.Next(1, before);
                    SMTxHandle handle = w.Engine.BeginWithdraw(unit, stack, takeCount, SMTxKind.DumpUI, out MockItem piece);
                    Require(handle.IsValid, "op " + op + ": BeginWithdraw(partial) returned invalid handle");
                    Require(piece != null && !ReferenceEquals(piece, stack), "op " + op + ": partial withdraw must split off a piece");
                    Require(piece.Count == takeCount, "op " + op + ": staged piece count " + piece.Count + " != " + takeCount);
                    Require(w.UnitTotal(unit) == unitBefore - takeCount, "op " + op + ": unit total not reduced by the split");
                    if (rng.Next(100) < 20)
                    {
                        Require(w.Engine.RollbackWithdraw(handle, w.Units, out MockItem overflow), "op " + op + ": RollbackWithdraw(partial) failed");
                        Require(overflow == null, "op " + op + ": RollbackWithdraw(partial) overflowed unexpectedly");
                        Require(w.UnitTotal(unit) == unitBefore, "op " + op + ": RollbackWithdraw(partial) did not restore unit total");
                        rollbacks++;
                    }
                    else
                    {
                        Require(w.Engine.CommitWithdraw(handle, out MockItem delivered), "op " + op + ": CommitWithdraw(partial) failed");
                        Require(ReferenceEquals(delivered, piece), "op " + op + ": CommitWithdraw delivered a different object");
                        w.AddExternal(delivered);
                        partialWithdraws++;
                    }
                }
            }
            else if (roll < 92)
            {
                // Full stack withdraw: exact reference must come back.
                MockUnit unit;
                MockItem stack = PickStack(rng, w, false, out unit);
                if (stack != null)
                {
                    int before = stack.Count;
                    long unitBefore = w.UnitTotal(unit);
                    SMTxHandle handle = w.Engine.BeginWithdraw(unit, stack, before, out MockItem piece);
                    Require(handle.IsValid, "op " + op + ": BeginWithdraw(full) returned invalid handle");
                    Require(ReferenceEquals(piece, stack), "op " + op + ": full withdraw must keep the exact item reference");
                    Require(w.UnitTotal(unit) == unitBefore - before, "op " + op + ": full withdraw did not leave the unit");
                    Require(w.Engine.CommitWithdraw(handle, out MockItem delivered), "op " + op + ": CommitWithdraw(full) failed");
                    Require(ReferenceEquals(delivered, stack), "op " + op + ": full withdraw changed object identity");
                    w.AddExternal(delivered);
                    fullWithdraws++;
                }
            }
            else
            {
                // Capacity-full partial deposit: every slot occupied, unique item cannot merge.
                MockItem victim = PickExternal(rng, w, true);
                if (victim == null)
                {
                    victim = w.SpawnStack(1, 1);
                }
                w.FillAllSlots();
                Require(!w.IsInUnits(victim), "op " + op + ": full-pool fixture picked an item already in a unit");
                int before = victim.Count;
                w.RemoveExternal(victim);
                SMTxHandle handle = w.Engine.BeginDeposit(victim, w.Units, out int planned);
                Require(handle.IsValid, "op " + op + ": BeginDeposit on a full pool must still be Prepared");
                Require(planned == 0, "op " + op + ": plannedCount must be 0 on a full pool, got " + planned);
                Require(w.Engine.CommitDeposit(handle, w.Units, out int stored, out MockItem remainder), "op " + op + ": CommitDeposit on a full pool failed");
                Require(stored == 0, "op " + op + ": stored must be 0 on a full pool, got " + stored);
                Require(ReferenceEquals(remainder, victim) && victim.Count == before, "op " + op + ": full-pool deposit must return the untouched item");
                w.AddExternal(remainder);
                fullPoolOps++;
                w.FreeFillers(w.Units[rng.Next(w.Units.Length)]);
            }
            w.CheckConservation("test1 op " + op, true);
        }

        Console.WriteLine("  suite1: ops=" + ops + " deposits=" + deposits + " mergedDeposits=" + mergedDeposits
            + " partialWithdraws=" + partialWithdraws + " fullWithdraws=" + fullWithdraws
            + " fullPoolOps=" + fullPoolOps + " rollbacks=" + rollbacks
            + " total=" + w.TrackedTotal + " committed=" + w.Engine.CommittedCount + " rolledBack=" + w.Engine.RolledBackCount);
    }

    private static bool HasMergeRoom(World w, MockItem incoming)
    {
        for (int i = 0; i < w.Units.Length; i++)
        {
            List<MockItem> items = w.Units[i].Items;
            for (int k = 0; k < items.Count; k++)
            {
                if (w.ItemOps.CanStackWith(items[k], incoming)) return true;
            }
        }
        return false;
    }

    // ==================== Suite 2: 20 forced rollbacks ====================

    private static void Test2ForcedRollbacks()
    {
        World w = new World(new[] { 5, 4, 3 });
        Random rng = new Random(777);
        for (int i = 0; i < 6; i++)
        {
            MockItem s = w.SpawnStack(4, 10);
            w.RemoveExternal(s);
            SMTxHandle h = w.Engine.BeginDeposit(s, w.Units, out _);
            Require(h.IsValid, "preload deposit " + i + " invalid");
            Require(w.Engine.CommitDeposit(h, w.Units, out int stored, out MockItem rem) && stored == 4 && rem == null,
                "preload deposit " + i + " failed (stored=" + stored + ")");
        }
        w.CheckConservation("test2 preload", true);

        // 10 forced deposit rollbacks (including unstackable unique objects).
        for (int i = 0; i < 10; i++)
        {
            bool unique = i % 3 == 0;
            MockItem item = w.SpawnStack(unique ? 1 : 4 + (i % 4), unique ? 1 : 10);
            int before = item.Count;
            w.RemoveExternal(item);
            SMTxHandle h = w.Engine.BeginDeposit(item, w.Units, out int planned);
            Require(h.IsValid, "deposit rollback #" + i + ": invalid handle");
            Require(w.Engine.PendingCount == 1, "deposit rollback #" + i + ": PendingCount should be 1, got " + w.Engine.PendingCount);
            Require(w.Engine.StagingCount == 1, "deposit rollback #" + i + ": StagingCount should be 1");
            Require(planned >= 0 && planned <= before, "deposit rollback #" + i + ": plannedCount out of range");
            Require(w.Engine.RollbackDeposit(h, out MockItem returned), "deposit rollback #" + i + " failed");
            Require(ReferenceEquals(returned, item), "deposit rollback #" + i + ": identity changed");
            Require(item.Count == before, "deposit rollback #" + i + ": stack count changed");
            w.AddExternal(item);
            w.CheckConservation("test2 deposit rollback " + i, true);
        }

        // 8 forced withdraw rollbacks on partial splits (piece must re-merge into its stack).
        for (int i = 0; i < 8; i++)
        {
            MockUnit unit;
            MockItem stack = PickStack(rng, w, true, out unit);
            Require(stack != null, "withdraw rollback #" + i + ": no stackable stack available");
            long unitBefore = w.UnitTotal(unit);
            int takeCount = rng.Next(1, stack.Count);
            SMTxHandle h = w.Engine.BeginWithdraw(unit, stack, takeCount, out MockItem piece);
            Require(h.IsValid, "withdraw rollback #" + i + ": invalid handle");
            Require(piece != null && piece.Count == takeCount, "withdraw rollback #" + i + ": staged piece wrong");
            Require(w.UnitTotal(unit) == unitBefore - takeCount, "withdraw rollback #" + i + ": unit total not reduced");
            Require(w.Engine.RollbackWithdraw(h, w.Units, out MockItem overflow), "withdraw rollback #" + i + " failed");
            Require(overflow == null, "withdraw rollback #" + i + ": unexpected overflow");
            Require(w.UnitTotal(unit) == unitBefore, "withdraw rollback #" + i + ": unit total not restored");
            Require(piece.Count == 0, "withdraw rollback #" + i + ": split piece was not merged back (count=" + piece.Count + ")");
            w.CheckConservation("test2 withdraw rollback " + i, true);
        }

        // 2 overflow rollbacks: source unit refilled, no fallback vs. fallback unit available.
        for (int i = 0; i < 2; i++)
        {
            World w3 = new World(new[] { 1, 1 });
            MockItem stack = w3.SpawnStack(6, 10);
            MockItem filler = w3.SpawnStack(1, 1);
            w3.RemoveExternal(stack);
            SMTxHandle d1 = w3.Engine.BeginDeposit(stack, w3.Units, out _);
            Require(d1.IsValid, "overflow case " + i + ": setup deposit invalid");
            Require(w3.Engine.CommitDeposit(d1, w3.Units, out int storedA, out MockItem remA) && storedA == 6 && remA == null,
                "overflow case " + i + ": setup deposit failed");
            MockUnit source = w3.Units[0];
            SMTxHandle wh = w3.Engine.BeginWithdraw(source, stack, 6, out MockItem piece);
            Require(wh.IsValid, "overflow case " + i + ": withdraw begin failed");
            Require(ReferenceEquals(piece, stack), "overflow case " + i + ": whole stack reference changed");
            w3.RemoveExternal(filler);
            SMTxHandle d2 = w3.Engine.BeginDeposit(filler, new[] { source }, out int plannedF);
            Require(d2.IsValid, "overflow case " + i + ": blocking deposit invalid");
            Require(w3.Engine.CommitDeposit(d2, new[] { source }, out int storedF, out MockItem remF) && storedF == 1 && remF == null,
                "overflow case " + i + ": blocking deposit failed (planned=" + plannedF + ")");
            if (i == 0)
            {
                Require(w3.Engine.RollbackWithdraw(wh, new MockUnit[0], out MockItem overflow), "overflow case: rollback failed");
                Require(ReferenceEquals(overflow, stack), "overflow case: overflow must be the original reference");
                Require(stack.Count == 6, "overflow case: overflow lost items (count=" + stack.Count + ")");
                w3.AddExternal(overflow);
            }
            else
            {
                Require(w3.Engine.RollbackWithdraw(wh, w3.Units, out MockItem overflow), "fallback case: rollback failed");
                Require(overflow == null, "fallback case: unexpected overflow");
                Require(w3.Units[1].Items.Count == 1 && ReferenceEquals(w3.Units[1].Items[0], stack),
                    "fallback case: item not restored into the fallback unit with identity preserved");
            }
            w3.CheckConservation("test2 overflow case " + i, true);
        }
    }

    // ==================== Suite 3: mid-transaction crash recovery ====================

    private static void Test3CrashRecovery()
    {
        World w = new World(new[] { 3, 3, 3 });
        for (int i = 0; i < 6; i++)
        {
            MockItem s = w.SpawnStack(8, 10);
            w.RemoveExternal(s);
            SMTxHandle h = w.Engine.BeginDeposit(s, w.Units, out _);
            Require(h.IsValid, "recovery setup deposit " + i + " invalid");
            Require(w.Engine.CommitDeposit(h, w.Units, out int stored, out MockItem rem) && stored == 8 && rem == null,
                "recovery setup deposit " + i + " failed");
        }
        w.CheckConservation("test3 preload", true);

        // Leave 5 deposits Prepared.
        for (int i = 0; i < 5; i++)
        {
            bool unique = i % 2 == 0;
            MockItem item = w.SpawnStack(unique ? 1 : 4, unique ? 1 : 10);
            w.RemoveExternal(item);
            SMTxHandle h = w.Engine.BeginDeposit(item, w.Units, out _);
            Require(h.IsValid, "pending deposit " + i + " invalid");
        }

        // Leave 5 withdraws Prepared (partial splits across different stacks).
        int started = 0;
        for (int pass = 0; pass < 2 && started < 5; pass++)
        {
            for (int u = 0; u < w.Units.Length && started < 5; u++)
            {
                MockUnit unit = w.Units[u];
                int slots = unit.Items.Count;
                for (int k = 0; k < slots && started < 5; k++)
                {
                    MockItem stack = unit.Items[k];
                    if (stack == null || stack.Count <= 1) continue;
                    int takeCount = Math.Max(1, stack.Count / 2);
                    SMTxHandle h = w.Engine.BeginWithdraw(unit, stack, takeCount, out MockItem piece);
                    Require(h.IsValid, "pending withdraw " + started + " invalid");
                    Require(piece != null && piece.Count == takeCount, "pending withdraw " + started + " staged wrong");
                    started++;
                }
            }
        }
        Require(started == 5, "test3 could only start " + started + " pending withdraws");

        Require(w.Engine.PendingCount == 10, "expected 10 pending transactions, got " + w.Engine.PendingCount);
        Require(w.Engine.StagingCount == 10, "expected 10 staged items, got " + w.Engine.StagingCount);
        SMInvariantsReport mid = w.Engine.VerifyInvariants(w.Units);
        Require(mid.Ok, "mid-transaction invariants failed: " + (mid.FirstError ?? "<none>"));
        Require(w.PoolTotal() + w.StagingTotal() + w.ExternalTotal() == w.TrackedTotal, "mid-transaction conservation broken");

        int recovered = w.Engine.RecoverAllPending(w.Units, item => w.AddExternal(item));
        Require(recovered == 10, "RecoverAllPending recovered " + recovered + " transactions, expected 10");
        Require(w.Engine.PendingCount == 0, "PendingCount after recovery = " + w.Engine.PendingCount);
        Require(w.Engine.StagingCount == 0, "StagingCount after recovery = " + w.Engine.StagingCount);
        SMInvariantsReport after = w.Engine.VerifyInvariants(w.Units);
        Require(after.Ok, "post-recovery invariants failed: " + (after.FirstError ?? "<none>"));
        Require(w.PoolTotal() + w.StagingTotal() + w.ExternalTotal() == w.TrackedTotal, "post-recovery conservation broken");
        Require(after.TotalItemCount == w.PoolTotal() + w.StagingTotal(),
            "post-recovery tracked total " + after.TotalItemCount + " != pool+staging " + (w.PoolTotal() + w.StagingTotal()));
        Console.WriteLine("  suite3: recovered=" + recovered + " total=" + w.TrackedTotal + " rollbacksCounted=" + w.Engine.RolledBackCount);
    }

    // ==================== Suite 4: unique Thing reference identity ====================

    private static void Test4UniqueReferenceIdentity()
    {
        World w = new World(new[] { 2, 2 });
        MockItem corticalStack = w.SpawnStack(1, 1);
        corticalStack.Tag = "cortical-stack";
        MockItem second = w.SpawnStack(1, 1);
        second.Tag = "second-unique";

        w.RemoveExternal(corticalStack);
        SMTxHandle dh = w.Engine.BeginDeposit(corticalStack, w.Units, out int planned);
        Require(dh.IsValid, "unique deposit handle invalid");
        Require(planned == 1, "unique deposit planned count should be 1, got " + planned);
        Require(w.Engine.CommitDeposit(dh, w.Units, out int stored, out MockItem remainder), "unique deposit commit failed");
        Require(stored == 1 && remainder == null, "unique deposit stored count wrong");
        Require(w.Units[0].Items.Count == 1 && ReferenceEquals(w.Units[0].Items[0], corticalStack),
            "unique deposit rebuilt the object instead of keeping identity");

        w.RemoveExternal(second);
        SMTxHandle dh2 = w.Engine.BeginDeposit(second, w.Units, out int planned2);
        Require(dh2.IsValid, "second unique deposit handle invalid");
        Require(planned2 == 1, "second unique deposit planned count should be 1, got " + planned2);
        Require(w.Engine.CommitDeposit(dh2, w.Units, out int stored2, out MockItem rem2) && stored2 == 1 && rem2 == null,
            "second unique deposit failed");
        Require(w.Units[0].Items.Count == 2, "unique objects merged instead of taking one slot each");
        Require(ReferenceEquals(w.Units[0].Items[0], corticalStack) && ReferenceEquals(w.Units[0].Items[1], second),
            "unique object identities lost on deposit");

        SMTxHandle wh = w.Engine.BeginWithdraw(w.Units[0], corticalStack, 1, out MockItem piece);
        Require(wh.IsValid, "unique withdraw handle invalid");
        Require(ReferenceEquals(piece, corticalStack), "unique withdraw copied the object at begin");
        Require(w.Engine.CommitWithdraw(wh, out MockItem withdrawn), "unique withdraw commit failed");
        Require(ReferenceEquals(corticalStack, withdrawn), "unique withdraw did not return the original object reference");
        Require(withdrawn.Count == 1, "withdrawn unique count wrong");
        w.AddExternal(withdrawn);
        w.CheckConservation("test4 unique identity", true);

        // Repeated deposit/withdraw cycles must keep returning the very same instance.
        w.RemoveExternal(withdrawn);
        SMTxHandle dh3 = w.Engine.BeginDeposit(withdrawn, w.Units, out _);
        Require(dh3.IsValid, "redeposit handle invalid");
        Require(w.Engine.CommitDeposit(dh3, w.Units, out int stored3, out MockItem rem3) && stored3 == 1 && rem3 == null,
            "redeposit of the unique object failed");
        MockUnit holder = null;
        for (int i = 0; i < w.Units.Length; i++)
        {
            for (int k = 0; k < w.Units[i].Items.Count; k++)
            {
                if (ReferenceEquals(w.Units[i].Items[k], corticalStack)) holder = w.Units[i];
            }
        }
        Require(holder != null, "redeposited unique object not found in any unit");
        SMTxHandle wh2 = w.Engine.BeginWithdraw(holder, corticalStack, 1, out MockItem piece2);
        Require(wh2.IsValid && ReferenceEquals(piece2, corticalStack), "second withdraw changed identity");
        Require(w.Engine.CommitWithdraw(wh2, out MockItem withdrawn2) && ReferenceEquals(withdrawn2, corticalStack),
            "second withdraw did not return the original reference");
        w.AddExternal(withdrawn2);
        w.CheckConservation("test4 round trip", true);
    }

    // ==================== Helpers ====================

    private static MockItem PickExternal(Random rng, World w, bool uniqueOnly)
    {
        int count = w.External.Count;
        if (count == 0) return null;
        int start = rng.Next(count);
        for (int pass = 0; pass < count; pass++)
        {
            MockItem it = w.External[(start + pass) % count];
            if (it == null || it.Count <= 0) continue;
            if (uniqueOnly && !it.Unique) continue;
            if (w.IsInUnits(it)) continue;
            return it;
        }
        return null;
    }

    private static MockItem PickStack(Random rng, World w, bool requireCountAboveOne, out MockUnit unit)
    {
        unit = null;
        if (w.Units.Length == 0) return null;
        int start = rng.Next(w.Units.Length);
        for (int pass = 0; pass < w.Units.Length; pass++)
        {
            MockUnit u = w.Units[(start + pass) % w.Units.Length];
            if (u.Items.Count == 0) continue;
            int s = rng.Next(u.Items.Count);
            for (int k = 0; k < u.Items.Count; k++)
            {
                MockItem it = u.Items[(s + k) % u.Items.Count];
                if (it == null || it.Count <= 0) continue;
                if (requireCountAboveOne && it.Count <= 1) continue;
                unit = u;
                return it;
            }
        }
        return null;
    }
}
