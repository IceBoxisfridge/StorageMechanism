using System;
using System.Collections.Generic;
using LudeonTK;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // Dev Mode one-click research utilities for StorageMechanism (accessible both from
    // the Debug Actions menu and the Dev Mode button on the SM Research Tab).
    public static class SMDebugActions
    {
        [DebugAction("StorageMechanism", "Open SM Diagnostics Panel", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void OpenDiagnosticsPanel() { if (Find.CurrentMap != null) Find.WindowStack.Add(new Dialog_SMDevDiagnostics(Find.CurrentMap)); }

        [DebugAction("StorageMechanism", "Open SM Chip Policy Panel", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void OpenChipPolicyPanel() { if (Find.CurrentMap != null) Find.WindowStack.Add(new Dialog_SMChipPolicy(Find.CurrentMap)); }

        [DebugAction("StorageMechanism", "Open SM Pod & Caravan Console", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void OpenPodAndCaravanConsole() { if (Find.CurrentMap != null) Find.WindowStack.Add(new Dialog_SMPodAndCaravanLoad(Find.CurrentMap, Find.CurrentMap.Center)); }

        [DebugAction("StorageMechanism", "Trigger EMP on SM Units", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void TriggerEmpOnUnits()
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Find.CurrentMap);
            if (pool == null) return;
            for (int i = 0; i < pool.Units.Count; i++) pool.Units[i]?.ApplyEmpDisruption(40f);
        }

        [DebugAction("StorageMechanism", "Trigger SM Void Overload", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void TriggerVoidOverload()
        {
            if (Find.CurrentMap != null) SMVoidOverloadController.TriggerOverload(Find.CurrentMap);
        }

        [DebugAction("StorageMechanism", "Install SM Autonomic Chip (Selected)", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void InstallAutonomicChipSelected()
        {
            InstallChipOnSelected("SM_AutonomicLifeChip");
        }

        [DebugAction("StorageMechanism", "Install SM Nutrition Chip (Selected)", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void InstallNutritionChipSelected()
        {
            InstallChipOnSelected("SM_NutritionChip");
        }

        [DebugAction("StorageMechanism", "Install SM Direct-Link Chip (Selected)", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void InstallDirectLinkChipSelected()
        {
            InstallChipOnSelected("SM_DirectLinkChip");
        }

        private static void InstallChipOnSelected(string hediffDefName)
        {
            HediffDef chipDef = DefDatabase<HediffDef>.GetNamedSilentFail(hediffDefName);
            if (chipDef == null || Find.Selector == null) return;
            foreach (object obj in Find.Selector.SelectedObjects)
            {
                if (!(obj is Pawn p) || p.Dead || !p.RaceProps.Humanlike) continue;
                if (p.health.hediffSet.HasHediff(chipDef)) continue;
                BodyPartRecord torso = p.RaceProps.body.corePart;
                p.health.AddHediff(chipDef, torso);
            }
        }

        public const string ResearchTabDefName = "SM_ResearchTab";

        public static bool IsSMResearch(ResearchProjectDef proj)
        {
            if (proj == null)
            {
                return false;
            }
            if (proj.tab != null)
            {
                return proj.tab.defName == ResearchTabDefName;
            }
            return !string.IsNullOrEmpty(proj.defName) && proj.defName.StartsWith("SM_", StringComparison.Ordinal);
        }

        public static bool HasUnfinishedSMResearch()
        {
            if (Find.ResearchManager == null)
            {
                return false;
            }
            List<ResearchProjectDef> all = DefDatabase<ResearchProjectDef>.AllDefsListForReading;
            if (all == null)
            {
                return false;
            }
            for (int i = 0; i < all.Count; i++)
            {
                ResearchProjectDef proj = all[i];
                if (IsSMResearch(proj) && !proj.IsFinished)
                {
                    return true;
                }
            }
            return false;
        }

        [DebugAction("StorageMechanism", "Finish all SM research", allowedGameStates = AllowedGameStates.Playing)]
        public static void FinishAllSMResearch()
        {
            if (!Prefs.DevMode || Find.ResearchManager == null)
            {
                return;
            }
            List<ResearchProjectDef> all = DefDatabase<ResearchProjectDef>.AllDefsListForReading;
            if (all == null)
            {
                return;
            }
            int finished = 0;
            for (int i = 0; i < all.Count; i++)
            {
                ResearchProjectDef proj = all[i];
                if (IsSMResearch(proj) && !proj.IsFinished)
                {
                    Find.ResearchManager.FinishProject(proj, doCompletionDialog: false, researcher: null, doCompletionLetter: false);
                    finished++;
                }
            }
            if (finished > 0)
            {
                Messages.Message("SM_DebugFinishAllResearchDone".Translate(finished), MessageTypeDefOf.TaskCompletion, false);
                Log.Message("[StorageMechanism] [DEV] Finished all " + finished + " StorageMechanism research project(s).");
            }
            else
            {
                Messages.Message("SM_DebugFinishAllResearchNone".Translate(), MessageTypeDefOf.NeutralEvent, false);
            }
        }

        [DebugAction("StorageMechanism", "Finish SM research...", allowedGameStates = AllowedGameStates.Playing)]
        public static List<DebugActionNode> FinishSingleSMResearchMenu()
        {
            List<DebugActionNode> nodes = new List<DebugActionNode>();
            List<ResearchProjectDef> all = DefDatabase<ResearchProjectDef>.AllDefsListForReading;
            if (all == null)
            {
                return nodes;
            }
            for (int i = 0; i < all.Count; i++)
            {
                ResearchProjectDef proj = all[i];
                if (!IsSMResearch(proj))
                {
                    continue;
                }
                ResearchProjectDef captured = proj;
                string label = captured.LabelCap.ToString();
                if (captured.IsFinished)
                {
                    label += "SM_DebugDoneTag".Translate().ToString();
                }
                nodes.Add(new DebugActionNode(label, DebugActionType.Action, delegate
                {
                    FinishSingleSMResearch(captured);
                }));
            }
            return nodes;
        }

        public static void FinishSingleSMResearch(ResearchProjectDef proj)
        {
            if (!Prefs.DevMode || proj == null || !IsSMResearch(proj) || Find.ResearchManager == null)
            {
                return;
            }
            if (proj.IsFinished)
            {
                Messages.Message("SM_DebugFinishSingleResearchAlreadyDone".Translate(proj.LabelCap), MessageTypeDefOf.NeutralEvent, false);
                return;
            }
            Find.ResearchManager.FinishProject(proj, doCompletionDialog: false, researcher: null, doCompletionLetter: false);
            Messages.Message("SM_DebugFinishSingleResearchDone".Translate(proj.LabelCap), MessageTypeDefOf.TaskCompletion, false);
            Log.Message("[StorageMechanism] [DEV] Finished research project: " + proj.defName);
        }

        [DebugAction("StorageMechanism", "Record telemetry sample now", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void RecordTelemetrySampleNow()
        {
            if (!Prefs.DevMode || Find.CurrentMap == null) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Find.CurrentMap);
            if (pool == null) return;
            bool recorded = pool.RecordTelemetrySampleNow(forceUpdateCurrentDay: true);
            SMTelemetryHistoryState st = pool.TelemetryStore.State;
            if (recorded)
            {
                Messages.Message("SM_TelemetryDebugSampledMsg".Translate(st.Daily.Count, st.Quadrum.Count), MessageTypeDefOf.TaskCompletion, false);
            }
            else
            {
                Messages.Message("SM_TelemetryDebugSampleSkippedMsg".Translate(st.LastSampledDay + 1), MessageTypeDefOf.RejectInput, false);
            }
        }

        [DebugAction("StorageMechanism", "Open Global Grid Panel", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void OpenGlobalGridPanel()
        {
            if (!Prefs.DevMode || Find.CurrentMap == null) return;
            Find.WindowStack.Add(new Dialog_SMGlobalGrid(Find.CurrentMap));
        }

        [DebugAction("StorageMechanism", "Open SM Black Market Radio", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void OpenBlackMarketRadio()
        {
            if (!Prefs.DevMode || Find.CurrentMap == null) return;
            Find.WindowStack.Add(new Dialog_SMBlackMarket(Find.CurrentMap));
        }

        [DebugAction("StorageMechanism", "Reset SM Black Market Heat & Cooldown", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void ResetBlackMarketState()
        {
            if (!Prefs.DevMode || Find.CurrentMap == null) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Find.CurrentMap);
            if (pool == null) return;
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            pool.BlackMarket.DebugReset(now);
            Messages.Message("SM_BlackMarketDebugResetMsg".Translate(), MessageTypeDefOf.TaskCompletion, false);
        }

        [DebugAction("StorageMechanism", "Add +30 SM Black Market Heat", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void AddBlackMarketHeat()
        {
            if (!Prefs.DevMode || Find.CurrentMap == null) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Find.CurrentMap);
            if (pool == null) return;
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            pool.BlackMarket.AddHeat(now, 30f);
            Messages.Message("SM_BlackMarketDebugHeatMsg".Translate(Math.Round(pool.BlackMarket.Heat).ToString("0")), MessageTypeDefOf.NeutralEvent, false);
        }

        [DebugAction("StorageMechanism", "Open SM Milestones, Skins & Batch Eject", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void OpenMilestonesAndTools()
        {
            if (!Prefs.DevMode || Find.CurrentMap == null) return;
            Find.WindowStack.Add(new Dialog_SMMilestonesAndTools(Find.CurrentMap, Find.CurrentMap.Center));
        }

        [DebugAction("StorageMechanism", "Unlock All SM Milestones & Themes", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void UnlockAllMilestones()
        {
            if (!Prefs.DevMode) return;
            SMMilestoneProgressState st = SMVisualThemeService.GetState();
            if (st == null) return;
            st.DebugUnlockAll();
            Messages.Message("SM_S34DebugUnlockAllMsg".Translate(), MessageTypeDefOf.TaskCompletion, false);
        }
    }
}
