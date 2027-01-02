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

internal static class TestSM212Trade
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
        try { Run(); Console.WriteLine("TEST_SM212_TRADE_PASS checks=" + checks); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    static MapComponent_StoragePool pool;
    static bool throwAfterReserve;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var harmony = new Harmony("local.sm212.trade");
        var type = typeof(MapComponent_StoragePool);
        var mod = type.Assembly;
        HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(TestSM212Trade), name);
        harmony.Patch(AccessTools.Method(typeof(Find), "get_TickManager"), prefix: Hook(nameof(NoTick)));
        harmony.Patch(AccessTools.Method(type, "Get"), prefix: Hook(nameof(Pool)));
        harmony.Patch(AccessTools.Method(type, "IsStackUsable"), prefix: Hook(nameof(Use)));
        harmony.Patch(AccessTools.Method(type, "AvailableToWithdraw"), prefix: Hook(nameof(Available)));
        harmony.Patch(AccessTools.Method(type, "ReserveOutgoing"), postfix: Hook(nameof(AfterReserve)));

        var count = AccessTools.Method(typeof(Tradeable), "CountHeldBy");
        var patch = mod.GetType("StorageMechanism.SMOrbitalCountHeldPatch");
        if (Harmony.GetPatchInfo(count)?.Postfixes.Any(p => p.PatchMethod.DeclaringType == patch) != true)
            harmony.Patch(count, postfix: new HarmonyMethod(patch, "Postfix"));

        pool = new MapComponent_StoragePool(null);
        var stack = Blank<Thing>();
        stack.def = Blank<ThingDef>();
        stack.def.defName = "test";
        stack.def.stackLimit = 500;
        stack.stackCount = 100;
        stack.thingIDNumber = 123;
        stack.holdingOwner = new ThingOwner<Thing>(Blank<Building_SMStorageUnit>());
        TradeSession.trader = Blank<TradeShip>();

        Tradeable Sale()
        {
            var tradeable = Blank<Tradeable>();
            Set(tradeable, "thingsColony", new List<Thing> { stack });
            Set(tradeable, "thingsTrader", new List<Thing>());
            tradeable.ForceToDestination(60);
            return tradeable;
        }

        var sale = Sale();
        var deal = Blank<TradeDeal>();
        var sales = new List<Tradeable> { sale };
        Set(deal, "tradeables", sales);
        var coordinator = mod.GetType("StorageMechanism.SMTradeDealCoordinator");
        var begin = AccessTools.Method(coordinator, "BeginDeal");
        var end = AccessTools.Method(coordinator, "EndDealFinalizer");
        object Token() => AccessTools.Field(coordinator, "ActiveDealToken").GetValue(null);
        int Held() => sale.CountHeldBy(Transactor.Colony);
        int Balance() => sale.CountPostDealFor(Transactor.Colony);

        void CheckSale(int expected)
        {
            Check(Held() == expected && Balance() == expected - 60, "before deal");
            object[] args = { deal, false, false, false };
            Check((bool)begin.Invoke(null, args) && (bool)args[3], "begin deal");
            try
            {
                Check(pool.GetReservedCount(Token(), stack) == 60, "deal reserved 60");
                Check(pool.AvailableToWithdraw(stack, null) == expected - 60, "outside availability");
                Check(Held() == expected && Balance() == expected - 60, "active deal balance");
            }
            finally
            {
                end.Invoke(null, new object[] { args[3], null });
            }
            Check(Token() == null && Held() == expected, "deal released");
        }

        CheckSale(100);
        var other = new object();
        Check(pool.ReserveOutgoing(other, stack, 15) == 15, "other claim");
        CheckSale(85);

        // Two individually feasible lines demand 120 from the same 85 available.
        sales.Add(Sale());
        object[] rejected = { deal, true, true, false };
        Check(!(bool)begin.Invoke(null, rejected) && !(bool)rejected[1] &&
              !(bool)rejected[2] && !(bool)rejected[3], "partial grant rejected");
        Check(Token() == null && Held() == 85 && pool.GetReservedCount(other, stack) == 15,
              "partial grant released only deal claims");

        sales.RemoveAt(1);
        throwAfterReserve = true;
        bool caught = false;
        try
        {
            begin.Invoke(null, new object[] { deal, false, false, false });
        }
        catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException)
        {
            caught = true;
        }
        Check(caught && Token() == null && Held() == 85 && pool.GetReservedCount(other, stack) == 15,
              "exception released only deal claims");
    }

    static bool Pool(ref MapComponent_StoragePool __result) { __result = pool; return false; }
    static bool NoTick(ref TickManager __result) { __result = null; return false; }
    static bool Use(ref bool __result) { __result = true; return false; }

    // Bypass map checks in the headless fixture while retaining real reservation accounting.
    static bool Available(Thing stack, object owner, ref int __result)
    {
        var totals = (Dictionary<Thing, int>)AccessTools.Field(pool.GetType(), "reservedTotals").GetValue(pool);
        totals.TryGetValue(stack, out int reserved);
        __result = stack.stackCount - reserved + pool.GetReservedCount(owner, stack);
        return false;
    }

    static void AfterReserve()
    {
        if (throwAfterReserve) throw new InvalidOperationException("injected after reservation");
    }

    static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static void Set(object instance, string name, object value) =>
        AccessTools.Field(instance.GetType(), name).SetValue(instance, value);
}
