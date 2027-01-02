using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // Dynamic Trade Interface / TradeHelper inspired multi-column sortable withdrawal table
    // and full 7-tier quality (Awful -> Legendary) quick-filter bar.
    public sealed partial class Dialog_SMInventory
    {
        private const float TradeHeaderHeight = 24f;
        private const float QuickTakeBtnWidth = 34f;

        private bool HasAnyActiveFilter()
            => category != SMBatchEjectCategory.All ||
               quickFilter != SMInventoryQuickFilter.None ||
               cartOnlyView ||
               !string.IsNullOrEmpty(ActiveModFilter) ||
               ActiveQualityMin >= 0 ||
               !string.IsNullOrEmpty(searchText);

        private void DrawQuickFilterCapsuleBar(Rect rect)
        {
            float rowH = 24f;
            DrawModAndViewStrip(new Rect(rect.x, rect.y, rect.width, rowH));
            DrawFullQualityStrip(new Rect(rect.x, rect.y + rowH + 3f, rect.width, rowH));
        }

        private void DrawModAndViewStrip(Rect rect)
        {
            float x = rect.x;
            float y = rect.y;
            float h = rect.height;
            float right = rect.xMax;

            bool gridMode = IsViewGrid;
            float modeBtnW = 56f;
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
                right -= 56f;
                if (Widgets.ButtonText(new Rect(right, y, 50f, h), "SM_FilterResetShort".Translate()))
                {
                    UI.UnfocusCurrentControl();
                    category = SMBatchEjectCategory.All;
                    quickFilter = SMInventoryQuickFilter.None;
                    cartOnlyView = false;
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

            float modBtnW = Mathf.Min(230f, Mathf.Max(140f, (right - x) * 0.45f));
            bool modActive = !string.IsNullOrEmpty(ActiveModFilter);
            string modLabel = "SM_ModFilterPrefix".Translate(ResolveActiveModDisplayName().Truncate(modBtnW - 44f)).ToString();
            if (SMDialogControls.Choice(new Rect(x, y, modBtnW, h), modLabel, modActive, "SM_ModFilterTip".Translate()))
            {
                UI.UnfocusCurrentControl();
                OpenModFilterMenu();
            }
            x += modBtnW + 8f;

            // TradeHelper-style "Pending Withdraw (N)" toggle pill
            int cartKinds = CartKindCount;
            float cartPillW = Mathf.Min(154f, Mathf.Max(96f, right - x - 6f));
            if (cartPillW >= 80f)
            {
                string cartLbl = "SM_CartOnlyFilterBtn".Translate(cartKinds).ToString();
                if (SMDialogControls.Choice(new Rect(x, y, cartPillW, h), cartLbl, cartOnlyView, "SM_CartOnlyFilterTip".Translate()))
                {
                    UI.UnfocusCurrentControl();
                    cartOnlyView = !cartOnlyView;
                    ResetRowOrder();
                }
            }
        }

        private void DrawFullQualityStrip(Rect rect)
        {
            float x = rect.x;
            float y = rect.y;
            float h = rect.height;
            int curQ = ActiveQualityMin;
            bool exact = ActiveQualityExact;

            float modeW = 78f;
            Rect modeRect = new Rect(rect.xMax - modeW, y, modeW, h);
            string modeLbl = (exact ? "SM_QualModeExact" : "SM_QualModeMin").Translate().ToString();
            if (SMDialogControls.Choice(modeRect, modeLbl, exact, "SM_QualModeTip".Translate()))
            {
                UI.UnfocusCurrentControl();
                ToggleQualityExactMode();
            }

            List<QualityCategory> allQuals = QualityUtility.AllQualityCategories;
            int totalPills = 1 + allQuals.Count;
            float stripW = rect.width - modeW - 6f;
            float gap = 3f;
            float pillW = (stripW - gap * (totalPills - 1)) / totalPills;
            DrawQualityPill(new Rect(x, y, pillW, h), -1, curQ, "SM_QualFilterAll".Translate(), Color.white);
            x += pillW + gap;
            for (int i = 0; i < allQuals.Count; i++)
            {
                QualityCategory q = allQuals[i];
                string qLabel = (pillW >= 68f ? q.GetLabel() : q.GetLabelShort()).CapitalizeFirst();
                DrawQualityPill(new Rect(x, y, pillW, h), (int)q, curQ, qLabel, SMInventoryVisuals.GetQualityColor(q));
                x += pillW + gap;
            }
        }

        private void DrawQualityPill(Rect rect, int tier, int current, string label, Color tint)
        {
            bool active = current == tier;
            Color prev = GUI.color;
            if (tier >= 0) GUI.color = active ? tint : Color.Lerp(tint, Color.white, 0.45f);
            if (SMDialogControls.Choice(rect, label, active, "SM_QualFilterTip".Translate()))
            {
                UI.UnfocusCurrentControl();
                if (Event.current != null && Event.current.shift && tier >= 0 && StorageMechanismMod.Settings != null)
                {
                    StorageMechanismMod.Settings.vaultQualityExact = true;
                }
                SetQualityMinFilter(tier);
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

        private struct TradeColumns
        {
            public float LabelX, LabelW;
            public float QualX, QualW;
            public float HpX, HpW;
            public float ValX, ValW;
            public float StockX, StockW;
            public float StepperX;
            public float QuickBtnX;
        }

        private static TradeColumns ComputeTradeColumns(float rowWidth)
        {
            TradeColumns c = default;
            float right = rowWidth - 2f;
            c.QuickBtnX = right - QuickTakeBtnWidth;
            right = c.QuickBtnX - 4f;
            c.StepperX = right - StepperTotalWidth;
            right = c.StepperX - 6f;

            c.StockW = 78f;
            c.StockX = right - c.StockW;
            right = c.StockX - 4f;

            bool wide = rowWidth >= 560f;
            bool medium = rowWidth >= 470f;
            if (medium)
            {
                c.ValW = 54f;
                c.ValX = right - c.ValW;
                right = c.ValX - 4f;
            }
            if (wide)
            {
                c.HpW = 46f;
                c.HpX = right - c.HpW;
                right = c.HpX - 4f;

                c.QualW = 50f;
                c.QualX = right - c.QualW;
                right = c.QualX - 4f;
            }
            c.LabelX = 62f;
            c.LabelW = Mathf.Max(40f, right - c.LabelX);
            return c;
        }

        private void ToggleColumnSort(SMInventorySortMode col)
        {
            if (sortMode == col) sortDescending = !sortDescending;
            else
            {
                sortMode = col;
                sortDescending = col != SMInventorySortMode.Name;
            }
            ResetRowOrder();
        }

        private void DrawTradeTableView(Rect listOutRect, MapComponent_StoragePool pool, ref DisplayRow selectedRow, ref bool refreshNeeded)
        {
            float contentW = Mathf.Max(100f, listOutRect.width - 16f);
            TradeColumns cols = ComputeTradeColumns(contentW);

            Rect headerRect = new Rect(listOutRect.x, listOutRect.y, listOutRect.width, TradeHeaderHeight);
            DrawTradeTableHeader(headerRect, cols);

            Rect scrollOut = new Rect(listOutRect.x, listOutRect.y + TradeHeaderHeight + 2f,
                listOutRect.width, Mathf.Max(40f, listOutRect.height - TradeHeaderHeight - 2f));
            Rect viewRect = new Rect(0f, 0f, contentW, rows.Count * RowHeight);
            float maxScrollY = Mathf.Max(0f, viewRect.height - scrollOut.height);
            if (scrollPos.y > maxScrollY) scrollPos.y = maxScrollY;

            Widgets.BeginScrollView(scrollOut, ref scrollPos, viewRect);
            try
            {
                int start = Mathf.Max(0, Mathf.FloorToInt(scrollPos.y / RowHeight));
                int end = Mathf.Min(rows.Count, Mathf.CeilToInt((scrollPos.y + scrollOut.height) / RowHeight) + 1);
                for (int i = start; i < end; i++)
                {
                    DrawTradeRow(i, rows[i], viewRect.width, cols, pool, ref selectedRow, ref refreshNeeded);
                }
            }
            finally
            {
                Widgets.EndScrollView();
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = GameFont.Small;
            }
        }

        private void DrawTradeTableHeader(Rect rect, TradeColumns c)
        {
            Widgets.DrawBoxSolid(rect, new Color(0.06f, 0.10f, 0.14f, 0.92f));
            Color prev = GUI.color;
            GUI.color = new Color(0.24f, 0.36f, 0.44f, 0.85f);
            Widgets.DrawLineHorizontal(rect.x, rect.yMax - 1f, rect.width);
            GUI.color = prev;

            float x0 = rect.x;
            float y = rect.y;
            float h = rect.height;

            DrawHeaderButton(new Rect(x0 + 6f, y, c.LabelX + c.LabelW - 8f, h), "SM_ColItemName", SMInventorySortMode.Name, TextAnchor.MiddleLeft);
            if (c.QualW > 0f)
                DrawHeaderButton(new Rect(x0 + c.QualX, y, c.QualW, h), "SM_ColQuality", SMInventorySortMode.Quality, TextAnchor.MiddleCenter);
            if (c.HpW > 0f)
                DrawHeaderButton(new Rect(x0 + c.HpX, y, c.HpW, h), "SM_ColHp", SMInventorySortMode.HitPoints, TextAnchor.MiddleCenter);
            if (c.ValW > 0f)
                DrawHeaderButton(new Rect(x0 + c.ValX, y, c.ValW, h), "SM_ColValue", SMInventorySortMode.MarketValue, TextAnchor.MiddleRight);
            DrawHeaderButton(new Rect(x0 + c.StockX, y, c.StockW, h), "SM_ColStock", SMInventorySortMode.Available, TextAnchor.MiddleRight);

            TextAnchor prevA = Text.Anchor;
            GameFont prevF = Text.Font;
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color = SMInventoryVisuals.MutedText;
            Widgets.Label(new Rect(x0 + c.StepperX, y, StepperTotalWidth + QuickTakeBtnWidth + 4f, h), "SM_ColWithdraw".Translate());
            GUI.color = prev;
            Text.Anchor = prevA;
            Text.Font = prevF;
        }

        private void DrawHeaderButton(Rect rect, string labelKey, SMInventorySortMode mode, TextAnchor anchor)
        {
            bool active = sortMode == mode;
            if (Mouse.IsOver(rect)) Widgets.DrawHighlight(rect);
            Color prev = GUI.color;
            TextAnchor prevA = Text.Anchor;
            GameFont prevF = Text.Font;
            Text.Font = GameFont.Tiny;
            Text.Anchor = anchor;
            GUI.color = active ? SMInventoryVisuals.AccentCyan : SMInventoryVisuals.MutedText;
            string arrow = active ? (sortDescending ? " v" : " ^") : string.Empty;
            Widgets.Label(rect, labelKey.Translate() + arrow);
            GUI.color = prev;
            Text.Anchor = prevA;
            Text.Font = prevF;

            if (Widgets.ButtonInvisible(rect))
            {
                UI.UnfocusCurrentControl();
                ToggleColumnSort(mode);
            }
        }

        private void DrawTradeRow(
            int index,
            DisplayRow row,
            float rowWidth,
            TradeColumns c,
            MapComponent_StoragePool pool,
            ref DisplayRow selectedRow,
            ref bool refreshNeeded)
        {
            Rect rowRect = new Rect(0f, index * RowHeight, rowWidth, RowHeight - 2f);
            Thing rep = EnsureLiveRepresentative(row);
            if (rep == null) { DrawEmptySlot(rowRect, row.Label); return; }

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
            else if (index % 2 == 1)
            {
                Widgets.DrawLightHighlight(rowRect);
            }
            Widgets.DrawHighlightIfMouseover(rowRect);

            Widgets.ThingIcon(new Rect(rowRect.x + 6f, rowRect.y + 4f, 26f, 26f), rep);
            Widgets.InfoCardButton(rowRect.x + 35f, rowRect.y + 5f, rep);

            float badgesRight = c.LabelX + c.LabelW;
            float badgesWidth = DrawRowStatusBadges(pool, row, rowRect, badgesRight);
            float nameW = Mathf.Max(0f, c.LabelW - badgesWidth - 4f);

            Rect iconHit = new Rect(rowRect.x, rowRect.y, 34f, rowRect.height);
            Rect rowHit = new Rect(c.LabelX, rowRect.y, Mathf.Max(0f, c.StepperX - 4f - c.LabelX), rowRect.height);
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
                    if (Event.current.clickCount == 2 && row.AvailableTotal > 0)
                    {
                        int stackStep = row.Def != null && row.Def.stackLimit > 0 ? row.Def.stackLimit : 1;
                        AddCartDelta(row, stackStep);
                    }
                }
            }

            Color prevColor = GUI.color;
            GameFont prevFont = Text.Font;
            TextAnchor prevAnchor = Text.Anchor;

            // Name column (quality-colored)
            if (nameW > 4f)
            {
                GUI.color = SMInventoryVisuals.GetQualityColorForThing(rep);
                Text.Anchor = TextAnchor.MiddleLeft;
                SMDialogControls.Label(new Rect(c.LabelX, rowRect.y, nameW, rowRect.height), row.Label);
            }

            // Quality column
            Text.Font = GameFont.Tiny;
            if (c.QualW > 0f)
            {
                Text.Anchor = TextAnchor.MiddleCenter;
                if (rep.TryGetQuality(out QualityCategory q))
                {
                    GUI.color = SMInventoryVisuals.GetQualityColor(q);
                    Widgets.Label(new Rect(c.QualX, rowRect.y, c.QualW, rowRect.height), q.GetLabelShort().CapitalizeFirst());
                }
                else
                {
                    GUI.color = SMInventoryVisuals.MutedText;
                    Widgets.Label(new Rect(c.QualX, rowRect.y, c.QualW, rowRect.height), "-");
                }
            }

            // HP column
            if (c.HpW > 0f)
            {
                Text.Anchor = TextAnchor.MiddleCenter;
                if (rep.def.useHitPoints && rep.MaxHitPoints > 0)
                {
                    float frac = Mathf.Clamp01(row.BestHitPoints);
                    GUI.color = SMInventoryVisuals.GetHitPointsColor(frac);
                    Widgets.Label(new Rect(c.HpX, rowRect.y, c.HpW, rowRect.height - 4f), Mathf.RoundToInt(frac * 100f) + "%");
                    if (frac < 0.995f)
                        SMInventoryVisuals.DrawMiniHpBar(new Rect(c.HpX + 3f, rowRect.yMax - 5f, c.HpW - 6f, 3f), frac);
                }
                else
                {
                    GUI.color = SMInventoryVisuals.MutedText;
                    Widgets.Label(new Rect(c.HpX, rowRect.y, c.HpW, rowRect.height), "-");
                }
            }

            // Unit market value column
            if (c.ValW > 0f)
            {
                Text.Anchor = TextAnchor.MiddleRight;
                float val = row.MaxMarketValue > 0f ? row.MaxMarketValue : SafeMarketValue(rep);
                GUI.color = val > 0f ? Color.white : SMInventoryVisuals.MutedText;
                Widgets.Label(new Rect(c.ValX, rowRect.y, c.ValW, rowRect.height),
                    val > 0f ? ("$" + (val >= 1000f ? SMFormat.Compact((long)Math.Round(val)) : val.ToString("0.#"))) : "-");
            }

            // Available / Total stock column
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleRight;
            Rect countRect = new Rect(c.StockX, rowRect.y, c.StockW, rowRect.height);
            GUI.color = row.AvailableTotal <= 0 ? SMInventoryVisuals.AlertCoral
                : (row.AvailableTotal < row.TotalCount ? SMInventoryVisuals.WarnAmber : Color.white);
            Widgets.Label(countRect, SMFormat.Compact(row.AvailableTotal) + "/" + SMFormat.Compact(row.TotalCount));
            string tip = "SM_InventoryRowCount".Translate(SMFormat.Exact(row.TotalCount), SMFormat.Exact(row.AvailableTotal));
            if (row.AvailableTotal < row.TotalCount)
                tip += "\n" + GetUnavailableReasonKey(pool, row).Translate();
            TooltipHandler.TipRegion(countRect, tip);

            GUI.color = prevColor;
            Text.Font = prevFont;
            Text.Anchor = prevAnchor;

            // Inline trade-style stepper (with wheel support) + instant 1-click quick-take button
            DrawInlineQuantityStepper(new Rect(c.StepperX, rowRect.y + 4f, StepperTotalWidth, 26f), row, ref selectedRow);

            Rect quickRect = new Rect(c.QuickBtnX, rowRect.y + 4f, QuickTakeBtnWidth, 26f);
            bool canTake = row.AvailableTotal > 0;
            TooltipHandler.TipRegion(quickRect, "SM_QuickTakeRowTip".Translate());
            if (canTake && Event.current != null && Event.current.type == EventType.MouseDown &&
                Mouse.IsOver(quickRect) && Event.current.button == 1)
            {
                Event.current.Use();
                UI.UnfocusCurrentControl();
                if (Time.frameCount != lastDumpFrame)
                {
                    lastDumpFrame = Time.frameCount;
                    ExecuteBatchDump(pool, row, 1);
                    refreshNeeded = true;
                }
            }
            else if (Widgets.ButtonText(quickRect, "SM_QuickTakeRowBtn".Translate(), active: canTake))
            {
                UI.UnfocusCurrentControl();
                if (Time.frameCount != lastDumpFrame)
                {
                    lastDumpFrame = Time.frameCount;
                    HandleDumpClick(pool, row);
                    refreshNeeded = true;
                }
            }
        }
    }
}
