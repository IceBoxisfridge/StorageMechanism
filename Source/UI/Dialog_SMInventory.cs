using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed partial class Dialog_SMInventory : SMScrollableWindow
    {
        private sealed class DisplayRow
        {
            public string RowKey;
            public Thing Representative;
            public ThingDef Def;
            public List<Thing> Stacks = new List<Thing>(4);
            public string Label;
            public long TotalCount;
            public long AvailableTotal;
            public int AvailableStackCount;
            public float BestQuality = -1f;
            public float MaxMarketValue;
            public float BestHitPoints = 2f;
        }

        private const float RowHeight = 36f;
        private const float InspectorWidth = 272f;
        private const string SearchControlName = "SM_VaultSearchField";

        private readonly Map map;
        private IntVec3 dropCell;
        private string searchText = "";
        private Vector2 scrollPos;
        private SMBatchEjectCategory category;
        private SMInventorySortMode sortMode = SMInventorySortMode.Available;
        private SMInventoryQuickFilter quickFilter = SMInventoryQuickFilter.None;
        private bool separateStacks;
        private string selectedRowKey;
        private bool pendingAutoFocus;
        internal Map InventoryMap => map;
        private long cachedReservations = -1;
        private long cachedRevision = -1;
        private string cachedSearch = null;
        private int lastDumpFrame = -1;
        private readonly List<DisplayRow> rows = new List<DisplayRow>(32);

        public override Vector2 InitialSize => new Vector2(960f, 660f);

        public Dialog_SMInventory(Map map, IntVec3 dropCell)
        {
            this.map = map;
            this.dropCell = dropCell;
            doCloseX = true;
            doCloseButton = true;
            draggable = true;
            resizeable = true;
            absorbInputAroundWindow = false;
            pendingAutoFocus = StorageMechanismMod.Settings?.vaultAutoFocusSearch == true;
        }

        internal void UpdateDropCell(IntVec3 newDropCell)
        {
            if (newDropCell.IsValid) dropCell = newDropCell;
        }

        internal void RequestAutoFocusIfEnabled()
        {
            pendingAutoFocus = StorageMechanismMod.Settings?.vaultAutoFocusSearch == true;
        }

        internal void DrawInHub(Rect area)
        {
            EmbeddedMode = true;
            GUI.BeginGroup(area);
            try
            {
                DrawContents(new Rect(0f, 0f, area.width, area.height));
            }
            finally
            {
                GUI.EndGroup();
            }
        }

        private void RebuildRowsIfNeeded(MapComponent_StoragePool pool)
        {
            if (pool == null) return;
            if (cachedSearch != searchText) ResetRowOrder();
            if (cachedRevision == pool.Revision && cachedSearch == searchText)
            {
                if (cachedReservations == pool.ReservationRevision) return;
                cachedReservations = pool.ReservationRevision;
                foreach (DisplayRow row in rows) UpdateRowAvailability(pool, row);
                if (!holdRowOrder && sortMode == SMInventorySortMode.Available) SortRows();
                ReconcileCartWithLiveRows(pool);
                return;
            }
            cachedReservations = pool.ReservationRevision;
            cachedRevision = pool.Revision;
            cachedSearch = searchText;
            List<DisplayRow> matches = holdRowOrder ? incomingRows : rows;
            matches.Clear();

            string needle = string.IsNullOrWhiteSpace(searchText) ? null : searchText.Trim();
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
            RebuildModSourceIndex(indexed);
            string modFilter = ActiveModFilter;
            int minQuality = ActiveQualityMin;

            var byLabel = new Dictionary<string, DisplayRow>(StringComparer.Ordinal);
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                ThingDef def = kv.Key;
                if (def == null) continue;
                if (!string.IsNullOrEmpty(modFilter) &&
                    !string.Equals(GetModSourceId(def), modFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                byLabel.Clear();
                List<Thing> bucket = kv.Value;
                for (int i = 0; i < bucket.Count; i++)
                {
                    Thing item = bucket[i];
                    if (item == null || item.Destroyed || item.stackCount <= 0) continue;
                    if (category != SMBatchEjectCategory.All && SMBatchEjectEngine.ClassifyItem(item) != category)
                        continue;
                    if (quickFilter == SMInventoryQuickFilter.MinifiedOnly && !(item is MinifiedThing))
                        continue;
                    float qScore = (minQuality >= 0 || sortMode == SMInventorySortMode.Quality || sortMode == SMInventorySortMode.MarketValue)
                        ? ComputeQualityScore(item) : -1f;
                    if (minQuality >= 0 && !SMInventoryCartLogic.MatchesQualityThreshold((int)qScore, minQuality))
                        continue;
                    string label = item.LabelCapNoCount;
                    bool itemLocked = pool.Ops != null && (pool.Ops.Get(def.defName)?.locked == true || pool.Ops.pins.Contains(item.thingIDNumber));
                    if (!SMInventoryInput.MatchesRich(item, label, def, needle, itemLocked)) continue;
                    if (separateStacks || !byLabel.TryGetValue(label, out DisplayRow match))
                    {
                        string key = separateStacks ? ("#" + item.thingIDNumber) : (def.defName + "|" + label);
                        match = new DisplayRow { RowKey = key, Representative = item, Def = def, Label = label };
                        if (!separateStacks) byLabel.Add(label, match);
                        matches.Add(match);
                    }
                    match.Stacks.Add(item);
                    match.TotalCount += item.stackCount;
                    if (qScore > match.BestQuality) match.BestQuality = qScore;
                    if (sortMode == SMInventorySortMode.Quality || sortMode == SMInventorySortMode.MarketValue)
                    {
                        float mv = SafeMarketValue(item);
                        if (mv > match.MaxMarketValue) match.MaxMarketValue = mv;
                    }
                    float hp = ComputeHitPointsFraction(item);
                    if (match.Stacks.Count == 1 || hp < match.BestHitPoints) match.BestHitPoints = hp;
                    int avail = pool.AvailableToWithdraw(item, null);
                    if (avail > 0)
                    {
                        match.AvailableTotal += avail;
                        match.AvailableStackCount++;
                    }
                }
            }

            if (quickFilter == SMInventoryQuickFilter.PinnedOnly)
                matches.RemoveAll(r => !IsRowFavorite(r));
            else if (quickFilter == SMInventoryQuickFilter.LockedOnly)
                matches.RemoveAll(r => !IsRowLocked(pool, r));

            if (holdRowOrder) MergeRowsInPlace();
            else SortRows();
            ReconcileCartWithLiveRows(pool);
        }

        private void SortRows()
        {
            rows.Sort((a, b) =>
            {
                bool fa = IsRowFavorite(a), fb = IsRowFavorite(b);
                if (fa != fb) return fb.CompareTo(fa);
                int cmp = 0;
                switch (sortMode)
                {
                    case SMInventorySortMode.Available:
                        cmp = b.AvailableTotal.CompareTo(a.AvailableTotal);
                        if (cmp == 0) cmp = b.TotalCount.CompareTo(a.TotalCount);
                        break;
                    case SMInventorySortMode.Quality:
                        cmp = b.BestQuality.CompareTo(a.BestQuality);
                        if (cmp == 0) cmp = b.MaxMarketValue.CompareTo(a.MaxMarketValue);
                        break;
                    case SMInventorySortMode.MarketValue:
                        cmp = b.MaxMarketValue.CompareTo(a.MaxMarketValue);
                        break;
                    case SMInventorySortMode.HitPoints:
                        cmp = a.BestHitPoints.CompareTo(b.BestHitPoints);
                        break;
                }
                if (cmp == 0) cmp = string.Compare(a.Label, b.Label, StringComparison.CurrentCultureIgnoreCase);
                return cmp != 0 ? cmp : a.Representative.thingIDNumber.CompareTo(b.Representative.thingIDNumber);
            });
        }

        private static void UpdateRowAvailability(MapComponent_StoragePool pool, DisplayRow row)
        {
            long total = 0;
            int stackCount = 0;
            for (int i = 0; i < row.Stacks.Count; i++)
            {
                Thing s = row.Stacks[i];
                if (s == null || s.Destroyed || s.stackCount <= 0) continue;
                int avail = pool.AvailableToWithdraw(s, null);
                if (avail > 0)
                {
                    total += avail;
                    stackCount++;
                }
            }
            row.AvailableTotal = total;
            row.AvailableStackCount = stackCount;
        }

        protected override void DrawContents(Rect inRect)
        {
            if (map == null || map.Disposed || map != Find.CurrentMap) { if (!EmbeddedMode) Close(); return; }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null) { if (!EmbeddedMode) Close(); return; }
            if (!EmbeddedMode && SMInventoryInput.TryCloseWindowOnHotkey(this)) return;

            HandleSearchFocusShortcut();
            RebuildRowsIfNeeded(pool);

            float y = inRect.y;
            float w = inRect.width;

            if (!EmbeddedMode)
            {
                pool.GetTotalSlotStats(out long usedSlots, out long totalSlots);
                SMInventoryVisuals.DrawCapacityBar(
                    new Rect(inRect.x, y, Mathf.Max(180f, w - 210f), 28f),
                    usedSlots, totalSlots, pool.HasInfiniteCapacity, pool.ActiveUnitCount, pool.ActiveTerminalCount);
                if (Widgets.ButtonText(new Rect(inRect.xMax - 202f, y, 202f, 28f), "SM_HubTitle".Translate()))
                {
                    Close(false);
                    Dialog_SMControlHub.Open(map, dropCell, SMHubSection.Inventory);
                    return;
                }
                y += 34f;
            }

            // Toolbar row: Search + Quick Filter + Separate Stacks + Inspector Toggle
            float right = inRect.xMax;
            bool showInspector = StorageMechanismMod.Settings?.vaultShowInspector != false;
            right -= 78f;
            if (SMDialogControls.Choice(new Rect(right, y, 78f, 28f),
                "SM_InspectorToggleBtn".Translate(), showInspector, "SM_InspectorToggleHint".Translate()))
            {
                UI.UnfocusCurrentControl();
                if (StorageMechanismMod.Settings != null)
                {
                    StorageMechanismMod.Settings.vaultShowInspector = !showInspector;
                    StorageMechanismMod.Settings.Write();
                }
                showInspector = !showInspector;
            }
            right -= 104f;
            if (SMDialogControls.Choice(new Rect(right, y, 98f, 28f),
                "SM_SeparateStacks".Translate(), separateStacks, "SM_SeparateStacksHint".Translate()))
            {
                UI.UnfocusCurrentControl();
                separateStacks = !separateStacks;
                ClearCart();
                ResetRowOrder();
            }
            right -= 124f;
            bool hasIntakeFilter = pool.IntakeFilter != null;
            Rect intakeBtnRect = new Rect(right, y, 118f, 28f);
            Color prevC = GUI.color;
            GUI.color = SMInventoryVisuals.AccentCyan;
            TooltipHandler.TipRegion(intakeBtnRect, "SM_FilterGizmoMapDesc".Translate());
            if (Widgets.ButtonText(intakeBtnRect, hasIntakeFilter
                ? "SM_InvFilterBtnActive".Translate(pool.IntakeFilter.AllowedDefCount).ToString()
                : "SM_InvFilterBtn".Translate().ToString()))
            {
                UI.UnfocusCurrentControl();
                Find.WindowStack.Add(new Dialog_SMStorageFilter(map));
            }
            GUI.color = prevC;

            right -= 114f;
            bool filterActive = quickFilter != SMInventoryQuickFilter.None;
            string filterLabel = quickFilter != SMInventoryQuickFilter.None
                ? SMInventoryVisuals.GetQuickFilterKey(quickFilter).Translate().ToString()
                : "SM_QuickFilterBtn".Translate().ToString();
            if (SMDialogControls.Choice(new Rect(right, y, 108f, 28f),
                filterLabel, filterActive, "SM_QuickFilterBtnHint".Translate()))
            {
                UI.UnfocusCurrentControl();
                OpenQuickFilterMenu(pool);
            }
            if (!EmbeddedMode && pool.HasCryoItems)
            {
                right -= 136f;
                if (SMDialogControls.Choice(new Rect(right, y, 130f, 28f),
                    "SM_CryoThawGizmoLabel".Translate(pool.CryoVault.FrozenStackCount), false))
                    pool.ThawCryoVaultWithFeedback();
            }

            Rect searchRect = new Rect(inRect.x, y, Mathf.Max(120f, right - inRect.x - 6f), 28f);
            searchText = SMDialogControls.Search(searchRect, searchText, ref scrollPos, SearchControlName);
            if (pendingAutoFocus && Event.current.type == EventType.Repaint)
            {
                pendingAutoFocus = false;
                GUI.FocusControl(SearchControlName);
            }
            y += 34f;

            // Category tabs + Sort dropdown
            float step = (w - 132f) / 8f;
            for (int i = 0; i < 8; i++)
            {
                var cat = (SMBatchEjectCategory)i;
                if (SMDialogControls.Choice(new Rect(inRect.x + i * step, y, step - 3f, 28f),
                    SMDialogControls.GetCategoryKey(cat).Translate(), cat == category))
                {
                    category = cat;
                    ResetRowOrder();
                    UI.UnfocusCurrentControl();
                }
            }
            if (SMDialogControls.Choice(new Rect(inRect.xMax - 128f, y, 128f, 28f),
                GetSortKey(sortMode).Translate(), sortMode != SMInventorySortMode.Available, "SM_SortMenuHint".Translate()))
            {
                UI.UnfocusCurrentControl();
                OpenSortMenu();
            }
            y += 32f;

            // Compact Quick-Filter Capsule Bar (Source Mod + Quality Threshold + List/Grid Toggle)
            DrawQuickFilterCapsuleBar(new Rect(inRect.x, y, w, 24f));
            y += 28f;

            float footerH = EmbeddedMode ? 62f : 96f;
            float bodyH = Mathf.Max(120f, inRect.yMax - y - footerH - 4f);
            bool drawInspector = showInspector && w >= (IsViewGrid ? 660f : 820f);
            float listW = drawInspector ? (w - InspectorWidth - 8f) : w;
            Rect listOutRect = new Rect(inRect.x, y, listW, bodyH);

            DisplayRow selectedRow = ResolveSelectedRow();
            bool refreshNeeded = false;

            if (rows.Count == 0)
            {
                Widgets.DrawBoxSolid(listOutRect, new Color(0.02f, 0.04f, 0.06f, 0.50f));
                Widgets.Label(new Rect(listOutRect.x + 12f, listOutRect.y + 14f, listOutRect.width - 24f, 48f),
                    (pool.GetIndexedStacks().Count == 0 ? "SM_EmptyVault" : "SM_NoMatches").Translate());
            }
            else if (IsViewGrid)
            {
                DrawGridView(listOutRect, pool, ref selectedRow, ref refreshNeeded);
            }
            else
            {
                DrawRowsList(listOutRect, pool, ref selectedRow, ref refreshNeeded);
            }

            if (drawInspector)
            {
                Rect inspectorRect = new Rect(listOutRect.xMax + 8f, y, InspectorWidth, bodyH);
                DrawInspectorPane(inspectorRect, pool, selectedRow, ref refreshNeeded);
            }

            DrawCartFooter(new Rect(inRect.x, listOutRect.yMax + 4f, w, 34f), pool, ref refreshNeeded);
            DrawOrderFooter(new Rect(inRect.x, listOutRect.yMax + 40f, w, 22f));

            if (refreshNeeded)
            {
                cachedRevision = -1;
                RebuildRowsIfNeeded(pool);
            }
        }

        private void DrawRowsList(Rect listOutRect, MapComponent_StoragePool pool, ref DisplayRow selectedRow, ref bool refreshNeeded)
        {
            Rect viewRect = new Rect(0f, 0f, Mathf.Max(100f, listOutRect.width - 16f), rows.Count * RowHeight);
            float maxScrollY = Mathf.Max(0f, viewRect.height - listOutRect.height);
            if (scrollPos.y > maxScrollY) scrollPos.y = maxScrollY;

            Widgets.BeginScrollView(listOutRect, ref scrollPos, viewRect);
            try
            {
                int start = Mathf.Max(0, Mathf.FloorToInt(scrollPos.y / RowHeight));
                int end = Mathf.Min(rows.Count, Mathf.CeilToInt((scrollPos.y + listOutRect.height) / RowHeight) + 1);
                for (int i = start; i < end; i++)
                {
                    DisplayRow row = rows[i];
                    Rect rowRect = new Rect(0f, i * RowHeight, viewRect.width, RowHeight - 2f);
                    Thing rep = EnsureLiveRepresentative(row);
                    if (rep == null) { DrawEmptySlot(rowRect, row.Label); continue; }
                    bool isSelected = selectedRow != null && selectedRow.RowKey == row.RowKey;
                    bool inCart = GetCartCount(row.RowKey) > 0;
                    if (isSelected)
                    {
                        Widgets.DrawBoxSolid(rowRect, new Color(0.14f, 0.30f, 0.34f, 0.55f));
                        Widgets.DrawBoxSolid(new Rect(rowRect.x, rowRect.y, 3f, rowRect.height), SMInventoryVisuals.AccentCyan);
                    }
                    else if (inCart)
                    {
                        Widgets.DrawBoxSolid(rowRect, new Color(0.08f, 0.22f, 0.26f, 0.42f));
                        Widgets.DrawBoxSolid(new Rect(rowRect.x, rowRect.y, 2f, rowRect.height), SMInventoryVisuals.AccentCyan);
                    }
                    else if (i % 2 == 1)
                    {
                        Widgets.DrawLightHighlight(rowRect);
                    }
                    Widgets.DrawHighlightIfMouseover(rowRect);

                    Widgets.ThingIcon(new Rect(rowRect.x + 6f, rowRect.y + 4f, 26f, 26f), rep);
                    Widgets.InfoCardButton(rowRect.x + 35f, rowRect.y + 5f, rep);

                    // Inline quantity stepper (<< / - / [num] / + / >>) on far right replaces single withdraw button
                    float stepperX = rowRect.xMax - StepperTotalWidth - 2f;
                    float countW = 88f;
                    float countX = Mathf.Max(rowRect.x + 64f, stepperX - countW - 6f);
                    float badgesRight = countX - 4f;
                    float badgesWidth = DrawRowStatusBadges(pool, row, rowRect, badgesRight);
                    float labelX = rowRect.x + 62f;
                    float labelW = Mathf.Max(0f, badgesRight - badgesWidth - labelX - 4f);

                    Rect iconHit = new Rect(rowRect.x, rowRect.y, 34f, rowRect.height);
                    Rect rowHit = new Rect(labelX, rowRect.y, Mathf.Max(0f, stepperX - 4f - labelX), rowRect.height);
                    if (Event.current.type == EventType.MouseDown && (Mouse.IsOver(rowHit) || Mouse.IsOver(iconHit)))
                    {
                        if (Event.current.button == 1)
                        {
                            Event.current.Use();
                            UI.UnfocusCurrentControl();
                            selectedRowKey = row.RowKey;
                            selectedRow = row;
                            OpenRowContextMenu(pool, row);
                        }
                        else if (Event.current.button == 0)
                        {
                            Event.current.Use();
                            UI.UnfocusCurrentControl();
                            selectedRowKey = row.RowKey;
                            selectedRow = row;
                        }
                    }

                    // Quality-colored title + optional mini HP bar
                    Color prevColor = GUI.color;
                    if (labelW > 4f)
                    {
                        bool showHp = rep.def.useHitPoints && rep.MaxHitPoints > 0 && row.BestHitPoints < 0.995f;
                        GUI.color = SMInventoryVisuals.GetQualityColorForThing(rep);
                        Text.Anchor = showHp ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
                        Rect lblRect = showHp
                            ? new Rect(labelX, rowRect.y + 2f, labelW, 22f)
                            : new Rect(labelX, rowRect.y, labelW, rowRect.height);
                        SMDialogControls.Label(lblRect, row.Label);
                        if (showHp)
                        {
                            SMInventoryVisuals.DrawMiniHpBar(new Rect(labelX, rowRect.yMax - 7f, Mathf.Min(92f, labelW), 4f), row.BestHitPoints);
                        }
                    }

                    // Available / Total readout
                    Text.Anchor = TextAnchor.MiddleRight;
                    Rect countRect = new Rect(countX, rowRect.y, countW, rowRect.height);
                    if (countW > 4f)
                    {
                        GUI.color = row.AvailableTotal <= 0 ? SMInventoryVisuals.AlertCoral
                            : (row.AvailableTotal < row.TotalCount ? SMInventoryVisuals.WarnAmber : Color.white);
                        Widgets.Label(countRect, SMFormat.Compact(row.AvailableTotal) + " / " + SMFormat.Compact(row.TotalCount));
                        string tip = "SM_InventoryRowCount".Translate(SMFormat.Exact(row.TotalCount), SMFormat.Exact(row.AvailableTotal));
                        if (row.AvailableTotal < row.TotalCount)
                            tip += "\n" + GetUnavailableReasonKey(pool, row).Translate();
                        TooltipHandler.TipRegion(countRect, tip);
                    }
                    GUI.color = prevColor;
                    Text.Anchor = TextAnchor.UpperLeft;

                    // Inline quantity stepper (<< / - / [num] / + / >>)
                    DrawInlineQuantityStepper(new Rect(stepperX, rowRect.y + 4f, StepperTotalWidth, 26f), row, ref selectedRow);
                }
            }
            finally
            {
                Widgets.EndScrollView();
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = GameFont.Small;
            }
        }
    }
}
