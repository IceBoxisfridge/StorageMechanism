using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using RimWorld;
using StorageMechanism;
using Verse;

internal static class TestSM190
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
        try { Run(); Console.WriteLine("TEST_SM190_PASS checks=" + checks); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        // 1. Tier scaling for effective skill and work speed
        Check(SMCraftTerminalLogic.GetEffectiveSkill(1) == 10, "T1 skill 10");
        Check(SMCraftTerminalLogic.GetEffectiveSkill(3) == 10, "T3 skill 10");
        Check(SMCraftTerminalLogic.GetEffectiveSkill(4) == 12, "T4 skill 12");
        Check(SMCraftTerminalLogic.GetEffectiveSkill(5) == 14, "T5 skill 14");
        Check(SMCraftTerminalLogic.GetEffectiveSkill(6) == 16, "T6 skill 16");
        Check(Math.Abs(SMCraftTerminalLogic.GetWorkSpeedFactor(3) - 0.75f) < 0.001f, "T3 speed 75%");
        Check(Math.Abs(SMCraftTerminalLogic.GetWorkSpeedFactor(4) - 0.90f) < 0.001f, "T4 speed 90%");
        Check(Math.Abs(SMCraftTerminalLogic.GetWorkSpeedFactor(5) - 1.05f) < 0.001f, "T5 speed 105%");
        Check(Math.Abs(SMCraftTerminalLogic.GetWorkSpeedFactor(6) - 1.20f) < 0.001f, "T6 speed 120%");

        // 2. Quality cap strictly <= Excellent across all tiers and edge rolls
        foreach (int skill in new[] { 10, 12, 14, 16 })
        {
            foreach (float roll in new[] { 0.0f, 0.05f, 0.25f, 0.50f, 0.85f, 1.0f })
            {
                QualityCategory q = SMCraftTerminalLogic.RollQuality(skill, roll);
                Check(q >= QualityCategory.Normal && q <= QualityCategory.Excellent, "quality bounded Normal..Excellent");
            }
        }
        Check(SMCraftTerminalLogic.RollQuality(10, 0.0f) == QualityCategory.Excellent, "best roll hits Excellent");
        Check(SMCraftTerminalLogic.RollQuality(10, 0.99f) == QualityCategory.Normal, "worst roll hits Normal");

        // 3. Recipe support checks (including minifiable building vs non-minifiable)
        Check(!SMCraftTerminalLogic.IsRecipeSupported(null, 10, out string rNull) && rNull == "SM_CraftSkipUnsupported", "null recipe rejected");
        var emptyRecipe = new RecipeDef();
        Check(!SMCraftTerminalLogic.IsRecipeSupported(emptyRecipe, 10, out string rEmpty) && rEmpty == "SM_CraftSkipUnsupported", "no-product recipe rejected");

        var itemDef = new ThingDef { defName = "Steel", category = ThingCategory.Item };
        var goodRecipe = new RecipeDef
        {
            products = new List<ThingDefCountClass> { new ThingDefCountClass(itemDef, 5) },
            skillRequirements = new List<SkillRequirement> { new SkillRequirement { minLevel = 12 } }
        };
        Check(!SMCraftTerminalLogic.IsRecipeSupported(goodRecipe, 10, out string rSkill) && rSkill == "SM_CraftSkipSkill", "skill 12 rejected at T3");
        Check(SMCraftTerminalLogic.IsRecipeSupported(goodRecipe, 12, out string rOk) && rOk == null, "skill 12 accepted at T4");

        var unminifiableBldg = new ThingDef { defName = "SolidWall", category = ThingCategory.Building };
        var unminRecipe = new RecipeDef { products = new List<ThingDefCountClass> { new ThingDefCountClass(unminifiableBldg, 1) } };
        Check(!SMCraftTerminalLogic.IsRecipeSupported(unminRecipe, 16, out string rUnmin) && rUnmin == "SM_CraftSkipUnsupported", "unminifiable building rejected");

        // 3b. P0-04 Fixed ingredient exemption & P1-07 Nutrition float precision
        Check(SMCraftTerminalLogic.IsIngredientDefAllowed(true, true, false, false), "fixed ingredient bypasses adjustable bill filter");
        Check(!SMCraftTerminalLogic.IsIngredientDefAllowed(false, true, true, true), "fixed ingredient still obeys own slot filter");
        Check(!SMCraftTerminalLogic.IsIngredientDefAllowed(true, false, false, true), "non-fixed obeys bill filter");
        Check(SMCraftTerminalLogic.IsIngredientDefAllowed(true, false, true, true), "non-fixed allowed when both pass");
        float remAfter33Rice = 2.0f - 33 * 0.05f; // float error -> 0.3500000238f -> /0.05f = 7.0000004768f
        Check(SMCraftTerminalLogic.ComputeMixedTakeCount(remAfter33Rice, 0.05f, 100) == 7, "mixed nutrition takes exact 7 not 8");
        Check(SMCraftTerminalLogic.ComputeMixedTakeCount(0.00005f, 0.05f, 100) == 0, "epsilon remaining takes 0");

        // 4. Preferred facing direction toward linked workbench
        Check(SMCraftTerminalLogic.PreferredFacingToward(new IntVec3(10, 0, 10), new IntVec3(10, 0, 11)) == Rot4.North, "face North");
        Check(SMCraftTerminalLogic.PreferredFacingToward(new IntVec3(10, 0, 10), new IntVec3(10, 0, 9)) == Rot4.South, "face South");
        Check(SMCraftTerminalLogic.PreferredFacingToward(new IntVec3(10, 0, 10), new IntVec3(11, 0, 10)) == Rot4.East, "face East");
        Check(SMCraftTerminalLogic.PreferredFacingToward(new IntVec3(10, 0, 10), new IntVec3(9, 0, 10)) == Rot4.West, "face West");

        // 5. Type registrations (IThingHolder, PlaceWorker, Harmony patch)
        Check(typeof(IThingHolder).IsAssignableFrom(typeof(Building_SMCraftTerminal)), "CraftTerminal implements IThingHolder");
        Check(typeof(PlaceWorker).IsAssignableFrom(typeof(PlaceWorker_SMCraftTerminal)), "PlaceWorker_SMCraftTerminal registered");
        var skipPatch = typeof(Building_SMCraftTerminal).Assembly.GetType("StorageMechanism.Patch_DoBillSkipAutoCraftedBench", false);
        Check(skipPatch != null, "Patch_DoBillSkipAutoCraftedBench registered");

        // 6. Fabrication Mainframe Server scaling, power, heat, thermal hysteresis, and Masterwork/Legendary rolls
        Check(SMCraftServerLogic.ComputePowerWatts(1, 0, 0) == 600f, "Lv.1 idle 600W");
        Check(SMCraftServerLogic.ComputePowerWatts(4, 10, 10) > 7000f, "Lv.4 10 active terminals >7kW");
        float heat4 = SMCraftServerLogic.ComputeHeatPerSecond(4, 4);
        float heat5 = SMCraftServerLogic.ComputeHeatPerSecond(4, 5);
        Check(heat5 > heat4 * 1.3f, "cluster heat penalty above 4 active terminals");
        Check(!SMCraftServerLogic.UpdateThermalShutdown(false, 74f), "74C does not trip");
        Check(SMCraftServerLogic.UpdateThermalShutdown(false, 75f), "75C trips overheat");
        Check(SMCraftServerLogic.UpdateThermalShutdown(true, 65f), "65C stays tripped (hysteresis)");
        Check(!SMCraftServerLogic.UpdateThermalShutdown(true, 60f), "60C recovers from overheat");
        Check(Math.Abs(SMCraftServerLogic.ComputeThermalFactor(false, 20f) - 1f) < 0.001f, "20C full clock");
        Check(Math.Abs(SMCraftServerLogic.ComputeThermalFactor(false, 70f) - 0.5f) < 0.001f, "70C 50% throttle");
        Check(SMCraftServerLogic.ComputeThermalFactor(true, 65f) == 0f, "shutdown gives 0 clock");

        Check(SMCraftServerLogic.RollQualityWithServer(12, 1, 1f, 0.01f) == QualityCategory.Masterwork, "Lv.1 unlocks Masterwork");
        Check(SMCraftServerLogic.GetMaxQualityForServer(1, 1f) == QualityCategory.Masterwork, "Lv.1 max Masterwork");
        Check(SMCraftServerLogic.RollQualityWithServer(14, 2, 1f, 0.005f) == QualityCategory.Legendary, "Lv.2 unlocks Legendary");
        Check(SMCraftServerLogic.RollQualityWithServer(18, 4, 1f, 0.05f) == QualityCategory.Legendary, "Lv.4 10% Legendary");
        Check(SMCraftServerLogic.RollQualityWithServer(18, 4, 0f, 0.0f) == QualityCategory.Excellent, "overheated server falls back to Excellent cap");

        var srv = (Building_SMCraftServer)RuntimeHelpers.GetUninitializedObject(typeof(Building_SMCraftServer));
        srv.SetCustomName("  Alpha-Mainframe-01  ");
        Check(srv.CustomName == "Alpha-Mainframe-01", "custom server name trimmed");
        // P0-03 surrogate boundary & XML control char sanitization
        string thirtyOnePlusEmoji = new string('A', 31) + "\uD83D\uDE80" + "Z"; // 31 ASCII + 1 rocket emoji (surrogate pair) + Z
        string sanitized = SMCraftServerLogic.SanitizeServerName(thirtyOnePlusEmoji + "\u0001\u0007");
        Check(sanitized.Length == 33 && char.IsHighSurrogate(sanitized[31]) && char.IsLowSurrogate(sanitized[32]), "surrogate pair kept intact at 32 codepoints");
        string loneSurrogate = "Srv\uD83DTest\u0000\uFFFF";
        Check(SMCraftServerLogic.SanitizeServerName(loneSurrogate) == "SrvTest", "lone surrogate and XML-illegal chars stripped");
        // P1-04 TargetCount quality reachability
        Check(!SMCraftTerminalLogic.IsQualityRangeReachable(new QualityRange(QualityCategory.Masterwork, QualityCategory.Legendary), QualityCategory.Excellent), "Masterwork+ unreachable at Excellent cap");
        Check(SMCraftTerminalLogic.IsQualityRangeReachable(new QualityRange(QualityCategory.Masterwork, QualityCategory.Legendary), QualityCategory.Masterwork), "Masterwork reachable at Lv.1 server");
        Check(SMCraftServerLogic.GetUpgradeCost(4).ComponentSpacer == 16, "Lv.4 upgrade cost defined");

        // 7. P0-04 skill cap at 20 & P2-01 quality monotonicity with Lv.1 server on T6 terminal
        Check(SMCraftTerminalLogic.ClampBillEffectiveSkill(16 + 8) == 20, "T6+Lv4 effective skill clamped to 20");
        Check(SMCraftTerminalLogic.ClampBillEffectiveSkill(16 + 6) == 20, "T6+Lv3 effective skill clamped to 20");
        Check(SMCraftTerminalLogic.ClampBillEffectiveSkill(10 + 2) == 12, "T3+Lv1 effective skill stays 12");
        Check(SMCraftServerLogic.RollQualityWithServer(16, 1, 1f, 0.44f) >= QualityCategory.Excellent, "T6+Lv1 Excellent+ rate >= 45% standalone");
        Check(SMCraftServerLogic.RollQualityWithServer(16, 1, 1f, 0.03f) == QualityCategory.Masterwork, "T6+Lv1 still unlocks 4% Masterwork");

        // 8. P1-09 special product / custom worker recipe rejection
        var customWorkerRecipe = new RecipeDef
        {
            products = new List<ThingDefCountClass> { new ThingDefCountClass(itemDef, 1) },
            workerClass = typeof(RecipeWorkerCounter) // non-RecipeWorker custom type
        };
        Check(!SMCraftTerminalLogic.IsRecipeSupported(customWorkerRecipe, 16, out string rWorker) && rWorker == "SM_CraftSkipUnsupported", "custom workerClass rejected");
        var specialProdRecipe = new RecipeDef
        {
            products = new List<ThingDefCountClass> { new ThingDefCountClass(itemDef, 1) },
            specialProducts = new List<SpecialProductType> { SpecialProductType.Butchery }
        };
        Check(!SMCraftTerminalLogic.IsRecipeSupported(specialProdRecipe, 16, out string rSpecial) && rSpecial == "SM_CraftSkipUnsupported", "specialProducts recipe rejected");

        // 9. P0-05 gravship snapshot tracks craft terminals & P1-11 hotkey migration respects completed flag
        var snap = new SMGravshipSnapshot();
        Check(snap.CraftTerminalIds != null, "gravship snapshot has CraftTerminalIds");
        var hkType = typeof(Building_SMCraftTerminal).Assembly.GetType("StorageMechanism.SMHotkeyMigration", false);
        var shouldMig = hkType?.GetMethod("ShouldMigrate", BindingFlags.NonPublic | BindingFlags.Static);
        Check(shouldMig != null, "SMHotkeyMigration.ShouldMigrate exists");
        Check(!(bool)shouldMig.Invoke(null, new object[] { true, UnityEngine.KeyCode.V, UnityEngine.KeyCode.None }), "completed migration does not re-migrate V/None");
        Check((bool)shouldMig.Invoke(null, new object[] { false, UnityEngine.KeyCode.V, UnityEngine.KeyCode.None }), "unmigrated V/None migrates");

        // 10. Icebox special nutrient paste bridge, hopper check, and FoodUtility patch
        var dispDefPatch = typeof(Building_SMCraftTerminal).Assembly.GetType("StorageMechanism.Patch_NutrientPasteDispensableDef", false);
        Check(dispDefPatch != null, "Patch_NutrientPasteDispensableDef registered");
        var bestFoodPatch = typeof(Building_SMCraftTerminal).Assembly.GetType("StorageMechanism.Patch_BestFoodSourceIceboxPaste", false);
        Check(bestFoodPatch != null, "Patch_BestFoodSourceIceboxPaste registered");
        var pasteBridge = typeof(Building_SMCraftTerminal).Assembly.GetType("StorageMechanism.SMNutrientPasteBridge", false);
        var hopperFn = pasteBridge?.GetMethod("HasEnoughVanillaHopperFeedstock", BindingFlags.Public | BindingFlags.Static);
        Check(hopperFn != null && !(bool)hopperFn.Invoke(null, new object[] { null }), "HasEnoughVanillaHopperFeedstock null-safe");
        var dispensePatch = typeof(Building_SMCraftTerminal).Assembly.GetType("StorageMechanism.Patch_NutrientPasteDispense", false);
        Check(dispensePatch?.GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Static) != null, "Patch_NutrientPasteDispense Postfix upgrades hopper meals");

        // 11. 1x1 Nutrient Synthesizer, 12 Icebox Blind-Box Buffs, Mod API, and Profile/Orders
        Check(SMIceboxBuffRegistry.BuiltInBuffDefNames.Length == 12, "12 built-in Icebox blind-box buffs");
        Check(SMIceboxBuffRegistry.SelectRandomIndex(12, 0.0f) == 0, "buff roll 0 -> index 0");
        Check(SMIceboxBuffRegistry.SelectRandomIndex(12, 0.999f) == 11, "buff roll 0.999 -> index 11");
        Check(StorageMechanismAPI.RegisterIceboxBuff("ExternalMod_CustomBuff"), "API registers extra blind-box buff");
        Check(SMIceboxBuffRegistry.RegisteredCount == 13, "extra blind-box buff counted");

        var dummyMre = new ThingDef { defName = "ExternalMod_TacticalMRE", label = "Tactical MRE", category = ThingCategory.Item, stackLimit = 10 };
        Check(!StorageMechanismAPI.RegisterNutritionRecipe("Ext_NaN", dummyMre, float.NaN, 1), "API rejects NaN nutritionCost");
        Check(!StorageMechanismAPI.RegisterNutritionRecipe("Ext_Inf", dummyMre, float.PositiveInfinity, 1), "API rejects Infinity nutritionCost");
        Check(!StorageMechanismAPI.RegisterNutritionRecipe("Ext_OverStack", dummyMre, 0.5f, 11), "API rejects outputCount > stackLimit");
        Check(StorageMechanismAPI.RegisterNutritionRecipe("Ext_MRE", dummyMre, 0.7f, 1, 360, true, null, 90, "Tactical MRE", "Test MRE"), "API registers external MRE recipe");
        var fetchedMre = SMNutritionRegistry.GetById("Ext_MRE");
        Check(fetchedMre != null && fetchedMre.IsPackagedRation && fetchedMre.OutputDef == dummyMre, "registered MRE retrievable");
        Check(StorageMechanismAPI.UnregisterNutritionRecipe("Ext_MRE"), "API unregisters external MRE recipe");

        var prof = new SMNutritionProfile();
        Check(prof.activeMainRecipeId == SMNutritionProfile.DefaultMainRecipeId, "default main recipe is IceboxPaste");
        prof.AddBatchOrder("SM_NutRec_SurvivalPack", 25);
        prof.SetMaintainTarget("SM_NutRec_SurvivalPack", 40);
        var ord = prof.FindOrder("SM_NutRec_SurvivalPack");
        Check(ord != null && ord.queuedCount == 25 && ord.maintainTarget == 40, "packaged ration queue & maintain target tracked");
        prof.ClearQueued("SM_NutRec_SurvivalPack");
        Check(ord.queuedCount == 0 && ord.maintainTarget == 40, "clearing queue preserves maintain target");
        prof.SetIngredientAllowed("RawRice", false);
        Check(prof.IsIngredientForbiddenByDef("RawRice"), "per-def ingredient blacklist works");
        prof.SetIngredientAllowed("RawRice", true);
        Check(!prof.IsIngredientForbiddenByDef("RawRice"), "per-def ingredient un-blacklist works");

        var synthFoodPatch = typeof(Building_SMCraftTerminal).Assembly.GetType("StorageMechanism.Patch_GetFoodFromSynthesizer", false);
        Check(synthFoodPatch != null, "Patch_GetFoodFromSynthesizer registered");
        Check(typeof(Building_SMNutrientSynthesizer).IsSubclassOf(typeof(Building)), "Building_SMNutrientSynthesizer registered");

        // 12. Mines 2.0 & Rimefeller soft compat bridge helpers
        Check(Compat_MinesAndRimefeller.IsRimefellerAutomatableDef(new ThingDef { defName = "ResourceConsole" }), "ResourceConsole recognized");
        Check(Compat_MinesAndRimefeller.IsRimefellerAutomatableDef(new ThingDef { defName = "Autoclave" }), "Autoclave recognized");
        Check(Compat_MinesAndRimefeller.IsRimefellerAutomatableDef(new ThingDef { defName = "OilWell" }), "OilWell recognized");
        Check(Compat_MinesAndRimefeller.IsRimefellerAutomatableDef(new ThingDef { defName = "DeepOilWell" }), "DeepOilWell recognized");
        Check(Compat_MinesAndRimefeller.IsRimefellerAutomatableDef(new ThingDef { defName = "ChemfuelSiphon" }), "ChemfuelSiphon recognized");
        Check(!Compat_MinesAndRimefeller.IsRimefellerAutomatableDef(new ThingDef { defName = "Wall" }), "non-Rimefeller def rejected");
        var rfBay = (Building)RuntimeHelpers.GetUninitializedObject(typeof(Building_Storage));
        rfBay.def = new ThingDef { defName = "RefineryLoadingBay" };
        Check(Compat_MinesAndRimefeller.IsRimefellerOutputBay(rfBay), "RefineryLoadingBay recognized as output bay");
        Check(!SMForeignStorageDetector.IsForeignStorageBuilding(rfBay), "RefineryLoadingBay exempt from foreign storage block");
        var rfSiphon = (Building)RuntimeHelpers.GetUninitializedObject(typeof(Building_Storage));
        rfSiphon.def = new ThingDef { defName = "ChemfuelSiphon" };
        Check(!Compat_MinesAndRimefeller.IsRimefellerOutputBay(rfSiphon), "ChemfuelSiphon NOT treated as output bay");
        Check(SMForeignStorageDetector.IsForeignStorageBuilding(rfSiphon), "ChemfuelSiphon protected from hopper reabsorb");

        // 13. Rich multi-token inventory search (label + defName + stuff + category + negation + hp + locked)
        var invInputType = typeof(Building_SMCraftTerminal).Assembly.GetType("StorageMechanism.SMInventoryInput", false);
        var matchRich4 = invInputType?.GetMethod("MatchesRich", BindingFlags.NonPublic | BindingFlags.Static, null,
            new[] { typeof(Thing), typeof(string), typeof(ThingDef), typeof(string) }, null);
        var matchRich5 = invInputType?.GetMethod("MatchesRich", BindingFlags.NonPublic | BindingFlags.Static, null,
            new[] { typeof(Thing), typeof(string), typeof(ThingDef), typeof(string), typeof(bool) }, null);
        Check(matchRich4 != null && matchRich5 != null, "SMInventoryInput.MatchesRich overloads exist");
        var armorDef = new ThingDef { defName = "Apparel_PowerArmor", label = "marine armor", useHitPoints = true };
        Check((bool)matchRich4.Invoke(null, new object[] { null, "Plasteel Marine Armor (Legendary)", armorDef, "Plasteel Legendary" }), "multi-token AND search matches");
        Check(!(bool)matchRich4.Invoke(null, new object[] { null, "Plasteel Marine Armor (Legendary)", armorDef, "Plasteel Poor" }), "multi-token AND search rejects partial mismatch");
        Check((bool)matchRich5.Invoke(null, new object[] { null, "Plasteel Marine Armor (Legendary)", armorDef, "Plasteel -Poor", false }), "negation token keeps non-matching item");
        Check(!(bool)matchRich5.Invoke(null, new object[] { null, "Plasteel Marine Armor (Legendary)", armorDef, "Plasteel -Legendary", false }), "negation token excludes matching item");
        Check((bool)matchRich5.Invoke(null, new object[] { null, "Plasteel Marine Armor (Legendary)", armorDef, "locked", true }), "locked token matches locked item");
        Check(!(bool)matchRich5.Invoke(null, new object[] { null, "Plasteel Marine Armor (Legendary)", armorDef, "已鎖定", false }), "已鎖定 token rejects unlocked item");

        // 14. v1.9.1 stability fixes: ration expedition calculator, maintain target clearing, StaticConstructorOnStartup materials
        int packTarget = SMNutritionProfile.ComputeRationTargetForExpedition(0.90f, 1, 5, 4, 1.15f);
        int pemTarget = SMNutritionProfile.ComputeRationTargetForExpedition(0.05f, 16, 5, 4, 1.15f);
        Check(packTarget >= 40 && packTarget <= 50, "survival pack 5x4d expedition target ~46");
        Check(pemTarget >= 800 && pemTarget % 16 == 0, "pemmican 5x4d expedition target scales 18x and aligns to batch 16");
        Check(Math.Abs(packTarget * 0.90f - pemTarget * 0.05f) < 2.5f, "pack and pemmican expedition presets deliver matching total nutrition");
        var clearProf = new SMNutritionProfile();
        clearProf.SetMaintainTarget("SM_NutRec_SurvivalPack", 40);
        clearProf.SetMaintainTarget("SM_NutRec_Pemmican", 800);
        Check(clearProf.ClearAllMaintainTargets() == 2, "ClearAllMaintainTargets clears 2 targets");
        Check(clearProf.FindOrder("SM_NutRec_SurvivalPack").maintainTarget == 0, "SurvivalPack maintain cleared to 0");
        var barMatsType = typeof(Building_SMCraftTerminal).Assembly.GetType("StorageMechanism.SMBarMaterials", false);
        Check(barMatsType != null && barMatsType.IsDefined(typeof(StaticConstructorOnStartup), false), "SMBarMaterials has [StaticConstructorOnStartup]");

        // 15. Surgery / Operations tab void-pool ingredient sensing patches & representative slot matching
        var surgeryHelper = typeof(Building_SMCraftTerminal).Assembly.GetType("StorageMechanism.SMSurgeryMenuHelper", false);
        var surgeryPatches = typeof(Building_SMCraftTerminal).Assembly.GetType("StorageMechanism.SMSurgeryMenuPatches", false);
        Check(surgeryHelper != null && surgeryPatches != null, "surgery menu void-pool patch types registered");
        var repMethod = surgeryHelper?.GetMethod("GetRepresentativeMissingDef", BindingFlags.Public | BindingFlags.Static);
        var mvStat = new StatDef { defName = "MarketValue" };
        var medCheap = new ThingDef { defName = "TestMedCheap", statBases = new List<StatModifier> { new StatModifier { stat = mvStat, value = 10f } } };
        var medExp = new ThingDef { defName = "TestMedExp", statBases = new List<StatModifier> { new StatModifier { stat = mvStat, value = 50f } } };
        var slotFilter = new ThingFilter();
        slotFilter.SetAllow(medExp, true);
        slotFilter.SetAllow(medCheap, true);
        var ic = new IngredientCount { filter = slotFilter };
        var dummyRecipe = new RecipeDef { fixedIngredientFilter = slotFilter };
        Check(ReferenceEquals(repMethod?.Invoke(null, new object[] { dummyRecipe, ic }), medCheap), "representative missing def picks cheapest allowed def");
    }
}
