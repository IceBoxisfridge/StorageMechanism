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
}
