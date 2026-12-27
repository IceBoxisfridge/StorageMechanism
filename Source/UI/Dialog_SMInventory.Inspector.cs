using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed partial class Dialog_SMInventory
    {
        private static readonly Color InspectorBg = new Color(0.04f, 0.07f, 0.10f, 0.85f);
        private static readonly Color InspectorBorder = new Color(0.22f, 0.34f, 0.42f, 0.70f);

        private void DrawInspectorPane(Rect rect, MapComponent_StoragePool pool, DisplayRow selected, ref bool refreshNeeded)
        {
            Widgets.DrawBoxSolid(rect, InspectorBg);
            Color prevColor = GUI.color;
            GUI.color = InspectorBorder;
            Widgets.DrawBox(rect, 1);
            GUI.color = prevColor;

            Rect inner = rect.ContractedBy(10f);
            Thing rep = selected != null ? EnsureLiveRepresentative(selected) : null;
            if (rep == null)
            {
                DrawInspectorEmptyState(inner, pool);
                return;
            }
            SMDirective rule = pool.Ops?.Get(selected.Def.defName);
            float y = inner.y;
            float w = inner.width;

            // Header: large icon + quality-colored title + info button
            Widgets.ThingIcon(new Rect(inner.x, y, 42f, 42f), rep);
            Widgets.InfoCardButton(inner.xMax - 24f, y + 2f, rep);

            Color titleColor = SMInventoryVisuals.GetQualityColorForThing(rep);
            GUI.color = titleColor;
            Text.Font = GameFont.Small;
            SMDialogControls.Label(new Rect(inner.x + 48f, y, w - 76f, 24f), selected.Label);
            GUI.color = SMInventoryVisuals.MutedText;
            Text.Font = GameFont.Tiny;
            SMDialogControls.Label(new Rect(inner.x + 48f, y + 23f, w - 50f, 18f),
                selected.Def.defName + "  ·  " + "SM_InspectorStacksCount".Translate(selected.Stacks.Count));
            Text.Font = GameFont.Small;
            GUI.color = prevColor;
            y += 48f;

            // Stats card
            Widgets.DrawBoxSolid(new Rect(inner.x, y, w, 1f), InspectorBorder);
            y += 6f;

            bool restricted = selected.AvailableTotal < selected.TotalCount;
            Color availColor = selected.AvailableTotal <= 0 ? SMInventoryVisuals.AlertCoral : SMInventoryVisuals.AccentCyan;
            DrawStatLine(inner.x, ref y, w, "SM_InspectorAvailLabel".Translate(),
                SMFormat.Exact(selected.AvailableTotal) + " / " + SMFormat.Exact(selected.TotalCount), availColor);

            if (restricted)
            {
                string reasonKey = GetUnavailableReasonKey(pool, selected);
                GUI.color = selected.AvailableTotal <= 0 ? SMInventoryVisuals.AlertCoral : SMInventoryVisuals.WarnAmber;
                Text.Font = GameFont.Tiny;
                SMDialogControls.Label(new Rect(inner.x, y, w, 19f), reasonKey.Translate());
                Text.Font = GameFont.Small;
                GUI.color = prevColor;
                y += 20f;
            }

            if (rep.TryGetQuality(out QualityCategory quality))
            {
                DrawStatLine(inner.x, ref y, w, "SM_InspectorQualityLabel".Translate(),
                    quality.GetLabel().CapitalizeFirst(), SMInventoryVisuals.GetQualityColor(quality));
            }
            if (rep.def.useHitPoints && rep.MaxHitPoints > 0)
            {
                float hpFrac = ComputeHitPointsFraction(rep);
                DrawStatLine(inner.x, ref y, w, "SM_InspectorHpLabel".Translate(),
                    rep.HitPoints + " / " + rep.MaxHitPoints + " (" + Mathf.RoundToInt(hpFrac * 100f) + "%)",
                    SMInventoryVisuals.GetHitPointsColor(hpFrac));
                SMInventoryVisuals.DrawMiniHpBar(new Rect(inner.x, y, w, 5f), hpFrac);
                y += 10f;
            }

            float unitValue = SafeMarketValue(rep);
            if (unitValue > 0f)
            {
                double totalVal = unitValue * (double)selected.TotalCount;
                string totalStr = totalVal >= 1e9 ? SMFormat.Compact((long)Math.Min(long.MaxValue, totalVal)) : SMFormat.Compact((long)Math.Round(totalVal));
                DrawStatLine(inner.x, ref y, w, "SM_InspectorValueLabel".Translate(),
                    "$" + unitValue.ToString("0.#") + "  /  $" + totalStr, Color.white);
            }

            y += 4f;
            Widgets.DrawBoxSolid(new Rect(inner.x, y, w, 1f), InspectorBorder);
            y += 8f;

            // Primary Withdraw Actions (2x2)
            bool canDump = selected.AvailableTotal > 0;
            int stackAmt = Mathf.Clamp(selected.Def.stackLimit > 0 ? selected.Def.stackLimit : 1, 1,
                (int)Math.Min(int.MaxValue, Math.Max(1L, selected.AvailableTotal)));
            float halfW = (w - 6f) * 0.5f;

            if (Widgets.ButtonText(new Rect(inner.x, y, halfW, 28f), "SM_InspectorTakeOne".Translate(), active: canDump))
            {
                UI.UnfocusCurrentControl();
                ExecuteBatchDump(pool, selected, 1);
                refreshNeeded = true;
            }
            if (Widgets.ButtonText(new Rect(inner.x + halfW + 6f, y, halfW, 28f),
                "SM_InspectorTakeStack".Translate(stackAmt), active: canDump))
            {
                UI.UnfocusCurrentControl();
                ExecuteBatchDump(pool, selected, stackAmt);
                refreshNeeded = true;
            }
            y += 33f;

            if (Widgets.ButtonText(new Rect(inner.x, y, halfW, 28f), "SM_InspectorTakeCustom".Translate(), active: canDump))
            {
                UI.UnfocusCurrentControl();
                OpenDumpSlider(pool, selected);
            }
            if (Widgets.ButtonText(new Rect(inner.x + halfW + 6f, y, halfW, 28f), "SM_InspectorTakeAll".Translate(), active: canDump))
            {
                UI.UnfocusCurrentControl();
                TriggerWithdrawAllWithConfirm(pool, selected);
                refreshNeeded = true;
            }
            y += 34f;

            // Special Minified Install highlight button
            if (rep is MinifiedThing)
            {
                GUI.color = canDump ? SMInventoryVisuals.InstallGreen : prevColor;
                if (Widgets.ButtonText(new Rect(inner.x, y, w, 30f), "SM_InvMenuInstall".Translate(), active: canDump))
                {
                    GUI.color = prevColor;
                    UI.UnfocusCurrentControl();
                    WithdrawAndInstallMinified(pool, selected);
                    return;
                }
                GUI.color = prevColor;
                y += 36f;
            }
            else if (rep != null && (rep.def.IsApparel || rep.def.IsWeapon))
            {
                Pawn selPawn = GetSingleSelectedPlayerPawn();
                if (selPawn != null)
                {
                    GUI.color = canDump ? SMInventoryVisuals.InstallGreen : prevColor;
                    string eqKey = rep.def.IsApparel ? "SM_InvQuickWearBtn" : "SM_InvQuickEquipBtn";
                    if (Widgets.ButtonText(new Rect(inner.x, y, w, 28f), eqKey.Translate(selPawn.LabelShortCap), active: canDump))
                    {
                        GUI.color = prevColor;
                        UI.UnfocusCurrentControl();
                        AssignSelectedPawnToEquipOrWear(pool, selected, selPawn);
                        refreshNeeded = true;
                    }
                    GUI.color = prevColor;
                    y += 33f;
                }
            }

            // Pin & Lock buttons
            bool fav = IsRowFavorite(selected);
            bool locked = IsRowLocked(pool, selected);
            if (fav) GUI.color = PinnedTint;
            if (Widgets.ButtonText(new Rect(inner.x, y, halfW, 28f),
                (fav ? "SM_InvMenuUnpin" : "SM_InvMenuPin").Translate()))
            {
                UI.UnfocusCurrentControl();
                ToggleRowFavorite(selected);
                refreshNeeded = true;
            }
            GUI.color = locked ? LockedTint : prevColor;
            if (Widgets.ButtonText(new Rect(inner.x + halfW + 6f, y, halfW, 28f), GetLockButtonLabel(pool, selected)))
            {
                UI.UnfocusCurrentControl();
                ToggleRowLock(pool, selected);
                refreshNeeded = true;
            }
            GUI.color = prevColor;
            y += 33f;

            // 1-click intake filter allow/forbid toggle for this ThingDef
            bool intakeAllowed = pool.IntakeFilter == null || pool.IntakeFilter.Allows(selected.Def);
            if (!intakeAllowed) GUI.color = SMInventoryVisuals.AlertCoral;
            if (Widgets.ButtonText(new Rect(inner.x, y, w, 26f),
                (intakeAllowed ? "SM_InvIntakeForbidBtn" : "SM_InvIntakeAllowBtn").Translate()))
            {
                UI.UnfocusCurrentControl();
                ToggleRowIntakeAllow(pool, selected.Def);
                refreshNeeded = true;
            }
            GUI.color = prevColor;
            y += 31f;

            // Inline Quota & Policy Section (Reserve + Auto-Sell)
            if (y + 92f <= inner.yMax)
            {
                Widgets.DrawBoxSolid(new Rect(inner.x, y, w, 1f), InspectorBorder);
                y += 7f;
                int keep = rule != null ? rule.keep : 0;
                bool sell = rule != null && rule.sell;

                DrawStatLine(inner.x, ref y, w, "SM_InspectorKeepLabel".Translate(),
                    keep > 0 ? SMFormat.Exact(keep) : "SM_InspectorKeepNone".Translate().ToString(),
                    keep > 0 ? SMInventoryVisuals.KeepGold : SMInventoryVisuals.MutedText);

                float thirdW = (w - 10f) / 3f;
                if (Widgets.ButtonText(new Rect(inner.x, y, thirdW, 26f), "SM_InspectorSetKeep".Translate()))
                {
                    UI.UnfocusCurrentControl();
                    ThingDef def = selected.Def;
                    Find.WindowStack.Add(new Dialog_SMNumber(keep, 999999, true, val =>
                    {
                        SMDirective r = pool.Ops.Ensure(def.defName);
                        r.keep = Math.Max(0, val);
                        pool.MarkDirty();
                        cachedRevision = -1;
                    }));
                }
                if (Widgets.ButtonText(new Rect(inner.x + thirdW + 5f, y, thirdW, 26f),
                    "SM_InspectorClearKeep".Translate(), active: keep > 0))
                {
                    UI.UnfocusCurrentControl();
                    if (rule != null)
                    {
                        rule.keep = 0;
                        pool.MarkDirty();
                        refreshNeeded = true;
                    }
                }
                bool canSell = selected.Def != ThingDefOf.Silver && SMBlackMarketEngine.IsEligibleForBlackMarketSale(rep);
                Rect sellRect = new Rect(inner.x + (thirdW + 5f) * 2f, y, thirdW, 26f);
                if (!canSell) TooltipHandler.TipRegion(sellRect, "SM_InspectorSellDisabledTip".Translate());
                if (sell) GUI.color = SMInventoryVisuals.SellLime;
                if (Widgets.ButtonText(sellRect,
                    (sell ? "SM_InspectorSellOn" : "SM_InspectorSellOff").Translate(), active: canSell || sell))
                {
                    UI.UnfocusCurrentControl();
                    SMDirective r = pool.Ops.Ensure(selected.Def.defName);
                    r.sell = canSell && !r.sell;
                    pool.MarkDirty();
                    refreshNeeded = true;
                }
                GUI.color = prevColor;
                y += 32f;

                if (y + 28f <= inner.yMax &&
                    Widgets.ButtonText(new Rect(inner.x, inner.yMax - 28f, w, 28f), "SM_InspectorOpenPolicy".Translate()))
                {
                    UI.UnfocusCurrentControl();
                    Dialog_SMControlHub.Open(map, dropCell, SMHubSection.Economy, 0, selected.Def);
                }
            }
        }

        private void DrawInspectorEmptyState(Rect inner, MapComponent_StoragePool pool)
        {
            Color prev = GUI.color;
            GUI.color = SMInventoryVisuals.AccentCyan;
            Text.Font = GameFont.Small;
            Widgets.Label(new Rect(inner.x, inner.y + 4f, inner.width, 26f), "SM_InspectorTitle".Translate());
            GUI.color = SMInventoryVisuals.MutedText;
            Widgets.Label(new Rect(inner.x, inner.y + 34f, inner.width, 72f), "SM_InspectorEmptyHint".Translate());
            int pinnedCount = StorageMechanismMod.Settings?.favoriteDefs?.Count ?? 0;
            int lockedCount = 0;
            if (pool?.Ops != null)
            {
                lockedCount += pool.Ops.pins.Count;
                for (int i = 0; i < pool.Ops.rules.Count; i++)
                {
                    if (pool.Ops.rules[i].locked) lockedCount++;
                }
            }
            Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(inner.x, inner.y + 114f, inner.width, 46f),
                "SM_InspectorSummary".Translate(rows.Count, pinnedCount, lockedCount));
            Text.Font = GameFont.Small;
            GUI.color = prev;
        }

        private static void DrawStatLine(float x, ref float y, float w, string label, string value, Color valueColor)
        {
            Color prev = GUI.color;
            TextAnchor prevAnchor = Text.Anchor;
            GUI.color = SMInventoryVisuals.MutedText;
            Text.Anchor = TextAnchor.MiddleLeft;
            SMDialogControls.Label(new Rect(x, y, w * 0.44f, 22f), label);
            GUI.color = valueColor;
            Text.Anchor = TextAnchor.MiddleRight;
            SMDialogControls.Label(new Rect(x + w * 0.44f, y, w * 0.56f, 22f), value);
            Text.Anchor = prevAnchor;
            GUI.color = prev;
            y += 22f;
        }
    }
}
