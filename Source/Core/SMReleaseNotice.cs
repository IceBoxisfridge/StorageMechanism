using System;
using Verse;
using RimWorld;

namespace StorageMechanism
{
    // Update runs even while the clock is paused. Only the global settings remember
    // the release, so additional colonies and maps do not generate another notice.
    public sealed class SMReleaseNotice : GameComponent
    {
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

        public override void GameComponentUpdate()
        {
            if (finished || Current.ProgramState != ProgramState.Playing) return;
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
                finished = true;
                Open();
            }
            catch (Exception ex) { finished = true; Bootstrap.ReportError("ReleaseNotice",ex); }
        }

        internal static void Open()
        {
            var stack = Find.WindowStack;
            if (stack == null || stack.IsOpen<Dialog_SMWhatsNew>()) return;
            var notice = new Dialog_SMWhatsNew();
            stack.Add(notice);
            var settings = StorageMechanismMod.Settings;
            if (!stack.IsOpen(notice) || settings == null || settings.lastReleaseSeen == StorageMechanismMod.Version) return;
            if (System.Version.TryParse(settings.lastReleaseSeen,out var last) &&
                System.Version.TryParse(StorageMechanismMod.Version,out var current) && last > current) return;
            settings.lastReleaseSeen = StorageMechanismMod.Version;
            // ModSettings.Write only persists settings. It avoids forcing a map wealth recount.
            try { settings.Write(); }
            catch (Exception ex) { Bootstrap.ReportError("ReleaseNoticeSettings",ex); }
        }
    }
}
