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

        // 16. Nutrition chip 50% routine feed trigger, IceboxPaste priority, and main-meal stock locking
        var awakeAt49 = new SMNutritionEvalInput
        {
            NowTick = 10000,
            LastFeedTick = -1,
            DailyFeedsUsed = 0,
            DailyFeedCap = 12,
            ReadinessMode = SMReadinessMode.Normal,
            FoodPercentage = 0.49f,
            NutritionWanted = 0.45f,
            RoutineTriggerFoodPct = 0.50f
        };
        Check(SMNutritionChipLogic.EvaluateTrigger(awakeAt49) == SMNutritionTriggerMode.RoutineFeed, "awake pawn at 49% triggers RoutineFeed");
        awakeAt49.FoodPercentage = 0.55f;
        Check(SMNutritionChipLogic.EvaluateTrigger(awakeAt49) == SMNutritionTriggerMode.None, "awake pawn at 55% does not trigger at 50% threshold");
        awakeAt49.RoutineTriggerFoodPct = 0.65f;
        Check(SMNutritionChipLogic.EvaluateTrigger(awakeAt49) == SMNutritionTriggerMode.RoutineFeed, "custom 65% threshold triggers at 55%");
        awakeAt49.FoodPercentage = 0.12f;
        Check(SMNutritionChipLogic.EvaluateTrigger(awakeAt49) == SMNutritionTriggerMode.UrgentStarvation, "starving pawn at 12% still classifies as UrgentStarvation");
        Check(Math.Abs(SMNutritionChipLogic.ClampRoutineTriggerPct(float.NaN) - 0.50f) < 0.001f, "NaN nutrition trigger clamps to 50%");

        var defRaw = new ThingDef { defName = "RawRice", ingestible = new IngestibleProperties { preferability = FoodPreferability.RawBad } };
        var defSimple = new ThingDef { defName = "MealSimple", ingestible = new IngestibleProperties { preferability = FoodPreferability.MealSimple } };
        var defFine = new ThingDef { defName = "MealFine", ingestible = new IngestibleProperties { preferability = FoodPreferability.MealFine } };
        var defLavish = new ThingDef { defName = "MealLavish", ingestible = new IngestibleProperties { preferability = FoodPreferability.MealLavish } };
        var defIcebox = new ThingDef { defName = "SM_IceboxNutrientPaste", ingestible = new IngestibleProperties { preferability = FoodPreferability.MealFine } };
        Check(SMNutritionFoodChoiceLogic.ShouldPreferSynthesizer(defRaw, defIcebox, defIcebox), "synthesizer IceboxPaste beats raw food in vault");
        Check(SMNutritionFoodChoiceLogic.ShouldPreferSynthesizer(defSimple, defIcebox, defIcebox), "synthesizer IceboxPaste beats MealSimple");
        Check(SMNutritionFoodChoiceLogic.ShouldPreferSynthesizer(defFine, defIcebox, defIcebox), "synthesizer IceboxPaste beats ordinary MealFine");
        Check(!SMNutritionFoodChoiceLogic.ShouldPreferSynthesizer(defLavish, defIcebox, defIcebox), "synthesizer IceboxPaste yields to MealLavish");
        Check(!SMNutritionFoodChoiceLogic.ShouldPreferSynthesizer(defIcebox, defIcebox, defIcebox), "stocked vault IceboxPaste stays on closer terminal");
        Check(SMNutritionFoodChoiceLogic.ScoreVaultFoodBonus(defIcebox, defIcebox) > 0f && SMNutritionFoodChoiceLogic.ScoreVaultFoodBonus(defFine, defIcebox) == 0f, "vault score bonus favors IceboxPaste over MealFine");
        var lockProf = new SMNutritionProfile();
        lockProf.SetMaintainTarget("SM_NutRec_IceboxPaste", 15);
        Check(lockProf.showProductionNotice && lockProf.FindOrder("SM_NutRec_IceboxPaste")?.maintainTarget == 15, "main meal IceboxPaste supports demand lock & notice defaults ON");

        // 17. Verified autonomous worktable compat (DMS_AutoConstructor) & Core-vs-Server thermal equilibrium
        var defAutoCtor = new ThingDef { defName = "DMS_AutoConstructorSmall", thingClass = typeof(Building_WorkTableAutonomous) };
        var defUnknownAuto = new ThingDef { defName = "Mod_UnknownAutoBench", thingClass = typeof(Building_WorkTableAutonomous) };
        var defGestator = new ThingDef { defName = "MechGestator", thingClass = typeof(Building_MechGestator) };
        Check(SMCraftTerminalLogic.IsSupportedWorkTableDef(defAutoCtor), "verified DMS_AutoConstructorSmall is supported");
        Check(!SMCraftTerminalLogic.IsSupportedWorkTableDef(defUnknownAuto), "unverified third-party Building_WorkTableAutonomous stays excluded");
        Check(!SMCraftTerminalLogic.IsSupportedWorkTableDef(defGestator), "Building_MechGestator stays excluded");
        // Same-tier core cooling/sec (2 * ComputeCoolingEnergy per 0.5s tick) balances same-tier server heat/sec
        float t3CoolPerSec = SMCryoCoolingLogic.ComputeCoolingEnergy(3, false, 20f, 500) * 2f;
        float lv1Heat4 = SMCraftServerLogic.ComputeHeatPerSecond(1, 4);
        float t6CoolPerSec = SMCryoCoolingLogic.ComputeCoolingEnergy(6, false, 20f, 5000) * 2f;
        float lv4Heat8 = SMCraftServerLogic.ComputeHeatPerSecond(4, 8);
        float lv4Heat16 = SMCraftServerLogic.ComputeHeatPerSecond(4, 16);
        Check(t3CoolPerSec > lv1Heat4, "T3 core cooling balances Lv.1 server with 4 active terminals");
        Check(t6CoolPerSec > lv4Heat8, "T6 core cooling balances Lv.4 server with 8 active terminals");
        Check(lv4Heat16 > t6CoolPerSec, "16-terminal mega cluster still exceeds single T6 core cooling");

        // 18. GPT-6.3 P0/P1 audit regression checks: P0-01 feedstock loop guard & P0-02 child BodySize overdose guard
        var defPemmican = new ThingDef { defName = "Pemmican", ingestible = new IngestibleProperties { foodType = FoodTypeFlags.Processed, preferability = FoodPreferability.MealSimple } };
        var defMeal = new ThingDef { defName = "MealFine", ingestible = new IngestibleProperties { foodType = FoodTypeFlags.Meal, preferability = FoodPreferability.MealFine } };
        Check(!SMNutritionProfile.IsRawFeedstockDef(defPemmican), "P0-01: processed Pemmican rejected as synthesizer feedstock");
        Check(!SMNutritionProfile.IsRawFeedstockDef(defMeal), "P0-01: cooked Meal rejected as synthesizer feedstock");
        float childGoJuiceDelta = SMAutonomicChipLogic.ComputeProjectedOverdoseDelta(0.35f, 0.005f, 0.35f, 0.20f, false);
        Check(!SMAutonomicChipLogic.IsOverdoseSafe(0.20f, childGoJuiceDelta, false), "P0-02: child BodySize 0.35 GoJuice blocked before lethal overdose");
        float invalidBodyDelta = SMAutonomicChipLogic.ComputeProjectedOverdoseDelta(0.20f, 0f, 0f, 0f, false);
        Check(!SMAutonomicChipLogic.IsOverdoseSafe(0f, invalidBodyDelta, true), "P0-02: invalid BodySize<=0 fail-closed blocked");
        float adultFreshGoJuice = SMAutonomicChipLogic.ComputeProjectedOverdoseDelta(0.35f, 0.005f, 1.0f, 0f, false);
        Check(SMAutonomicChipLogic.IsOverdoseSafe(0f, adultFreshGoJuice, false), "P0-02: healthy adult at 0 overdose still allowed GoJuice");
        float adultMidOdGoJuice = SMAutonomicChipLogic.ComputeProjectedOverdoseDelta(0.35f, 0.005f, 1.0f, 0.20f, false);
        Check(!SMAutonomicChipLogic.IsOverdoseSafe(0.20f, adultMidOdGoJuice, false), "P0-02: adult with existing overdose blocked from largeOverdoseChance drug");
        CheckStockAccess();
        CheckAnomalyHooks();
        CheckShelfDemand();
        CheckV211CartAndBugfixes();
    }

    static void CheckV211CartAndBugfixes()
    {
        // Cart & Stepper pure logic
        Check(SMInventoryCartLogic.ComputeStepDelta(1, 1) == 1, "stepper base delta 1");
        Check(SMInventoryCartLogic.ComputeStepDelta(1, 10) == 10, "stepper shift delta 10");
        Check(SMInventoryCartLogic.ComputeStepDelta(1, 100) == 100, "stepper ctrl delta 100");
        Check(SMInventoryCartLogic.ClampCartQuantity(5, 100, 30) == 30, "cart clamps to maxAvailable");
        Check(SMInventoryCartLogic.ClampCartQuantity(5, -20, 30) == 0, "cart clamps floor to 0");
        Check(SMInventoryCartLogic.ComputeBigStepUp(0, 75, 200, false) == 75, ">> adds 1 stack");
        Check(SMInventoryCartLogic.ComputeBigStepUp(75, 75, 200, false) == 150, ">> adds 2nd stack");
        Check(SMInventoryCartLogic.ComputeBigStepUp(75, 75, 200, true) == 200, "Shift+>> jumps to max");
        Check(SMInventoryCartLogic.ComputeBigStepUp(0, 1, 4, false) == 4, ">> on stackLimit=1 selects all");
        Check(SMInventoryCartLogic.ComputeBigStepDown(150, 75, false) == 75, "<< subtracts 1 stack");
        Check(SMInventoryCartLogic.ComputeBigStepDown(150, 75, true) == 0, "Shift+<< clears to 0");
        Check(SMInventoryCartLogic.ComputeBigStepDown(4, 1, false) == 0, "<< on stackLimit=1 clears to 0");
        Check(SMInventoryCartLogic.MatchesQualityThreshold(-1, -1), "All quality includes non-quality items");
        Check(!SMInventoryCartLogic.MatchesQualityThreshold(-1, (int)QualityCategory.Good), "Good+ excludes non-quality items");
        Check(!SMInventoryCartLogic.MatchesQualityThreshold((int)QualityCategory.Normal, (int)QualityCategory.Good), "Good+ excludes Normal");
        Check(SMInventoryCartLogic.MatchesQualityThreshold((int)QualityCategory.Good, (int)QualityCategory.Good), "Good+ includes Good");
        Check(SMInventoryCartLogic.MatchesQualityThreshold((int)QualityCategory.Legendary, (int)QualityCategory.Masterwork), "Masterwork+ includes Legendary");

        // P2-04 Gravship conservation verifies CraftTerminalIds separately from MissingPods
        var gLaunch = new SMGravshipSnapshot { ItemCount = 0 };
        gLaunch.CraftTerminalIds.Add(9001);
        var gLandMissing = new SMGravshipSnapshot { ItemCount = 0 };
        var gLandOk = new SMGravshipSnapshot { ItemCount = 0 };
        gLandOk.CraftTerminalIds.Add(9001);
        var gMissRes = SMGravshipConservationLogic.Verify(gLaunch, gLandMissing);
        Check(!gMissRes.Conserved && gMissRes.MissingPods == 0 && gMissRes.MissingCraftTerminals == 1, "missing CraftTerminal reported separately from MissingPods");
        Check(SMGravshipConservationLogic.Verify(gLaunch, gLandOk).Conserved, "matching CraftTerminal preserves conservation");

        // P1-08 Self-closing <allowedDefs /> recognized and truncated/malformed XML rejected
        Check(SMDefaultIntakePreset.ParsePresetXml("<smIntakeFilter><allowedDefs /></smIntakeFilter>").HasAnyRule, "self-closing <allowedDefs /> parsed as explicit rule");
        Check(SMDefaultIntakePreset.ParsePresetXml("<smIntakeFilter><allowedDefs/></smIntakeFilter>").HasAnyRule, "compact <allowedDefs/> parsed as explicit rule");
        Check(!SMDefaultIntakePreset.ParsePresetXml("<smIntakeFilter><disallowedSpecialFilters><li>AllowRotten</li></disallowedSpecialFilters><allowedDefs><li>Steel</li></smIntakeFilter>").HasAnyRule, "truncated <allowedDefs> rejected as malformed");
        Check(!SMDefaultIntakePreset.ParsePresetXml("<smIntakeFilter><allowedDefs/></smIntakeFilter><extra/>").HasAnyRule, "multiple root elements rejected as malformed");

        // P1-09 SupplyCrate first-run retry delay honors NextDueTick even when LastDeliveredTick == -1
        Check(!SMSupplyCrateScheduleLogic.ShouldDeliverNow(null, -1, 20000, true, 1, 10000), "first-run retry delay blocks before NextDueTick");
        Check(SMSupplyCrateScheduleLogic.ShouldDeliverNow(null, -1, 20000, true, 1, 20000), "first-run retry delay delivers at NextDueTick");
        Check(SMSupplyCrateScheduleLogic.ShouldDeliverNow(null, -1, -1, true, 1, 500), "brand-new crate delivers immediately");

        // P1-11 & P1-05 DoBill partial-cap redistribution coalesces duplicate Thing references
        var doBillType = typeof(Building_SMCraftTerminal).Assembly.GetType("StorageMechanism.SMDoBillPatches", true);
        var redist = AccessTools.Method(doBillType, "TryRedistributeCappedChosen");
        var checkCaps = AccessTools.Method(doBillType, "CheckPartialCaps");
        Check(redist != null && checkCaps != null, "SMDoBillPatches cap redistribution methods exist");
        var silverDef = new ThingDef { defName = "Silver", stackLimit = 500 };
        var s1 = (Thing)RuntimeHelpers.GetUninitializedObject(typeof(Thing));
        var s2 = (Thing)RuntimeHelpers.GetUninitializedObject(typeof(Thing));
        s1.def = silverDef; s1.stackCount = 10; s1.thingIDNumber = 1001;
        s2.def = silverDef; s2.stackCount = 10; s2.thingIDNumber = 1002;
        var chosen = new List<ThingCount> { new ThingCount(s1, 5), new ThingCount(s2, 1) };
        var combined = new List<Thing> { s1, s2 };
        var caps = new Dictionary<Thing, int> { { s1, 3 }, { s2, 3 } };
        Check((bool)redist.Invoke(null, new object[] { chosen, combined, caps, null }), "partial caps redistribute 5+1 across 3+3");
        Check(chosen.Count == 2 && chosen[0].Count == 3 && chosen[1].Count == 3, "redistributed counts coalesced to 3 + 3 with zero duplicate stack refs");
        object[] capArgs = { chosen, caps, null };
        Check((bool)checkCaps.Invoke(null, capArgs), "redistributed selection passes CheckPartialCaps");
    }

    static void CheckStockAccess()
    {
        var stock = typeof(Building_SMCraftTerminal).Assembly.GetType("StorageMechanism.SMStockAccess", true);
        var count = AccessTools.Method(stock, "TransferCount", new[] { typeof(int), typeof(int), typeof(int), typeof(int) });
        Check(count != null && count.ReturnType == typeof(int), "stock transfer count signature");
        int Transfer(int missing, int available, int surplus, int limit)
            => (int)count.Invoke(null, new object[] { missing, available, surplus, limit });

        Check(Transfer(5 - 3, 20, 15, 5) == 2, "refill only the missing two units");
        Check(Transfer(5 - 7, 20, 15, 5) == 0, "overstocked shelf pulls nothing");
        Check(Transfer(5, 1, 20, 5) == 1, "last available unit");
        Check(Transfer(5, 20, 2, 5) == 2, "respect protected stock");
        Check(Transfer(100, 200, 150, 75) == 75, "limit transfer to one stack");
        Check(Transfer(0, 1, 1, 1) == 0 && Transfer(1, 0, 1, 1) == 0, "no demand or no stock");
        Check(Transfer(1, 1, 0, 1) == 0 && Transfer(1, 1, 1, 0) == 0, "no surplus or no capacity");
        Check(Transfer(1, -1, 1, 1) == 0 && Transfer(1, 1, -1, 1) == 0 &&
            Transfer(1, 1, 1, int.MinValue) == 0, "negative inputs cannot generate a transfer");
        Check(Transfer(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue) == int.MaxValue, "no overflow");

        var query = AccessTools.Method(stock, "Count", new[] { typeof(Map), typeof(Pawn), typeof(ThingFilter), typeof(ThingDef), typeof(int) });
        var find = AccessTools.Method(stock, "Find", new[] { typeof(Map), typeof(Pawn), typeof(ThingFilter), typeof(ThingDef),
            typeof(Thing).MakeByRefType(), typeof(ISMTerminal).MakeByRefType(), typeof(int).MakeByRefType() });
        Check(query != null && find != null, "stock availability and lookup signatures");
        Check((int)query.Invoke(null, new object[] { null, null, null, null, 5 }) == 0, "no map means zero available");
        object[] args = { null, null, null, null, null, null, 0 };
        Check(!(bool)find.Invoke(null, args) && args[4] == null && args[5] == null && (int)args[6] == 0,
            "no map means no stack or terminal");
    }

    static int testTick;
    static bool FakeTick(ref int __result) { __result = testTick; return false; }

    static void CheckShelfDemand()
    {
        var pool = new MapComponent_StoragePool(null);
        var type = pool.GetType();
        var harmony = new Harmony("local.sm190.shelf");
        harmony.Patch(AccessTools.Method(type, "NowTick"), prefix: new HarmonyMethod(typeof(TestSM190), nameof(FakeTick)));
        var shelf = (Building_Storage)RuntimeHelpers.GetUninitializedObject(typeof(Building_Storage));
        var requests = (Dictionary<ThingDef, int>)AccessTools.Field(type, "shelfRequests").GetValue(pool);
        var note = AccessTools.Method(type, "NoteMissing");
        var toggle = AccessTools.Method(type, "ToggleDemand");
        var active = AccessTools.Method(type, "HasShelfRequests");
        void Record(ThingDef d) => note.Invoke(pool, new object[] { d });
        void Switch() => toggle.Invoke(pool, new object[] { shelf });
        bool Pending() => (bool)active.Invoke(pool, null);
        ThingDef NewMaterial(int id) => new ThingDef { defName = "ExampleMod_Alloy" + id,
            category = ThingCategory.Item, stackLimit = 75, stuffProps = new StuffProperties() };
        var alloy = NewMaterial(1);
        testTick = 1;
        Record(alloy);
        Check(requests.Count == 0, "no request on old saves");
        AccessTools.Field(type, "supplyShelves").SetValue(pool, new List<Building_Storage> { shelf });
        Record(alloy);
        Check(requests.Count == 0, "regular stocking ignores search hints");
        Switch();
        alloy.stackLimit = 1;
        Record(alloy);
        alloy.stackLimit = 75;
        alloy.ingestible = new IngestibleProperties();
        Record(alloy);
        Check(requests.Count == 0, "unique and edible items excluded");
        alloy.ingestible = null;
        Record(alloy);
        testTick = 20;
        Record(alloy);
        Check(requests.Count == 1 && requests[alloy] == 20, "modded material hints coalesce and refresh");
        testTick = 6020;
        Check(Pending(), "request valid through 6000 ticks");
        testTick++;
        Check(!Pending(), "stale request expires");
        var fixedSearch = AccessTools.Method(type, "NoteIngredients");
        var pawn = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        var found = new List<Thing> { (Thing)RuntimeHelpers.GetUninitializedObject(typeof(Thing)) };
        found[0].stackCount = 7;
        void Ask(int id, int count) {
            pawn.thingIDNumber = id;
            fixedSearch.Invoke(pool, new object[] { pawn, alloy, count, found });
        }
        Ask(1, 12); Ask(1, 12); Ask(2, 14); found[0].stackCount = 14; Ask(2, 14);
        Check(Pending(), "satisfying second pawn keeps first pawn's shortage");
        Ask(1, 12);
        Check(!Pending(), "retries coalesce and resolve independently");
        for (int i = 0; i < 40; i++) Record(NewMaterial(100 + i));
        Check(requests.Count == 32, "demand queue bounded");
        Switch();
        Check(!Pending(), "disabling final demand shelf discards hints");
        Check(pool.PendingTxCount == 0 && pool.TxStagingCount == 0 && pool.CommittedTxCount == 0,
            "search hints do not start withdrawals");

        void Mock(string name, string prefix) => harmony.Patch(AccessTools.Method(type, name),
            prefix: new HarmonyMethod(typeof(TestSM190), prefix));
        harmony.Patch(AccessTools.PropertyGetter(typeof(Find), "TickManager"),
            prefix: new HarmonyMethod(typeof(TestSM190), nameof(SkipTickManager)));
        Mock("IsStackUsable", nameof(SimulateUsable));
        Mock("AvailableToWithdraw", nameof(SimulateOne));
        Mock("TryWithdrawToGround", nameof(SimulateBlockedDrop));
        var item = (ThingWithComps)RuntimeHelpers.GetUninitializedObject(typeof(ThingWithComps));
        item.def = alloy;
        item.stackCount = 1;
        var deliver = AccessTools.Method(type.Assembly.GetType("StorageMechanism.SMStockAccess"), "Deliver");
        var totals = (Dictionary<Thing, int>)AccessTools.Field(type, "reservedTotals").GetValue(pool);
        var revision = pool.ReservationRevision;
        bool Attempt(int n) => (bool)deliver.Invoke(null, new object[] { pool, item, n, IntVec3.Zero, null });
        Check(!Attempt(2) && totals.Count == 0, "partial claim released when exact count unavailable");
        Check(!Attempt(1) && totals.Count == 0 && pool.ReservationRevision >= revision + 4,
            "failed placement releases the actual pool claim");
        Check(item.stackCount == 1 && pool.CommittedTxCount == 0, "blocked delivery does not consume stock");

        var reqType = type.GetNestedType("ShelfRequest", BindingFlags.NonPublic);
        var listType = typeof(List<>).MakeGenericType(reqType);
        var pickGen = AccessTools.Method(type, "PickGeneralRequest");
        object MakeReq(int pid) { var r = Activator.CreateInstance(reqType); AccessTools.Field(reqType, "pawnId").SetValue(r, pid); return r; }
        var genList = (System.Collections.IList)Activator.CreateInstance(listType);
        var rP1 = MakeReq(1); var rP2 = MakeReq(2); var rAnon = MakeReq(-1);
        genList.Add(rP1); genList.Add(rP2); // newest first (reversed scan order)
        Check(ReferenceEquals(pickGen.Invoke(null, new object[] { genList, null }), rP2), "general selection prefers oldest eligible request");
        Check(ReferenceEquals(pickGen.Invoke(null, new object[] { genList, new HashSet<int> { 1 } }), rP2), "waiting pawn skips only its own general hint");
        Check(ReferenceEquals(pickGen.Invoke(null, new object[] { genList, new HashSet<int> { 2 } }), rP1), "non-waiting pawn still selected when oldest waits");
        Check(pickGen.Invoke(null, new object[] { genList, new HashSet<int> { 1, 2 } }) == null, "all waiting pawns return null general hint");
        genList.Clear(); genList.Add(rP1); genList.Add(rAnon);
        Check(ReferenceEquals(pickGen.Invoke(null, new object[] { genList, new HashSet<int> { 1 } }), rAnon), "anonymous general hint remains eligible");
    }

    static bool SkipTickManager() => false;
    static bool SimulateUsable(ref bool __result) { __result = true; return false; }
    static bool SimulateOne(ref int __result) { __result = 1; return false; }
    static bool SimulateBlockedDrop(ref bool __result) { __result = false; return false; }

    static bool EnableAnomaly(ref bool __result)
    {
        __result = true;
        return false;
    }

    static void CheckAnomalyHooks()
    {
        var asm = typeof(Building_SMCraftTerminal).Assembly;
        Type driver = asm.GetType("StorageMechanism.JobDriver_SMGatherOffering", true);
        Check(typeof(JobDriver_SMTerminalBase).IsAssignableFrom(driver) && !driver.IsAbstract,
            "offering job uses the terminal reservation driver");
        Check(driver.GetMethod("TryMakePreToilReservations")?.DeclaringType == driver, "offering job validates reservations");
        var jobs = File.ReadAllText(Path.Combine("Defs", "JobDefs", "SM_Jobs.xml"));
        Check(jobs.Contains("<defName>SM_GatherOffering</defName>") &&
            jobs.Contains("<driverClass>" + driver.FullName + "</driverClass>"), "offering JobDef points to driver");

        var harmony = new Harmony("local.sm190.anomaly");
        harmony.Patch(AccessTools.PropertyGetter(typeof(SMFeatureGate), "Anomaly"),
            prefix: new HarmonyMethod(typeof(TestSM190), nameof(EnableAnomaly)));
        foreach (string name in new[] { "SMRitualSupply", "SMRitualOfferingJob", "SMShardInteraction", "SMObeliskDelivery", "SMCubeDelivery", "SMSupplyShelfGizmo", "SMShelfClosestMiss", "SMShelfIngredientMiss" })
            harmony.CreateClassProcessor(asm.GetType("StorageMechanism." + name, true)).Patch();

        var targets = harmony.GetPatchedMethods().ToList();
        bool Patched(Type type, string name) => targets.Any(method => method.DeclaringType == type && method.Name == name);
        Check(Patched(typeof(Building_Storage), "GetGizmos"), "enable shelf command");
        Check(Patched(typeof(GenClosest), "ClosestThingReachable"), "listen for exact searches");
        Check(Patched(typeof(Verse.AI.HaulAIUtility), "FindFixedIngredientCount"), "listen for ingredient searches");
        Check(Patched(typeof(PsychicRitualDef), "OfferingReachable"), "ritual availability hook");
        Check(Patched(typeof(JobGiver_GatherOfferingsForPsychicRitual), "TryGiveJob"), "ritual gathering hook");
        Check(Patched(typeof(CompGoldenCube), "CanInteract") && Patched(typeof(CompObeliskDeactivationInteractor), "CanInteract"),
            "both shard interaction checks");
        Check(Patched(typeof(CompObeliskDeactivationInteractor), "OrderDeactivation"), "obelisk delivery hook");
        Check(!Patched(typeof(CompGoldenCube), "OrderDeactivation"), "opening cube confirmation cannot release stock");
        var accepted = targets.OfType<MethodInfo>().Where(m => m.DeclaringType?.DeclaringType == typeof(CompGoldenCube) &&
            m.Name.StartsWith("<OrderDeactivation>b__", StringComparison.Ordinal)).ToList();
        Check(accepted.Count == 1 && accepted[0].ReturnType == typeof(void) && accepted[0].GetParameters().Length == 0,
            "one void cube confirmation callback with no arguments");
        var closure = accepted[0].DeclaringType;
        Check(AccessTools.Field(closure, "pawn")?.FieldType == typeof(Pawn) &&
            AccessTools.Field(closure, "<>4__this")?.FieldType == typeof(CompGoldenCube), "cube callback captures pawn and cube");
    }
}
