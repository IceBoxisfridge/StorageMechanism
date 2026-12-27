using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public enum SMInventoryQuickFilter
    {
        None = 0,
        PinnedOnly = 1,
        LockedOnly = 2,
        MinifiedOnly = 3
    }

    public static class SMInventoryVisuals
    {
        public static readonly Color AccentCyan = new Color(0.40f, 0.92f, 0.81f);
        public static readonly Color WarnAmber = new Color(0.96f, 0.74f, 0.28f);
        public static readonly Color AlertCoral = new Color(0.96f, 0.42f, 0.36f);
        public static readonly Color CryoIce = new Color(0.48f, 0.84f, 1.00f);
        public static readonly Color MutedText = new Color(0.70f, 0.76f, 0.82f);
        public static readonly Color InstallGreen = new Color(0.36f, 0.88f, 0.56f);
        public static readonly Color KeepGold = new Color(0.95f, 0.80f, 0.35f);
        public static readonly Color SellLime = new Color(0.55f, 0.88f, 0.48f);

        private static readonly Color QualityPoor = new Color(0.68f, 0.70f, 0.72f);
        private static readonly Color QualityGood = new Color(0.84f, 0.96f, 0.86f);
        private static readonly Color QualityExcellent = new Color(0.46f, 0.86f, 1.00f);
        private static readonly Color QualityMasterwork = new Color(0.76f, 0.62f, 1.00f);
        private static readonly Color QualityLegendary = new Color(1.00f, 0.80f, 0.30f);

        private static readonly Color BarBg = new Color(0.08f, 0.11f, 0.14f, 0.92f);
        private static readonly Color BarBorder = new Color(0.28f, 0.36f, 0.44f, 0.85f);

        public static Color GetQualityColor(QualityCategory quality)
        {
            switch (quality)
            {
                case QualityCategory.Awful:
                case QualityCategory.Poor: return QualityPoor;
                case QualityCategory.Good: return QualityGood;
                case QualityCategory.Excellent: return QualityExcellent;
                case QualityCategory.Masterwork: return QualityMasterwork;
                case QualityCategory.Legendary: return QualityLegendary;
                default: return Color.white;
            }
        }

        public static Color GetQualityColorForThing(Thing thing)
        {
            if (thing != null && thing.TryGetQuality(out QualityCategory q))
                return GetQualityColor(q);
            return Color.white;
        }

        public static Color GetFillBarColor(float ratio, bool infinite)
        {
            if (infinite) return AccentCyan;
            if (ratio >= 0.90f) return AlertCoral;
            if (ratio >= 0.75f) return WarnAmber;
            return new Color(0.26f, 0.80f, 0.66f);
        }

        public static Color GetHitPointsColor(float fraction)
        {
            if (fraction < 0.40f) return AlertCoral;
            if (fraction < 0.70f) return WarnAmber;
            return InstallGreen;
        }

        public static Color GetReadinessColor(SMReadinessMode mode)
        {
            switch (mode)
            {
                case SMReadinessMode.CombatDefense: return WarnAmber;
                case SMReadinessMode.EmergencySilent: return AlertCoral;
                default: return AccentCyan;
            }
        }

        public static int EvaluateAlertLevel(float fillRatio, bool infinite, bool hasCryo, bool orbitalScanActive)
        {
            if (orbitalScanActive || (!infinite && fillRatio >= 0.90f)) return 2;
            if (hasCryo || (!infinite && fillRatio >= 0.75f)) return 1;
            return 0;
        }

        public static string ExplainUnavailableReasonKey(bool silentMode, bool locked, bool hasKeepReserve, bool hasReservedClaims)
        {
            if (silentMode) return "SM_UnavailReasonSilent";
            if (locked) return "SM_UnavailReasonLocked";
            if (hasKeepReserve) return "SM_UnavailReasonKeep";
            if (hasReservedClaims) return "SM_UnavailReasonClaimed";
            return "SM_UnavailReasonGeneric";
        }

        public static string GetQuickFilterKey(SMInventoryQuickFilter filter)
        {
            switch (filter)
            {
                case SMInventoryQuickFilter.PinnedOnly: return "SM_QuickFilterPinned";
                case SMInventoryQuickFilter.LockedOnly: return "SM_QuickFilterLocked";
                case SMInventoryQuickFilter.MinifiedOnly: return "SM_QuickFilterMinified";
                default: return "SM_QuickFilterAll";
            }
        }

        public static void DrawCapacityBar(Rect rect, long usedSlots, long totalSlots, bool infinite, int activeUnits, int activeTerminals)
        {
            Widgets.DrawBoxSolid(rect, BarBg);
            float ratio = infinite ? 1f : (totalSlots > 0 ? Mathf.Clamp01((float)usedSlots / totalSlots) : 0f);
            Color fillColor = GetFillBarColor(ratio, infinite);
            if (ratio > 0f)
            {
                float fillW = Mathf.Max(infinite ? rect.width : 2f, (rect.width - 2f) * (infinite ? 0.22f : ratio));
                Color barTint = fillColor;
                barTint.a = infinite ? 0.35f : 0.48f;
                Widgets.DrawBoxSolid(new Rect(rect.x + 1f, rect.y + 1f, fillW, rect.height - 2f), barTint);
                Widgets.DrawBoxSolid(new Rect(rect.x + 1f, rect.yMax - 3f, infinite ? rect.width - 2f : fillW, 2f), fillColor);
            }

            Color prev = GUI.color;
            GUI.color = BarBorder;
            Widgets.DrawBox(rect, 1);

            TextAnchor prevAnchor = Text.Anchor;
            GameFont prevFont = Text.Font;
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color = Color.white;
            string capText = infinite
                ? SMFormat.Compact(usedSlots) + " / " + SMFormat.Capacity(totalSlots, true)
                : SMFormat.Compact(usedSlots) + " / " + SMFormat.Compact(totalSlots) + " (" + Mathf.RoundToInt(ratio * 100f) + "%)";
            Widgets.Label(rect, capText.Truncate(rect.width - 8f));
            Text.Anchor = prevAnchor;
            Text.Font = prevFont;
            GUI.color = prev;

            TooltipHandler.TipRegion(rect, "SM_HudCapacityTooltip".Translate(
                SMFormat.Exact(usedSlots),
                SMFormat.Capacity(totalSlots, infinite),
                activeUnits,
                activeTerminals));
        }

        public static void DrawMiniHpBar(Rect rect, float fraction)
        {
            float clamped = Mathf.Clamp01(fraction);
            Widgets.DrawBoxSolid(rect, new Color(0.06f, 0.08f, 0.10f, 0.88f));
            if (clamped > 0f)
            {
                Widgets.DrawBoxSolid(new Rect(rect.x, rect.y, rect.width * clamped, rect.height), GetHitPointsColor(clamped));
            }
        }

        public static void DrawStatusBadge(Rect rect, string text, Color tint, string tooltip)
        {
            Color bg = tint;
            bg.a = 0.20f;
            Widgets.DrawBoxSolid(rect, bg);
            Color prev = GUI.color;
            GUI.color = tint;
            Widgets.DrawBox(rect, 1);
            TextAnchor prevAnchor = Text.Anchor;
            GameFont prevFont = Text.Font;
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(rect, text);
            Text.Anchor = prevAnchor;
            Text.Font = prevFont;
            GUI.color = prev;
            if (!string.IsNullOrEmpty(tooltip))
            {
                TooltipHandler.TipRegion(rect, tooltip);
            }
        }
    }
}
