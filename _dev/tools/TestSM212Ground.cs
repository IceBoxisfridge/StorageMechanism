using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using StorageMechanism;
using Verse;

internal static class TestSM212Ground
{
    static int checks;
    static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception("FAIL " + what);
        checks++;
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
        try { Run(); Console.WriteLine("TEST_SM212_GROUND_PASS checks=" + checks); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var pool = new MapComponent_StoragePool(null);
        var t = typeof(MapComponent_StoragePool);
        var journal = (SMTransactionJournal)AccessTools.Field(t, "txJournal").GetValue(pool);
        var settle = AccessTools.Method(t, "FinalizeGroundDrop");
        var stack = Blank<Thing>();
        stack.def = Blank<ThingDef>();
        stack.def.defName = "TestSteel";
        stack.stackCount = 100;
        object[] Settle(Thing staged, int callback, bool success, int count)
        {
            var record = journal.Begin(SMTxKind.WithdrawToGround, 1, 1, 60, "test", "ground");
            object[] args = { null, stack, staged, 60, null, false, callback, null,
                default(SMTxHandle), record, false, null, 0 };
            bool ok = (bool)settle.Invoke(pool, args);
            Check(ok == success && (int)args[12] == count,
                "expected delivered " + count + ", got " + args[12] + " success=" + ok);
            Check(journal.PendingCount == 0, "settled journal");
            return args;
        }

        // Simulate an exception from SplitOff before the staged reference is assigned.
        var failed = Settle(null, 0, false, 0);
        Check(failed[11] == null && journal.RolledBackCount == 1 &&
            journal.CommittedCount == 0 && stack.stackCount == 100, "staging failure rolls back");

        var h = new Harmony("local.sm212.ground");
        h.Patch(AccessTools.Method(t, "ReturnStagedToWorld"),
            prefix: new HarmonyMethod(typeof(TestSM212Ground), nameof(Recover)));
        var piece = Blank<Thing>();
        piece.def = stack.def;
        piece.stackCount = 60;
        Settle(piece, 0, false, 0);
        Check(recovered == 60, "no placement restores all");
        recovered = 0;
        piece.stackCount = 35;
        Settle(piece, 25, true, 25);
        Check(recovered == 35 && journal.RolledBackCount == 3, "partial placement restores only remainder");
        piece.stackCount = 0;
        Settle(piece, 60, true, 60);
        Check(journal.CommittedCount == 1 && recovered == 35, "merged stack delivered once");

        var map = Blank<Map>();
        map.resourceCounter = Blank<ResourceCounter>();
        var batchPool = new MapComponent_StoragePool(map);
        h.Patch(AccessTools.Method(typeof(ResourceCounter), "UpdateResourceCounts"),
            prefix: new HarmonyMethod(typeof(TestSM212Ground), nameof(CountRefresh)));
        var begin = AccessTools.Method(t, "BeginGroundDropBatch");
        var refresh = AccessTools.Method(t, "RefreshGroundDropResources");
        IDisposable Batch() => (IDisposable)begin.Invoke(batchPool, null);
        void Refresh() => refresh.Invoke(batchPool, null);
        using (Batch()) { }
        Check(refreshes == 0, "empty batch");
        try
        {
            using (Batch())
            {
                Refresh();
                using (Batch()) for (int i = 0; i < 100; i++) Refresh();
                Check(refreshes == 0, "nested batch deferred");
                throw new OperationCanceledException();
            }
        }
        catch (OperationCanceledException) { }
        Check(refreshes == 1, "exception flushes outer batch exactly once");
        Refresh();
        Check(refreshes == 2, "standalone drop refreshes immediately");

        var meal = AccessTools.Method(typeof(JobDriver_SMTakeSynthesizedMeal), "ShouldDispense");
        bool Eat(bool forced, float level) => (bool)meal.Invoke(null, new object[] { forced, level });
        Check(Eat(true, 0.9f) && !Eat(false, 0.85f) && Eat(false, 0.7f), "manual and autonomous meals");
        Check(!Eat(true, float.NaN) && !Eat(true, float.PositiveInfinity), "invalid food levels");
    }

    static int recovered, refreshes;
    static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static bool Recover(Thing item) { recovered += item?.stackCount ?? 0; return false; }
    static bool CountRefresh() { refreshes++; return false; }
}
