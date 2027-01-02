using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using StorageMechanism;
using Verse;
using Verse.AI;

internal static class TestSM215Perf
{
    private sealed class ReflectSample
    {
        private int secretField = 42;
        private static int staticField = 99;
        private string SecretProp => "vault";
        private int Add(int a, int b) => a + b + secretField;
        public void SetSecret(int v) => secretField = v;
        public static void SetStatic(int v) => staticField = v;
    }

    private sealed class DummyMapComp : MapComponent
    {
        public DummyMapComp(Map map) : base(map) { }
    }

    static void Main()
    {
        string game = @"C:\Program Files (x86)\Steam\steamapps\common\RimWorld";
        string workshop = Path.GetFullPath(Path.Combine(game, @"..\..\workshop\content\294100"));
        string harmony = Path.Combine(workshop, @"2009463077\1.7\Assemblies");
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string dll = new AssemblyName(e.Name).Name + ".dll";
            foreach (string dir in new[] { "Assemblies", game, harmony })
            {
                string path = Path.GetFullPath(Path.Combine(dir, dll));
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        Run(workshop);
        Console.WriteLine("TEST_SM215_PERF_PASS");
    }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("FAIL " + message);
        Console.WriteLine("PASS " + message);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string workshopDir)
    {
        var smAsm = typeof(SMChipWorkCoordinator).Assembly;
        TestFastReflect(smAsm);
        TestHotCaches(smAsm);
        TestUniversalDiscoveryAndWorkGivers(smAsm);
        TestCompatBridges(smAsm, workshopDir);
    }

