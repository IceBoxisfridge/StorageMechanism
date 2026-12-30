using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // S25 Chip Policy Panel: per-group (Colonists / Prisoners / Guests) permissions for S21-S24 chips,
    // plus dangerous low-stock alert thresholds and deduplicated auto-bill wakeup controls.
    public sealed class Dialog_SMChipPolicy : SMScrollableWindow
    {
        private readonly Map map;

        public override Vector2 InitialSize => new Vector2(740f, 600f);

        public Dialog_SMChipPolicy(Map map)
        {
            this.map = map;
            doCloseX = true;
            doCloseButton = true;
            absorbInputAroundWindow = true;
            closeOnClickedOutside = true;
        }

        public static Command_Action CreateOpenPolicyGizmo(Map map)
        {
            return new Command_Action
            {
                defaultLabel = "SM_ChipPolicyGizmoLabel".Translate(),
                defaultDesc = "SM_ChipPolicyGizmoDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_PhaseMatrix", false) ?? BaseContent.BadTex,
                action = delegate
                {
                    if (map != null) Find.WindowStack.Add(new Dialog_SMChipPolicy(map));
                }
            };
        }

        protected override void DrawContents(Rect inRect)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null)
            {
                Close();
                return;
            }
            SMChipPolicyConfig cfg = pool.ChipPolicy;
            cfg.Clamp();

            float y = inRect.y;
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(inRect.x, y, inRect.width, 32f), "SM_ChipPolicyTitle".Translate());
            Text.Font = GameFont.Small;
            y += 38f;

            // Section 1: Group Permissions Matrix
            Widgets.Label(new Rect(inRect.x, y, inRect.width, 24f), "SM_ChipPolicyGroupSection".Translate());
            y += 28f;

            float labelW = 322f;
            Widgets.DrawLightHighlight(new Rect(inRect.x, y, inRect.width, 24f));
            float colW = (inRect.width - labelW) / 3f;
            DrawHeaderCell(new Rect(inRect.x + labelW, y, colW, 24f), "SM_ChipGroupColonists".Translate());
            DrawHeaderCell(new Rect(inRect.x + labelW + colW, y, colW, 24f), "SM_ChipGroupPrisoners".Translate());
            DrawHeaderCell(new Rect(inRect.x + labelW + colW * 2f, y, colW, 24f), "SM_ChipGroupGuests".Translate());
            y += 26f;

            DrawFeatureRow(inRect.x, ref y, labelW, colW, "SM_ChipFeatAutonomicDrugs".Translate(),
                ref cfg.colonists.allowAutonomicDrugs, ref cfg.prisoners.allowAutonomicDrugs, ref cfg.guests.allowAutonomicDrugs);
            DrawFeatureRow(inRect.x, ref y, labelW, colW, "SM_ChipFeatPreventive".Translate(),
                ref cfg.colonists.allowPreventive, ref cfg.prisoners.allowPreventive, ref cfg.guests.allowPreventive);
            DrawFeatureRow(inRect.x, ref y, labelW, colW, "SM_ChipFeatCombatAid".Translate(),
                ref cfg.colonists.allowCombatFirstAid, ref cfg.prisoners.allowCombatFirstAid, ref cfg.guests.allowCombatFirstAid);
            DrawFeatureRow(inRect.x, ref y, labelW, colW, "SM_ChipFeatNutrition".Translate(),
                ref cfg.colonists.allowNutrition, ref cfg.prisoners.allowNutrition, ref cfg.guests.allowNutrition);
            DrawFeatureRow(inRect.x, ref y, labelW, colW, "SM_ChipFeatDirectLink".Translate(),
                ref cfg.colonists.allowDirectLink, ref cfg.prisoners.allowDirectLink, ref cfg.guests.allowDirectLink);

            y += 8f;
            int pctDisplay = Mathf.RoundToInt(cfg.nutritionTriggerPct * 100f);
            SMDialogControls.Label(new Rect(inRect.x, y, inRect.width * 0.52f, 26f),
                "SM_ChipNutritionTriggerRow".Translate(pctDisplay));
            float rawPct = Widgets.HorizontalSlider(
                new Rect(inRect.x + inRect.width * 0.54f, y + 3f, inRect.width * 0.46f, 22f),
                cfg.nutritionTriggerPct,
                SMNutritionChipLogic.MinRoutineTriggerFoodPct,
                SMNutritionChipLogic.MaxRoutineTriggerFoodPct,
                true);
            cfg.nutritionTriggerPct = SMNutritionChipLogic.ClampRoutineTriggerPct(Mathf.Round(rawPct * 20f) / 20f);
            y += 30f;

            y += 8f;
            Widgets.DrawLineHorizontal(inRect.x, y, inRect.width);
            y += 12f;

            // Section 2: Low-Stock Alerts & Deduplicated Auto-Bill Wakeup
            Widgets.Label(new Rect(inRect.x, y, inRect.width, 24f), "SM_ChipPolicyStockSection".Translate());
            y += 28f;

            Widgets.CheckboxLabeled(new Rect(inRect.x, y, inRect.width, 26f), "SM_ChipLowStockEnable".Translate(), ref cfg.lowStockAlertEnabled);
            y += 30f;
            Widgets.CheckboxLabeled(new Rect(inRect.x, y, inRect.width, 26f), "SM_ChipAutoWakeupEnable".Translate(), ref cfg.autoWakeupBillsEnabled);
            y += 34f;

            DrawThresholdRow(inRect.x, inRect.width, ref y,
                MapComponent_StoragePool.GetCategoryLabel(SMStockWatchCategory.Medicine),
                pool.GetCachedChipCategoryStock(SMStockWatchCategory.Medicine),
                ref cfg.minMedicineStock, SMChipPolicyLogic.MaxMedicineThreshold);
            DrawThresholdRow(inRect.x, inRect.width, ref y,
                MapComponent_StoragePool.GetCategoryLabel(SMStockWatchCategory.Meals),
                pool.GetCachedChipCategoryStock(SMStockWatchCategory.Meals),
                ref cfg.minMealStock, SMChipPolicyLogic.MaxMealThreshold);
            DrawThresholdRow(inRect.x, inRect.width, ref y,
                MapComponent_StoragePool.GetCategoryLabel(SMStockWatchCategory.KeyDrugs),
                pool.GetCachedChipCategoryStock(SMStockWatchCategory.KeyDrugs),
                ref cfg.minKeyDrugStock, SMChipPolicyLogic.MaxKeyDrugThreshold);
        }

        private static void DrawHeaderCell(Rect rect, string text)
        {
            TextAnchor prev = Text.Anchor;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(rect, text);
            Text.Anchor = prev;
        }

        private static void DrawFeatureRow(float x, ref float y, float labelW, float colW, string label,
            ref bool colVal, ref bool priVal, ref bool gstVal)
        {
            Rect row = new Rect(x, y, labelW + colW * 3f, 28f);
            Widgets.DrawHighlightIfMouseover(row);
            SMDialogControls.Label(new Rect(x + 4f, y + 3f, labelW - 8f, 24f), label);
            DrawCenteredCheck(x + labelW, y + 2f, colW, ref colVal);
            DrawCenteredCheck(x + labelW + colW, y + 2f, colW, ref priVal);
            DrawCenteredCheck(x + labelW + colW * 2f, y + 2f, colW, ref gstVal);
            y += 30f;
        }

        private static void DrawCenteredCheck(float x, float y, float colW, ref bool val)
        {
            float cx = x + (colW - 24f) * 0.5f;
            Widgets.Checkbox(new Vector2(cx, y), ref val);
        }

        private static void DrawThresholdRow(float x, float width, ref float y, string catLabel, long curStock, ref int threshold, int max)
        {
            Rect labelRect = new Rect(x, y, width * 0.52f, 26f);
            if (curStock < threshold) Widgets.DrawBoxSolid(labelRect, new Color(0.85f, 0.42f, 0.08f, 0.24f));
            SMDialogControls.Label(labelRect, "SM_ChipStockThresholdRow".Translate(catLabel, threshold, SMFormat.Exact(curStock)));
            Rect sliderRect = new Rect(x + width * 0.54f, y + 3f, width * 0.46f, 22f);
            threshold = SMChipPolicyLogic.ClampThreshold(Mathf.RoundToInt(Widgets.HorizontalSlider(sliderRect, threshold, 0f, max, true)), max);
            y += 32f;
        }
    }
}
