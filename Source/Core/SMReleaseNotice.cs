using System;
using HarmonyLib;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // Achtung!-style login notice: pops up on the RimWorld Main Menu once ready,
    // with a GameComponentUpdate fallback when Quickstart bypasses the entry screen.
    public sealed class SMReleaseNotice : GameComponent
    {
        private static int entryReadyFrames;
        private static bool sessionOpened;
        private bool finished;
        private int readyFrames;

        public SMReleaseNotice(Game game) { }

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

        internal static void TryOpenOnMainMenu()
        {
            if (sessionOpened || Current.ProgramState != ProgramState.Entry) return;
            var settings = StorageMechanismMod.Settings;
            if (settings == null || !Needed(settings, StorageMechanismMod.Version)) return;
            var stack = Find.WindowStack;
            bool ready = !LongEventHandler.AnyEventNowOrWaiting &&
                         stack != null && !stack.NonImmediateDialogWindowOpen &&
                         !stack.AnyWindowAbsorbingAllInput;
            if (!Advance(ref entryReadyFrames, ready)) return;
            sessionOpened = true;
            Open(autoTriggered: true);
        }

        public override void GameComponentUpdate()
        {
            if (Current.ProgramState == ProgramState.Playing &&
                StorageMechanismMod.Settings != null && !StorageMechanismMod.Settings.hotkeyMigrated181)
                SMHotkeyMigration.TryRun();
            if (finished || Current.ProgramState != ProgramState.Playing) return;
            if (sessionOpened) { finished = true; return; }
            try
            {
                var settings = StorageMechanismMod.Settings;
                if (settings == null) return;
                if (!Needed(settings, StorageMechanismMod.Version)) { finished = true; return; }
                var stack = Find.WindowStack;
                if (!Advance(ref readyFrames, !LongEventHandler.AnyEventNowOrWaiting &&
                    Find.CurrentMap != null && !Find.CurrentMap.Disposed && !TutorSystem.TutorialMode &&
                    stack != null && !stack.WindowsForcePause && !stack.NonImmediateDialogWindowOpen &&
                    !stack.AnyWindowAbsorbingAllInput)) return;
                sessionOpened = true;
                finished = true;
                Open(autoTriggered: true);
            }
            catch (Exception ex) { finished = true; Bootstrap.ReportError("ReleaseNotice", ex); }
        }

        internal static void Open(bool autoTriggered = false)
        {
            var stack = Find.WindowStack;
            if (stack == null || stack.IsOpen<Dialog_SMWhatsNew>()) return;
            stack.Add(new Dialog_SMWhatsNew(autoTriggered));
        }

        internal static void CommitDismissal(bool dontShowThisVersion)
        {
            var settings = StorageMechanismMod.Settings;
            if (settings == null) return;
            string current = StorageMechanismMod.Version;
            bool dirty = false;
            if (ShouldRecordSeen(settings.lastReleaseSeen, current, dontShowThisVersion))
            {
                settings.lastReleaseSeen = current;
                dirty = true;
            }
            else if (!dontShowThisVersion && settings.lastReleaseSeen == current)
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

    [HarmonyPatch(typeof(MainMenuDrawer), nameof(MainMenuDrawer.MainMenuOnGUI))]
    internal static class Patch_MainMenuReleaseNotice
    {
        private static void Postfix()
        {
            try { SMReleaseNotice.TryOpenOnMainMenu(); }
            catch (Exception ex) { Bootstrap.ReportError("MainMenuReleaseNotice", ex); }
        }
    }
}
