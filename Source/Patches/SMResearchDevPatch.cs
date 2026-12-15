using System;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // Draws a Dev Mode one-click "Finish all SM research" button at the top-right of the
    // SM_ResearchTab panel (beside vanilla's Edit toggle), working even when an SM project
    // is already the active research project or lacks prerequisites.
    [HarmonyPatch(typeof(MainTabWindow_Research), "DrawRightRect")]
    public static class Patch_MainTabWindow_Research_DevFinishAll
    {
        public static void Postfix(MainTabWindow_Research __instance, Rect rightOutRect)
        {
            if (!Prefs.DevMode || __instance == null)
            {
                return;
            }
            try
            {
                ResearchTabDef tab = __instance.CurTab;
                if (tab == null || tab.defName != SMDebugActions.ResearchTabDefName)
                {
                    return;
                }
                if (!SMDebugActions.HasUnfinishedSMResearch())
                {
                    return;
                }
                if (rightOutRect.width < 280f || rightOutRect.height < 30f)
                {
                    return;
                }
                Rect btnRect = new Rect(rightOutRect.xMax - 270f, rightOutRect.yMin, 184f, 22f);
                GameFont prevFont = Text.Font;
                try
                {
                    Text.Font = GameFont.Tiny;
                    if (Widgets.ButtonText(btnRect, "SM_DevFinishAllResearchBtn".Translate()))
                    {
                        SMDebugActions.FinishAllSMResearch();
                    }
                }
                finally
                {
                    Text.Font = prevFont;
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("Patch_MainTabWindow_Research_DevFinishAll", ex);
            }
        }
    }
}
