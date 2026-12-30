using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using StorageMechanism;
using Verse;

internal static class TestSM170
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
        try { Run(); Console.WriteLine("TEST_SM170_PASS checks=" + checks); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    static bool QuietVerbose(ref bool __result) { __result = false; return false; }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var h = new Harmony("local.sm170.check");
        h.Patch(AccessTools.PropertyGetter(typeof(Prefs), "LogVerbose"), prefix: new HarmonyMethod(typeof(TestSM170), nameof(QuietVerbose)));

        // 1. Cryogenic core cooling logic (chills room below zero, stops at tier floor)
        Check(SMCryoCoolingLogic.TargetCryoTempC(1, false) == -4f, "T1 target -4C");
        Check(SMCryoCoolingLogic.TargetCryoTempC(3, false) == -16f, "T3 target -16C");
        Check(SMCryoCoolingLogic.TargetCryoTempC(6, false) == -35f, "T6 target -35C");
        Check(SMCryoCoolingLogic.TargetCryoTempC(3, true) == -6f, "Shipboard target -6C");
        Check(SMCryoCoolingLogic.ComputeCoolingEnergy(3, false, 20f, 1000) > 10f, "warm T3 room actively cools");
        Check(SMCryoCoolingLogic.ComputeCoolingEnergy(3, false, -16f, 1000) == 0f, "stops at target floor");
        Check(SMCryoCoolingLogic.ComputeCoolingEnergy(3, false, -25f, 1000) == 0f, "never over-cools below floor");
        Check(SMCryoCoolingLogic.ComputeCoolingEnergy(6, false, 20f, 0) > SMCryoCoolingLogic.ComputeCoolingEnergy(1, false, 20f, 0), "higher tier cools stronger");

        // 2. Orbital scan incident trigger & EmergencySilent evasion
        Check(!SMOrbitalScanLogic.CanTriggerScan(false, 80f, false), "needs active core");
        Check(!SMOrbitalScanLogic.CanTriggerScan(true, 44.9f, false), "below min heat");
        Check(SMOrbitalScanLogic.CanTriggerScan(true, 45f, false), "triggers at >=45 heat");
        Check(!SMOrbitalScanLogic.CanTriggerScan(true, 80f, true), "no duplicate scan");
        Check(SMOrbitalScanLogic.IsEvaded(SMReadinessMode.EmergencySilent), "EmergencySilent evades scan");
        Check(!SMOrbitalScanLogic.IsEvaded(SMReadinessMode.Normal), "Normal detected");
        Check(!SMOrbitalScanLogic.IsEvaded(SMReadinessMode.CombatDefense), "CombatDefense detected");

        var market = new SMBlackMarketState();
        AccessTools.Method(typeof(SMBlackMarketState), "AddHeat").Invoke(market, new object[] { 100, 60f });
        var evade = AccessTools.Method(typeof(SMBlackMarketState), "ApplyScanEvasion");
        Check((float)evade.Invoke(market, new object[] { 100 }) == 25f && market.Heat == 35f, "scan evasion lowers actual heat");
        evade.Invoke(market, new object[] { 100 });
        Check((float)evade.Invoke(market, new object[] { 100 }) == 10f && market.Heat == 0f, "evasion reports clamped relief");

        // 3. 3-tier balance presets + Scribe roundtrip & legacy defaults
        var s = new StorageMechanismSettings();
        s.ApplyBalancePreset(0);
        Check(Math.Abs(s.slotMultiplier - 0.5f) < 0.01f && s.enableCoreCryoCooling && !s.directWorkbenchSupply && !s.directProductDeposit && !s.hidePoolWealth, "Hardcore preset");
        s.ApplyBalancePreset(2);
        Check(Math.Abs(s.slotMultiplier - 3.0f) < 0.01f && !s.enableCoreCryoCooling && s.directWorkbenchSupply && s.directProductDeposit && s.hidePoolWealth, "Casual preset");
        s.ApplyBalancePreset(1);
        Check(Math.Abs(s.slotMultiplier - 1.0f) < 0.01f && s.enableCoreCryoCooling && !s.directWorkbenchSupply && s.groundTradeVaultAccess && s.orbitalTradeDirectDeposit, "Standard preset");

        string path = Path.GetFullPath(Path.Combine("_dev", "scratch", "s170-" + Guid.NewGuid().ToString("N") + ".xml"));
        try
        {
            s.directProductDeposit = true;
            s.groundTradeVaultAccess = false;
            s.enableCoreCryoCooling = false;
            Scribe.saver.InitSaving(path, "mod");
            s.ExposeData();
            Scribe.saver.FinalizeSaving();
            var restored = new StorageMechanismSettings();
            Scribe.loader.InitLoading(path);
            restored.ExposeData();
            Scribe.loader.FinalizeLoading();
            Check(restored.directProductDeposit && !restored.groundTradeVaultAccess && !restored.enableCoreCryoCooling, "v1.7.0 settings roundtrip");

            File.WriteAllText(path, "<mod><slotMultiplier>1</slotMultiplier></mod>");
            var legacy = new StorageMechanismSettings();
            Scribe.loader.InitLoading(path);
            legacy.ExposeData();
            Scribe.loader.FinalizeLoading();
            Check(!legacy.directProductDeposit && legacy.groundTradeVaultAccess && legacy.enableCoreCryoCooling, "legacy defaults safe");
        }
        finally { if (File.Exists(path)) File.Delete(path); }

        // 4. Registered types & inert CE bridge when CE absent
        Check(typeof(Designator).IsAssignableFrom(typeof(Designator_SMVoidSweep)), "Designator_SMVoidSweep registered");
        Check(typeof(IncidentWorker).IsAssignableFrom(typeof(IncidentWorker_SMOrbitalScan)), "IncidentWorker_SMOrbitalScan registered");
        Check(typeof(JobDriver_SMTerminalBase).IsAssignableFrom(typeof(JobDriver_SMDeliverPrisonerFoodFromPool)), "Warden job driver");
        Check(typeof(JobDriver_SMTerminalBase).IsAssignableFrom(typeof(JobDriver_SMTakeAnimalFoodFromPool)), "Animal job driver");
        Check(typeof(JobDriver_SMTerminalBase).IsAssignableFrom(typeof(JobDriver_SMTakeDrugFromPool)), "Drug/Hemogen job driver");
        Check(typeof(JobDriver_SMTerminalBase).IsAssignableFrom(typeof(JobDriver_SMDeliverFacilityNutritionFromPool)), "Facility nutrition job driver");
        Check(!Compat_CombatExtended.IsLoaded && !Compat_CombatExtended.BridgeActive, "CE bridge inert without CE");
    }
}
