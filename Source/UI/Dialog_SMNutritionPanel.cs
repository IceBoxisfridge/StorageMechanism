using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    /// <summary>
    /// Dedicated "Nutrition" hub panel inside Dialog_SMControlHub:
    /// - Synthesizer & Nutrition Chip status banner + quick scheme presets.
    /// - Main meal / chip dispenser recipe selector (built-in + XML/API third-party mods).
    /// - Packaged food & military ration batch order buttons (+10/+25/+50/custom) & maintain-stock quotas.
    /// - Live pool raw-ingredient allow/forbid filter with one-click dietary toggles.
    /// </summary>
    internal sealed class Dialog_SMNutritionPanel
    {
        private readonly Map map;
        private readonly MapComponent_StoragePool pool;
        private Vector2 recipeScroll;
        private Vector2 rationScroll;
        private Vector2 ingredientScroll;

        private static readonly Color CardBg = new Color(0.08f, 0.12f, 0.16f, 0.88f);
        private static readonly Color ActiveRowBg = new Color(0.10f, 0.30f, 0.36f, 0.92f);
        private static readonly Color WarnBg = new Color(0.38f, 0.12f, 0.10f, 0.82f);

        public Dialog_SMNutritionPanel(Map map, MapComponent_StoragePool pool)
        {
            this.map = map;
            this.pool = pool;
        }

        public void DrawEmbedded(Rect area)
        {
            if (map == null || map.Disposed || pool == null) return;
            SMNutritionProfile profile = pool.Nutrition;
            IReadOnlyList<SMNutritionRecipeEntry> allRecipes = SMNutritionRegistry.GetAll();
            int activeSynths = Building_SMNutrientSynthesizer.CountActiveSynthesizers(map);

            float y = area.y;
            DrawStatusAndPresets(new Rect(area.x, y, area.width, 64f), profile, activeSynths);
            y += 70f;

            float colGap = 10f;
            float leftW = Mathf.Floor((area.width - colGap) * 0.56f);
            float rightW = area.width - leftW - colGap;
            float bodyH = Mathf.Max(200f, area.yMax - y);

            float topLeftH = Mathf.Floor(bodyH * 0.48f);
            float botLeftH = bodyH - topLeftH - 8f;

            DrawMainMealSection(new Rect(area.x, y, leftW, topLeftH), profile, allRecipes);
            DrawPackagedRationsSection(new Rect(area.x, y + topLeftH + 8f, leftW, botLeftH), profile, allRecipes);
            DrawIngredientSection(new Rect(area.x + leftW + colGap, y, rightW, bodyH), profile);
        }

        private void DrawStatusAndPresets(Rect r, SMNutritionProfile profile, int activeSynths)
        {
            Color prev = GUI.color;
            Rect statusBar = new Rect(r.x, r.y, r.width, 28f);
            Widgets.DrawBoxSolid(statusBar, activeSynths > 0 ? CardBg : WarnBg);
            GUI.color = activeSynths > 0 ? SMInventoryVisuals.AccentCyan : SMInventoryVisuals.AlertCoral;
            Widgets.DrawBox(statusBar, 1);
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.MiddleLeft;
            string statusMsg = activeSynths > 0
                ? "SM_NutUiStatusOnline".Translate(activeSynths, SMIceboxBuffRegistry.RegisteredCount).ToString()
                : "SM_NutUiStatusMissing".Translate().ToString();
            SMDialogControls.Label(new Rect(statusBar.x + 10f, statusBar.y, statusBar.width - 20f, 28f), statusMsg);
            Text.Anchor = TextAnchor.UpperLeft;

            float py = r.y + 34f;
            SMDialogControls.Label(new Rect(r.x, py + 3f, 88f, 24f), "SM_NutUiPresetsLabel".Translate());
            float noticeW = 196f;
            float bx = r.x + 90f;
            float bw = Mathf.Max(84f, Mathf.Min(132f, (r.width - 90f - noticeW - 24f) / 3f));
            if (Widgets.ButtonText(new Rect(bx, py, bw, 26f), "SM_NutPresetDaily".Translate()))
            {
                int cleared = profile.ApplyPreset(SMNutritionPresetKind.IceboxDaily);
                string msg = cleared > 0
                    ? "SM_NutPresetAppliedCleared".Translate("SM_NutPresetDaily".Translate(), cleared).ToString()
                    : "SM_NutPresetApplied".Translate("SM_NutPresetDaily".Translate()).ToString();
                Messages.Message(msg, MessageTypeDefOf.NeutralEvent, false);
            }
            if (Widgets.ButtonText(new Rect(bx + bw + 8f, py, bw, 26f), "SM_NutPresetMorale".Translate()))
            {
                int cleared = profile.ApplyPreset(SMNutritionPresetKind.HighMorale);
                string msg = cleared > 0
                    ? "SM_NutPresetAppliedCleared".Translate("SM_NutPresetMorale".Translate(), cleared).ToString()
                    : "SM_NutPresetApplied".Translate("SM_NutPresetMorale".Translate()).ToString();
                Messages.Message(msg, MessageTypeDefOf.NeutralEvent, false);
            }
            if (Widgets.ButtonText(new Rect(bx + (bw + 8f) * 2f, py, bw, 26f), "SM_NutPresetRation".Translate()))
            {
                profile.ApplyPreset(SMNutritionPresetKind.ExpeditionRations);
                Messages.Message("SM_NutPresetApplied".Translate("SM_NutPresetRation".Translate()), MessageTypeDefOf.NeutralEvent, false);
            }
            Rect noticeBtn = new Rect(r.xMax - noticeW, py, noticeW, 26f);
            bool noticeOn = profile.showProductionNotice;
            Widgets.DrawBoxSolid(noticeBtn, noticeOn ? ActiveRowBg : CardBg);
            GUI.color = noticeOn ? SMInventoryVisuals.AccentCyan : SMInventoryVisuals.MutedText;
            Widgets.DrawBox(noticeBtn, 1);
            if (Widgets.ButtonText(noticeBtn, (noticeOn ? "SM_NutUiNoticeOn" : "SM_NutUiNoticeOff").Translate(), drawBackground: false, doMouseoverSound: true))
            {
                profile.showProductionNotice = !profile.showProductionNotice;
                Messages.Message((profile.showProductionNotice ? "SM_NutUiNoticeOn" : "SM_NutUiNoticeOff").Translate(), MessageTypeDefOf.SilentInput, false);
            }
            GUI.color = Color.white;
            TooltipHandler.TipRegion(noticeBtn, "SM_NutUiNoticeTip".Translate());
            GUI.color = prev;
        }

        private void DrawMainMealSection(Rect r, SMNutritionProfile profile, IReadOnlyList<SMNutritionRecipeEntry> allRecipes)
        {
            Widgets.DrawBoxSolid(r, CardBg);
            Rect inner = r.ContractedBy(6f);
            SMDialogControls.Label(new Rect(inner.x, inner.y, inner.width, 22f), "SM_NutUiMainMealHead".Translate());

            Rect listOuter = new Rect(inner.x, inner.y + 24f, inner.width, Math.Max(40f, inner.height - 24f));
            float rowH = 38f;
            Rect view = new Rect(0f, 0f, listOuter.width - 16f, Math.Max(listOuter.height, allRecipes.Count * (rowH + 4f)));
            Widgets.BeginScrollView(listOuter, ref recipeScroll, view);
            float cy = 0f;
            Color prev = GUI.color;

            for (int i = 0; i < allRecipes.Count; i++)
            {
                SMNutritionRecipeEntry rec = allRecipes[i];
                if (rec?.OutputDef == null) continue;
                bool selected = profile.activeMainRecipeId == rec.Id;
                bool unlocked = rec.IsUnlocked;
                Rect row = new Rect(0f, cy, view.width, rowH);
                Widgets.DrawBoxSolid(row, selected ? ActiveRowBg : new Color(0.06f, 0.08f, 0.11f, 0.78f));
                if (selected)
                {
                    GUI.color = SMInventoryVisuals.AccentCyan;
                    Widgets.DrawBox(row, 1);
                    GUI.color = Color.white;
                }

                Widgets.DefIcon(new Rect(row.x + 4f, row.y + 5f, 28f, 28f), rec.OutputDef);
                SMNutritionOrder mealOrder = profile.FindOrder(rec.Id);
                int lockTarget = mealOrder != null ? mealOrder.maintainTarget : 0;
                long mealStock = pool.GetTotalCount(rec.OutputDef);
                string tag = rec.IsPackagedRation ? " [" + "SM_NutTagRation".Translate() + "]" : "";
                float rightReserved = unlocked ? 174f : 94f;
                SMDialogControls.Label(new Rect(row.x + 38f, row.y + 2f, Math.Max(60f, row.width - 38f - rightReserved), 19f), rec.DisplayLabel + tag);

                GUI.color = unlocked ? SMInventoryVisuals.MutedText : SMInventoryVisuals.AlertCoral;
                Text.Font = GameFont.Tiny;
                string sub = unlocked
                    ? "SM_NutUiRecipeMetaStock".Translate(rec.NutritionCost.ToString("0.00"), rec.OutputCount, SMFormat.Exact(mealStock)).ToString()
                    : "SM_CraftServerNeedResearch".Translate(rec.RequiredResearch.LabelCap).ToString();
                SMDialogControls.Label(new Rect(row.x + 38f, row.y + 20f, Math.Max(60f, row.width - 38f - rightReserved), 16f), sub);
                Text.Font = GameFont.Small;
                GUI.color = Color.white;

                if (unlocked)
                {
                    Rect lockBtn = new Rect(row.xMax - 170f, row.y + 6f, 78f, 26f);
                    if (lockTarget > 0) GUI.color = SMInventoryVisuals.AccentCyan;
                    if (Widgets.ButtonText(lockBtn, "SM_NutUiLockBtn".Translate(lockTarget)))
                    {
                        string id = rec.Id;
                        Find.WindowStack.Add(new Dialog_SMNumber(lockTarget, 9999, true, val => profile.SetMaintainTarget(id, val)));
                    }
                    GUI.color = Color.white;
                    TooltipHandler.TipRegion(lockBtn, "SM_NutUiLockTip".Translate());
                }

                Rect btn = new Rect(row.xMax - 88f, row.y + 6f, 82f, 26f);
                if (!unlocked)
                {
                    GUI.color = SMInventoryVisuals.MutedText;
                    Widgets.ButtonText(btn, "SM_NutUiLocked".Translate(), active: false);
                    GUI.color = Color.white;
                }
                else if (selected)
                {
                    GUI.color = SMInventoryVisuals.AccentCyan;
                    Widgets.ButtonText(btn, "SM_NutUiSelected".Translate(), active: false);
                    GUI.color = Color.white;
                }
                else if (Widgets.ButtonText(btn, "SM_NutUiUseAsMain".Translate()))
                {
                    profile.activeMainRecipeId = rec.Id;
                }

                TooltipHandler.TipRegion(new Rect(row.x, row.y, Math.Max(40f, row.width - rightReserved), row.height), rec.Description);
                cy += rowH + 4f;
            }
            GUI.color = prev;
            Widgets.EndScrollView();
        }

        private void DrawPackagedRationsSection(Rect r, SMNutritionProfile profile, IReadOnlyList<SMNutritionRecipeEntry> allRecipes)
        {
            Widgets.DrawBoxSolid(r, CardBg);
            Rect inner = r.ContractedBy(6f);
            SMDialogControls.Label(new Rect(inner.x, inner.y, inner.width, 22f), "SM_NutUiRationsHead".Translate());

            List<SMNutritionRecipeEntry> rations = new List<SMNutritionRecipeEntry>(8);
            for (int i = 0; i < allRecipes.Count; i++)
            {
                if (allRecipes[i]?.OutputDef != null && allRecipes[i].IsPackagedRation) rations.Add(allRecipes[i]);
            }

            Rect listOuter = new Rect(inner.x, inner.y + 24f, inner.width, Math.Max(40f, inner.height - 24f));
            bool narrow = listOuter.width - 16f < 368f;
            float rowH = narrow ? 90f : 62f;
            Rect view = new Rect(0f, 0f, listOuter.width - 16f, Math.Max(listOuter.height, rations.Count * (rowH + 6f)));
            Widgets.BeginScrollView(listOuter, ref rationScroll, view);
            float cy = 0f;
            Color prev = GUI.color;

            for (int i = 0; i < rations.Count; i++)
            {
                SMNutritionRecipeEntry rec = rations[i];
                bool unlocked = rec.IsUnlocked;
                SMNutritionOrder order = profile.FindOrder(rec.Id);
                int queued = order != null ? order.queuedCount : 0;
                int target = order != null ? order.maintainTarget : 0;
                long stock = pool.GetTotalCount(rec.OutputDef);

                Rect row = new Rect(0f, cy, view.width, rowH);
                Widgets.DrawBoxSolid(row, new Color(0.06f, 0.09f, 0.13f, 0.85f));
                Widgets.DefIcon(new Rect(row.x + 5f, row.y + 6f, 26f, 26f), rec.OutputDef);

                float unitNut = Math.Max(0.01f, rec.OutputDef.GetStatValueAbstract(StatDefOf.Nutrition));
                float stockDays = (stock * unitNut) / 1.8f;
                string head = "SM_NutUiRationRowV2".Translate(rec.DisplayLabel, SMFormat.Exact(stock), stockDays.ToString("0.#"), queued, target).ToString();
                SMDialogControls.Label(new Rect(row.x + 36f, row.y + 4f, row.width - 42f, 22f), head);

                float by = row.y + 30f;
                float bx = row.x + 6f;
                if (!unlocked)
                {
                    GUI.color = SMInventoryVisuals.AlertCoral;
                    SMDialogControls.Label(new Rect(bx, by + 2f, row.width - 12f, 22f),
                        "SM_CraftServerNeedResearch".Translate(rec.RequiredResearch.LabelCap));
                    GUI.color = Color.white;
                }
                else
                {
                    if (Widgets.ButtonText(new Rect(bx, by, 42f, 26f), "+10")) profile.AddBatchOrder(rec.Id, 10);
                    bx += 46f;
                    if (Widgets.ButtonText(new Rect(bx, by, 42f, 26f), "+25")) profile.AddBatchOrder(rec.Id, 25);
                    bx += 46f;
                    if (Widgets.ButtonText(new Rect(bx, by, 58f, 26f), "SM_NutUiCalcBtn".Translate()))
                    {
                        OpenRationCalcMenu(profile, rec, unitNut);
                    }
                    bx += 62f;
                    if (Widgets.ButtonText(new Rect(bx, by, 60f, 26f), "SM_NutUiCustomQty".Translate()))
                    {
                        string id = rec.Id;
                        Find.WindowStack.Add(new Dialog_SMNumber(10, 9999, false, val => profile.AddBatchOrder(id, val)));
                    }
                    if (narrow) { bx = row.x + 6f; by += 30f; } else { bx += 64f; }
                    if (Widgets.ButtonText(new Rect(bx, by, 88f, 26f), "SM_NutUiMaintainBtn".Translate(target)))
                    {
                        string id = rec.Id;
                        Find.WindowStack.Add(new Dialog_SMNumber(target, 9999, true, val => profile.SetMaintainTarget(id, val)));
                    }
                    bx += 92f;
                    if (queued > 0 && Widgets.ButtonText(new Rect(bx, by, 48f, 26f), "SM_InspectorClearKeep".Translate()))
                    {
                        profile.ClearQueued(rec.Id);
                    }
                }
                cy += rowH + 6f;
            }
            GUI.color = prev;
            Widgets.EndScrollView();
        }

        private static void OpenRationCalcMenu(SMNutritionProfile profile, SMNutritionRecipeEntry rec, float unitNut)
        {
            var combos = new (int people, int days)[] { (4, 5), (6, 7), (10, 7), (12, 10), (20, 15) };
            var opts = new List<FloatMenuOption>(combos.Length);
            for (int i = 0; i < combos.Length; i++)
            {
                int p = combos[i].people, d = combos[i].days;
                int units = SMNutritionProfile.ComputeRationTargetForExpedition(unitNut, rec.OutputCount, p, d, 1.15f);
                string label = "SM_NutUiCalcOption".Translate(p, d, SMFormat.Exact(units), (units * unitNut).ToString("0.#"));
                opts.Add(new FloatMenuOption(label, () =>
                {
                    profile.SetMaintainTarget(rec.Id, units);
                    Messages.Message("SM_NutUiCalcSetMsg".Translate(rec.DisplayLabel, SMFormat.Exact(units)), MessageTypeDefOf.NeutralEvent, false);
                }));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private void DrawIngredientSection(Rect r, SMNutritionProfile profile)
        {
            Widgets.DrawBoxSolid(r, CardBg);
            Rect inner = r.ContractedBy(6f);
            SMDialogControls.Label(new Rect(inner.x, inner.y, inner.width, 22f), "SM_NutUiIngHead".Translate());

            float y = inner.y + 24f;
            float halfW = (inner.width - 6f) * 0.5f;
            Widgets.CheckboxLabeled(new Rect(inner.x, y, halfW, 24f), "SM_NutUiAllowPlants".Translate(), ref profile.allowPlants);
            Widgets.CheckboxLabeled(new Rect(inner.x + halfW + 6f, y, halfW, 24f), "SM_NutUiAllowMeat".Translate(), ref profile.allowMeat);
            y += 24f;
            Widgets.CheckboxLabeled(new Rect(inner.x, y, halfW, 24f), "SM_NutUiAllowAnimalProd".Translate(), ref profile.allowAnimalProducts);
            Widgets.CheckboxLabeled(new Rect(inner.x + halfW + 6f, y, halfW, 24f), "SM_NutUiAllowInsect".Translate(), ref profile.allowInsectMeat);
            y += 24f;
            Widgets.CheckboxLabeled(new Rect(inner.x, y, halfW, 24f), "SM_NutUiAllowHuman".Translate(), ref profile.allowHumanMeat);
            if (Widgets.ButtonText(new Rect(inner.x + halfW + 6f, y, halfW, 24f), "SM_NutUiResetBlacklist".Translate()))
            {
                profile.forbiddenIngredientDefs.Clear();
            }
            y += 30f;

            // Collect live feedstock defs currently in pool + any explicitly blacklisted defs.
            List<ThingDef> defs = new List<ThingDef>(24);
            var seen = new HashSet<ThingDef>();
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in pool.GetIndexedStacks())
            {
                if (kv.Key != null && SMNutritionProfile.IsRawFeedstockDef(kv.Key) && seen.Add(kv.Key))
                    defs.Add(kv.Key);
            }
            foreach (string defName in profile.forbiddenIngredientDefs)
            {
                ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                if (d != null && SMNutritionProfile.IsRawFeedstockDef(d) && seen.Add(d))
                    defs.Add(d);
            }
            defs.Sort((a, b) => pool.GetTotalCount(b).CompareTo(pool.GetTotalCount(a)));

            Rect listOuter = new Rect(inner.x, y, inner.width, Math.Max(40f, inner.yMax - y));
            float rowH = 28f;
            Rect view = new Rect(0f, 0f, listOuter.width - 16f, Math.Max(listOuter.height, defs.Count * (rowH + 2f)));
            Widgets.BeginScrollView(listOuter, ref ingredientScroll, view);
            float cy = 0f;
            Color prev = GUI.color;
            if (defs.Count == 0)
            {
                GUI.color = SMInventoryVisuals.MutedText;
                SMDialogControls.Label(new Rect(4f, 6f, view.width - 8f, 24f), "SM_NutUiNoFeedstockInPool".Translate());
                GUI.color = prev;
            }
            for (int i = 0; i < defs.Count; i++)
            {
                ThingDef d = defs[i];
                bool allowed = profile.AllowsIngredient(d);
                bool defAllowed = !profile.IsIngredientForbiddenByDef(d.defName);
                long cnt = pool.GetTotalCount(d);
                float totalNut = cnt * d.GetStatValueAbstract(StatDefOf.Nutrition);

                Rect row = new Rect(0f, cy, view.width, rowH);
                if (i % 2 == 1) Widgets.DrawBoxSolid(row, new Color(1f, 1f, 1f, 0.03f));
                Widgets.DefIcon(new Rect(row.x + 2f, row.y + 3f, 22f, 22f), d);

                GUI.color = allowed ? Color.white : SMInventoryVisuals.MutedText;
                SMDialogControls.Label(new Rect(row.x + 28f, row.y + 3f, row.width - 148f, 22f), d.LabelCap);
                Text.Font = GameFont.Tiny;
                SMDialogControls.Label(new Rect(row.xMax - 118f, row.y + 5f, 84f, 18f),
                    SMFormat.Compact(cnt) + " (" + totalNut.ToString("0.0") + ")");
                Text.Font = GameFont.Small;
                GUI.color = Color.white;

                bool next = defAllowed;
                Widgets.Checkbox(new Vector2(row.xMax - 28f, row.y + 2f), ref next);
                if (next != defAllowed) profile.SetIngredientAllowed(d.defName, next);
                cy += rowH + 2f;
            }
            GUI.color = prev;
            Widgets.EndScrollView();
        }
    }
}
