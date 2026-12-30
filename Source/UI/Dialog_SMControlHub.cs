using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public enum SMHubSection
    {
        Inventory = 0,
        Overview = 1,
        Production = 2,
        Nutrition = 3,
        Economy = 4,
        Defense = 5,
        Logistics = 6,
        System = 7
    }

    // Unified v1.8.0 StorageMechanism Workbench:
    // Single-window hub combining Inventory + Control Console with glanceable HUD,
    // collapsible sidebar, alert banner, readiness pill, and auto-pause toggle.
    public sealed class Dialog_SMControlHub : SMScrollableWindow
    {
        private static readonly Color SidebarBg = new Color(0.05f, 0.08f, 0.11f, 0.92f);
        private static readonly Color PaneBg = new Color(0.03f, 0.05f, 0.08f, 0.65f);

        private readonly Map map;
        private IntVec3 dropCell;
        private readonly MapComponent_StoragePool pool;
        private SMHubSection section;
        private int subIndex;

        private Dialog_SMInventory inventoryPanel;
        private Dialog_SMCommand commandPanel;
        private Dialog_SMLogistics logisticsPanel;
        private Dialog_SMTelemetryReport telemetryPanel;
        private Dialog_SMGlobalGrid gridPanel;
        private Dialog_SMBlackMarket blackMarketPanel;
        private Dialog_SMChipPolicy chipPolicyPanel;
        private Dialog_SMPodAndCaravanLoad podPanel;
        private Dialog_SMMilestonesAndTools toolsPanel;
        private Dialog_SMNutritionPanel nutritionPanel;

        private static readonly string[] SectionKeys =
        {
            "SM_OpenVaultLabel",
            "SM_HubSecOverview",
            "SM_HubSecProduction",
            "SM_HubSecNutrition",
            "SM_HubSecEconomy",
            "SM_HubSecDefense",
            "SM_HubSecLogistics",
            "SM_HubSecSystem"
        };

        private static readonly string[] CompactSectionKeys =
        {
            "SM_HubShortInv",
            "SM_HubShortOverview",
            "SM_HubShortProd",
            "SM_HubShortNut",
            "SM_HubShortEcon",
            "SM_HubShortDef",
            "SM_HubShortLogi",
            "SM_HubShortSys"
        };

        internal Map HubMap => map;

        public override Vector2 InitialSize
        {
            get
            {
                float maxW = Mathf.Max(820f, UI.screenWidth - 40f);
                float maxH = Mathf.Max(580f, UI.screenHeight - 40f);
                StorageMechanismSettings s = StorageMechanismMod.Settings;
                float prefW = s != null && s.vaultWindowWidth >= 780f ? s.vaultWindowWidth : 1140f;
                float prefH = s != null && s.vaultWindowHeight >= 540f ? s.vaultWindowHeight : 720f;
                return new Vector2(Mathf.Min(prefW, maxW), Mathf.Min(prefH, maxH));
            }
        }

        public Dialog_SMControlHub(Map map, IntVec3 dropCell, SMHubSection startSection = SMHubSection.Inventory, int startSub = 0, ThingDef focusDef = null)
        {
            this.map = map;
            this.dropCell = dropCell;
            pool = MapComponent_StoragePool.Get(map);
            section = startSection;
            subIndex = Math.Max(0, startSub);
            doCloseX = true;
            doCloseButton = false;
            draggable = true;
            resizeable = true;
            forcePause = StorageMechanismMod.Settings?.vaultAutoPause == true;
            absorbInputAroundWindow = false;
            if (focusDef != null && pool != null)
            {
                EnsureCommand().SelectTab(startSection == SMHubSection.Production ? 1 : 2, focusDef);
            }
            if (section == SMHubSection.Inventory)
            {
                EnsureInventory().RequestAutoFocusIfEnabled();
            }
        }

        public static void Open(Map map, IntVec3 dropCell, SMHubSection startSection = SMHubSection.Inventory, int startSub = 0, ThingDef focusDef = null)
        {
            if (map == null || map.Disposed) return;
            Find.WindowStack.WindowOfType<Dialog_SMInventory>()?.Close(false);
            Dialog_SMControlHub existing = Find.WindowStack.WindowOfType<Dialog_SMControlHub>();
            if (existing != null && existing.map == map)
            {
                existing.UpdateDropCell(dropCell);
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
            action = () => Open(map, dropCell, SMHubSection.Overview)
        };

        public override void PreClose()
        {
            base.PreClose();
            StorageMechanismSettings s = StorageMechanismMod.Settings;
            if (s != null && windowRect.width >= 780f && windowRect.height >= 540f)
            {
                if (Mathf.Abs(s.vaultWindowWidth - windowRect.width) > 4f ||
                    Mathf.Abs(s.vaultWindowHeight - windowRect.height) > 4f)
                {
                    s.vaultWindowWidth = windowRect.width;
                    s.vaultWindowHeight = windowRect.height;
                    s.Write();
                }
            }
        }

        internal void UpdateDropCell(IntVec3 newDropCell)
        {
            if (!newDropCell.IsValid) return;
            dropCell = newDropCell;
            inventoryPanel?.UpdateDropCell(newDropCell);
            podPanel?.UpdateDropCell(newDropCell);
            toolsPanel?.UpdateDropCell(newDropCell);
        }

        internal void Navigate(SMHubSection targetSection, int targetSub = 0, ThingDef focusDef = null)
        {
            if (section != targetSection && section == SMHubSection.Inventory) inventoryPanel?.ResetRowOrder();
            section = targetSection;
            subIndex = Math.Max(0, targetSub);
            if (focusDef != null && pool != null)
            {
                EnsureCommand().SelectTab(targetSection == SMHubSection.Production ? 1 : 2, focusDef);
            }
            if (targetSection == SMHubSection.Inventory)
            {
                EnsureInventory().RequestAutoFocusIfEnabled();
            }
        }

        private Dialog_SMInventory EnsureInventory()
        {
            if (inventoryPanel == null) inventoryPanel = new Dialog_SMInventory(map, dropCell) { EmbeddedMode = true };
            return inventoryPanel;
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
                case SMHubSection.Inventory:
                    return Array.Empty<string>();
                case SMHubSection.Overview:
                    return new[] { "SM_HubSubStatus", "SM_HubSubForecast", "SM_HubSubTelemetry" };
                case SMHubSection.Production:
                    return new[] { "SM_HubSubFactory" };
                case SMHubSection.Nutrition:
                    return Array.Empty<string>();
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
            if (SMInventoryInput.TryCloseWindowOnHotkey(this)) return;

            float y = rect.y;
            DrawHudHeader(new Rect(rect.x, y, rect.width, 32f));
            y += 38f;

            float alertH = DrawAlertBannerIfNeeded(rect.x, y, rect.width);
            if (alertH > 0f) y += alertH + 6f;

            float bodyH = Mathf.Max(220f, rect.yMax - y);
            bool collapsed = StorageMechanismMod.Settings?.vaultSidebarCollapsed == true;
            float sideW = collapsed ? 54f : 158f;
            Rect sideRect = new Rect(rect.x, y, sideW, bodyH);
            DrawSidebar(sideRect, collapsed);

            float paneX = sideRect.xMax + 8f;
            float paneW = Mathf.Max(320f, rect.xMax - paneX);
            string[] subKeys = GetSubTabKeys(section);
            if (subKeys.Length > 0 && subIndex >= subKeys.Length) subIndex = 0;

            float contentY = y;
            if (subKeys.Length > 1)
            {
                float tabW = (paneW - (subKeys.Length - 1) * 4f) / subKeys.Length;
                for (int i = 0; i < subKeys.Length; i++)
                {
                    if (SMDialogControls.Choice(new Rect(paneX + i * (tabW + 4f), y, tabW, 28f),
                        subKeys[i].Translate(), subIndex == i))
                    {
                        UI.UnfocusCurrentControl();
                        subIndex = i;
                    }
                }
                contentY = y + 34f;
            }

            Rect paneRect = new Rect(paneX, contentY, paneW, Mathf.Max(140f, rect.yMax - contentY));
            Widgets.DrawBoxSolid(paneRect, PaneBg);
            DrawActiveSubPanel(paneRect.ContractedBy(6f));
        }

        private void DrawHudHeader(Rect header)
        {
            Color prevColor = GUI.color;
            float right = header.xMax - 12f;

            // [?] Release notes + [Sweep] 1-click battlefield vacuum shortcut
            right -= 32f;
            Rect helpRect = new Rect(right, header.y + 1f, 30f, 28f);
            TooltipHandler.TipRegion(helpRect, "SM_WhatsNewTitle".Translate() + "  v" + StorageMechanismMod.Version);
            if (Widgets.ButtonText(helpRect, "?")) { UI.UnfocusCurrentControl(); SMReleaseNotice.Open(); }
            right -= 88f;
            Rect sweepRect = new Rect(right, header.y + 1f, 82f, 28f);
            GUI.color = SMInventoryVisuals.AccentCyan;
            TooltipHandler.TipRegion(sweepRect, "SM_SweepDesignatorDesc".Translate());
            if (Widgets.ButtonText(sweepRect, "SM_HudSweepShort".Translate())) { UI.UnfocusCurrentControl(); Close(false); Designator_SMVoidSweep.ActivateSweepMode(); return; }
            GUI.color = prevColor;

            // [Pause] Auto-pause toggle
            right -= 64f;
            bool autoPause = StorageMechanismMod.Settings?.vaultAutoPause == true;
            Rect pauseRect = new Rect(right, header.y + 1f, 58f, 28f);
            if (autoPause) GUI.color = SMInventoryVisuals.WarnAmber;
            TooltipHandler.TipRegion(pauseRect, "SM_HudAutoPauseHint".Translate());
            if (Widgets.ButtonText(pauseRect, autoPause ? "SM_HudPauseOn".Translate() : "SM_HudPauseOff".Translate()))
            {
                UI.UnfocusCurrentControl();
                autoPause = !autoPause;
                forcePause = autoPause;
                if (StorageMechanismMod.Settings != null)
                {
                    StorageMechanismMod.Settings.vaultAutoPause = autoPause;
                    StorageMechanismMod.Settings.Write();
                }
            }
            GUI.color = prevColor;

            // Readiness 1-click mode pill
            right -= 126f;
            Rect readyRect = new Rect(right, header.y + 1f, 120f, 28f);
            GUI.color = SMInventoryVisuals.GetReadinessColor(pool.ReadinessMode);
            TooltipHandler.TipRegion(readyRect, "SM_ReadinessGizmoDesc".Translate());
            if (Widgets.ButtonText(readyRect, SMReadinessLogic.GetLabelKey(pool.ReadinessMode).Translate()))
            {
                UI.UnfocusCurrentControl();
                OpenReadinessMenu();
            }
            GUI.color = prevColor;

            // Spendable Silver pill (click -> Economy/Wallet)
            right -= 154f;
            long spendable = SMBlackMarketEngine.GetPoolSilverCount(pool);
            int keepSilver = pool.Ops?.Get("Silver")?.keep ?? 0;
            Rect silverRect = new Rect(right, header.y + 1f, 148f, 28f);
            string silverText = keepSilver > 0
                ? "SM_HudSilverKeep".Translate(SMFormat.Compact(spendable), SMFormat.Compact(keepSilver)).ToString()
                : "SM_HudSilverOnly".Translate(SMFormat.Compact(spendable)).ToString();
            TooltipHandler.TipRegion(silverRect, "SM_HudSilverTooltip".Translate(SMFormat.Exact(spendable), SMFormat.Exact(keepSilver)));
            if (Widgets.ButtonText(silverRect, silverText.Truncate(silverRect.width - 8f)))
            {
                UI.UnfocusCurrentControl();
                Navigate(SMHubSection.Economy, 0, ThingDefOf.Silver);
            }

            // Capacity bar
            right -= 206f;
            pool.GetTotalSlotStats(out long usedSlots, out long totalSlots);
            SMInventoryVisuals.DrawCapacityBar(
                new Rect(right, header.y + 1f, 198f, 28f),
                usedSlots, totalSlots, pool.HasInfiniteCapacity, pool.ActiveUnitCount, pool.ActiveTerminalCount);

            // Title + Map + Tech badge on left
            float titleW = Mathf.Max(100f, right - header.x - 10f);
            Text.Font = GameFont.Medium;
            SMDialogControls.Label(new Rect(header.x, header.y, titleW, 32f),
                "SM_HubBrandShort".Translate() + " · " + WorldComponent_SMGlobalGrid.FormatMapLabel(map) + " (T" + pool.Tech + ")");
            Text.Font = GameFont.Small;
            GUI.color = prevColor;
        }

        private float DrawAlertBannerIfNeeded(float x, float y, float w)
        {
            if (pool.IsOrbitalScanActive)
            {
                Rect banner = new Rect(x, y, w, 30f);
                Widgets.DrawBoxSolid(banner, new Color(0.45f, 0.12f, 0.10f, 0.85f));
                Color prev = GUI.color;
                GUI.color = SMInventoryVisuals.AlertCoral;
                Widgets.DrawBox(banner, 1);
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.MiddleLeft;
                SMDialogControls.Label(new Rect(x + 10f, y, w - 184f, 30f),
                    "SM_HudScanAlert".Translate(pool.OrbitalScanHoursRemaining.ToString("0.0")));
                Text.Anchor = TextAnchor.UpperLeft;
                if (pool.ReadinessMode != SMReadinessMode.EmergencySilent &&
                    Widgets.ButtonText(new Rect(banner.xMax - 168f, y + 3f, 162f, 24f), "SM_HudSwitchSilentBtn".Translate()))
                {
                    int released = pool.SetReadinessMode(SMReadinessMode.EmergencySilent);
                    Messages.Message("SM_ReadinessSilentReleased".Translate(released), MessageTypeDefOf.NeutralEvent, false);
                }
                GUI.color = prev;
                return 30f;
            }
            if (pool.HasCryoItems)
            {
                Rect banner = new Rect(x, y, w, 30f);
                Widgets.DrawBoxSolid(banner, new Color(0.08f, 0.22f, 0.34f, 0.85f));
                Color prev = GUI.color;
                GUI.color = SMInventoryVisuals.CryoIce;
                Widgets.DrawBox(banner, 1);
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.MiddleLeft;
                SMDialogControls.Label(new Rect(x + 10f, y, w - 184f, 30f),
                    "SM_HudCryoAlert".Translate(pool.CryoVault.FrozenStackCount));
                Text.Anchor = TextAnchor.UpperLeft;
                if (Widgets.ButtonText(new Rect(banner.xMax - 168f, y + 3f, 162f, 24f),
                    "SM_CryoThawGizmoLabel".Translate(pool.CryoVault.FrozenStackCount)))
                {
                    pool.ThawCryoVaultWithFeedback();
                }
                GUI.color = prev;
                return 30f;
            }
            return 0f;
        }

        private void DrawSidebar(Rect sideRect, bool collapsed)
        {
            Widgets.DrawBoxSolid(sideRect, SidebarBg);
            Color prev = GUI.color;
            for (int i = 0; i < SectionKeys.Length; i++)
            {
                SMHubSection sec = (SMHubSection)i;
                Rect btn = new Rect(sideRect.x + 5f, sideRect.y + 8f + i * 42f, sideRect.width - 10f, 36f);
                string label = (collapsed ? CompactSectionKeys[i] : SectionKeys[i]).Translate();
                string tip = SectionKeys[i].Translate();
                if (SMDialogControls.Choice(btn, label, section == sec, tip))
                {
                    if (section != sec) { UI.UnfocusCurrentControl(); Navigate(sec); }
                }
            }

            // Labeled release notes + quick tutorial entry (was a tiny "?" in the header; easy to miss).
            Rect guideBtn = new Rect(sideRect.x + 5f, sideRect.yMax - 68f, sideRect.width - 10f, 30f);
            GUI.color = SMInventoryVisuals.AccentCyan;
            TooltipHandler.TipRegion(guideBtn, "SM_WhatsNewTitle".Translate() + "  v" + StorageMechanismMod.Version);
            if (Widgets.ButtonText(guideBtn, collapsed ? "?" : "SM_WhatsNewTitle".Translate().ToString())) { UI.UnfocusCurrentControl(); SMReleaseNotice.Open(); }
            GUI.color = prev;

            float lastSectionBottom = sideRect.y + 8f + SectionKeys.Length * 42f;
            float infoY = sideRect.yMax - 92f;
            if (!collapsed && infoY > lastSectionBottom + 4f)
            {
                GUI.color = SMInventoryVisuals.MutedText;
                Text.Font = GameFont.Tiny;
                SMDialogControls.Label(new Rect(sideRect.x + 8f, infoY, sideRect.width - 16f, 20f),
                    "SM_OPointsShort".Translate() + ": " + SMFormat.Compact(pool.Ops.credits));
                Text.Font = GameFont.Small;
                GUI.color = prev;
            }

            Rect toggleBtn = new Rect(sideRect.x + 5f, sideRect.yMax - 34f, sideRect.width - 10f, 28f);
            string toggleLabel = collapsed ? ">>" : "SM_HubCollapseSidebar".Translate().ToString();
            TooltipHandler.TipRegion(toggleBtn, "SM_HubCollapseSidebarTip".Translate());
            if (Widgets.ButtonText(toggleBtn, toggleLabel))
            {
                UI.UnfocusCurrentControl();
                if (StorageMechanismMod.Settings != null)
                {
                    StorageMechanismMod.Settings.vaultSidebarCollapsed = !collapsed;
                    StorageMechanismMod.Settings.Write();
                }
            }
        }

        private void OpenReadinessMenu()
        {
            List<FloatMenuOption> opts = new List<FloatMenuOption>(3);
            for (int i = 0; i < 3; i++)
            {
                SMReadinessMode target = (SMReadinessMode)i;
                string mark = pool.ReadinessMode == target ? "* " : "";
                opts.Add(new FloatMenuOption(mark + SMReadinessLogic.GetLabelKey(target).Translate(), () =>
                {
                    int released = pool.SetReadinessMode(target);
                    if (target == SMReadinessMode.EmergencySilent && released > 0)
                        Messages.Message("SM_ReadinessSilentReleased".Translate(released), MessageTypeDefOf.NeutralEvent, false);
                    else
                        Messages.Message("SM_ReadinessSwitched".Translate(SMReadinessLogic.GetLabelKey(target).Translate()), MessageTypeDefOf.NeutralEvent, false);
                }));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private void DrawActiveSubPanel(Rect area)
        {
            switch (section)
            {
                case SMHubSection.Inventory:
                    EnsureInventory().DrawInHub(area);
                    break;
                case SMHubSection.Overview:
                    if (subIndex == 0) { var c = EnsureCommand(); c.SelectTab(0); c.DrawEmbedded(area); }
                    else if (subIndex == 1) { var l = EnsureLogistics(); l.SelectPage(0); l.DrawEmbedded(area); }
                    else { (telemetryPanel ??= new Dialog_SMTelemetryReport(map)).DrawEmbedded(area); }
                    break;
                case SMHubSection.Production:
                    { var c = EnsureCommand(); c.SelectTab(1); c.DrawEmbedded(area); }
                    break;
                case SMHubSection.Nutrition:
                    (nutritionPanel ??= new Dialog_SMNutritionPanel(map, pool)).DrawEmbedded(area);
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
