// Standalone process. Real cart and snapshot logic with simulated storage and drops.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using StorageMechanism;
using Verse;

internal static class TestSM212Cart
{
    static int Main()
    {
        string game = @"C:\Program Files (x86)\Steam\steamapps\common\RimWorld";
        string harmony = Path.GetFullPath(Path.Combine(game, @"..\..\workshop\content\294100\2009463077\1.7\Assemblies"));
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            foreach (string root in new[] { "Assemblies", game, harmony })
            {
                string file = Path.GetFullPath(Path.Combine(root, new AssemblyName(e.Name).Name + ".dll"));
                if (File.Exists(file)) return Assembly.LoadFrom(file);
            }
            return null;
        };
        try { Run(); Console.WriteLine("TEST_SM212_CART_PASS"); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    sealed class Sample : Thing
    {
        public string text;
        public override string LabelCapNoCount => text;
    }

    static int scans;
    static int reserved;
    static readonly List<int> drops = new List<int>();
    static List<Thing> stacks;
    static void Scan() { scans++; }
    static bool Usable(ref bool __result) { __result = true; return false; }
    static bool Available(Thing stack, ref int __result)
    {
        __result = stack.stackCount - (stack.thingIDNumber == 2 ? reserved : 0);
        return false;
    }
    static bool Take(Thing stack, int requestedCount, ref int __result)
    {
        drops.Add(stack.thingIDNumber);
        __result = Math.Min(requestedCount, stack.thingIDNumber == 2 ? 1 : stack.stackCount);
        stack.stackCount -= __result;
        if (stack.stackCount == 0) stacks.Remove(stack);
        return false;
    }
    static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static FieldInfo Field(object obj, string name) => AccessTools.Field(obj.GetType(), name);
    static object Get(object obj, string name) => Field(obj, name).GetValue(obj);
    static void Set(object obj, string name, object value) => Field(obj, name).SetValue(obj, value);
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var harmony = new Harmony("local.sm212.cart");
        var pool = new MapComponent_StoragePool(null);
        void Hook(string method, string prefix)
        {
            harmony.Patch(AccessTools.Method(pool.GetType(), method), prefix: new HarmonyMethod(typeof(TestSM212Cart), prefix));
        }
        Hook("GetStacksOfDef", nameof(Scan));
        Hook("AvailableToWithdraw", nameof(Available));
        Hook("IsStackUsable", nameof(Usable));
        Hook("TryDumpToSafeGround", nameof(Take));
        Set(pool, "indexDirty", false);
        var def = Blank<ThingDef>();
        def.defName = "Bow";
        stacks = new List<Thing>();
        ((Dictionary<ThingDef, List<Thing>>)Get(pool, "stacksByDef"))[def] = stacks;
        var dlg = Blank<Dialog_SMInventory>();
        foreach (string name in new[] { "rows", "cartOrder", "qtyBuffers", "cartByRowKey" })
            Set(dlg, name, Activator.CreateInstance(Field(dlg, name).FieldType));
        var rows = (IList)Get(dlg, "rows");
        var order = (List<string>)Get(dlg, "cartOrder");
        var buffers = (Dictionary<string, string>)Get(dlg, "qtyBuffers");
        object Call(string name, params object[] args) => AccessTools.Method(dlg.GetType(), name).Invoke(dlg, args);
        Sample Add(int id)
        {
            var item = Blank<Sample>();
            item.def = def;
            item.text = "Bow";
            item.stackCount = 4;
            item.thingIDNumber = id;
            stacks.Add(item);
            return item;
        }
        void Row(string key, params Thing[] items)
        {
            var row = Activator.CreateInstance(AccessTools.Inner(dlg.GetType(), "DisplayRow"));
            Set(row, "RowKey", key);
            Set(row, "Def", def);
            Set(row, "Label", "Bow");
            Set(row, "Representative", items[0]);
            Set(row, "AvailableTotal", 4L * items.Length);
            ((List<Thing>)Get(row, "Stacks")).AddRange(items);
            rows.Add(row);
        }
        Set(dlg, "separateStacks", true);
        for (int i = 1; i <= 4000; i++) Row("#" + i, Add(i));
        Call("SelectAllVisibleToCart", false);
        rows.Clear();
        stacks.RemoveAll(item => item.thingIDNumber % 4 == 0);
        stacks.Reverse();
        reserved = 2;
        Call("ReconcileCartWithLiveRows", pool);
        Check(scans == 1 && buffers["#2"] == "2", "one scan and reservation clamp");
        Check(order.SequenceEqual(Enumerable.Range(1, 4000).Where(i => i % 4 != 0).Select(i => "#" + i)), "hidden rows and order");
        Call("ClearCart");
        stacks.Clear();
        Set(dlg, "separateStacks", false);
        var first = Add(1);
        var second = Add(2);
        Row("Bow|Bow", first, second);
        Call("SelectAllVisibleToCart", false);
        rows.Clear();
        Set(dlg, "separateStacks", true);
        Row("#3", Add(3));
        Call("SelectAllVisibleToCart", false);
        rows.Clear();
        Add(4);
        stacks.Reverse();
        Call("ReconcileCartWithLiveRows", pool);
        Check(buffers["Bow|Bow"] == "6", "group excludes new stacks");
        scans = 0;
        object[] args = { pool, false, 0, 0, null };
        Check((int)Call("ExecuteCartEntries", args) == 9 && scans == 1, "one snapshot per def");
        Check(drops.SequenceEqual(new[] { 2, 1, 3 }) && order.SequenceEqual(new[] { "Bow|Bow" }) &&
            buffers["Bow|Bow"] == "1" && buffers["#3"] == "0", "partial and full withdrawals in order");
        second.text = "Changed";
        Check((int)Call("ExecuteCartEntries", args) == 0 && drops.Count == 3, "reject changed label");
    }
}
