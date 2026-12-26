using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // Configuration & live rejection diagnostics dialog for Building_SMHopper.
    public sealed class Dialog_SMHopperConfig : SMScrollableWindow
    {
        private readonly Building_SMHopper hopper;
        private Vector2 diagScrollPos;
        private string keepStockBuffer;

        public override Vector2 InitialSize => new Vector2(680f, 656f);

        public Dialog_SMHopperConfig(Building_SMHopper hopper)
        {
            this.hopper = hopper;
            doCloseX = true;
            closeOnClickedOutside = true;
            absorbInputAroundWindow = true;
            forcePause = false;
            keepStockBuffer = hopper != null && hopper.FilterConfig != null
                ? hopper.FilterConfig.keepStockCount.ToString()
                : "0";
        }

        protected override void DrawContents(Rect inRect)
        {
            if (hopper == null || hopper.Destroyed || !hopper.Spawned || hopper.FilterConfig == null)
            {
                Close();
                return;
            }

            SMHopperFilterConfig cfg = hopper.FilterConfig;
            cfg.Clamp();

            Text.Font = GameFont.Medium;
            Rect titleRect = new Rect(inRect.x, inRect.y, inRect.width, 32f);
            Widgets.Label(titleRect, "SM_HopperConfigTitle".Translate());
            Text.Font = GameFont.Small;

            float y = titleRect.yMax + 8f;
            float w = inRect.width;

            float half = (w - 8f) / 2f;
            Rect local = new Rect(inRect.x, y, half, 30f);
            Rect shared = new Rect(local.xMax + 8f, y, half, 30f);
            TooltipHandler.TipRegion(local, "SM_HopperFilterHint".Translate());
            TooltipHandler.TipRegion(shared, "SM_MapFilterHint".Translate());
            if (Widgets.ButtonText(local, "SM_HopperFilter".Translate()))
                Find.WindowStack.Add(new Dialog_SMStorageFilter(hopper.Map, hopper));
            if (Widgets.ButtonText(shared, SMDialogControls.MapFilterLabel(MapComponent_StoragePool.Get(hopper.Map))))
                Find.WindowStack.Add(new Dialog_SMStorageFilter(hopper.Map));
            y += 34f;
            GUI.color = new Color(0.68f, 0.86f, 0.86f);
            Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(inRect.x, y, w, 20f), "SM_HopperEffectiveRuleHint".Translate());
            Text.Font = GameFont.Small;
            GUI.color = Color.white;
            y += 22f;

            // 1. Absorb radius (0..5, gated by SM_Research_Tier2)
            bool tier2Unlocked = Building_SMHopper.IsRangeAbsorbUnlocked;
            string radiusText = cfg.absorbRadius > 0
                ? "SM_HopperRangeOptionCells".Translate(cfg.absorbRadius).ToString()
                : "SM_HopperRangeOptionContact".Translate().ToString();
            Widgets.Label(new Rect(inRect.x, y, w, 24f), "SM_HopperCfgRadius".Translate(radiusText));
            y += 24f;
            if (!tier2Unlocked)
            {
                GUI.color = new Color(0.95f, 0.72f, 0.28f);
                Widgets.Label(new Rect(inRect.x, y, w, 24f), "SM_HopperRangeNeedTier2".Translate());
                GUI.color = Color.white;
                y += 28f;
            }
            else
            {
                float newRad = Widgets.HorizontalSlider(
                    new Rect(inRect.x, y, w, 24f),
                    cfg.absorbRadius,
                    SMHopperFilterConfig.MinRadius,
                    SMHopperFilterConfig.MaxRadius,
                    true,
                    radiusText,
                    "0",
                    "5",
                    1f);
                cfg.absorbRadius = Mathf.Clamp(Mathf.RoundToInt(newRad),
                    SMHopperFilterConfig.MinRadius,
                    SMHopperFilterConfig.MaxRadius);
                y += 30f;
            }

            // 2. Tainted & Biocoded checkboxes
            Widgets.CheckboxLabeled(
                new Rect(inRect.x, y, w, 24f),
                "SM_HopperCfgDisallowTainted".Translate(),
                ref cfg.disallowTainted);
            y += 26f;

            Widgets.CheckboxLabeled(
                new Rect(inRect.x, y, w, 24f),
                "SM_HopperCfgDisallowBiocoded".Translate(),
                ref cfg.disallowBiocoded);
            y += 30f;

            // 3. Quality range
            Widgets.Label(new Rect(inRect.x, y, w, 22f), "SM_HopperCfgQualityRange".Translate());
            y += 22f;
            QualityRange qRange = new QualityRange(cfg.minQuality, cfg.maxQuality);
            Widgets.QualityRange(new Rect(inRect.x, y, w, 28f), 8811021, ref qRange);
            cfg.minQuality = qRange.min;
            cfg.maxQuality = qRange.max;
            y += 34f;

            // 4. Hit points range
            Widgets.Label(new Rect(inRect.x, y, w, 22f), "SM_HopperCfgHitPointsRange".Translate());
            y += 22f;
            FloatRange hpRange = new FloatRange(cfg.minHitPointsPct, cfg.maxHitPointsPct);
            Widgets.FloatRange(new Rect(inRect.x, y, w, 28f), 8811022, ref hpRange, 0f, 1f, "HitPoints", ToStringStyle.PercentZero);
            cfg.minHitPointsPct = hpRange.min;
            cfg.maxHitPointsPct = hpRange.max;
            y += 34f;

            // 5. Keep Stock N
            SMDialogControls.Label(new Rect(inRect.x, y, w, 24f), "SM_HopperCfgKeepStock".Translate(cfg.keepStockCount));
            y += 26f;

            float bx = inRect.x;
            if (Widgets.ButtonText(new Rect(bx, y, 48f, 26f), "-10"))
            {
                cfg.keepStockCount = Math.Max(SMHopperFilterConfig.MinKeepStock, cfg.keepStockCount - 10);
                keepStockBuffer = cfg.keepStockCount.ToString();
            }
            bx += 52f;
            if (Widgets.ButtonText(new Rect(bx, y, 42f, 26f), "-1"))
            {
                cfg.keepStockCount = Math.Max(SMHopperFilterConfig.MinKeepStock, cfg.keepStockCount - 1);
                keepStockBuffer = cfg.keepStockCount.ToString();
            }
            bx += 46f;
            int val = cfg.keepStockCount;
            Widgets.TextFieldNumeric(new Rect(bx, y, 90f, 26f), ref val, ref keepStockBuffer,
                SMHopperFilterConfig.MinKeepStock, SMHopperFilterConfig.MaxKeepStock);
            cfg.keepStockCount = val;
            bx += 94f;
            if (Widgets.ButtonText(new Rect(bx, y, 42f, 26f), "+1"))
            {
                cfg.keepStockCount = Math.Min(SMHopperFilterConfig.MaxKeepStock, cfg.keepStockCount + 1);
                keepStockBuffer = cfg.keepStockCount.ToString();
            }
            bx += 46f;
            if (Widgets.ButtonText(new Rect(bx, y, 48f, 26f), "+10"))
            {
                cfg.keepStockCount = Math.Min(SMHopperFilterConfig.MaxKeepStock, cfg.keepStockCount + 10);
                keepStockBuffer = cfg.keepStockCount.ToString();
            }
            bx += 52f;
            if (Widgets.ButtonText(new Rect(bx, y, 48f, 26f), "+50"))
            {
                cfg.keepStockCount = Math.Min(SMHopperFilterConfig.MaxKeepStock, cfg.keepStockCount + 50);
                keepStockBuffer = cfg.keepStockCount.ToString();
            }
            y += 36f;

            cfg.Clamp();

            // 6. Live rejection diagnostics list
            Widgets.DrawLineHorizontal(inRect.x, y, w);
            y += 8f;
            Widgets.Label(new Rect(inRect.x, y, w, 24f), "SM_HopperCfgDiagHeader".Translate());
            y += 24f;

            float footerH = 38f;
            float diagH = Math.Max(60f, inRect.yMax - footerH - y - 6f);
            Rect diagOuter = new Rect(inRect.x, y, w, diagH);
            Widgets.DrawBoxSolid(diagOuter, new Color(0.11f, 0.12f, 0.14f, 0.7f));

            IReadOnlyList<SMHopperRejectEntry> rejections = hopper.LastRejections;
            if (rejections == null || rejections.Count == 0)
            {
                GUI.color = Color.gray;
                Widgets.Label(diagOuter.ContractedBy(8f), "SM_HopperCfgDiagEmpty".Translate());
                GUI.color = Color.white;
            }
            else
            {
                float rowH = 24f;
                Rect viewRect = new Rect(0f, 0f, diagOuter.width - 26f, rejections.Count * rowH + 8f);
                Widgets.BeginScrollView(diagOuter.ContractedBy(4f), ref diagScrollPos, viewRect);
                for (int i = 0; i < rejections.Count; i++)
                {
                    SMHopperRejectEntry entry = rejections[i];
                    if (entry == null)
                    {
                        continue;
                    }
                    Rect row = new Rect(4f, i * rowH + 2f, viewRect.width - 8f, rowH);
                    string reason = SMHopperFilterEvaluator.FormatReason(entry.Reason, entry.DetailInt);
                    SMDialogControls.Label(row, entry.ItemLabel + " — " + reason);
                }
                Widgets.EndScrollView();
            }

            // 7. Footer buttons
            float fy = inRect.yMax - 32f;
            if (Widgets.ButtonText(new Rect(inRect.x, fy, 118f, 30f), "SM_HopperCfgReset".Translate()))
            {
                cfg.ResetToDefaults();
                keepStockBuffer = cfg.keepStockCount.ToString();
            }
            if (Widgets.ButtonText(new Rect(inRect.x + 124f, fy, 132f, 30f), "SM_HopperCopyLabel".Translate()))
                SMHopperClipboard.CopyFrom(hopper);
            if (Widgets.ButtonText(new Rect(inRect.x + 262f, fy, 132f, 30f), "SM_HopperPasteLabel".Translate(), active: SMHopperClipboard.HasData))
            {
                if (SMHopperClipboard.PasteTo(hopper)) keepStockBuffer = cfg.keepStockCount.ToString();
            }
            if (Widgets.ButtonText(new Rect(inRect.xMax - 120f, fy, 120f, 30f), "SM_HopperCfgClose".Translate()))
            {
                Close();
            }
        }
    }
}
