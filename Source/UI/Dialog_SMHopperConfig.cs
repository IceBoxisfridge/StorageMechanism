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

            // Main Core map-wide intake filter entry (single source of truth for all hoppers)
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(hopper.Map);
            Rect shared = new Rect(inRect.x, y, w, 30f);
            TooltipHandler.TipRegion(shared, "SM_MapFilterHint".Translate());
            Color prevC = GUI.color;
            GUI.color = SMInventoryVisuals.AccentCyan;
            if (Widgets.ButtonText(shared, SMDialogControls.MapFilterLabel(pool)))
                Find.WindowStack.Add(new Dialog_SMStorageFilter(hopper.Map));
            GUI.color = prevC;
            y += 34f;
            GUI.color = new Color(0.68f, 0.86f, 0.86f);
            Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(inRect.x, y, w, 34f), "SM_HopperEffectiveRuleHint".Translate());
            Text.Font = GameFont.Small;
            GUI.color = Color.white;
            y += 36f;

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

            // 2. Keep Stock N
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

    // In-session clipboard for copying & pasting Building_SMHopper spatial settings
    // (absorb radius and KeepStock; item filtering strictly follows the Main Core).
    public static class SMHopperClipboard
    {
        private static SMHopperFilterConfig copiedConfig;

        public static bool HasData => copiedConfig != null;

        public static void CopyFrom(Building_SMHopper hopper)
        {
            if (hopper?.FilterConfig == null) return;
            copiedConfig = CloneConfig(hopper.FilterConfig);
            Messages.Message("SM_HopperCopiedMsg".Translate(), hopper, MessageTypeDefOf.NeutralEvent, false);
        }

        public static bool PasteTo(Building_SMHopper hopper)
        {
            if (!HasData || hopper?.FilterConfig == null) return false;
            ApplyConfig(copiedConfig, hopper.FilterConfig);
            Messages.Message("SM_HopperPastedMsg".Translate(), hopper, MessageTypeDefOf.PositiveEvent, false);
            return true;
        }

        public static SMHopperFilterConfig CloneConfig(SMHopperFilterConfig src)
        {
            SMHopperFilterConfig dst = new SMHopperFilterConfig();
            ApplyConfig(src, dst);
            return dst;
        }

        public static void ApplyConfig(SMHopperFilterConfig src, SMHopperFilterConfig dst)
        {
            if (src == null || dst == null) return;
            dst.absorbRadius = src.absorbRadius;
            dst.disallowTainted = src.disallowTainted;
            dst.disallowBiocoded = src.disallowBiocoded;
            dst.minQuality = src.minQuality;
            dst.maxQuality = src.maxQuality;
            dst.minHitPointsPct = src.minHitPointsPct;
            dst.maxHitPointsPct = src.maxHitPointsPct;
            dst.keepStockCount = src.keepStockCount;
            dst.Clamp();
        }

        internal static void ClearForTest()
        {
            copiedConfig = null;
        }

        public static Command_Action CreateCopyGizmo(Building_SMHopper hopper) => new Command_Action
        {
            defaultLabel = "SM_HopperCopyLabel".Translate(),
            defaultDesc = "SM_HopperCopyDesc".Translate(),
            icon = ContentFinder<Texture2D>.Get("UI/Commands/CopySettings", false) ?? BaseContent.BadTex,
            action = () => CopyFrom(hopper)
        };

        public static Command_Action CreatePasteGizmo(Building_SMHopper hopper) => new Command_Action
        {
            defaultLabel = "SM_HopperPasteLabel".Translate(),
            defaultDesc = "SM_HopperPasteDesc".Translate(),
            icon = ContentFinder<Texture2D>.Get("UI/Commands/PasteSettings", false) ?? BaseContent.BadTex,
            action = () => PasteTo(hopper)
        };
    }
}
