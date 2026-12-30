using System;
using HarmonyLib;
using RimWorld;
using Verse;
using UnityEngine;

namespace StorageMechanism
{
    // Achtung! (Brrainz.ModFeatures) popup trigger mechanism:
    // Game.FinalizeInit schedules the dialog once a save/new game finishes loading,
    // and Root.Update opens it on the first clean playing frame (never on the Main Menu).
    public sealed class SMReleaseNotice : GameComponent
    {
        private static bool pendingAfterFinalizeInit;
        private static bool sessionOpened;
        private static int readyFrames;
        public bool iceboxPolicyMigrated;

        public SMReleaseNotice(Game game) { }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            // New games already initialize vanilla default FoodPolicies with SM_IceboxNutrientPaste included.
            iceboxPolicyMigrated = true;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref iceboxPolicyMigrated, "smIceboxPolicyMigrated", false);
        }

        internal static bool Needed(StorageMechanismSettings settings, string version)
        {
            if (settings == null || !settings.showReleaseNotes || string.IsNullOrEmpty(version)) return false;
            if (settings.lastReleaseSeen == version) return false;
            // Rolling back a local installation must not replay old announcements.
            return !System.Version.TryParse(settings.lastReleaseSeen, out var last) ||
                   !System.Version.TryParse(version, out var next) || next.CompareTo(last) > 0;
        }

        internal static bool Advance(ref int frames, bool ready)
        {
            frames = ready ? frames + 1 : 0;
            return frames >= 12;
        }

        internal static bool ShouldRecordSeen(string currentSeen, string version, bool dontShowThisVersion)
        {
            if (!dontShowThisVersion || string.IsNullOrEmpty(version) || currentSeen == version) return false;
            if (System.Version.TryParse(currentSeen, out var last) &&
                System.Version.TryParse(version, out var cur) && last > cur) return false;
            return true;
        }

        internal static void NotifyGameFinalized()
        {
            if (sessionOpened) return;
            StorageMechanismSettings settings = StorageMechanismMod.Settings;
            if (settings == null || !Needed(settings, StorageMechanismMod.Version)) return;
            pendingAfterFinalizeInit = true;
            readyFrames = 0;
        }

        internal static void TryOpenOnRootUpdate()
        {
            if (!pendingAfterFinalizeInit || sessionOpened) return;
            if (Current.ProgramState != ProgramState.Playing)
            {
                pendingAfterFinalizeInit = false;
                readyFrames = 0;
                return;
            }
            try
            {
                StorageMechanismSettings settings = StorageMechanismMod.Settings;
                if (settings == null || !Needed(settings, StorageMechanismMod.Version))
                {
                    pendingAfterFinalizeInit = false;
                    return;
                }
                WindowStack stack = Find.WindowStack;
                bool ready = !LongEventHandler.AnyEventNowOrWaiting &&
                             Find.CurrentMap != null && !Find.CurrentMap.Disposed &&
                             !TutorSystem.TutorialMode &&
                             stack != null && !stack.WindowsForcePause &&
                             !stack.NonImmediateDialogWindowOpen &&
                             !stack.AnyWindowAbsorbingAllInput;
                if (!Advance(ref readyFrames, ready)) return;
                pendingAfterFinalizeInit = false;
                sessionOpened = true;
                Open(autoTriggered: true);
            }
            catch (Exception ex)
            {
                pendingAfterFinalizeInit = false;
                Bootstrap.ReportError("ReleaseNotice", ex);
            }
        }

        public override void GameComponentUpdate()
        {
            if (Current.ProgramState == ProgramState.Playing &&
                StorageMechanismMod.Settings != null && !StorageMechanismMod.Settings.hotkeyMigrated181)
                SMHotkeyMigration.TryRun();
        }

        internal static void Open(bool autoTriggered = false)
        {
            var stack = Find.WindowStack;
            if (stack == null || stack.IsOpen<Dialog_SMWhatsNew>()) return;
            // Record current version immediately on auto-open so Alt+F4 / reload never replays the popup every launch.
            if (autoTriggered)
            {
                CommitDismissal(dontShowThisVersion: true);
            }
            stack.Add(new Dialog_SMWhatsNew(autoTriggered));
        }

        internal static void CommitDismissal(bool dontShowThisVersion)
        {
            StorageMechanismSettings settings = StorageMechanismMod.Settings;
            bool neverAuto = settings != null && !settings.showReleaseNotes;
            CommitDismissal(dontShowThisVersion, neverAuto);
        }

        internal static void CommitDismissal(bool dontShowThisVersion, bool neverShowAutomatically)
        {
            var settings = StorageMechanismMod.Settings;
            if (settings == null) return;
            string current = StorageMechanismMod.Version;
            bool dirty = false;
            bool desiredShow = !neverShowAutomatically;
            if (settings.showReleaseNotes != desiredShow)
            {
                settings.showReleaseNotes = desiredShow;
                dirty = true;
            }
            if (ShouldRecordSeen(settings.lastReleaseSeen, current, dontShowThisVersion || neverShowAutomatically))
            {
                settings.lastReleaseSeen = current;
                dirty = true;
            }
            else if (!dontShowThisVersion && !neverShowAutomatically && settings.lastReleaseSeen == current)
            {
                settings.lastReleaseSeen = string.Empty;
                dirty = true;
            }
            if (!dirty) return;
            // ModSettings.Write only persists settings. It avoids forcing a map wealth recount.
            try { settings.Write(); }
            catch (Exception ex) { Bootstrap.ReportError("ReleaseNoticeSettings", ex); }
        }
    }

    // Mirrors Brrainz.ModFeatures (Achtung!): schedule on Game.FinalizeInit, open in Root.Update.
    [HarmonyPatch(typeof(Game), nameof(Game.FinalizeInit))]
    internal static class Patch_GameFinalizeInitReleaseNotice
    {
        private static void Postfix()
        {
            try { SMReleaseNotice.NotifyGameFinalized(); }
            catch (Exception ex) { Bootstrap.ReportError("GameFinalizeInitReleaseNotice", ex); }
        }
    }

    [HarmonyPatch(typeof(Root), nameof(Root.Update))]
    internal static class Patch_RootUpdateReleaseNotice
    {
        private static void Postfix()
        {
            try { SMReleaseNotice.TryOpenOnRootUpdate(); }
            catch (Exception ex) { Bootstrap.ReportError("RootUpdateReleaseNotice", ex); }
        }
    }

    // v1.8.0 moved the default vault key from V to I / Alpha5, and v1.8.1 moved to I / U.
    // RimWorld persists every binding in KeyPrefs.xml, so existing players keep old defaults unless migrated.
    // Migrate on the main thread, verify SetBinding + read-back before marking done, and never overwrite custom keys.
    internal static class SMHotkeyMigration
    {
        internal static bool ShouldMigrate(bool alreadyDone, KeyCode currentA, KeyCode currentB)
            => !alreadyDone && (
                (currentA == KeyCode.V && currentB == KeyCode.None) ||
                (currentA == KeyCode.I && currentB == KeyCode.Alpha5));

        internal static void TryRun()
        {
            try
            {
                StorageMechanismSettings settings = StorageMechanismMod.Settings;
                KeyBindingDef def = SMKeyBindingDefOf.SM_OpenVaultHotkey;
                KeyPrefsData data = KeyPrefs.KeyPrefsData;
                if (settings == null || def == null || data == null || settings.hotkeyMigrated181) return;

                KeyCode a = data.GetBoundKeyCode(def, KeyPrefs.BindingSlot.A);
                KeyCode b = data.GetBoundKeyCode(def, KeyPrefs.BindingSlot.B);

                if (ShouldMigrate(settings.hotkeyMigrated181, a, b))
                {
                    bool okA = data.SetBinding(def, KeyPrefs.BindingSlot.A, def.defaultKeyCodeA);
                    bool okB = data.SetBinding(def, KeyPrefs.BindingSlot.B, def.defaultKeyCodeB);
                    KeyCode verifyA = data.GetBoundKeyCode(def, KeyPrefs.BindingSlot.A);
                    KeyCode verifyB = data.GetBoundKeyCode(def, KeyPrefs.BindingSlot.B);
                    if (!okA || !okB || verifyA != def.defaultKeyCodeA || verifyB != def.defaultKeyCodeB)
                    {
                        Log.Warning("[StorageMechanism] Vault hotkey migration verification failed; will retry on next launch.");
                        return;
                    }
                    KeyPrefs.Save();
                    Log.Message("[StorageMechanism] Vault hotkey migrated from " + a + " / " + b + " to " + def.defaultKeyCodeA + " / " + def.defaultKeyCodeB + ".");
                }
                settings.hotkeyMigrated180 = true;
                settings.hotkeyMigrated181 = true;
                settings.Write();
            }
            catch (Exception ex) { Bootstrap.ReportError("HotkeyMigration", ex); }
        }
    }
}