    static void TestUniversalDiscoveryAndWorkGivers(Assembly smAsm)
    {
        // 1. Verify all new universal discovery & WorkGiver patch types exist.
        string[] patchTypes =
        {
            "StorageMechanism.Patch_ItemAvailabilityFromVault",
            "StorageMechanism.Patch_PossiblyAccessibleFromVault",
            "StorageMechanism.Patch_GlobalReachableDemandMiss",
            "StorageMechanism.Patch_FillFermentingBarrelHasJob",
            "StorageMechanism.Patch_FillFermentingBarrelJob",
            "StorageMechanism.Patch_HaulToAtomizerHasJob",
            "StorageMechanism.Patch_HaulToAtomizerJob",
            "StorageMechanism.Patch_HaulResourcesToCarrierHasJob",
            "StorageMechanism.Patch_HaulResourcesToCarrierJob",
            "StorageMechanism.Patch_LoadTransporterHasJobFromVault",
            "StorageMechanism.Patch_LoadTransporterJobFromVault",
            "StorageMechanism.Patch_EnterPortalHasJobFromVault",
            "StorageMechanism.Patch_EnterPortalJobFromVault",
            "StorageMechanism.Patch_OpportunisticWeaponFromVault"
        };
        foreach (string name in patchTypes)
        {
            Check(smAsm.GetType(name, false) != null, "Patch type present: " + name);
        }

        // 2. Verify ListerThings reverse-map resolves emptied def-specific lists and ignores shared EmptyList.
        Map mockMap = MakeMockMap(205, 4, out MapComponent_StoragePool pool);
        ListerThings lister = new ListerThings(ListerThingsUse.Global);
        mockMap.listerThings = lister;
        ThingDef customDef = new ThingDef { defName = "SM_TestModMaterial", shortHash = 1001 };
        ThingDef neverSeenDef = new ThingDef { defName = "SM_NeverSeenMaterial", shortHash = 1002 };
        var listsByDefField = AccessTools.Field(typeof(ListerThings), "listsByDef");
        var byDef = (Dictionary<ThingDef, List<Thing>>)listsByDefField.GetValue(lister);
        var emptiedList = new List<Thing>(); // simulates an item def that was absorbed into the vault
        byDef[customDef] = emptiedList;

        MethodInfo resolveDef = typeof(MapComponent_StoragePool).GetMethod("TryResolveListerListToDef", BindingFlags.Instance | BindingFlags.NonPublic);
        object[] args1 = new object[] { emptiedList, null };
        Check((bool)resolveDef.Invoke(pool, args1) && ReferenceEquals(args1[1], customDef),
            "TryResolveListerListToDef resolves emptied def list to exact ThingDef");
        object[] args2 = new object[] { lister.ThingsOfDef(neverSeenDef), null };
        Check(!(bool)resolveDef.Invoke(pool, args2) && args2[1] == null,
            "TryResolveListerListToDef safely ignores shared ListerThings.EmptyList");
        Thing customThing = (Thing)RuntimeHelpers.GetUninitializedObject(typeof(Thing));
        customThing.def = customDef;
        var nonListerCustom = new List<Thing> { customThing };
        object[] args3 = new object[] { nonListerCustom, null };
        Check(!(bool)resolveDef.Invoke(pool, args3) && args3[1] == null,
            "TryResolveListerListToDef rejects non-ListerThings custom searchSet");

        // 3. Verify opportunistic weapon safety filter (shield belt, non-shooting, one-use rockets, destroyOnDrop).
        Type wpnPatch = smAsm.GetType("StorageMechanism.Patch_OpportunisticWeaponFromVault", true);
        MethodInfo isSafeWpn = wpnPatch.GetMethod("IsSafeOpportunisticWeapon", BindingFlags.Static | BindingFlags.NonPublic);
        var verbsField = AccessTools.Field(typeof(ThingDef), "verbs");
        ThingDef MakeWpn(bool ranged, bool oneUse, bool destroyOnDrop)
        {
            var d = new ThingDef
            {
                defName = "WpnTest",
                category = ThingCategory.Item,
                equipmentType = EquipmentType.Primary,
                destroyOnDrop = destroyOnDrop,
                comps = new List<CompProperties> { new CompProperties { compClass = typeof(CompEquippable) } },
                weaponTags = new List<string> { ranged ? "Gun" : "Melee" }
            };
            verbsField.SetValue(d, new List<VerbProperties>
            {
                new VerbProperties
                {
                    verbClass = oneUse ? typeof(Verb_ShootOneUse) : (ranged ? typeof(Verb_Shoot) : typeof(Verb_MeleeAttackDamage)),
                    range = ranged ? 25f : 1.5f
                }
            });
            return d;
        }
        ThingDef rifle = MakeWpn(true, false, false);
        ThingDef sword = MakeWpn(false, false, false);
        ThingDef doomsday = MakeWpn(true, true, false);
        ThingDef biocodedDrop = MakeWpn(true, false, true);

        Check((bool)isSafeWpn.Invoke(null, new object[] { rifle, false, false }), "Opportunistic weapon allows rifle for shooter");
        Check(!(bool)isSafeWpn.Invoke(null, new object[] { rifle, true, false }), "Opportunistic weapon blocks rifle when wearing shield belt");
        Check(!(bool)isSafeWpn.Invoke(null, new object[] { rifle, false, true }), "Opportunistic weapon blocks rifle for non-shooter");
        Check((bool)isSafeWpn.Invoke(null, new object[] { sword, true, true }), "Opportunistic weapon allows melee with shield belt");
        Check(!(bool)isSafeWpn.Invoke(null, new object[] { doomsday, false, false }), "Opportunistic weapon blocks single-use rocket launcher");
        Check(!(bool)isSafeWpn.Invoke(null, new object[] { biocodedDrop, false, false }), "Opportunistic weapon blocks destroyOnDrop weapon");

        // 4. Verify Mech Mod Bay strict classification (weapons & mech/exosuit modules ONLY; no clothes/organs/subcores).
        Check(SMMechModBayRules.ClassifyThingDef(rifle, out SMMechModSlotKind skWpn) && skWpn == SMMechModSlotKind.PrimaryWeapon,
            "MechBay accepts equippable weapon");
        ThingDef shirt = new ThingDef
        {
            defName = "Apparel_BasicShirt",
            category = ThingCategory.Item,
            apparel = new ApparelProperties { layers = new List<ApparelLayerDef> { ApparelLayerDefOf.OnSkin } }
        };
        Check(!SMMechModBayRules.ClassifyThingDef(shirt, out _), "MechBay rejects ordinary colonist shirt");
        ThingDef bionicHeart = new ThingDef
        {
            defName = "BionicHeart",
            category = ThingCategory.Item,
            isTechHediff = true,
            thingCategories = new List<ThingCategoryDef> { new ThingCategoryDef { defName = "BodyPartsBionic" } }
        };
        Check(!SMMechModBayRules.ClassifyThingDef(bionicHeart, out _), "MechBay rejects bionic organs / tech hediffs");
        ThingDef subcore = new ThingDef
        {
            defName = "SubcoreHigh",
            category = ThingCategory.Item,
            thingCategories = new List<ThingCategoryDef> { new ThingCategoryDef { defName = "MechParts" } }
        };
        Check(!SMMechModBayRules.ClassifyThingDef(subcore, out _), "MechBay rejects non-equippable mech subcores/parts");
        ThingDef dmsArmor = new ThingDef
        {
            defName = "DMS_MechArmorPlate",
            category = ThingCategory.Item,
            apparel = new ApparelProperties { layers = new List<ApparelLayerDef> { ApparelLayerDefOf.Shell } }
        };
        Check(SMMechModBayRules.ClassifyThingDef(dmsArmor, out SMMechModSlotKind skArm) && skArm == SMMechModSlotKind.ApparelOrModule,
            "MechBay accepts DMS/Exosuit mech armor");

        // 5. Verify full 7-tier quality filter (Awful=0 .. Legendary=6) in both >= and Exact modes.
        Check(SMInventoryCartLogic.MatchesQualityFilter(-1, -1, true), "Quality All matches non-quality items");
        Check(SMInventoryCartLogic.MatchesQualityFilter((int)QualityCategory.Awful, (int)QualityCategory.Awful, true), "Quality Exact Awful matches Awful");
        Check(!SMInventoryCartLogic.MatchesQualityFilter((int)QualityCategory.Poor, (int)QualityCategory.Awful, true), "Quality Exact Awful excludes Poor");
        Check(SMInventoryCartLogic.MatchesQualityFilter((int)QualityCategory.Legendary, (int)QualityCategory.Awful, false), "Quality Min Awful includes Legendary");
        Check(!SMInventoryCartLogic.MatchesQualityFilter(-1, (int)QualityCategory.Awful, false), "Quality Min Awful excludes non-quality items");
        Check(SMInventoryCartLogic.MatchesQualityFilter((int)QualityCategory.Normal, (int)QualityCategory.Normal, true), "Quality Exact Normal matches Normal");
        Check(!SMInventoryCartLogic.MatchesQualityFilter((int)QualityCategory.Good, (int)QualityCategory.Normal, true), "Quality Exact Normal excludes Good");
    }

