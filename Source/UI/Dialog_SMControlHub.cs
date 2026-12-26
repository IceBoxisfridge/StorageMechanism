using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public enum SMHubSection
    {
        Overview = 0,
        Production = 1,
        Economy = 2,
        Defense = 3,
        Logistics = 4,
        System = 5
    }

    // Unified v1.6.0 Control Console: consolidates Command Center, Logistics, Telemetry,
    // Global Grid, Black Market, Chip Policy, Pod/Caravan Loader, and Milestones/Skins
    // into one clean sidebar-driven hub without nested popups.
    public sealed class Dialog_SMControlHub : SMScrollableWindow
    {
        private static readonly Color Accent = new Color(0.40f, 0.92f, 0.81f);
        private static readonly Color Muted = new Color(0.72f, 0.78f, 0.84f);
        private static readonly Color SidebarBg = new Color(0.05f, 0.08f, 0.11f, 0.90f);
        private static readonly Color PaneBg = new Color(0.03f, 0.05f, 0.08f, 0.65f);

        private readonly Map map;
        private readonly IntVec3 dropCell;
        private readonly MapComponent_StoragePool pool;
        private SMHubSection section;
        private int subIndex;

        private Dialog_SMCommand commandPanel;
        private Dialog_SMLogistics logisticsPanel;
        private Dialog_SMTelemetryReport telemetryPanel;
        private Dialog_SMGlobalGrid gridPanel;
        private Dialog_SMBlackMarket blackMarketPanel;
        private Dialog_SMChipPolicy chipPolicyPanel;
        private Dialog_SMPodAndCaravanLoad podPanel;
        private Dialog_SMMilestonesAndTools toolsPanel;

        private static readonly string[] SectionKeys =
        {
            "SM_HubSecOverview",
            "SM_HubSecProduction",
            "SM_HubSecEconomy",
            "SM_HubSecDefense",
            "SM_HubSecLogistics",
            "SM_HubSecSystem"
        };

        public override Vector2 InitialSize => new Vector2(
            Mathf.Min(1120f, UI.screenWidth - 40f),
            Mathf.Min(720f, UI.screenHeight - 40f));

        public Dialog_SMControlHub(Map map, IntVec3 dropCell, SMHubSection startSection = SMHubSection.Overview, int startSub = 0, ThingDef focusDef = null)
        {
            this.map = map;
            this.dropCell = dropCell;
            pool = MapComponent_StoragePool.Get(map);
            section = startSection;
            subIndex = Math.Max(0, startSub);
            doCloseX = true;
            doCloseButton = true;
            draggable = true;
            resizeable = true;
            forcePause = false;
            absorbInputAroundWindow = false;
            if (focusDef != null && pool != null)
            {
                EnsureCommand().SelectTab(startSection == SMHubSection.Production ? 1 : 2, focusDef);
            }
        }

        public static void Open(Map map, IntVec3 dropCell, SMHubSection startSection = SMHubSection.Overview, int startSub = 0, ThingDef focusDef = null)
        {
            if (map == null || map.Disposed) return;
            Dialog_SMControlHub existing = Find.WindowStack.WindowOfType<Dialog_SMControlHub>();
            if (existing != null && existing.map == map)
            {
                existing.Navigate(startSection, startSub, focusDef);
                return;
            }
            existing?.Close(false);
            Find.WindowStack.Add(new Dialog_SMControlHub(map, dropCell, startSection, startSub, focusDef));
        }

        public static Command_Action CreateOpenHubGizmo(Map map, IntVec3 dropCell) => new Command_Action
        {
            defaultLabel = "SM_HubTitle".Translate(),
            defaultDesc = "SM_HubDesc".Translate(),
            icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_ArrayCore", false) ?? BaseContent.BadTex,
            action = () => Open(map, dropCell)
        };

        internal void Navigate(SMHubSection targetSection, int targetSub = 0, ThingDef focusDef = null)
        {
            section = targetSection;
            subIndex = Math.Max(0, targetSub);
            if (focusDef != null && pool != null)
            {
                EnsureCommand().SelectTab(targetSection == SMHubSection.Production ? 1 : 2, focusDef);
            }
        }

        private Dialog_SMCommand EnsureCommand()
        {
            if (commandPanel == null) commandPanel = new Dialog_SMCommand(pool) { EmbeddedMode = true };
            return commandPanel;
        }

        private Dialog_SMLogistics EnsureLogistics()
        {
            if (logisticsPanel == null) logisticsPanel = new Dialog_SMLogistics(map) { EmbeddedMode = true };
            return logisticsPanel;
        }

        private string[] GetSubTabKeys(SMHubSection sec)
        {
            switch (sec)
            {
                case SMHubSection.Overview:
                    return new[] { "SM_HubSubStatus", "SM_HubSubForecast", "SM_HubSubTelemetry" };
                case SMHubSection.Production:
                    return new[] { "SM_HubSubFactory" };
                case SMHubSection.Economy:
                    return new[] { "SM_HubSubWallet", "SM_HubSubBlackMarket" };
                case SMHubSection.Defense:
                    return new[] { "SM_HubSubCombat", "SM_HubSubCrates", "SM_HubSubKits", "SM_HubSubChips" };
                case SMHubSection.Logistics:
                    return SMPodLoaderLogic.IsPodConsoleUnlocked(map)
                        ? new[] { "SM_HubSubGrid", "SM_HubSubRoutes", "SM_HubSubPacks", "SM_HubSubPods", "SM_HubSubEvac", "SM_HubSubTech" }
                        : new[] { "SM_HubSubGrid", "SM_HubSubRoutes", "SM_HubSubPacks", "SM_HubSubEvac", "SM_HubSubTech" };
                default:
                    return new[] { "SM_HubSubSkins", "SM_HubSubAudit" };
            }
        }

        protected override void DrawContents(Rect rect)
        {
            if (map == null || map.Disposed || pool == null || Find.CurrentMap != map)
            {
                Close();
                return;
            }

            // Header
            Text.Font = GameFont.Medium;
            SMDialogControls.Label(new Rect(rect.x, rect.y, rect.width - 360f, 32f),
                "SM_HubTitle".Translate() + "  /  " + WorldComponent_SMGlobalGrid.FormatMapLabel(map));
            Text.Font = GameFont.Small;

            Color oldColor = GUI.color;
            GUI.color = Accent;
            Text.Anchor = TextAnchor.MiddleRight;
            SMDialogControls.Label(new Rect(rect.xMax - 356f, rect.y + 2f, 226f, 28f),
                "T" + pool.Tech + "  /  " + SMReadinessLogic.GetLabelKey(pool.ReadinessMode).Translate());
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = oldColor;

            if (Widgets.ButtonText(new Rect(rect.xMax - 122f, rect.y, 122f, 30f), "SM_OpenVaultLabel".Translate()))
            {
                if (Find.WindowStack.WindowOfType<Dialog_SMInventory>() == null)
                    Find.WindowStack.Add(new Dialog_SMInventory(map, dropCell));
            }

            float bodyY = rect.y + 38f;
            float bodyH = Mathf.Max(200f, rect.yMax - bodyY - 42f);

            // Left sidebar
            float sideW = 166f;
            Rect sideRect = new Rect(rect.x, bodyY, sideW, bodyH);
            Widgets.DrawBoxSolid(sideRect, SidebarBg);
            for (int i = 0; i < SectionKeys.Length; i++)
            {
                SMHubSection sec = (SMHubSection)i;
                Rect btn = new Rect(sideRect.x + 6f, sideRect.y + 8f + i * 44f, sideW - 12f, 38f);
                if (SMDialogControls.Choice(btn, SectionKeys[i].Translate(), section == sec))
                {
                    if (section != sec) { section = sec; subIndex = 0; }
                }
            }

            // Quick status readout in sidebar footer
            long spendable = SMBlackMarketEngine.GetPoolSilverCount(pool);
            pool.GetTotalSlotStats(out long usedSlots, out long totalSlots);
            GUI.color = Muted;
            Text.Font = GameFont.Tiny;
            float infoY = sideRect.yMax - 76f;
            SMDialogControls.Label(new Rect(sideRect.x + 8f, infoY, sideW - 16f, 22f),
                "SM_OSilverShort".Translate() + ": " + SMFormat.Compact(spendable));
            SMDialogControls.Label(new Rect(sideRect.x + 8f, infoY + 22f, sideW - 16f, 22f),
                "SM_OPointsShort".Translate() + ": " + SMFormat.Compact(pool.Ops.credits));
            SMDialogControls.Label(new Rect(sideRect.x + 8f, infoY + 44f, sideW - 16f, 22f),
                SMFormat.Compact(usedSlots) + " / " + SMFormat.Capacity(totalSlots, pool.HasInfiniteCapacity));
            Text.Font = GameFont.Small;
            GUI.color = oldColor;

            // Right pane: sub-tab strip + embedded active panel
            float paneX = sideRect.xMax + 10f;
            float paneW = Mathf.Max(320f, rect.xMax - paneX);
            string[] subKeys = GetSubTabKeys(section);
            if (subIndex >= subKeys.Length) subIndex = 0;

            float contentY = bodyY;
            if (subKeys.Length > 1)
            {
                float tabW = (paneW - (subKeys.Length - 1) * 4f) / subKeys.Length;
                for (int i = 0; i < subKeys.Length; i++)
                {
                    if (SMDialogControls.Choice(new Rect(paneX + i * (tabW + 4f), bodyY, tabW, 30f),
                        subKeys[i].Translate(), subIndex == i))
                    {
                        subIndex = i;
                    }
                }
                contentY = bodyY + 36f;
            }

            Rect paneRect = new Rect(paneX, contentY, paneW, Mathf.Max(140f, rect.yMax - contentY - 42f));
            Widgets.DrawBoxSolid(paneRect, PaneBg);
            DrawActiveSubPanel(paneRect.ContractedBy(6f));
        }

        private void DrawActiveSubPanel(Rect area)
        {
            switch (section)
            {
                case SMHubSection.Overview:
                    if (subIndex == 0) { var c = EnsureCommand(); c.SelectTab(0); c.DrawEmbedded(area); }
                    else if (subIndex == 1) { var l = EnsureLogistics(); l.SelectPage(0); l.DrawEmbedded(area); }
                    else { (telemetryPanel ??= new Dialog_SMTelemetryReport(map)).DrawEmbedded(area); }
                    break;
                case SMHubSection.Production:
                    { var c = EnsureCommand(); c.SelectTab(1); c.DrawEmbedded(area); }
                    break;
                case SMHubSection.Economy:
                    if (subIndex == 0) { var c = EnsureCommand(); c.SelectTab(2); c.DrawEmbedded(area); }
                    else { (blackMarketPanel ??= new Dialog_SMBlackMarket(map)).DrawEmbedded(area); }
                    break;
                case SMHubSection.Defense:
                    if (subIndex == 0) { var c = EnsureCommand(); c.SelectTab(3); c.DrawEmbedded(area); }
                    else if (subIndex == 1) { var l = EnsureLogistics(); l.SelectPage(1); l.DrawEmbedded(area); }
                    else if (subIndex == 2) { var l = EnsureLogistics(); l.SelectPage(2); l.DrawEmbedded(area); }
                    else { (chipPolicyPanel ??= new Dialog_SMChipPolicy(map)).DrawEmbedded(area); }
                    break;
                case SMHubSection.Logistics:
                    bool hasPods = SMPodLoaderLogic.IsPodConsoleUnlocked(map);
                    if (subIndex == 0) { (gridPanel ??= new Dialog_SMGlobalGrid(map)).DrawEmbedded(area); }
                    else if (subIndex == 1) { var l = EnsureLogistics(); l.SelectPage(3); l.DrawEmbedded(area); }
                    else if (subIndex == 2) { var c = EnsureCommand(); c.SelectTab(4); c.DrawEmbedded(area); }
                    else if (hasPods && subIndex == 3) { (podPanel ??= new Dialog_SMPodAndCaravanLoad(map, dropCell)).DrawEmbedded(area); }
                    else if ((!hasPods && subIndex == 3) || (hasPods && subIndex == 4))
                    { var c = EnsureCommand(); c.SelectTab(6); c.DrawEmbedded(area); }
                    else { var c = EnsureCommand(); c.SelectTab(5); c.DrawEmbedded(area); }
                    break;
                default:
                    if (subIndex == 0) { (toolsPanel ??= new Dialog_SMMilestonesAndTools(map, dropCell)).DrawEmbedded(area); }
                    else { var c = EnsureCommand(); c.SelectTab(7); c.DrawEmbedded(area); }
                    break;
            }
        }
    }
}
