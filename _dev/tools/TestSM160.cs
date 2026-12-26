using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using StorageMechanism;
using Verse;

internal static class TestSM160
{
    static int checks;
    static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception("FAIL " + what);
        checks++;
    }

    const BindingFlags flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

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
        try { Run(); Console.WriteLine("TEST_SM160_PASS checks=" + checks); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private sealed class DummyThing : Thing { }
    static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static bool QuietVerbose(ref bool __result) { __result = false; return false; }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var h = new Harmony("local.sm160.check");
        h.Patch(AccessTools.PropertyGetter(typeof(Prefs), "LogVerbose"), prefix: new HarmonyMethod(typeof(TestSM160), nameof(QuietVerbose)));
        // 1. Orbital trade partial-stack exposure & colony held adjustment
        Check(SMOrbitalTradeLogic.CanExposePoolItemForTrade(true, true, false, false, false, 500, 420), "partial silver exposed");
        Check(!SMOrbitalTradeLogic.CanExposePoolItemForTrade(true, true, false, false, false, 500, 0), "zero avail hidden");
        Check(SMOrbitalTradeLogic.ComputeColonyHeldAdjustment(500, 420) == 80, "adjust 500->420 deducts 80");
        Check(SMOrbitalTradeLogic.ComputeColonyHeldAdjustment(500, 500) == 0, "full avail deducts 0");
        Check(SMOrbitalTradeLogic.ComputeColonyHeldAdjustment(500, 0) == 500, "zero avail deducts full");
        Check(SMOrbitalTradeLogic.ComputeColonyHeldAdjustment(500, 600) == 0, "clamped above stack");

        // 2. Workbench bill partial-cap guard
        var billPatchType = typeof(MapComponent_StoragePool).Assembly.GetType("StorageMechanism.SMDoBillPatches", true);
        var checkCaps = billPatchType.GetMethod("CheckPartialCaps", flags);
        Check(checkCaps != null, "CheckPartialCaps exists");
        var silverDef = Blank<ThingDef>(); silverDef.defName = "Silver";
        var stackA = Blank<DummyThing>(); stackA.def = silverDef; stackA.thingIDNumber = 101; stackA.stackCount = 500;
        var caps = new Dictionary<Thing, int> { [stackA] = 420 };
        var okChosen = new List<ThingCount> { new ThingCount(stackA, 200), new ThingCount(stackA, 220) };
        object[] okArgs = { okChosen, caps, null };
        Check((bool)checkCaps.Invoke(null, okArgs) && okArgs[2] == null, "sum 420 within cap 420");
        var badChosen = new List<ThingCount> { new ThingCount(stackA, 250), new ThingCount(stackA, 200) };
        object[] badArgs = { badChosen, caps, null };
        Check(!(bool)checkCaps.Invoke(null, badArgs) && ((HashSet<Thing>)badArgs[2]).Contains(stackA), "sum 450 exceeds cap 420");

        // 3. Black Market post-purchase balance preview
        Check(SMBlackMarketLogic.ComputePostPurchaseSilver(420, 100, 4) == 20, "420 - 400 = 20");
        Check(SMBlackMarketLogic.ComputePostPurchaseSilver(420, 100, 5) == 0, "floor at 0");
        Check(SMBlackMarketLogic.ComputePostPurchaseSilver(420, 100, 0) == 420, "zero qty unchanged");
        Check(SMBlackMarketLogic.ComputePostPurchaseSilver(0, 50, 1) == 0, "zero balance stays 0");

        // 4. Hopper clipboard clone & apply
        var src = new SMHopperFilterConfig
        {
            absorbRadius = 4,
            disallowTainted = false,
            disallowBiocoded = false,
            minQuality = QualityCategory.Good,
            maxQuality = QualityCategory.Masterwork,
            minHitPointsPct = 0.25f,
            maxHitPointsPct = 0.90f,
            keepStockCount = 35
        };
        var clone = SMHopperClipboard.CloneConfig(src);
        Check(clone != src && clone.absorbRadius == 4 && !clone.disallowTainted && !clone.disallowBiocoded &&
              clone.minQuality == QualityCategory.Good && clone.maxQuality == QualityCategory.Masterwork &&
              Math.Abs(clone.minHitPointsPct - 0.25f) < 0.001f && Math.Abs(clone.maxHitPointsPct - 0.90f) < 0.001f &&
              clone.keepStockCount == 35, "hopper config clone parity");
        src.absorbRadius = 0;
        Check(clone.absorbRadius == 4, "clone isolated from source");

        // 5. Built-in core terminal interface & unified hub types
        Check(typeof(ISMTerminal).IsAssignableFrom(typeof(Building_SMStorageUnit)), "core implements ISMTerminal");
        Check(typeof(Building_SMStorageUnit).IsAssignableFrom(typeof(Building_SMGravPort)), "gravport inherits core");
        Check(typeof(SMScrollableWindow).IsAssignableFrom(typeof(Dialog_SMControlHub)), "control hub is scrollable window");

        // 6. Settings favorites Scribe roundtrip & legacy defaults
        var settings = new StorageMechanismSettings();
        Check(!settings.IsFavorite("Silver"), "not favorite initially");
        Check(settings.ToggleFavorite("Silver") && settings.IsFavorite("Silver"), "pin Silver");
        Check(settings.ToggleFavorite("ComponentIndustrial") && settings.favoriteDefs.Count == 2, "pin ComponentIndustrial");
        Check(!settings.ToggleFavorite("Silver") && !settings.IsFavorite("Silver") && settings.favoriteDefs.Count == 1, "unpin Silver");
        string path = Path.GetFullPath(Path.Combine("_dev", "scratch", "fav-" + Guid.NewGuid().ToString("N") + ".xml"));
        try
        {
            Scribe.saver.InitSaving(path, "mod");
            settings.ExposeData();
            Scribe.saver.FinalizeSaving();
            var restored = new StorageMechanismSettings();
            Scribe.loader.InitLoading(path);
            restored.ExposeData();
            Scribe.loader.FinalizeLoading();
            Check(restored.IsFavorite("ComponentIndustrial") && !restored.IsFavorite("Silver"), "favorites roundtrip");
            File.WriteAllText(path, "<mod><slotMultiplier>1</slotMultiplier></mod>");
            var legacy = new StorageMechanismSettings();
            Scribe.loader.InitLoading(path);
            legacy.ExposeData();
            Scribe.loader.FinalizeLoading();
            Check(legacy.favoriteDefs != null && legacy.favoriteDefs.Count == 0, "legacy defaults empty favorites");
        }
        finally { if (File.Exists(path)) File.Delete(path); }

        // 7. Inventory sort mode keys
        for (int i = 0; i < 5; i++)
        {
            string key = Dialog_SMInventory.GetSortKey((SMInventorySortMode)i);
            Check(!string.IsNullOrEmpty(key) && key.StartsWith("SM_Sort"), "sort key " + i);
        }

        // 8. v1.6.1 GravPort A+B balance, supercap exclusion, rotatable standing cell & deposit types
        Check(SMResilienceLogic.HasSupercapacitor(true, 3, false), "land T3 core has supercap");
        Check(!SMResilienceLogic.HasSupercapacitor(true, 3, true), "shipboard GravPort has no 8h supercap");
        Check(SMTerminalRoutingLogic.ResolvePathEndMode(SMTerminalKind.BulkheadPort, true) == Verse.AI.PathEndMode.InteractionCell, "rotatable GravPort uses InteractionCell");
        Check(SMTerminalRoutingLogic.ResolvePathEndMode(SMTerminalKind.BulkheadPort, false) == Verse.AI.PathEndMode.Touch, "legacy BulkheadPort uses Touch");
        Check(typeof(PlaceWorker).IsAssignableFrom(typeof(PlaceWorker_SMGravPortInterior)), "PlaceWorker_SMGravPortInterior registered");
        Check(typeof(WorkGiver_Scanner).IsAssignableFrom(typeof(WorkGiver_SMGravPortDeposit)), "WorkGiver_SMGravPortDeposit registered");
        Check(typeof(Verse.AI.JobDriver).IsAssignableFrom(typeof(JobDriver_SMDepositToGravPort)), "JobDriver_SMDepositToGravPort registered");
    }
}
