using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed class Dialog_SMInventory : Window
    {
        private sealed class DisplayRow
        {
            public Thing Representative;
            public List<Thing> Stacks = new List<Thing>(4);
            public string Label;
            public string SearchKey;
            public long TotalCount;
        }

        private readonly Map map;
        private readonly IntVec3 dropCell;
        private string searchText = "";
        private Vector2 scrollPos;
        private long cachedRevision = -1;
        private string cachedSearch = null;
        private readonly List<DisplayRow> rows = new List<DisplayRow>();

        public override Vector2 InitialSize => new Vector2(760f, 620f);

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
            if (cachedRevision == pool.Revision && cachedSearch == searchText)
            {
                return;
            }
            cachedRevision = pool.Revision;
            cachedSearch = searchText;
            rows.Clear();

            string needle = string.IsNullOrWhiteSpace(searchText) ? null : searchText.Trim().ToLowerInvariant();
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();

            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                List<Thing> bucket = kv.Value;
                for (int i = 0; i < bucket.Count; i++)
                {
                    Thing item = bucket[i];
                    if (item == null || item.Destroyed || item.stackCount <= 0)
                    {
                        continue;
                    }
                    DisplayRow match = null;
                    for (int r = 0; r < rows.Count; r++)
                    {
                        if (rows[r].Representative.def == item.def && TransferableUtility.TransferAsOne(rows[r].Representative, item, TransferAsOneMode.PodsOrCaravanPacking))
                        {
                            match = rows[r];
                            break;
                        }
                    }
                    if (match == null)
                    {
                        string label = item.LabelCapNoCount;
                        string key = (label + " " + item.def.defName).ToLowerInvariant();
                        if (needle != null && !key.Contains(needle))
                        {
                            continue;
                        }
                        match = new DisplayRow
                        {
                            Representative = item,
                            Label = label,
                            SearchKey = key,
                            TotalCount = 0
                        };
                        rows.Add(match);
                    }
                    match.Stacks.Add(item);
                    match.TotalCount += item.stackCount;
                }
            }

            rows.Sort((a, b) =>
            {
                int cmp = b.TotalCount.CompareTo(a.TotalCount);
                return cmp != 0 ? cmp : string.Compare(a.Label, b.Label, StringComparison.CurrentCultureIgnoreCase);
            });
        }

        public override void DoWindowContents(Rect inRect)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null)
            {
                Close();
                return;
            }
            RebuildRowsIfNeeded(pool);
            pool.GetTotalSlotStats(out int usedSlots, out int totalSlots);

            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width - 40f, 32f),
                "SM_WindowTitle".Translate(usedSlots, totalSlots, rows.Count));
            Text.Font = GameFont.Small;

            float searchY = inRect.y + 38f;
            Widgets.Label(new Rect(inRect.x, searchY + 4f, 150f, 26f), "SM_SearchPlaceholder".Translate());
            searchText = Widgets.TextField(new Rect(inRect.x + 152f, searchY, inRect.width - 240f, 28f), searchText ?? "");
            if (Widgets.ButtonText(new Rect(inRect.xMax - 80f, searchY, 80f, 28f), "SM_ClearSearch".Translate()))
            {
                searchText = "";
            }

            Rect listOutRect = new Rect(inRect.x, searchY + 36f, inRect.width, inRect.height - 122f);
            if (rows.Count == 0)
            {
                Widgets.Label(new Rect(listOutRect.x + 8f, listOutRect.y + 12f, listOutRect.width - 16f, 40f), "SM_EmptyVault".Translate());
                return;
            }

            float rowH = 34f;
            Rect viewRect = new Rect(0f, 0f, listOutRect.width - 16f, rows.Count * rowH);
            Widgets.BeginScrollView(listOutRect, ref scrollPos, viewRect);

            for (int i = 0; i < rows.Count; i++)
            {
                float y = i * rowH;
                if (y + rowH < scrollPos.y || y > scrollPos.y + listOutRect.height)
                {
                    continue;
                }
                DisplayRow row = rows[i];
                Rect rowRect = new Rect(0f, y, viewRect.width, rowH - 2f);
                if (i % 2 == 1)
                {
                    Widgets.DrawLightHighlight(rowRect);
                }
                Widgets.DrawHighlightIfMouseover(rowRect);

                Widgets.ThingIcon(new Rect(rowRect.x + 4f, rowRect.y + 3f, 26f, 26f), row.Representative);
                Widgets.InfoCardButton(rowRect.x + 34f, rowRect.y + 4f, row.Representative);

                Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.Label(new Rect(rowRect.x + 62f, rowRect.y, rowRect.width - 330f, rowRect.height), row.Label);
                Text.Anchor = TextAnchor.MiddleRight;
                Widgets.Label(new Rect(rowRect.xMax - 265f, rowRect.y, 75f, rowRect.height), "x" + row.TotalCount);
                Text.Anchor = TextAnchor.UpperLeft;

                int stackLim = Mathf.Max(1, row.Representative.def.stackLimit);
                if (Widgets.ButtonText(new Rect(rowRect.xMax - 182f, rowRect.y + 3f, 54f, 26f), "SM_Withdraw1".Translate()))
                {
                    WithdrawFromRow(pool, row, 1);
                }
                if (Widgets.ButtonText(new Rect(rowRect.xMax - 124f, rowRect.y + 3f, 58f, 26f), "SM_WithdrawCustom".Translate()))
                {
                    WithdrawFromRow(pool, row, Mathf.Max(1, stackLim / 2));
                }
                if (Widgets.ButtonText(new Rect(rowRect.xMax - 62f, rowRect.y + 3f, 60f, 26f), "SM_WithdrawStack".Translate()))
                {
                    WithdrawFromRow(pool, row, stackLim);
                }
            }

            Widgets.EndScrollView();
        }

        private void WithdrawFromRow(MapComponent_StoragePool pool, DisplayRow row, int desired)
        {
            int left = desired;
            IntVec3 cell = dropCell.IsValid && dropCell.InBounds(map) ? dropCell : map.Center;
            for (int i = 0; i < row.Stacks.Count && left > 0; i++)
            {
                Thing s = row.Stacks[i];
                if (s == null || s.Destroyed || s.stackCount <= 0)
                {
                    continue;
                }
                int take = Mathf.Min(left, pool.AvailableToWithdraw(s, null));
                if (take <= 0)
                {
                    continue;
                }
                if (pool.TryWithdrawToGround(s, take, cell, out Thing dropped) && dropped != null)
                {
                    left -= dropped.stackCount;
                }
            }
        }
    }
}
