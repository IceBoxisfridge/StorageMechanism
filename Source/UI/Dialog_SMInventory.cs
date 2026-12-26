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

        private const float RowHeight = 34f;

        private readonly Map map;
        private readonly IntVec3 dropCell;
        private string searchText = "";
        private Vector2 scrollPos;
        private SMBatchEjectCategory category;
        private SMInventorySortMode sortMode = SMInventorySortMode.Available;
        private bool separateStacks;
        internal Map InventoryMap => map;
        private long cachedReservations = -1;
        private long cachedRevision = -1;
        private string cachedSearch = null;
        private int lastDumpFrame = -1;
        private readonly List<DisplayRow> rows = new List<DisplayRow>(32);

        public override Vector2 InitialSize => new Vector2(820f, 640f);

        public Dialog_SMInventory(Map map, IntVec3 dropCell)
        {
            this.map = map;
            this.dropCell = dropCell;
            doCloseX = true;
            doCloseButton = true;
            draggable = true;
            resizeable = true;
            absorbInputAroundWindow = false;
        }

        private void RebuildRowsIfNeeded(MapComponent_StoragePool pool)
        {
            if (pool == null) return;
            if (cachedRevision == pool.Revision && cachedSearch == searchText)
            {
                if (cachedReservations == pool.ReservationRevision) return;
                cachedReservations = pool.ReservationRevision;
                foreach (DisplayRow row in rows) UpdateRowAvailability(pool, row);
                if (sortMode == SMInventorySortMode.Available) SortRows();
                return;
            }
            cachedReservations = pool.ReservationRevision;
            cachedRevision = pool.Revision;
            cachedSearch = searchText;
            rows.Clear();

            string needle = string.IsNullOrWhiteSpace(searchText) ? null : searchText.Trim();
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
            var byLabel = new Dictionary<string, DisplayRow>(StringComparer.Ordinal);
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                ThingDef def = kv.Key;
                if (def == null)
                {
                    continue;
                }
                byLabel.Clear();
                List<Thing> bucket = kv.Value;
                for (int i = 0; i < bucket.Count; i++)
                {
                    Thing item = bucket[i];
                    if (item == null || item.Destroyed || item.stackCount <= 0)
                    {
                        continue;
                    }
                    if (category != SMBatchEjectCategory.All && SMBatchEjectEngine.ClassifyItem(item) != category)
                        continue;
                    string label = item.LabelCapNoCount;
                    if (!SMInventoryInput.Matches(label, def.defName, needle)) continue;
                    if (separateStacks || !byLabel.TryGetValue(label, out DisplayRow match))
                    {
                        match = new DisplayRow { Representative = item, Def = def, Label = label };
                        if (!separateStacks) byLabel.Add(label, match);
                        rows.Add(match);
                    }
                    match.Stacks.Add(item);
                    match.TotalCount += item.stackCount;
                    if (sortMode == SMInventorySortMode.Quality || sortMode == SMInventorySortMode.MarketValue)
                    {
                        float q = ComputeQualityScore(item);
                        if (q > match.BestQuality) match.BestQuality = q;
                        float mv = SafeMarketValue(item);
                        if (mv > match.MaxMarketValue) match.MaxMarketValue = mv;
                    }
                    else if (sortMode == SMInventorySortMode.HitPoints)
                    {
                        float hp = ComputeHitPointsFraction(item);
                        if (match.Stacks.Count == 1 || hp < match.BestHitPoints) match.BestHitPoints = hp;
                    }
                    int avail = pool.AvailableToWithdraw(item, null);
                    if (avail > 0)
                    {
                        match.AvailableTotal += avail;
                        match.AvailableStackCount++;
                    }
                }
            }

            SortRows();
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
                if (s == null || s.Destroyed || s.stackCount <= 0)
                {
                    continue;
                }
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
            if (map == null || map.Disposed || map != Find.CurrentMap) { Close(); return; }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null)
            {
                Close();
                return;
            }
            RebuildRowsIfNeeded(pool);
            pool.GetTotalSlotStats(out long usedSlots, out long totalSlots);

            Text.Font = GameFont.Medium;
            try
            {
                SMDialogControls.Label(new Rect(inRect.x, inRect.y, Mathf.Max(80f, inRect.width - 230f), 32f),
                    "SM_WindowTitle".Translate(
                        SMFormat.Exact(usedSlots),
                        SMFormat.Capacity(totalSlots, pool.HasInfiniteCapacity),
                        SMFormat.Exact(rows.Count)));
            }
            finally
            {
                Text.Font = GameFont.Small;
            }

            if (Widgets.ButtonText(new Rect(inRect.xMax - 224f, inRect.y, 188f, 30f), "SM_HubTitle".Translate()))
                Dialog_SMControlHub.Open(map, dropCell);
            float searchY = inRect.y + 38f;
            float w = inRect.width;
            float right = inRect.xMax;
            Rect rules = new Rect(right - 198f, searchY, 198f, 28f);
            if (SMDialogControls.Choice(rules, SMDialogControls.MapFilterLabel(pool), pool.IntakeFilter != null, "SM_MapFilterHint".Translate()))
                Find.WindowStack.Add(new Dialog_SMStorageFilter(map));
            right = rules.x - 6f;
            if (pool.HasCryoItems)
            {
                right -= 150f;
                if (SMDialogControls.Choice(new Rect(right, searchY, 144f, 28f),
                    "SM_CryoThawGizmoLabel".Translate(pool.CryoVault.FrozenStackCount), false)) pool.ThawCryoVaultWithFeedback();
            }
            if (Prefs.DevMode)
            {
                right -= 112f;
                if (Widgets.ButtonText(new Rect(right, searchY, 106f, 28f), "SM_DevDiagOpenBtn".Translate()))
                    Find.WindowStack.Add(new Dialog_SMDevDiagnostics(map));
            }
            right -= 118f;
            if (SMDialogControls.Choice(new Rect(right, searchY, 112f, 28f),
                "SM_SeparateStacks".Translate(), separateStacks, "SM_SeparateStacksHint".Translate()))
            {
                separateStacks = !separateStacks;
                cachedRevision = -1;
                scrollPos = Vector2.zero;
            }
            searchText = SMDialogControls.Search(new Rect(inRect.x, searchY, right - inRect.x, 28f), searchText, ref scrollPos);
            float tabY = searchY + 35f;
            float step = (w - 130f) / 8f;
            for (int i = 0; i < 8; i++)
            {
                var cat = (SMBatchEjectCategory)i;
                if (SMDialogControls.Choice(new Rect(inRect.x + i * step, tabY, step - 3f, 28f),
                    SMDialogControls.GetCategoryKey(cat).Translate(), cat == category))
                {
                    category = cat;
                    cachedRevision = -1;
                    scrollPos = Vector2.zero;
                }
            }
            if (SMDialogControls.Choice(new Rect(inRect.xMax - 126f, tabY, 126f, 28f),
                GetSortKey(sortMode).Translate(), sortMode != SMInventorySortMode.Available, "SM_SortMenuHint".Translate()))
            {
                OpenSortMenu();
            }
            Rect listOutRect = new Rect(inRect.x, tabY + 36f, w, inRect.yMax - tabY - 84f);
            if (Widgets.ButtonText(new Rect(inRect.x, inRect.yMax - 38f, 188f, 30f), "SM_WhatsNewTitle".Translate()))
                SMReleaseNotice.Open();
            if (rows.Count == 0)
            {
                Widgets.Label(new Rect(listOutRect.x + 8f, listOutRect.y + 12f, listOutRect.width - 16f, 40f),
                    (pool.GetIndexedStacks().Count == 0 ? "SM_EmptyVault" : "SM_NoMatches").Translate());
                return;
            }

            Rect viewRect = new Rect(0f, 0f, Mathf.Max(100f, listOutRect.width - 16f), rows.Count * RowHeight);
            float maxScrollY = Mathf.Max(0f, viewRect.height - listOutRect.height);
            if (scrollPos.y > maxScrollY)
            {
                scrollPos.y = maxScrollY;
            }
            bool refreshNeeded = false;
            Widgets.BeginScrollView(listOutRect, ref scrollPos, viewRect);
            try
            {
                int start = Mathf.Max(0, Mathf.FloorToInt(scrollPos.y / RowHeight));
                int end = Mathf.Min(rows.Count, Mathf.CeilToInt((scrollPos.y + listOutRect.height) / RowHeight) + 1);
                for (int i = start; i < end; i++)
                {
                    float y = i * RowHeight;
                    DisplayRow row = rows[i];
                    Thing rep = row.Representative;
                    if (rep == null || rep.Destroyed || rep.stackCount <= 0)
                    {
                        rep = null;
                        for (int k = 0; k < row.Stacks.Count; k++)
                        {
                            Thing candidate = row.Stacks[k];
                            if (candidate != null && !candidate.Destroyed && candidate.stackCount > 0)
                            {
                                rep = candidate;
                                break;
                            }
                        }
                        if (rep == null)
                        {
                            continue;
                        }
                        row.Representative = rep;
                    }

                    Rect rowRect = new Rect(0f, y, viewRect.width, RowHeight - 2f);
                    if (i % 2 == 1)
                    {
                        Widgets.DrawLightHighlight(rowRect);
                    }
                    Widgets.DrawHighlightIfMouseover(rowRect);

                    Widgets.ThingIcon(new Rect(rowRect.x + 4f, rowRect.y + 3f, 26f, 26f), rep);
                    Widgets.InfoCardButton(rowRect.x + 34f, rowRect.y + 4f, rep);

                    Text.Anchor = TextAnchor.MiddleLeft;
                    float countX = Mathf.Max(rowRect.x + 62f, rowRect.xMax - 336f);
                    float countW = Mathf.Max(0f, rowRect.xMax - 158f - countX);
                    float rowLabelW = Mathf.Max(0f, countX - (rowRect.x + 66f));
                    Rect labelHit = new Rect(rowRect.x + 62f, rowRect.y, Mathf.Max(0f, rowRect.xMax - 158f - (rowRect.x + 62f)), rowRect.height);
                    if (Event.current.type == EventType.MouseDown && Event.current.button == 1 && Mouse.IsOver(labelHit))
                    {
                        Event.current.Use();
                        OpenRowContextMenu(pool, row);
                    }
                    if (rowLabelW > 4f)
                    {
                        SMDialogControls.Label(new Rect(rowRect.x + 62f, rowRect.y, rowLabelW, rowRect.height), row.Label);
                    }
                    Text.Anchor = TextAnchor.MiddleRight;
                    Rect countRect = new Rect(countX, rowRect.y, countW, rowRect.height);
                    if (countW > 4f)
                    {
                        Widgets.Label(countRect,
                            "SM_InventoryRowCount".Translate(SMFormat.Compact(row.TotalCount), SMFormat.Compact(row.AvailableTotal)));
                        if (row.TotalCount >= 1000000L || row.AvailableTotal >= 1000000L)
                        {
                            TooltipHandler.TipRegion(countRect,
                                "SM_InventoryRowCount".Translate(SMFormat.Exact(row.TotalCount), SMFormat.Exact(row.AvailableTotal)));
                        }
                    }
                    Text.Anchor = TextAnchor.UpperLeft;
                    DrawRowInlineActions(pool, row, rowRect, ref refreshNeeded);

                    Rect dumpRect = new Rect(rowRect.xMax - 68f, rowRect.y + 3f, 66f, 26f);
                    TooltipHandler.TipRegion(dumpRect, "SM_DumpButtonTooltip".Translate());
                    bool canDump = row.AvailableTotal > 0;
                    bool rightClick = canDump && Time.frameCount != lastDumpFrame
                        && Event.current.type == EventType.MouseDown
                        && Event.current.button == 1
                        && Mouse.IsOver(dumpRect);
                    if (rightClick)
                    {
                        Event.current.Use();
                        lastDumpFrame = Time.frameCount;
                        OpenDumpSlider(pool, row);
                    }
                    else if (Widgets.ButtonText(dumpRect, "SM_DumpButton".Translate(), active: canDump))
                    {
                        if (canDump && Time.frameCount != lastDumpFrame)
                        {
                            lastDumpFrame = Time.frameCount;
                            HandleDumpClick(pool, row);
                            refreshNeeded = true;
                        }
                    }
                }
            }
            finally
            {
                Widgets.EndScrollView();
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = GameFont.Small;
            }
            if (refreshNeeded)
            {
                cachedRevision = -1;
                RebuildRowsIfNeeded(pool);
            }
        }

        private void OpenDumpSlider(MapComponent_StoragePool pool, DisplayRow row)
        {
            if (pool == null || row == null || row.Def == null)
            {
                return;
            }
            int max = (int)Math.Min(int.MaxValue, row.AvailableTotal);
            if (max <= 0)
            {
                return;
            }
            ThingDef def = row.Def;
            string label = row.Label;
            int start = Mathf.Clamp(def.stackLimit > 0 ? def.stackLimit : 1, 1, max);
            string title = "SM_DumpSliderTitle".Translate(label, SMFormat.Exact(max)).ToString();
            Find.WindowStack.Add(new Dialog_SMWithdrawAmount(title, max, start,
                chosen => ExecuteBatchDump(pool, row, chosen)));
        }

        private void HandleDumpClick(MapComponent_StoragePool pool, DisplayRow row)
        {
            if (pool == null || row == null || row.Def == null)
            {
                return;
            }
            ThingDef def = row.Def;
            string label = row.Label;
            bool ctrl = Event.current != null && Event.current.control;
            bool shift = Event.current != null && Event.current.shift;
            int total = (int)Math.Min(int.MaxValue, row.AvailableTotal);
            if (total <= 0)
            {
                return;
            }
            if (ctrl)
            {
                ExecuteBatchDump(pool, row, 1);
                return;
            }
            if (shift)
            {
                int stackCount = row.AvailableStackCount;
                if (stackCount > 5)
                {
                    string text = "SM_DumpConfirmBatch".Translate(label, stackCount, SMFormat.Exact(row.AvailableTotal)).ToString();
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(text, delegate
                    {
                        ExecuteBatchDump(pool, row, total);
                    }));
                }
                else
                {
                    ExecuteBatchDump(pool, row, total);
                }
                return;
            }
            int requested = Mathf.Min(Mathf.Max(1, def.stackLimit), total);
            ExecuteBatchDump(pool, row, requested);
        }

        private int ExecuteBatchDump(MapComponent_StoragePool pool, DisplayRow row, int count)
        {
            if (pool == null || row?.Def == null || count <= 0 || map == null || map.Disposed || map != Find.CurrentMap)
            {
                return 0;
            }
            // Delayed confirmations must use exactly the stacks displayed when the dialog opened.
            int dumped = pool.TryDumpSnapshot(row.Def, row.Stacks, count, dropCell, out string failKey, 1800, row.Label);
            cachedRevision = -1;
            if (dumped <= 0)
            {
                string key = !string.IsNullOrEmpty(failKey) ? failKey : "SM_DumpErrReserved";
                Messages.Message(key.Translate(), MessageTypeDefOf.RejectInput, false);
                return 0;
            }
            if (dumped < count)
                Messages.Message("SM_PartialWithdraw".Translate(row.Label, SMFormat.Exact(dumped), SMFormat.Exact(count)),
                    MessageTypeDefOf.CautionInput, false);
            else
                Messages.Message("SM_DumpSuccess".Translate(SMFormat.Exact(dumped), row.Label), MessageTypeDefOf.PositiveEvent, false);
            return dumped;
        }
    }
}