    static void TestFastReflect(Assembly smAsm)
    {
        Type fastType = smAsm.GetType("StorageMechanism.SMFastReflect", true);
        MethodInfo compileProp = fastType.GetMethod("CompilePropertyGetter", BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(typeof(string));
        MethodInfo compileField = fastType.GetMethod("CompileFieldGetter", BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(typeof(int));
        MethodInfo compileMethod = fastType.GetMethod("CompileMethod", BindingFlags.Static | BindingFlags.NonPublic);

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        PropertyInfo prop = typeof(ReflectSample).GetProperty("SecretProp", flags);
        FieldInfo instField = typeof(ReflectSample).GetField("secretField", flags);
        FieldInfo statField = typeof(ReflectSample).GetField("staticField", flags);
        MethodInfo addMethod = typeof(ReflectSample).GetMethod("Add", flags);

        var fastProp = (Func<object, string>)compileProp.Invoke(null, new object[] { prop });
        var fastInstField = (Func<object, int>)compileField.Invoke(null, new object[] { instField });
        var fastStatField = (Func<object, int>)compileField.Invoke(null, new object[] { statField });
        var fastAdd = (FastInvokeHandler)compileMethod.Invoke(null, new object[] { addMethod });

        var sample = new ReflectSample();
        Check(fastProp(sample) == "vault" && fastProp(null) == null, "SMFastReflect property getter + null safety");
        Check(fastInstField(sample) == 42 && fastInstField(null) == 0, "SMFastReflect instance field getter + null safety");
        sample.SetSecret(77);
        Check(fastInstField(sample) == 77, "SMFastReflect reads live mutated field");
        Check(fastStatField(null) == 99, "SMFastReflect static field getter");
        ReflectSample.SetStatic(123);
        Check(fastStatField(null) == 123, "SMFastReflect reads live mutated static field");
        Check((int)fastAdd(sample, 10, 20) == 107, "SMFastReflect method invoker");

        const int N = 200000;
        var swRaw = Stopwatch.StartNew();
        int sinkRaw = 0;
        for (int i = 0; i < N; i++)
        {
            sinkRaw += (int)instField.GetValue(sample);
            sinkRaw += ((string)prop.GetValue(sample, null)).Length;
            sinkRaw += (int)addMethod.Invoke(sample, new object[] { 1, 2 });
        }
        swRaw.Stop();

        var swFast = Stopwatch.StartNew();
        int sinkFast = 0;
        for (int i = 0; i < N; i++)
        {
            sinkFast += fastInstField(sample);
            sinkFast += fastProp(sample).Length;
            sinkFast += (int)fastAdd(sample, 1, 2);
        }
        swFast.Stop();

        Check(sinkRaw == sinkFast, "SMFastReflect benchmark output parity");
        double speedup = swRaw.Elapsed.TotalMilliseconds / Math.Max(0.001, swFast.Elapsed.TotalMilliseconds);
        Console.WriteLine($"BENCH SMFastReflect ({N}x3 ops): raw={swRaw.Elapsed.TotalMilliseconds:F2}ms fast={swFast.Elapsed.TotalMilliseconds:F2}ms speedup={speedup:F1}x");
    }

    static Map MakeMockMap(int uniqueId, int dummyCompCount, out MapComponent_StoragePool pool)
    {
        Map map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        map.uniqueID = uniqueId;
        map.components = new List<MapComponent>(dummyCompCount + 1);
        for (int i = 0; i < dummyCompCount; i++) map.components.Add(new DummyMapComp(map));
        pool = new MapComponent_StoragePool(map);
        map.components.Add(pool);
        return map;
    }

    static void TestHotCaches(Assembly smAsm)
    {
        PropertyInfo tickOverrideProp = typeof(MapComponent_StoragePool).GetProperty("TestTickOverride", BindingFlags.Static | BindingFlags.NonPublic);
        MethodInfo clearStatic = typeof(MapComponent_StoragePool).GetMethod("ClearStaticPoolCaches", BindingFlags.Static | BindingFlags.NonPublic);
        MethodInfo isPinnedFast = typeof(MapComponent_StoragePool).GetMethod("IsPinnedFast", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo getSilverKeepFast = typeof(MapComponent_StoragePool).GetMethod("GetSilverKeepFast", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo tryGetTerm = typeof(MapComponent_StoragePool).GetMethod("TryGetCachedNearestTerminal", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo storeTerm = typeof(MapComponent_StoragePool).GetMethod("StoreCachedNearestTerminal", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo tryGetConstruct = typeof(MapComponent_StoragePool).GetMethod("TryGetCachedConstructResult", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo storeConstruct = typeof(MapComponent_StoragePool).GetMethod("StoreCachedConstructResult", BindingFlags.Instance | BindingFlags.NonPublic);

        try
        {
            clearStatic.Invoke(null, null);
            Map mapA = MakeMockMap(101, 45, out MapComponent_StoragePool poolA);
            Map mapB = MakeMockMap(102, 45, out MapComponent_StoragePool poolB);
            Map mapZero1 = MakeMockMap(0, 10, out MapComponent_StoragePool poolZ1);
            Map mapZero2 = MakeMockMap(0, 10, out MapComponent_StoragePool poolZ2);

            Check(ReferenceEquals(MapComponent_StoragePool.Get(mapA), poolA), "Tier0 GetFast mapA");
            Check(ReferenceEquals(MapComponent_StoragePool.Get(mapB), poolB), "Tier0 GetFast mapB");
            Check(ReferenceEquals(MapComponent_StoragePool.Get(mapZero1), poolZ1), "Tier0 GetFast mock map uniqueID=0 #1");
            Check(ReferenceEquals(MapComponent_StoragePool.Get(mapZero2), poolZ2), "Tier0 GetFast mock map uniqueID=0 #2");

            const int N0 = 500000;
            var swLinear = Stopwatch.StartNew();
            int hitL = 0;
            for (int i = 0; i < N0; i++)
            {
                if (mapA.GetComponent<MapComponent_StoragePool>() != null) hitL++;
            }
            swLinear.Stop();

            var swFast0 = Stopwatch.StartNew();
            int hitF = 0;
            for (int i = 0; i < N0; i++)
            {
                if (MapComponent_StoragePool.Get(mapA) != null) hitF++;
            }
            swFast0.Stop();
            Check(hitL == N0 && hitF == N0, "Tier0 GetFast parity");
            double sp0 = swLinear.Elapsed.TotalMilliseconds / Math.Max(0.001, swFast0.Elapsed.TotalMilliseconds);
            Console.WriteLine($"BENCH Tier0 GetFast ({N0} ops, 46 comps): linear={swLinear.Elapsed.TotalMilliseconds:F2}ms fast={swFast0.Elapsed.TotalMilliseconds:F2}ms speedup={sp0:F1}x");

            // Tier 1: Ops snapshot + invalidation
            for (int i = 0; i < 80; i++)
            {
                poolA.Ops.rules.Add(new SMDirective { item = "Item_" + i, locked = (i % 10 == 0), keep = i });
            }
            poolA.Ops.rules.Add(new SMDirective { item = "Silver", keep = 2500 });
            for (int i = 1; i <= 150; i++) poolA.Ops.pins.Add(i * 10);

            ThingDef lockedDef = new ThingDef { defName = "Item_70" };
            ThingDef freeDef = new ThingDef { defName = "Item_71" };
            Thing tLocked = (Thing)RuntimeHelpers.GetUninitializedObject(typeof(Thing));
            tLocked.def = lockedDef; tLocked.thingIDNumber = 99999;
            Thing tPinned = (Thing)RuntimeHelpers.GetUninitializedObject(typeof(Thing));
            tPinned.def = freeDef; tPinned.thingIDNumber = 1500;
            Thing tFree = (Thing)RuntimeHelpers.GetUninitializedObject(typeof(Thing));
            tFree.def = freeDef; tFree.thingIDNumber = 88888;

            tickOverrideProp.SetValue(null, 5000);
            Check((bool)isPinnedFast.Invoke(poolA, new object[] { tLocked }), "Tier1 locked def detected");
            Check((bool)isPinnedFast.Invoke(poolA, new object[] { tPinned }), "Tier1 pinned thingID detected");
            Check(!(bool)isPinnedFast.Invoke(poolA, new object[] { tFree }), "Tier1 unlocked free item allowed");
            Check((int)getSilverKeepFast.Invoke(poolA, null) == 2500, "Tier1 Silver keep=2500");

            // Same-tick paused mutation + MarkDirty must invalidate immediately
            poolA.Ops.Get("Silver").keep = 4000;
            poolA.Ops.Get("Item_70").locked = false;
            poolA.MarkDirty();
            Check((int)getSilverKeepFast.Invoke(poolA, null) == 4000, "Tier1 MarkDirty invalidates Silver keep same-tick");
            Check(!(bool)isPinnedFast.Invoke(poolA, new object[] { tLocked }), "Tier1 MarkDirty invalidates lock same-tick");

            // Clockless mode (TestTickOverride = null) never serves stale mutations even without MarkDirty
            tickOverrideProp.SetValue(null, null);
            poolA.Ops.Get("Silver").keep = 1234;
            Check((int)getSilverKeepFast.Invoke(poolA, null) == 1234, "Tier1 clockless mode sees live mutation");

            // Benchmark Tier 1 (with tick active)
            tickOverrideProp.SetValue(null, 5001);
            const int N1 = 200000;
            var swOld1 = Stopwatch.StartNew();
            int cOld1 = 0;
            for (int i = 0; i < N1; i++)
            {
                if (poolA.Ops.pins.Contains(tFree.thingIDNumber) || poolA.Ops.rules.Find(x => x.item == tFree.def.defName)?.locked == true) cOld1++;
                cOld1 += poolA.Ops.rules.Find(x => x.item == "Silver")?.keep ?? 0;
            }
            swOld1.Stop();

            var pinDel = (Func<Thing, bool>)Delegate.CreateDelegate(typeof(Func<Thing, bool>), poolA, isPinnedFast);
            var keepDel = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), poolA, getSilverKeepFast);
            var swFast1 = Stopwatch.StartNew();
            int cFast1 = 0;
            for (int i = 0; i < N1; i++)
            {
                if (pinDel(tFree)) cFast1++;
                cFast1 += keepDel();
            }
            swFast1.Stop();
            Check(cOld1 == cFast1, "Tier1 benchmark parity");
            double sp1 = swOld1.Elapsed.TotalMilliseconds / Math.Max(0.001, swFast1.Elapsed.TotalMilliseconds);
            Console.WriteLine($"BENCH Tier1 OpsSnapshot ({N1} ops, 81 rules/150 pins): old={swOld1.Elapsed.TotalMilliseconds:F2}ms fast={swFast1.Elapsed.TotalMilliseconds:F2}ms speedup={sp1:F1}x");

            // Tier 2: GetUsableDefSummary correctness, invalidation & 500-stack benchmark
            TestTier2Summary(poolA, tickOverrideProp);

            // Tier 3A & 3B cache hit + invalidation
            Pawn mockPawn = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
            mockPawn.thingIDNumber = 7001;
            Thing mockTarget = (Thing)RuntimeHelpers.GetUninitializedObject(typeof(Thing));
            mockTarget.thingIDNumber = 8001;

            tickOverrideProp.SetValue(null, 6000);
            object[] tArgs = new object[] { mockPawn, new IntVec3(10, 0, 20), Danger.Some, null };
            Check(!(bool)tryGetTerm.Invoke(poolA, tArgs), "Tier3A initial miss");
            storeTerm.Invoke(poolA, new object[] { mockPawn, new IntVec3(10, 0, 20), Danger.Some, null });
            Check((bool)tryGetTerm.Invoke(poolA, tArgs), "Tier3A same-tick hit (including cached null)");
            tickOverrideProp.SetValue(null, 6001);
            Check(!(bool)tryGetTerm.Invoke(poolA, tArgs), "Tier3A invalidated on next tick");

            object[] cArgs = new object[] { mockPawn, mockTarget, false, false };
            Check(!(bool)tryGetConstruct.Invoke(poolA, cArgs), "Tier3B initial miss");
            storeConstruct.Invoke(poolA, new object[] { mockPawn, mockTarget, false, true });
            Check((bool)tryGetConstruct.Invoke(poolA, cArgs) && (bool)cArgs[3], "Tier3B same-tick hit=true");
            poolA.MarkDirty();
            Check(!(bool)tryGetConstruct.Invoke(poolA, cArgs), "Tier3B invalidated on Revision bump");
        }
        finally
        {
            tickOverrideProp.SetValue(null, null);
            clearStatic.Invoke(null, null);
        }
    }

    static void TestCompatBridges(Assembly smAsm, string workshopDir)
    {
        Check(smAsm.GetType("StorageMechanism.Compat_ExtraMods", false) != null, "Compat_ExtraMods type present");
        Check(smAsm.GetType("StorageMechanism.SMFastReflect", false) != null, "SMFastReflect type present");

        // Verify real Workshop DLL signatures when present locally.
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        void Probe(string[] relPaths, string label, Action<Assembly> verify)
        {
            string full = null;
            foreach (string rel in relPaths)
            {
                string cand = Path.Combine(workshopDir, rel);
                if (File.Exists(cand)) { full = cand; break; }
            }
            if (full == null)
            {
                Console.WriteLine("SKIP " + label + " (workshop DLL not installed locally)");
                return;
            }
            Assembly a = Assembly.LoadFrom(full);
            verify(a);
            Console.WriteLine("PASS " + label + " real DLL signature verified");
        }

        Probe(new[] { @"3540066516\1.7\Assemblies\RimworldPrefabProject.dll" }, "Universal Blueprints", a =>
        {
            Type fw = a.GetType("RimworldPrefabProject.UI.PrefabPlaceFilterWindow", true);
            Check(fw.GetMethod("CountAvailableMaterial", any, null, new[] { typeof(Map), typeof(ThingDef) }, null) != null, "UB CountAvailableMaterial");
            Type dp = a.GetType("RimworldPrefabProject.Core.Designators.DesignatorPlacePrefab", true);
            Check(dp.GetMethod("RefreshPreviewMaterialInventory", any, null, new[] { typeof(Map) }, null) != null, "UB RefreshPreviewMaterialInventory");
            Check(dp.GetField("previewMaterialInventory", any) != null && dp.GetField("sortedPreviewMaterialRequirements", any) != null, "UB preview fields");
        });

        Probe(new[] { @"2134308519\1.7\Assemblies\VanillaCookingExpanded.dll", @"2134308519\1.6\Assemblies\VanillaCookingExpanded.dll" }, "Vanilla Cooking Expanded", a =>
        {
            Type sc = a.GetType("VanillaCookingExpanded.StaticCollections", true);
            Check(sc.GetField("MealUpgrades", any) != null, "VCE MealUpgrades field");
            Type cu = a.GetType("VanillaCookingExpanded.CompMealUpgrade", true);
            Check(cu.GetField("OriginalDef", any) != null || cu.GetProperty("OriginalDef", any) != null, "VCE CompMealUpgrade.OriginalDef");
        });

        Probe(new[] { @"3864463501\1.7\Assemblies\A6K_SharedTools.dll", @"3864463501\Assemblies\A6K_SharedTools.dll" }, "[A6K] Shared Tools", a =>
        {
            Type sup = a.GetType("A6K.SharedTools.Supply", true);
            Check(sup.GetMethod("JobOnThing", any, null, new[] { typeof(Pawn), typeof(Thing), typeof(bool) }, null) != null, "SharedTools Supply.JobOnThing");
            Type rack = a.GetType("A6K.SharedTools.ToolRack", true);
            Check(rack.GetProperty("SlotsLeft", any) != null && rack.GetProperty("Forbidden", any) != null &&
                rack.GetField("quota", any) != null && rack.GetMethod("Owned", any, null, new[] { typeof(ThingDef) }, null) != null, "SharedTools ToolRack members");
        });

        Probe(new[] { @"3865706377\1.7\Assemblies\DiceLivestockAutomation.dll" }, "Livestock Automation", a =>
        {
            Type wg = a.GetType("DiceLivestockAutomation.WorkGiver_HaulFeedToTrough", true);
            Check(wg.GetMethod("ShouldSkip", any, null, new[] { typeof(Pawn), typeof(bool) }, null) != null, "DLA ShouldSkip");
            Type defOf = a.GetType("DiceLivestockAutomation.LivestockDefOf", true);
            Check(defOf.GetField("DLA_FeedMash", any) != null && defOf.GetField("DLA_FeedTrough", any) != null, "DLA DefOf fields");
            Type trough = a.GetType("DiceLivestockAutomation.Building_FeedTrough", true);
            Check(trough.GetMethod("CanAcceptHaulNow", any, null, new[] { typeof(bool), typeof(bool) }, null) != null, "DLA CanAcceptHaulNow");
        });
    }

    static bool ForceStackUsablePrefix(ref bool __result) { __result = true; return false; }

    static void TestTier2Summary(MapComponent_StoragePool pool, PropertyInfo tickOverrideProp)
    {
        var h = new Harmony("StorageMechanism.TestSM215Perf.Tier2");
        try
        {
            h.Patch(AccessTools.Method(typeof(MapComponent_StoragePool), "IsStackUsable"),
                prefix: new HarmonyMethod(typeof(TestSM215Perf), nameof(ForceStackUsablePrefix)));

            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            var stacksField = typeof(MapComponent_StoragePool).GetField("stacksByDef", priv);
            var dirtyField = typeof(MapComponent_StoragePool).GetField("indexDirty", priv);
            var getSummary = typeof(MapComponent_StoragePool).GetMethod("GetUsableDefSummary", priv);
            var availPre = typeof(MapComponent_StoragePool).GetMethod("AvailableToWithdrawPrechecked", priv);
            var sumDel = (Func<ThingDef, Pawn, SMDefUsableSummary>)Delegate.CreateDelegate(typeof(Func<ThingDef, Pawn, SMDefUsableSummary>), pool, getSummary);
            var availDel = (Func<Thing, int>)Delegate.CreateDelegate(typeof(Func<Thing, int>), pool, availPre);

            ThingDef steel = new ThingDef { defName = "Steel" };
            var bucket = new List<Thing>(500);
            long expectedTotal = 0;
            for (int i = 0; i < 500; i++)
            {
                Thing t = (Thing)RuntimeHelpers.GetUninitializedObject(typeof(Thing));
                t.def = steel;
                t.thingIDNumber = 50000 + i;
                t.stackCount = (i == 333) ? 750 : 75;
                bucket.Add(t);
                expectedTotal += t.stackCount;
            }
            var dict = (Dictionary<ThingDef, List<Thing>>)stacksField.GetValue(pool);
            dict[steel] = bucket;
            dirtyField.SetValue(pool, false);

            tickOverrideProp.SetValue(null, 7000);
            SMDefUsableSummary s1 = sumDel(steel, null);
            Check(s1.TotalAvail == expectedTotal && s1.LargestAvail == 750 && ReferenceEquals(s1.LargestStack, bucket[333]),
                "Tier2 GetUsableDefSummary exact total & largest stack across 500 stacks");

            // Mutate underlying stack without changing tick/revision -> cached hit proves cache active
            bucket[0].stackCount = 1;
            SMDefUsableSummary sCached = sumDel(steel, null);
            Check(sCached.TotalAvail == expectedTotal, "Tier2 same-tick cache hit");

            // Next tick invalidates cache cleanly
            tickOverrideProp.SetValue(null, 7001);
            SMDefUsableSummary sNext = sumDel(steel, null);
            Check(sNext.TotalAvail == expectedTotal - 74, "Tier2 invalidated on next tick");

            // Restore and benchmark 20,000 queries on 500 stacks
            bucket[0].stackCount = 75;
            tickOverrideProp.SetValue(null, 7002);
            sumDel(steel, null); // warm cache

            const int N2 = 20000;
            var swUncached = Stopwatch.StartNew();
            long accOld = 0;
            for (int i = 0; i < N2; i++)
            {
                long tot = 0;
                for (int j = 0; j < bucket.Count; j++)
                {
                    Thing s = bucket[j];
                    if (pool.IsStackUsable(s, null)) tot += availDel(s);
                }
                accOld += tot;
            }
            swUncached.Stop();

            var swCached = Stopwatch.StartNew();
            long accFast = 0;
            for (int i = 0; i < N2; i++)
            {
                accFast += sumDel(steel, null).TotalAvail;
            }
            swCached.Stop();

            Check(accOld == accFast, "Tier2 benchmark parity");
            double sp2 = swUncached.Elapsed.TotalMilliseconds / Math.Max(0.001, swCached.Elapsed.TotalMilliseconds);
            Console.WriteLine($"BENCH Tier2 UsableDefSummary ({N2} queries x 500 stacks): scan={swUncached.Elapsed.TotalMilliseconds:F2}ms cached={swCached.Elapsed.TotalMilliseconds:F2}ms speedup={sp2:F1}x");
            dict.Remove(steel);
        }
        finally
        {
            h.UnpatchAll("StorageMechanism.TestSM215Perf.Tier2");
        }
    }
}
