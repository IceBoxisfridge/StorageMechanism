using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public static class SMInventoryCartLogic
    {
        public static int ComputeStepDelta(int baseStep, int modifierMultiplier)
        {
            int mult = modifierMultiplier > 0 ? modifierMultiplier : 1;
            long val = (long)baseStep * mult;
            if (val > int.MaxValue) return int.MaxValue;
            if (val < int.MinValue) return int.MinValue;
            return (int)val;
        }

        public static int ClampCartQuantity(long current, long delta, long maxAvailable)
        {
            if (maxAvailable <= 0) return 0;
            long cap = Math.Min(int.MaxValue, maxAvailable);
            long next = current + delta;
            if (next < 0) return 0;
            if (next > cap) return (int)cap;
            return (int)next;
        }

        public static int ComputeBigStepUp(int current, int stackLimit, long maxAvailable, bool toMax)
        {
            if (maxAvailable <= 0) return 0;
            int cap = (int)Math.Min(int.MaxValue, maxAvailable);
            if (toMax || stackLimit <= 1) return cap;
            return ClampCartQuantity(current, stackLimit, cap);
        }

        public static int ComputeBigStepDown(int current, int stackLimit, bool toZero)
        {
            if (toZero || stackLimit <= 1 || current <= 0) return 0;
            return Math.Max(0, current - stackLimit);
        }

        public static bool MatchesQualityThreshold(int itemQualityOrMinusOne, int minQualityThreshold)
        {
            if (minQualityThreshold < 0) return true;
            return itemQualityOrMinusOne >= minQualityThreshold;
        }
    }

    public sealed partial class Dialog_SMInventory
    {
        private sealed class ModSourceOption
        {
            public string PackageId;
            public string DisplayName;
            public int KindCount;
            public bool IsOfficial;
        }

        private List<ModSourceOption> cachedModSources = new List<ModSourceOption>(16);

        private static bool IsViewGrid => StorageMechanismMod.Settings?.vaultViewGrid == true;
        private static int ActiveQualityMin => StorageMechanismMod.Settings != null ? StorageMechanismMod.Settings.vaultQualityMin : -1;
        private static string ActiveModFilter => StorageMechanismMod.Settings?.vaultModFilter ?? string.Empty;

        internal static string GetModSourceId(ThingDef def)
        {
            ModContentPack mcp = def?.modContentPack;
            if (mcp == null) return "ludeon.rimworld";
            return !string.IsNullOrEmpty(mcp.PackageId) ? mcp.PackageId : (mcp.Name ?? "ludeon.rimworld");
        }

        internal static string GetModSourceName(ThingDef def)
        {
            ModContentPack mcp = def?.modContentPack;
            if (mcp == null) return "Core";
            return !string.IsNullOrEmpty(mcp.Name) ? mcp.Name : mcp.PackageId;
        }

        private void RebuildModSourceIndex(IReadOnlyDictionary<ThingDef, List<Thing>> indexed)
        {
            if (cachedModSources == null) cachedModSources = new List<ModSourceOption>(16);
            cachedModSources.Clear();
            if (indexed == null || indexed.Count == 0) return;
            var byId = new Dictionary<string, ModSourceOption>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                if (kv.Key == null || kv.Value == null || kv.Value.Count == 0) continue;
                string id = GetModSourceId(kv.Key);
                if (!byId.TryGetValue(id, out ModSourceOption opt))
                {
                    opt = new ModSourceOption
                    {
                        PackageId = id,
                        DisplayName = GetModSourceName(kv.Key),
                        IsOfficial = kv.Key.modContentPack == null || kv.Key.modContentPack.IsOfficialMod
                    };
                    byId[id] = opt;
                    cachedModSources.Add(opt);
                }
                opt.KindCount++;
            }
            cachedModSources.Sort((a, b) =>
            {
                if (a.IsOfficial != b.IsOfficial) return b.IsOfficial.CompareTo(a.IsOfficial);
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase);
            });

            // Auto-clear stale saved mod filter if that mod is no longer loaded in the game.
            string cur = ActiveModFilter;
            if (!string.IsNullOrEmpty(cur) && !byId.ContainsKey(cur))
            {
                bool loaded = false;
                List<ModContentPack> running = LoadedModManager.RunningModsListForReading;
                if (running != null)
                {
                    for (int i = 0; i < running.Count; i++)
                    {
                        ModContentPack m = running[i];
                        if (m != null && (string.Equals(m.PackageId, cur, StringComparison.OrdinalIgnoreCase) ||
                                          string.Equals(m.Name, cur, StringComparison.OrdinalIgnoreCase)))
                        {
                            loaded = true;
                            break;
                        }
                    }
                }
                if (!loaded && StorageMechanismMod.Settings != null)
                {
                    StorageMechanismMod.Settings.vaultModFilter = string.Empty;
                }
            }
        }

        private string ResolveActiveModDisplayName()
        {
            string cur = ActiveModFilter;
            if (string.IsNullOrEmpty(cur)) return "SM_ModFilterAll".Translate().ToString();
            for (int i = 0; i < cachedModSources.Count; i++)
            {
                if (string.Equals(cachedModSources[i].PackageId, cur, StringComparison.OrdinalIgnoreCase))
                    return cachedModSources[i].DisplayName;
            }
            List<ModContentPack> running = LoadedModManager.RunningModsListForReading;
            if (running != null)
            {
                for (int i = 0; i < running.Count; i++)
                {
                    if (running[i] != null && string.Equals(running[i].PackageId, cur, StringComparison.OrdinalIgnoreCase))
                        return running[i].Name;
                }
            }
            return cur;
        }

        internal void SetModFilter(string packageId)
        {
            if (StorageMechanismMod.Settings != null)
            {
                StorageMechanismMod.Settings.vaultModFilter = packageId ?? string.Empty;
                StorageMechanismMod.Settings.Write();
            }
            ResetRowOrder();
        }

        internal void SetQualityMinFilter(int qualityMin)
        {
            if (StorageMechanismMod.Settings != null)
            {
                StorageMechanismMod.Settings.vaultQualityMin = qualityMin;
                StorageMechanismMod.Settings.Write();
            }
            ResetRowOrder();
        }

        internal void SetViewGridMode(bool grid)
        {
            if (StorageMechanismMod.Settings != null)
            {
                StorageMechanismMod.Settings.vaultViewGrid = grid;
                StorageMechanismMod.Settings.Write();
            }
            scrollPos = Vector2.zero;
        }

        private bool HasAnyActiveFilter()
            => category != SMBatchEjectCategory.All ||
               quickFilter != SMInventoryQuickFilter.None ||
               !string.IsNullOrEmpty(ActiveModFilter) ||
               ActiveQualityMin >= 0 ||
               !string.IsNullOrEmpty(searchText);

        private void DrawQuickFilterCapsuleBar(Rect rect)
        {
            float x = rect.x;
            float y = rect.y;
            float h = rect.height;
            float right = rect.xMax;

            // Right-aligned: View mode toggle [List | Grid] + optional [Reset]
            bool gridMode = IsViewGrid;
            float modeBtnW = 54f;
            right -= modeBtnW;
            if (SMDialogControls.Choice(new Rect(right, y, modeBtnW, h),
                "SM_ViewModeGrid".Translate(), gridMode, "SM_ViewModeGridTip".Translate()))
            {
                UI.UnfocusCurrentControl();
                if (!gridMode) SetViewGridMode(true);
            }
            right -= (modeBtnW + 2f);
            if (SMDialogControls.Choice(new Rect(right, y, modeBtnW, h),
                "SM_ViewModeList".Translate(), !gridMode, "SM_ViewModeListTip".Translate()))
            {
                UI.UnfocusCurrentControl();
                if (gridMode) SetViewGridMode(false);
            }

            if (HasAnyActiveFilter())
            {
                right -= 54f;
                if (Widgets.ButtonText(new Rect(right, y, 48f, h), "SM_FilterResetShort".Translate()))
                {
                    UI.UnfocusCurrentControl();
                    category = SMBatchEjectCategory.All;
                    quickFilter = SMInventoryQuickFilter.None;
                    searchText = string.Empty;
                    if (StorageMechanismMod.Settings != null)
                    {
                        StorageMechanismMod.Settings.vaultModFilter = string.Empty;
                        StorageMechanismMod.Settings.vaultQualityMin = -1;
                        StorageMechanismMod.Settings.Write();
                    }
                    ResetRowOrder();
                }
            }

            // Left-aligned: Source Mod dropdown capsule
            float modBtnW = Mathf.Min(196f, Mathf.Max(120f, right - x - 246f));
            bool modActive = !string.IsNullOrEmpty(ActiveModFilter);
            string modLabel = "SM_ModFilterPrefix".Translate(ResolveActiveModDisplayName().Truncate(modBtnW - 44f)).ToString();
            if (SMDialogControls.Choice(new Rect(x, y, modBtnW, h), modLabel, modActive, "SM_ModFilterTip".Translate()))
            {
                UI.UnfocusCurrentControl();
                OpenModFilterMenu();
            }
            x += modBtnW + 8f;

            // Middle: Quality threshold capsule strip (All / Good+ / Excellent+ / Masterwork+ / Legendary)
            int curQ = ActiveQualityMin;
            float availQWidth = right - x - 6f;
            float pillW = Mathf.Min(54f, Mathf.Max(34f, (availQWidth - 12f) / 5f));
            DrawQualityPill(new Rect(x, y, pillW, h), -1, curQ, "SM_QualFilterAll", Color.white); x += pillW + 3f;
            DrawQualityPill(new Rect(x, y, pillW, h), (int)QualityCategory.Good, curQ, "SM_QualFilterGood", SMInventoryVisuals.GetQualityColor(QualityCategory.Good)); x += pillW + 3f;
            DrawQualityPill(new Rect(x, y, pillW, h), (int)QualityCategory.Excellent, curQ, "SM_QualFilterExcellent", SMInventoryVisuals.GetQualityColor(QualityCategory.Excellent)); x += pillW + 3f;
            DrawQualityPill(new Rect(x, y, pillW, h), (int)QualityCategory.Masterwork, curQ, "SM_QualFilterMasterwork", SMInventoryVisuals.GetQualityColor(QualityCategory.Masterwork)); x += pillW + 3f;
            DrawQualityPill(new Rect(x, y, pillW, h), (int)QualityCategory.Legendary, curQ, "SM_QualFilterLegendary", SMInventoryVisuals.GetQualityColor(QualityCategory.Legendary));
        }

        private void DrawQualityPill(Rect rect, int threshold, int current, string labelKey, Color tint)
        {
            bool active = current == threshold;
            Color prev = GUI.color;
            if (active && threshold >= 0) GUI.color = tint;
            if (SMDialogControls.Choice(rect, labelKey.Translate(), active, "SM_QualFilterTip".Translate()))
            {
                UI.UnfocusCurrentControl();
                SetQualityMinFilter(threshold);
            }
            GUI.color = prev;
        }

        private void OpenModFilterMenu()
        {
            string cur = ActiveModFilter;
            List<FloatMenuOption> opts = new List<FloatMenuOption>(cachedModSources.Count + 1);
            opts.Add(new FloatMenuOption((string.IsNullOrEmpty(cur) ? "* " : "") + "SM_ModFilterAll".Translate(),
                () => SetModFilter(string.Empty)));
            for (int i = 0; i < cachedModSources.Count; i++)
            {
                ModSourceOption opt = cachedModSources[i];
                string mark = string.Equals(cur, opt.PackageId, StringComparison.OrdinalIgnoreCase) ? "* " : "";
                string capturedId = opt.PackageId;
                opts.Add(new FloatMenuOption(mark + opt.DisplayName + " (" + opt.KindCount + ")",
                    () => SetModFilter(capturedId)));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private void DrawGridView(Rect listOutRect, MapComponent_StoragePool pool, ref DisplayRow selectedRow, ref bool refreshNeeded)
        {
            const float Gap = 4f;
            const float MinTileW = 68f;
            const float TileH = 72f;

            float innerW = Mathf.Max(MinTileW, listOutRect.width - 16f);
            int cols = Mathf.Max(1, Mathf.FloorToInt((innerW + Gap) / (MinTileW + Gap)));
            float tileW = (innerW - (cols - 1) * Gap) / cols;
            int totalRows = (rows.Count + cols - 1) / cols;
            float rowPitch = TileH + Gap;
            Rect viewRect = new Rect(0f, 0f, innerW, Mathf.Max(listOutRect.height, totalRows * rowPitch));

            float maxScrollY = Mathf.Max(0f, viewRect.height - listOutRect.height);
            if (scrollPos.y > maxScrollY) scrollPos.y = maxScrollY;

            Widgets.BeginScrollView(listOutRect, ref scrollPos, viewRect);
            try
            {
                int firstRow = Mathf.Max(0, Mathf.FloorToInt(scrollPos.y / rowPitch));
                int lastRow = Mathf.Min(totalRows - 1, Mathf.CeilToInt((scrollPos.y + listOutRect.height) / rowPitch));
                for (int r = firstRow; r <= lastRow; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        int idx = r * cols + c;
                        if (idx >= rows.Count) break;
                        DisplayRow row = rows[idx];
                        Rect tileRect = new Rect(c * (tileW + Gap), r * rowPitch, tileW, TileH);
                        DrawGridTile(tileRect, pool, row, ref selectedRow, ref refreshNeeded);
                    }
                }
            }
            finally
            {
                Widgets.EndScrollView();
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = GameFont.Small;
            }
        }

        private void DrawGridTile(Rect tileRect, MapComponent_StoragePool pool, DisplayRow row,
            ref DisplayRow selectedRow, ref bool refreshNeeded)
        {
            Thing rep = EnsureLiveRepresentative(row);
            bool isSelected = selectedRow != null && selectedRow.RowKey == row.RowKey;
            int cartQty = GetCartCount(row.RowKey);

            // Tile background
            Color bg = isSelected
                ? new Color(0.14f, 0.30f, 0.35f, 0.85f)
                : (cartQty > 0 ? new Color(0.08f, 0.22f, 0.26f, 0.86f) : new Color(0.06f, 0.08f, 0.11f, 0.86f));
            Widgets.DrawBoxSolid(tileRect, bg);

            if (rep == null)
            {
                Color prevEmpty = GUI.color;
                GUI.color = new Color(0.24f, 0.28f, 0.32f, 0.6f);
                Widgets.DrawBox(tileRect, 1);
                Text.Font = GameFont.Tiny;
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = SMInventoryVisuals.MutedText;
                Widgets.Label(tileRect.ContractedBy(3f), "SM_InvRowEmpty".Translate());
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = GameFont.Small;
                GUI.color = prevEmpty;
                return;
            }

            // Quality-colored border (2px cyan when selected, quality color otherwise)
            Color prev = GUI.color;
            Color qCol = SMInventoryVisuals.GetQualityColorForThing(rep);
            bool hasQualityTint = rep.TryGetQuality(out _);
            GUI.color = isSelected ? SMInventoryVisuals.AccentCyan : (hasQualityTint ? qCol : new Color(0.28f, 0.35f, 0.42f, 0.85f));
            Widgets.DrawBox(tileRect, isSelected || hasQualityTint ? 2 : 1);
            GUI.color = Color.white;
            Widgets.DrawHighlightIfMouseover(tileRect);

            // Item icon
            float iconSize = Mathf.Min(42f, tileRect.width - 14f);
            Rect iconRect = new Rect(tileRect.x + (tileRect.width - iconSize) * 0.5f, tileRect.y + 5f, iconSize, iconSize);
            Widgets.ThingIcon(iconRect, rep);

            // Top-left mini status indicator (Lock / Pin / Install)
            if (IsRowLocked(pool, row))
            {
                Widgets.DrawBoxSolid(new Rect(tileRect.x + 3f, tileRect.y + 3f, 8f, 8f), LockedTint);
            }
            else if (IsRowFavorite(row))
            {
                Widgets.DrawBoxSolid(new Rect(tileRect.x + 3f, tileRect.y + 3f, 8f, 8f), PinnedTint);
            }
            else if (rep is MinifiedThing)
            {
                Widgets.DrawBoxSolid(new Rect(tileRect.x + 3f, tileRect.y + 3f, 8f, 8f), SMInventoryVisuals.InstallGreen);
            }

            // Top-right Cart badge (-N)
            GameFont prevFont = Text.Font;
            TextAnchor prevAnchor = Text.Anchor;
            Text.Font = GameFont.Tiny;
            if (cartQty > 0)
            {
                string badge = "-" + SMFormat.Compact(cartQty);
                float bw = Mathf.Min(tileRect.width - 6f, Mathf.Max(26f, Text.CalcSize(badge).x + 6f));
                Rect cartRect = new Rect(tileRect.xMax - bw - 2f, tileRect.y + 2f, bw, 16f);
                Widgets.DrawBoxSolid(cartRect, new Color(0.08f, 0.48f, 0.50f, 0.94f));
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(cartRect, badge);
            }

            // Bottom-right Available count badge
            string cntStr = SMFormat.Compact(row.AvailableTotal);
            float cw = Mathf.Min(tileRect.width - 6f, Mathf.Max(24f, Text.CalcSize(cntStr).x + 6f));
            bool showHp = rep.def.useHitPoints && rep.MaxHitPoints > 0 && row.BestHitPoints < 0.995f;
            float cntBottom = tileRect.yMax - (showHp ? 6f : 3f);
            Rect cntRect = new Rect(tileRect.xMax - cw - 2f, cntBottom - 16f, cw, 16f);
            Widgets.DrawBoxSolid(cntRect, new Color(0.02f, 0.04f, 0.06f, 0.84f));
            GUI.color = row.AvailableTotal <= 0 ? SMInventoryVisuals.AlertCoral
                : (row.AvailableTotal < row.TotalCount ? SMInventoryVisuals.WarnAmber : Color.white);
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(cntRect, cntStr);

            // Mini HP bar at very bottom if damaged
            if (showHp)
            {
                SMInventoryVisuals.DrawMiniHpBar(new Rect(tileRect.x + 2f, tileRect.yMax - 5f, tileRect.width - 4f, 3f), row.BestHitPoints);
            }

            Text.Anchor = prevAnchor;
            Text.Font = prevFont;
            GUI.color = prev;

            // Rich tooltip
            if (Mouse.IsOver(tileRect))
            {
                string tip = row.Label + "\n" +
                    "SM_InventoryRowCount".Translate(SMFormat.Exact(row.TotalCount), SMFormat.Exact(row.AvailableTotal)) +
                    "\n" + "SM_ModFilterPrefix".Translate(GetModSourceName(row.Def));
                if (cartQty > 0) tip += "\n" + "SM_GridTileCartTip".Translate(SMFormat.Exact(cartQty));
                tip += "\n" + "SM_GridTileControlsTip".Translate();
                TooltipHandler.TipRegion(tileRect, tip);
            }

            // Click handling: Left=1 stack, Right=1 item, Shift=add/remove cart, Ctrl=select only, Alt+Right=menu
            if (Event.current.type == EventType.MouseDown && Mouse.IsOver(tileRect) &&
                (Event.current.button == 0 || Event.current.button == 1))
            {
                bool shift = Event.current.shift;
                bool ctrl = Event.current.control;
                bool alt = Event.current.alt;
                int btn = Event.current.button;
                Event.current.Use();
                UI.UnfocusCurrentControl();
                selectedRowKey = row.RowKey;
                selectedRow = row;

                if (alt && btn == 1)
                {
                    OpenRowContextMenu(pool, row);
                    return;
                }
                if (ctrl)
                {
                    return;
                }
                if (row.AvailableTotal <= 0) return;

                int stackStep = row.Def != null && row.Def.stackLimit > 0 ? row.Def.stackLimit : 1;
                if (shift)
                {
                    AddCartDelta(row, btn == 0 ? stackStep : -stackStep);
                    return;
                }

                if (Time.frameCount != lastDumpFrame)
                {
                    lastDumpFrame = Time.frameCount;
                    int take = btn == 0
                        ? (int)Math.Min(stackStep, row.AvailableTotal)
                        : 1;
                    ExecuteBatchDump(pool, row, take);
                    refreshNeeded = true;
                }
            }
        }
    }
}
