using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using StorageMechanism;
using Verse.AI;
using Source = StorageMechanism.SMUpgradeMaterialSource;

internal static class TestSM211
{
    static int checks;

    static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception("FAIL " + what);
        checks++;
    }

    sealed class Material
    {
        public int Missing = 600;
        public int Space = 75;
        public int Available = 2000;
        public int GroundCount = 1;
        public int GroundDistSq = 150 * 150;
        public int TerminalDistSq = 2 * 2;
        public object Ground = new object();
        public object Terminal = new object();
        public object Stack = new object();
    }

    static SMUpgradeDeliverySelection<object, object, object> Select(
        Material[] costs, Action<Material> onPool = null,
        Action<Material, bool, int> onGround = null)
    {
        bool found = SMUpgradeMath.TrySelectDeliveryCandidate<Material, object, object, object>(
            costs, item => item.Missing,
            item => item.Missing > 0 ? item.Space : throw new Exception("checked space for a fulfilled cost"),
            item =>
            {
                if (item.Space <= 0) throw new Exception("pool query without carry space");
                onPool?.Invoke(item);
                return (item.Terminal, item.Stack, item.Available, item.TerminalDistSq);
            },
            (item, hasPool, distance) =>
            {
                if (item.Space <= 0) throw new Exception("ground query without carry space");
                onGround?.Invoke(item, hasPool, distance);
                return (item.Ground, item.GroundCount, item.GroundDistSq);
            }, out var plan);
        Check(found == (plan.Source != Source.None), "selection result");
        return plan;
    }

    static void Expect(string label, Source source, int count, Material expected, params Material[] costs)
    {
        var plan = Select(costs);
        Check(plan.Source == source && plan.Count == count &&
            plan.Ground == (source == Source.Ground ? expected.Ground : null) &&
            plan.Terminal == (source == Source.Pool ? expected.Terminal : null) &&
            plan.Stack == (source == Source.Pool ? expected.Stack : null), label);
    }

    static void Distances()
    {
        void Case(string label, int ground, int terminal, Source expected,
            bool hasGround = true, bool hasPool = true)
        {
            Check(SMUpgradeMath.ChooseMaterialSource(hasGround, ground, hasPool, terminal)
                == expected, label);
            var steel = new Material { GroundDistSq = ground, TerminalDistSq = terminal };
            if (!hasGround) steel.Ground = null;
            if (!hasPool) steel.Terminal = null;
            int count = expected == Source.Pool ? 75 : expected == Source.Ground ? 1 : 0;
            Expect(label + " plan", expected, count, steel, steel);
        }

        Case("A01", 150 * 150, 4, Source.Pool);
        Case("A02", 4, 150 * 150, Source.Ground);
        Case("A03", 25, 25, Source.Ground);
        Case("A04", 0, 1, Source.Ground);
        Case("A05", 1, 0, Source.Pool);
        Case("A06", 0, 0, Source.Ground);
        Case("A07", 100, 0, Source.Ground, true, false);
        Case("A08", 0, 100, Source.Pool, false, true);
        Case("A09", 0, 0, Source.None, false, false);
        Case("A10", 10, 9, Source.Pool);
        Case("negative ground", -1, 4, Source.Pool);
        Case("negative terminal", 4, -1, Source.Ground);
        Case("both invalid", -1, -1, Source.None);
    }

    static void Planning()
    {
        var steel = new Material();
        var wood = new Material { GroundDistSq = 0 };
        Expect("B01", Source.Pool, 75, steel, steel);
        steel.Missing = 12;
        Expect("B02", Source.Pool, 12, steel, steel);
        steel.Missing = 600;
        steel.Available = 8;
        Expect("B03", Source.Pool, 8, steel, steel);
        steel.Available = 2000;
        Expect("B04", Source.Ground, 1, wood, new Material { Space = 0 }, wood);
        Expect("B05", Source.Ground, 1, wood, new Material { Missing = 0 }, wood);
        Expect("B06", Source.Ground, 1, wood, new Material { Ground = null, Terminal = null }, wood);
        Expect("B07", Source.Pool, 75, steel, steel, wood);

        int calls = 0;
        var plan = Select(new[] { steel },
            item => Check(item == steel && calls++ == 0, "B08 pool first"),
            (item, hasPool, distance) => Check(item == steel && calls++ == 1 &&
                hasPool && distance == 4, "B08 ground hint"));
        Check(calls == 2 && plan.Source == Source.Pool, "B09 distant ground");

        var costs = new[] { steel, wood };
        int poolQueries = 0, groundQueries = 0;
        for (int i = 0; i < 100; i++)
        {
            var repeat = Select(costs, item => poolQueries++, (item, hasPool, distance) => groundQueries++);
            Check(repeat.Source == plan.Source && repeat.Count == plan.Count &&
                repeat.Terminal == plan.Terminal && repeat.Stack == plan.Stack, "B10 repeat");
        }
        Check(poolQueries == 100 && groundQueries == 100, "B10 fresh lookups, first cost only");
        Check(costs[0] == steel && costs[1] == wood && steel.Available == 2000 &&
            steel.GroundCount == 1 && steel.Space == 75 && steel.Missing == 600, "B10 unchanged");
    }

    static void Boundaries()
    {
        var silver = new Material { TerminalDistSq = 0 };
        Expect("silver available", Source.Pool, 75, silver, silver);
        silver.Available = 0;
        var fallback = Select(new[] { silver }, null,
            (item, hasPool, distance) => Check(!hasPool && distance == 0, "reserved silver hint"));
        Check(fallback.Source == Source.Ground && fallback.Ground == silver.Ground &&
            fallback.Count == 1 && fallback.Terminal == null && fallback.Stack == null, "reserved silver");
        silver.GroundCount = 0;
        Expect("empty", Source.None, 0, null, silver);
        var unit = new object();
        var core = new Material { Terminal = unit, TerminalDistSq = 0 };
        var plan = Select(new[] { core });
        Check(plan.Source == Source.Pool && plan.Terminal == unit && plan.Stack == core.Stack &&
            plan.Count == 75, "upgrade unit doubles as terminal");
        var steel = new Material { GroundDistSq = 0, GroundCount = 0 };
        Expect("empty ground", Source.Pool, 75, steel, steel);
        steel.GroundCount = 100;
        Expect("ground carry limit", Source.Ground, 75, steel, steel);
        steel.Missing = 12;
        Expect("ground missing limit", Source.Ground, 12, steel, steel);
        steel.GroundDistSq = 100;
        steel.Stack = null;
        Expect("missing pool stack", Source.Ground, 12, steel, steel);
        Expect("no costs", Source.None, 0, null);
        Expect("incomplete cost list", Source.Ground, 12, steel, null, steel);
        Check(SMUpgradeMath.ComputeDeliveryCount(0, 8, 75) == 0 &&
            SMUpgradeMath.ComputeDeliveryCount(600, 0, 75) == 0 &&
            SMUpgradeMath.ComputeDeliveryCount(600, 8, 0) == 0, "zero counts");
        Check(SMUpgradeMath.ComputeDeliveryCount(-1, 8, 75) == 0 &&
            SMUpgradeMath.ComputeDeliveryCount(600, -1, 75) == 0 &&
            SMUpgradeMath.ComputeDeliveryCount(600, 8, -1) == 0, "negative counts");
    }

    static void Transfer(bool rejectSecond)
    {
        var first = new Material { Available = 75 };
        var second = new Material { Available = 12 };
        var snapshot = new[] { first, second };
        var from = new List<Material>(snapshot);
        var to = new List<Material>();
        bool moved = SMUpgradeTransfer.TransferAllPreservingIdentity(snapshot, from.Remove,
            item => { from.Add(item); return true; },
            item =>
            {
                if (rejectSecond && item == second) return false;
                to.Add(item);
                return true;
            }, to.Remove, item => item.Available, out int stacks, out long count);
        var owner = rejectSecond ? from : to;
        Check(moved != rejectSecond && stacks == (rejectSecond ? 0 : 2) &&
            count == (rejectSecond ? 0 : 87), "transfer totals");
        Check(from.Count + to.Count == 2 && owner.Count == 2 &&
            owner.Contains(first) && owner.Contains(second) &&
            first.Available == 75 && second.Available == 12, "transfer identity and conservation");
    }

    static void ChipCoordination()
    {
        Check(SMChipWorkCoordinator.IsFoodStillNeeded(0.49f) &&
            SMChipWorkCoordinator.IsFoodStillNeeded(0.84f) &&
            !SMChipWorkCoordinator.IsFoodStillNeeded(0.85f) &&
            !SMChipWorkCoordinator.IsFoodStillNeeded(0.95f) &&
            !SMChipWorkCoordinator.IsFoodStillNeeded(float.NaN) &&
            !SMChipWorkCoordinator.IsFoodStillNeeded(float.PositiveInfinity), "food threshold");
        Check(SMChipWorkCoordinator.IsJoyDrugStillNeeded(0.50f) &&
            SMChipWorkCoordinator.IsJoyDrugStillNeeded(0.84f) &&
            !SMChipWorkCoordinator.IsJoyDrugStillNeeded(0.85f) &&
            !SMChipWorkCoordinator.IsJoyDrugStillNeeded(1.0f) &&
            !SMChipWorkCoordinator.IsJoyDrugStillNeeded(float.NaN) &&
            !SMChipWorkCoordinator.IsJoyDrugStillNeeded(float.PositiveInfinity), "joy threshold");
        Check(!SMChipWorkCoordinator.ShouldBlockDuplicateDrugWithdrawal(false, true, false) &&
            SMChipWorkCoordinator.ShouldBlockDuplicateDrugWithdrawal(true, true, true) &&
            SMChipWorkCoordinator.ShouldBlockDuplicateDrugWithdrawal(true, false, false) &&
            !SMChipWorkCoordinator.ShouldBlockDuplicateDrugWithdrawal(true, false, true), "duplicate drug guard");
        Check(!SMChipWorkCoordinator.ShouldSkipChipRoutineDrug(true, true) &&
            SMChipWorkCoordinator.ShouldSkipChipRoutineDrug(false, true) &&
            !SMChipWorkCoordinator.ShouldSkipChipRoutineDrug(false, false), "routine drug job guard");
        Check(SMChipWorkCoordinator.ShouldSkipChipRoutineFeed(SMNutritionTriggerMode.RoutineFeed, true) &&
            !SMChipWorkCoordinator.ShouldSkipChipRoutineFeed(SMNutritionTriggerMode.UrgentStarvation, true) &&
            !SMChipWorkCoordinator.ShouldSkipChipRoutineFeed(SMNutritionTriggerMode.ComaOrUnconscious, true) &&
            !SMChipWorkCoordinator.ShouldSkipChipRoutineFeed(SMNutritionTriggerMode.SpaceOrVacuum, true), "routine food job guard");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void TerminalCellAllowed()
    {
        MethodInfo method = typeof(MapComponent_StoragePool).GetMethod("IsTerminalCellAllowed",
            BindingFlags.NonPublic | BindingFlags.Static) ?? throw new Exception("FAIL terminal cell method exists");
        checks++;
        bool CheckCell(PathEndMode mode, SMTerminalKind kind, bool valid, bool forbidden)
            => method.Invoke(null, new object[] { mode, kind, valid, forbidden }) is bool allowed && allowed;
        Check(!CheckCell(PathEndMode.OnCell, SMTerminalKind.Standing, false, false) &&
            !CheckCell(PathEndMode.OnCell, SMTerminalKind.Standing, true, true) &&
            CheckCell(PathEndMode.OnCell, SMTerminalKind.Standing, true, false) &&
            !CheckCell(PathEndMode.InteractionCell, SMTerminalKind.Standing, false, false) &&
            !CheckCell(PathEndMode.InteractionCell, SMTerminalKind.Standing, true, true) &&
            CheckCell(PathEndMode.InteractionCell, SMTerminalKind.Standing, true, false) &&
            !CheckCell(PathEndMode.Touch, SMTerminalKind.BulkheadPort, false, false) &&
            !CheckCell(PathEndMode.Touch, SMTerminalKind.BulkheadPort, true, true) &&
            CheckCell(PathEndMode.Touch, SMTerminalKind.BulkheadPort, true, false) &&
            !CheckCell(PathEndMode.Touch, SMTerminalKind.FloorAnchor, false, false) &&
            !CheckCell(PathEndMode.Touch, SMTerminalKind.FloorAnchor, true, true) &&
            CheckCell(PathEndMode.Touch, SMTerminalKind.FloorAnchor, true, false) &&
            CheckCell(PathEndMode.Touch, SMTerminalKind.Standing, false, true),
            "fixed access cells and Touch core");
    }

    static void FailedRollbackReports()
    {
        var item = new Material();
        int rollbackErrors = 0;
        bool moved = SMUpgradeTransfer.TransferAllPreservingIdentity(new[] { item },
            value => true,
            value => false,
            value => false,
            value => true,
            value => value.Available,
            out int stacks, out long count,
            _ => rollbackErrors++);
        Check(!moved && stacks == 0 && count == 0 && rollbackErrors == 1,
            "failed rollback reports callback");
    }

    public static int Main()
    {
        string game = @"C:\Program Files (x86)\Steam\steamapps\common\RimWorld";
        string harmony = Path.GetFullPath(Path.Combine(game, @"..\..\workshop\content\294100\2009463077\1.7\Assemblies"));
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string dll = new AssemblyName(e.Name).Name + ".dll";
            foreach (var path in new[] { "Assemblies", game, harmony })
            {
                string full = Path.GetFullPath(Path.Combine(path, dll));
                if (File.Exists(full)) return Assembly.LoadFrom(full);
            }
            return null;
        };
        try
        {
            Run();
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        Distances();
        Console.WriteLine("PASS A01-A10 source choices and delivery targets");
        Planning();
        Console.WriteLine("PASS B01-B10 cost order, counts and 100 read-only plans");
        Boundaries();
        Transfer(false);
        Transfer(true);
        ChipCoordination();
        TerminalCellAllowed();
        FailedRollbackReports();
        Console.WriteLine("TEST_SM211_PASS checks=" + checks);
    }
}
