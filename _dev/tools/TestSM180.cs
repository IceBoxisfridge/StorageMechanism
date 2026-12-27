using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using StorageMechanism;
using UnityEngine;
using Verse;

internal static class TestSM180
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
        try { Run(); Console.WriteLine("TEST_SM180_PASS checks=" + checks); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    static bool QuietVerbose(ref bool __result) { __result = false; return false; }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var h = new Harmony("local.sm180.check");
        h.Patch(AccessTools.PropertyGetter(typeof(Prefs), "LogVerbose"), prefix: new HarmonyMethod(typeof(TestSM180), nameof(QuietVerbose)));

        // 1. Visual helper alert levels & colors
        Check(SMInventoryVisuals.EvaluateAlertLevel(0.50f, false, false, false) == 0, "50% healthy");
        Check(SMInventoryVisuals.EvaluateAlertLevel(0.80f, false, false, false) == 1, "80% warn");
        Check(SMInventoryVisuals.EvaluateAlertLevel(0.95f, false, false, false) == 2, "95% critical");
        Check(SMInventoryVisuals.EvaluateAlertLevel(0.99f, true, false, false) == 0, "infinite no capacity warn");
        Check(SMInventoryVisuals.EvaluateAlertLevel(0.20f, true, true, false) == 1, "cryo triggers warn");
        Check(SMInventoryVisuals.EvaluateAlertLevel(0.20f, true, false, true) == 2, "orbital scan triggers critical");
        Check(SMInventoryVisuals.GetQualityColor(QualityCategory.Legendary) != Color.white, "legendary tinted");
        Check(SMInventoryVisuals.GetQualityColor(QualityCategory.Normal) == Color.white, "normal white");
        Check(SMInventoryVisuals.GetFillBarColor(0.95f, false) == SMInventoryVisuals.AlertCoral, "95% bar coral");
        Check(SMInventoryVisuals.GetFillBarColor(0.95f, true) == SMInventoryVisuals.AccentCyan, "infinite bar cyan");
        Check(SMInventoryVisuals.GetHitPointsColor(0.25f) == SMInventoryVisuals.AlertCoral, "low hp coral");
        Check(SMInventoryVisuals.GetReadinessColor(SMReadinessMode.EmergencySilent) == SMInventoryVisuals.AlertCoral, "silent coral");

        // 2. Unavailable reason priority & quick filter keys
        Check(SMInventoryVisuals.ExplainUnavailableReasonKey(true, true, true, true) == "SM_UnavailReasonSilent", "silent first");
        Check(SMInventoryVisuals.ExplainUnavailableReasonKey(false, true, true, true) == "SM_UnavailReasonLocked", "locked second");
        Check(SMInventoryVisuals.ExplainUnavailableReasonKey(false, false, true, true) == "SM_UnavailReasonKeep", "keep third");
        Check(SMInventoryVisuals.ExplainUnavailableReasonKey(false, false, false, true) == "SM_UnavailReasonClaimed", "claimed fourth");
        Check(SMInventoryVisuals.ExplainUnavailableReasonKey(false, false, false, false) == "SM_UnavailReasonGeneric", "generic fallback");
        for (int i = 0; i < 4; i++)
        {
            string k = SMInventoryVisuals.GetQuickFilterKey((SMInventoryQuickFilter)i);
            Check(!string.IsNullOrEmpty(k) && k.StartsWith("SM_QuickFilter"), "quick filter key " + i);
        }

        // 3. Smart hotkey gizmo conflict guard + legacy parity
        var inputType = typeof(Dialog_SMInventory).Assembly.GetType("StorageMechanism.SMInventoryInput", true);
        var yieldMethod = inputType.GetMethod("ShouldYieldToSelectedGizmo", BindingFlags.Static | BindingFlags.Public);
        Check(yieldMethod != null, "ShouldYieldToSelectedGizmo exists");
        Check((bool)yieldMethod.Invoke(null, new object[] { false, true }), "yields when conflicting gizmo and no shift");
        Check(!(bool)yieldMethod.Invoke(null, new object[] { true, true }), "shift overrides conflicting gizmo");
        Check(!(bool)yieldMethod.Invoke(null, new object[] { false, false }), "opens freely when no conflict");

        // 4. Unified hub section & main tab worker types
        Check((int)SMHubSection.Inventory == 0, "Inventory is primary hub section");
        Check(typeof(MainButtonWorker).IsAssignableFrom(typeof(MainButtonWorker_SMVault)), "MainButtonWorker_SMVault registered");

        // 4b. One-time V/None or I/Alpha5 -> I/U hotkey migration only touches untouched legacy defaults
        var migType = typeof(Dialog_SMInventory).Assembly.GetType("StorageMechanism.SMHotkeyMigration", true);
        var should = migType.GetMethod("ShouldMigrate", BindingFlags.Static | BindingFlags.NonPublic);
        Check(should != null, "ShouldMigrate exists");
        Check((bool)should.Invoke(null, new object[] { false, KeyCode.V, KeyCode.None }), "legacy V/None migrates");
        Check((bool)should.Invoke(null, new object[] { false, KeyCode.I, KeyCode.Alpha5 }), "legacy I/Alpha5 migrates");
        Check(!(bool)should.Invoke(null, new object[] { true, KeyCode.I, KeyCode.Alpha5 }), "never migrates twice");
        Check(!(bool)should.Invoke(null, new object[] { false, KeyCode.K, KeyCode.None }), "custom key kept");
        Check(!(bool)should.Invoke(null, new object[] { false, KeyCode.I, KeyCode.U }), "already new default untouched");

        // 4c. Modal check does not block hotkey close for non-modal HUD/game windows
        var modalCheck = inputType.GetMethod("IsBlockingModal", BindingFlags.Static | BindingFlags.NonPublic);
        Check(modalCheck != null, "IsBlockingModal exists");
        var hubWin = (Window)RuntimeHelpers.GetUninitializedObject(typeof(Dialog_SMControlHub));
        var nonModal = (Window)RuntimeHelpers.GetUninitializedObject(typeof(Dialog_SMControlHub));
        nonModal.layer = WindowLayer.GameUI;
        nonModal.absorbInputAroundWindow = false;
        nonModal.forcePause = false;
        var absorbModal = (Window)RuntimeHelpers.GetUninitializedObject(typeof(Dialog_SMControlHub));
        absorbModal.layer = WindowLayer.Dialog;
        absorbModal.absorbInputAroundWindow = true;
        var pauseDialog = (Window)RuntimeHelpers.GetUninitializedObject(typeof(Dialog_SMControlHub));
        pauseDialog.layer = WindowLayer.Dialog;
        pauseDialog.forcePause = true;
        Check(!(bool)modalCheck.Invoke(null, new object[] { hubWin, hubWin, null }), "self does not block close");
        Check(!(bool)modalCheck.Invoke(null, new object[] { nonModal, hubWin, null }), "non-modal GameUI does not block close");
        Check((bool)modalCheck.Invoke(null, new object[] { absorbModal, hubWin, null }), "absorbing modal blocks close");
        Check((bool)modalCheck.Invoke(null, new object[] { pauseDialog, hubWin, null }), "forcePause Dialog blocks close");

        // 4d. Achtung-style release notice dismiss rule & MainMenu patch registration
        var noticeType = typeof(SMReleaseNotice);
        var recordMethod = noticeType.GetMethod("ShouldRecordSeen", BindingFlags.Static | BindingFlags.NonPublic);
        Check(recordMethod != null, "ShouldRecordSeen exists");
        Check((bool)recordMethod.Invoke(null, new object[] { "1.8.0", "1.8.1", true }), "checked records new version");
        Check(!(bool)recordMethod.Invoke(null, new object[] { "1.8.0", "1.8.1", false }), "unchecked keeps popup enabled");
        Check(!(bool)recordMethod.Invoke(null, new object[] { "1.8.1", "1.8.1", true }), "already seen skipped");
        Check(!(bool)recordMethod.Invoke(null, new object[] { "2.0.0", "1.8.1", true }), "downgrade does not overwrite");
        var mmPatch = typeof(SMReleaseNotice).Assembly.GetType("StorageMechanism.Patch_MainMenuReleaseNotice", false);
        Check(mmPatch != null, "Patch_MainMenuReleaseNotice registered");

        // 5. v1.8.0 UI settings Scribe roundtrip & legacy defaults
        var settings = new StorageMechanismSettings
        {
            showMainTabButton = false,
            vaultAutoPause = true,
            vaultAutoFocusSearch = true,
            vaultShowInspector = false,
            vaultSidebarCollapsed = true,
            vaultWindowWidth = 1240f,
            vaultWindowHeight = 760f,
            hotkeyMigrated181 = true
        };
        string path = Path.GetFullPath(Path.Combine("_dev", "scratch", "ui180-" + Guid.NewGuid().ToString("N") + ".xml"));
        try
        {
            Scribe.saver.InitSaving(path, "mod");
            settings.ExposeData();
            Scribe.saver.FinalizeSaving();
            var restored = new StorageMechanismSettings();
            Scribe.loader.InitLoading(path);
            restored.ExposeData();
            Scribe.loader.FinalizeLoading();
            Check(!restored.showMainTabButton && restored.vaultAutoPause && restored.vaultAutoFocusSearch &&
                  !restored.vaultShowInspector && restored.vaultSidebarCollapsed &&
                  restored.hotkeyMigrated181 &&
                  Math.Abs(restored.vaultWindowWidth - 1240f) < 0.1f &&
                  Math.Abs(restored.vaultWindowHeight - 760f) < 0.1f, "v1.8.0 UI settings roundtrip");

            File.WriteAllText(path, "<mod><slotMultiplier>1</slotMultiplier></mod>");
            var legacy = new StorageMechanismSettings();
            Scribe.loader.InitLoading(path);
            legacy.ExposeData();
            Scribe.loader.FinalizeLoading();
            Check(legacy.showMainTabButton && !legacy.vaultAutoPause && !legacy.vaultAutoFocusSearch &&
                  legacy.vaultShowInspector && !legacy.vaultSidebarCollapsed &&
                  !legacy.hotkeyMigrated181 &&
                  legacy.vaultWindowWidth == 0f && legacy.vaultWindowHeight == 0f, "v1.8.0 UI settings legacy defaults");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
