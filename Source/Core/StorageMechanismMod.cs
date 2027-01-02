using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    [DefOf]
    public static class SMKeyBindingDefOf
    {
        public static KeyBindingDef SM_OpenVaultHotkey;
        static SMKeyBindingDefOf() { DefOfHelper.EnsureInitializedInCtor(typeof(SMKeyBindingDefOf)); }
    }

    [DefOf]
    public static class SMJobDefOf
    {
        public static JobDef SM_DeliverConstruction;
        public static JobDef SM_FetchDoBillIngredients;
        public static JobDef SM_TakeMedicineAndTend;
        public static JobDef SM_TakeFoodAndEat;
        public static JobDef SM_DeliverRefuel;
        public static JobDef SM_TakeApparelAndWear;
        public static JobDef SM_DeliverUpgradeMaterial;
        public static JobDef SM_DeliverUpgradeFromPool;
        public static JobDef SM_DoUpgradeWork;
        public static JobDef SM_FixBrokenDownFromPool;
        public static JobDef SM_FeedPatientFromPool;
        [MayRequireBiotech] public static JobDef SM_BottleFeedBabyFromPool;
        public static JobDef SM_DeliverPrisonerFoodFromPool;
        public static JobDef SM_TakeAnimalFoodFromPool;
        public static JobDef SM_TakeDrugFromPool;
        public static JobDef SM_DeliverFacilityNutritionFromPool;
        public static JobDef SM_TakeSynthesizedMeal;

        static SMJobDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(SMJobDefOf));
        }
    }

    public sealed class SMUnitExtension : DefModExtension
    {
        public int slotCapacity = 512;
        public bool isCore = false;
        public int tier = 1;
        public bool isShipboard = false;
        public bool isInfiniteCapacity = false;
    }

    public sealed class StorageMechanismSettings : ModSettings
    {
        public float slotMultiplier = 1f;
        public int hopperIntervalTicks = 30;
        public bool showReleaseNotes = true;
        public string lastReleaseSeen = string.Empty;
        public bool directWorkbenchSupply = false;
        public bool directProductDeposit = false;
        public bool hidePoolWealth = false;
        public bool orbitalTradeDirectDeposit = true;
        public bool groundTradeVaultAccess = true;
        public bool enableCoreCryoCooling = true;
        public bool showMainTabButton = true;
        public bool vaultAutoPause = false;
        public bool vaultAutoFocusSearch = false;
        public bool vaultShowInspector = true;
        public bool vaultSidebarCollapsed = false;
        public bool vaultViewGrid = false;
        public int vaultQualityMin = -1;
        public bool vaultQualityExact = false;
        public string vaultModFilter = string.Empty;
        public bool vaultForbidOnWithdraw = false;
        public float vaultWindowWidth = 0f;
        public float vaultWindowHeight = 0f;
        public bool hotkeyMigrated180 = false;
        public bool hotkeyMigrated181 = false;
        public string customDefaultIntakePresetXml = string.Empty;
        public List<string> favoriteDefs = new List<string>();

        public void ApplyBalancePreset(int presetIndex)
        {
            if (presetIndex == 0) // Hardcore Industrial
            {
                slotMultiplier = 0.5f;
                directWorkbenchSupply = false;
                directProductDeposit = false;
                hidePoolWealth = false;
                orbitalTradeDirectDeposit = false;
                groundTradeVaultAccess = true;
                enableCoreCryoCooling = true;
            }
            else if (presetIndex == 2) // Casual Minimalist
            {
                slotMultiplier = 3.0f;
                directWorkbenchSupply = true;
                directProductDeposit = true;
                hidePoolWealth = true;
                orbitalTradeDirectDeposit = true;
                groundTradeVaultAccess = true;
                enableCoreCryoCooling = false;
            }
            else // Standard Recommended
            {
                slotMultiplier = 1.0f;
                directWorkbenchSupply = false;
                directProductDeposit = false;
                hidePoolWealth = false;
                orbitalTradeDirectDeposit = true;
                groundTradeVaultAccess = true;
                enableCoreCryoCooling = true;
            }
            slotMultiplier = SMCapacityMath.ClampMultiplier(slotMultiplier);
        }

        public bool IsFavorite(string defName)
            => !string.IsNullOrEmpty(defName) && favoriteDefs != null && favoriteDefs.Contains(defName);

        public bool ToggleFavorite(string defName)
        {
            if (string.IsNullOrEmpty(defName)) return false;
            if (favoriteDefs == null) favoriteDefs = new List<string>();
            if (favoriteDefs.Remove(defName)) return false;
            favoriteDefs.Add(defName);
            return true;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref showReleaseNotes, "smShowReleaseNotes", true);
            Scribe_Values.Look(ref lastReleaseSeen, "smLastReleaseSeen", string.Empty);
            Scribe_Values.Look(ref slotMultiplier, "slotMultiplier", SMCapacityMath.DefaultMultiplier);
            Scribe_Values.Look(ref hopperIntervalTicks, "hopperIntervalTicks", SMCapacityMath.DefaultHopperTicks);
            Scribe_Values.Look(ref directWorkbenchSupply, "directWorkbenchSupply", false);
            Scribe_Values.Look(ref directProductDeposit, "smDirectProductDeposit", false);
            Scribe_Values.Look(ref hidePoolWealth, "hidePoolWealth", false);
            Scribe_Values.Look(ref orbitalTradeDirectDeposit, "orbitalTradeDirectDeposit", true);
            Scribe_Values.Look(ref groundTradeVaultAccess, "smGroundTradeVaultAccess", true);
            Scribe_Values.Look(ref enableCoreCryoCooling, "smEnableCoreCryoCooling", true);
            Scribe_Values.Look(ref showMainTabButton, "smShowMainTabButton", true);
            Scribe_Values.Look(ref vaultAutoPause, "smVaultAutoPause", false);
            Scribe_Values.Look(ref vaultAutoFocusSearch, "smVaultAutoFocusSearch", false);
            Scribe_Values.Look(ref vaultShowInspector, "smVaultShowInspector", true);
            Scribe_Values.Look(ref vaultSidebarCollapsed, "smVaultSidebarCollapsed", false);
            Scribe_Values.Look(ref vaultViewGrid, "smVaultViewGrid", false);
            Scribe_Values.Look(ref vaultQualityMin, "smVaultQualityMin", -1);
            Scribe_Values.Look(ref vaultQualityExact, "smVaultQualityExact", false);
            Scribe_Values.Look(ref vaultModFilter, "smVaultModFilter", string.Empty);
            Scribe_Values.Look(ref vaultForbidOnWithdraw, "smVaultForbidOnWithdraw", false);
            Scribe_Values.Look(ref vaultWindowWidth, "smVaultWindowWidth", 0f);
            Scribe_Values.Look(ref vaultWindowHeight, "smVaultWindowHeight", 0f);
            Scribe_Values.Look(ref hotkeyMigrated180, "smHotkeyMigrated180", false);
            Scribe_Values.Look(ref hotkeyMigrated181, "smHotkeyMigrated181", false);
            Scribe_Values.Look(ref customDefaultIntakePresetXml, "customDefaultIntakePresetXml", string.Empty);
            Scribe_Collections.Look(ref favoriteDefs, "smFavoriteDefs", LookMode.Value);
            favoriteDefs ??= new List<string>();
            if (vaultQualityMin < -1 || vaultQualityMin > (int)QualityCategory.Legendary) vaultQualityMin = -1;
            vaultModFilter ??= string.Empty;
            slotMultiplier = SMCapacityMath.ClampMultiplier(slotMultiplier);
            hopperIntervalTicks = SMCapacityMath.ClampHopperTicks(hopperIntervalTicks);
        }
    }

    // Note: Harmony patching is performed exactly once in Bootstrap ([StaticConstructorOnStartup]),
    // never in this Mod constructor, to avoid double-patching.
    public sealed class StorageMechanismMod : Mod
    {
        public const string HarmonyId = "local.storagemechanism";
        public const string Version = "2.1.5";
        public const string ReleaseDate = "2027-01-02";

        public static StorageMechanismMod Instance { get; private set; }
        public static string ModRootDir { get; private set; }
        public static StorageMechanismSettings Settings { get; private set; }

        public StorageMechanismMod(ModContentPack content) : base(content)
        {
            Instance = this;
            ModRootDir = content != null ? content.RootDir : null;
            Settings = GetSettings<StorageMechanismSettings>();
        }

        public override string SettingsCategory()
        {
            return "SM_ModName".Translate();
        }

        private Vector2 settingsScroll;

        public override void DoSettingsWindowContents(Rect inRect)
        {
            float current = SMCapacityMath.ClampMultiplier(Settings.slotMultiplier);
            Settings.slotMultiplier = current;
            Rect view = new Rect(0f, 0f, inRect.width - 18f, 640f);
            Widgets.BeginScrollView(inRect, ref settingsScroll, view);
            Listing_Standard ls = new Listing_Standard();
            ls.Begin(view);
            Rect presetRow = ls.GetRect(30f);
            float pw = (presetRow.width - 12f) / 3f;
            if (Widgets.ButtonText(new Rect(presetRow.x, presetRow.y, pw, 28f), "SM_PresetHardcore".Translate())) Settings.ApplyBalancePreset(0);
            if (Widgets.ButtonText(new Rect(presetRow.x + pw + 6f, presetRow.y, pw, 28f), "SM_PresetStandard".Translate())) Settings.ApplyBalancePreset(1);
            if (Widgets.ButtonText(new Rect(presetRow.x + (pw + 6f) * 2f, presetRow.y, pw, 28f), "SM_PresetCasual".Translate())) Settings.ApplyBalancePreset(2);
            ls.Gap(6f);
            ls.Label("SM_SettingSlotMultiplier".Translate(current.ToString("0.0", CultureInfo.InvariantCulture)));
            Settings.slotMultiplier = SMCapacityMath.ClampMultiplier(
                ls.Slider(current, SMCapacityMath.MinMultiplier, SMCapacityMath.MaxMultiplier));
            ls.Label("SM_SettingSlotPreview".Translate(
                SMFormat.Exact(SMCapacityMath.ComputeUnitSlots(512, Settings.slotMultiplier)),
                SMFormat.Exact(SMCapacityMath.ComputeUnitSlots(2500, Settings.slotMultiplier)),
                SMFormat.Exact(SMCapacityMath.ComputeUnitSlots(12000, Settings.slotMultiplier)),
                SMFormat.Exact(SMCapacityMath.ComputeUnitSlots(60000, Settings.slotMultiplier)),
                SMFormat.Exact(SMCapacityMath.ComputeUnitSlots(250000, Settings.slotMultiplier)),
                SMFormat.Capacity(0L, true)));
            ls.Gap(6f);
            Settings.hopperIntervalTicks = SMCapacityMath.ClampHopperTicks(Settings.hopperIntervalTicks);
            ls.Label("SM_SettingHopperTicks".Translate(Settings.hopperIntervalTicks));
            Settings.hopperIntervalTicks = SMCapacityMath.ClampHopperTicks(
                Mathf.RoundToInt(ls.Slider(Settings.hopperIntervalTicks, SMCapacityMath.MinHopperTicks, SMCapacityMath.MaxHopperTicks)));
            ls.Gap(6f);
            ls.CheckboxLabeled("SM_SettingDirectWorkbench".Translate(), ref Settings.directWorkbenchSupply);
            ls.CheckboxLabeled("SM_SettingDirectProduct".Translate(), ref Settings.directProductDeposit);
            ls.CheckboxLabeled("SM_SettingHidePoolWealth".Translate(), ref Settings.hidePoolWealth);
            ls.CheckboxLabeled("SM_SettingOrbitalTradeDirectDeposit".Translate(), ref Settings.orbitalTradeDirectDeposit);
            ls.CheckboxLabeled("SM_SettingGroundTrade".Translate(), ref Settings.groundTradeVaultAccess);
            ls.CheckboxLabeled("SM_SettingCryoCooling".Translate(), ref Settings.enableCoreCryoCooling);
            ls.Gap(6f);
            ls.CheckboxLabeled("SM_SettingShowMainTab".Translate(), ref Settings.showMainTabButton);
            ls.CheckboxLabeled("SM_SettingVaultAutoPause".Translate(), ref Settings.vaultAutoPause);
            ls.CheckboxLabeled("SM_SettingVaultAutoFocus".Translate(), ref Settings.vaultAutoFocusSearch);
            ls.CheckboxLabeled("SM_WhatsNewAuto".Translate(), ref Settings.showReleaseNotes);
            if (ls.ButtonText("SM_WhatsNewTitle".Translate() + "   v" + Version + " (" + ReleaseDate + ")")) SMReleaseNotice.Open();
            ls.End();
            Widgets.EndScrollView();
        }

        public override void WriteSettings()
        {
            if (Settings != null)
            {
                Settings.slotMultiplier = SMCapacityMath.ClampMultiplier(Settings.slotMultiplier);
                Settings.hopperIntervalTicks = SMCapacityMath.ClampHopperTicks(Settings.hopperIntervalTicks);
            }
            base.WriteSettings();
            if (Current.ProgramState == ProgramState.Playing && Find.Maps != null)
            {
                for (int i = 0; i < Find.Maps.Count; i++)
                {
                    MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Find.Maps[i]);
                    if (pool != null)
                    {
                        pool.MarkDirty();
                    }
                    Find.Maps[i]?.wealthWatcher?.ForceRecount(false);
                }
            }
        }
    }

    [StaticConstructorOnStartup]
    public static class Bootstrap
    {
        static Bootstrap()
        {
            try
            {
                if (Harmony.HasAnyPatches(StorageMechanismMod.HarmonyId))
                {
                    Log.Warning("[StorageMechanism] Harmony patches already loaded. Skipping duplicate initialization. Enable only one copy (local or Steam Workshop).");
                    return;
                }
                Harmony harmony = new Harmony(StorageMechanismMod.HarmonyId);
                harmony.PatchAll(Assembly.GetExecutingAssembly());
                PawnScanIsolationPatch.Apply(harmony);
                SMDoBillPatches.Apply(harmony);
                SMSurgeryMenuPatches.TryApply(harmony);
                SMBuildMaterialMenu.TryApply(harmony);
                SMMechAndTowerPatches.TryApply(harmony);
                Patch_DoBillSkipAutoCraftedBench.TryPatchAutonomousWorkGivers(harmony);
                SMGravshipLifecyclePatch.TryApply(harmony);
                CeleTechSoftBridge.TryApply(harmony);
                SMMechModSoftBridge.Initialize();
                SMVehicleAndFactoryBridge.Initialize();
                Compat_MinesAndRimefeller.TryApply(harmony);
                SMDemandCompatHooks.TryApply(harmony);
                Compat_GtgAndCeleTechTrade.TryApply(harmony);
                Compat_VehicleRefuel.TryApply(harmony);
                Compat_EquipManager.TryApply(harmony);
                Compat_ExtraMods.TryApply(harmony);
                LongEventHandler.ExecuteWhenFinished(SMHotkeyMigration.TryRun);

                int count = 0;
                foreach (MethodBase m in harmony.GetPatchedMethods())
                {
                    count++;
                }
                Log.Message("[StorageMechanism] loaded v" + StorageMechanismMod.Version + "; Harmony patches applied: " + count);
            }
            catch (Exception ex)
            {
                Log.Error("[StorageMechanism] init failed: " + ex);
            }
        }

        public static void ReportError(string context, Exception ex)
        {
            if (ex == null)
            {
                return;
            }
            int key = (context + ":" + ex.GetType().FullName + ":" + ex.Message).GetHashCode() ^ 0x56564C54;
            Log.ErrorOnce("[StorageMechanism] " + context + ": " + ex, key);
        }
    }
}
