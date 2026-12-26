using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed class Dialog_SMStorageFilter : SMScrollableWindow
    {
        private readonly Map map;
        private readonly Building_SMHopper hopper;
        private readonly ThingFilterUI.UIState state = new ThingFilterUI.UIState();
        private readonly ThingFilter draft = new ThingFilter();

        public override Vector2 InitialSize => new Vector2(630f, 660f);

        public Dialog_SMStorageFilter(Map map, Building_SMHopper hopper = null)
        {
            this.map = map;
            this.hopper = hopper;
            forcePause = true;
            absorbInputAroundWindow = true;
            doCloseX = true;
            draggable = true;
            ThingFilter source = hopper != null ? hopper.GetStoreSettings().filter
                : MapComponent_StoragePool.Get(map)?.IntakeFilter;
            if (source == null) draft.SetAllowAll(null);
            else draft.CopyAllowancesFrom(source);
        }

        protected override void DrawContents(Rect rect)
        {
            if (map == null || map.Disposed || (hopper != null && hopper.Map != map))
            {
                Close();
                return;
            }
            var pool = MapComponent_StoragePool.Get(map);
            if (pool == null) { Close(); return; }
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(rect.x, rect.y, rect.width - 270f, 34f),
                (hopper == null ? "SM_MapFilter" : "SM_HopperFilter").Translate());
            Text.Font = GameFont.Small;
            if (Widgets.ButtonText(new Rect(rect.xMax - 260f, rect.y + 2f, 124f, 28f), "SM_FilterLoadPreset".Translate()))
            {
                ThingFilter preset = SMDefaultIntakePreset.BuildDefaultFilter();
                if (preset != null) draft.CopyAllowancesFrom(preset);
            }
            if (Widgets.ButtonText(new Rect(rect.xMax - 130f, rect.y + 2f, 130f, 28f), "SM_FilterSavePreset".Translate()))
            {
                if (SMDefaultIntakePreset.SaveAsDefaultPreset(draft))
                {
                    Messages.Message("SM_FilterPresetSavedMsg".Translate(draft.AllowedDefCount), MessageTypeDefOf.PositiveEvent, false);
                }
            }
            Widgets.Label(new Rect(rect.x, rect.y + 38f, rect.width, 64f),
                (hopper == null ? "SM_MapFilterHint" : "SM_HopperFilterHint").Translate());
            ThingFilterUI.DoThingFilterConfigWindow(
                new Rect(rect.x, rect.y + 104f, rect.width, rect.height - 150f),
                state, draft, hopper?.GetParentStoreSettings()?.filter, map: map);

            float y = rect.yMax - 34f;
            string allowed = "SM_AllowedTypes".Translate(draft.AllowedDefCount);
            SMDialogControls.Label(new Rect(rect.x + 183f, y + 5f, rect.width - 468f, 24f), allowed);
            if (hopper == null && pool.IntakeFilter != null &&
                Widgets.ButtonText(new Rect(rect.x, y, 175f, 32f), "SM_FilterDisable".Translate()))
            {
                pool.SetIntakeFilter(null);
                Close();
                return;
            }
            if (Widgets.ButtonText(new Rect(rect.xMax - 280f, y, 130f, 32f), "Cancel".Translate()))
            {
                Close();
                return;
            }
            if (Widgets.ButtonText(new Rect(rect.xMax - 144f, y, 144f, 32f), "SM_FilterApply".Translate()))
            {
                if (hopper == null) pool.SetIntakeFilter(draft);
                else hopper.GetStoreSettings().filter.CopyAllowancesFrom(draft);
                Close();
            }
        }
    }

    // Preserve the toolbar and footer geometry when players shrink a resizable window.
    public abstract class SMScrollableWindow : Window
    {
        private Vector2 viewport;
        internal bool EmbeddedMode;

        internal void DrawEmbedded(Rect rect)
        {
            EmbeddedMode = true;
            GUI.BeginGroup(rect);
            try
            {
                Rect inner = new Rect(0f, 0f, rect.width, rect.height);
                Vector2 minimum = InitialSize - new Vector2(Margin * 2f, Margin * 2f);
                if (rect.width >= minimum.x - 180f && rect.height >= minimum.y - 120f)
                {
                    DrawContents(inner);
                    return;
                }
                Rect view = new Rect(0f, 0f, Mathf.Max(minimum.x - 180f, rect.width - 18f),
                    Mathf.Max(minimum.y - 120f, rect.height - 18f));
                Widgets.BeginScrollView(inner, ref viewport, view);
                try { DrawContents(view); }
                finally { Widgets.EndScrollView(); }
            }
            finally { GUI.EndGroup(); }
        }

        public sealed override void DoWindowContents(Rect rect)
        {
            Vector2 minimum = InitialSize - new Vector2(Margin * 2f, Margin * 2f);
            if (rect.width >= minimum.x && rect.height >= minimum.y)
            {
                DrawContents(rect);
                return;
            }
            if (doCloseButton) rect.height = Mathf.Max(1f, rect.height - 42f);
            Rect view = new Rect(0f, 0f, Mathf.Max(minimum.x, rect.width - 18f),
                Mathf.Max(minimum.y, rect.height - 18f));
            Widgets.BeginScrollView(rect, ref viewport, view);
            try { DrawContents(view); }
            finally { Widgets.EndScrollView(); }
        }

        protected abstract void DrawContents(Rect rect);
    }

    internal static class SMDialogControls
    {
        internal static string GetCategoryKey(SMBatchEjectCategory cat)
        {
            switch (cat)
            {
                case SMBatchEjectCategory.Resources: return "SM_S34CatResources";
                case SMBatchEjectCategory.Food: return "SM_S34CatFood";
                case SMBatchEjectCategory.Medicine: return "SM_S34CatMedicine";
                case SMBatchEjectCategory.Weapons: return "SM_S34CatWeapons";
                case SMBatchEjectCategory.Apparel: return "SM_S34CatApparel";
                case SMBatchEjectCategory.Drugs: return "SM_S34CatDrugs";
                case SMBatchEjectCategory.Other: return "SM_S34CatOther";
                default: return "SM_S34CatAll";
            }
        }

        internal static string MapFilterLabel(MapComponent_StoragePool pool)
        {
            ThingFilter current = pool?.IntakeFilter;
            return current == null ? "SM_MapFilter".Translate().ToString()
                : "SM_MapFilterActive".Translate(current.AllowedDefCount).ToString();
        }

        internal static string Search(Rect rect, string value, ref Vector2 scroll)
        {
            Rect clear = new Rect(rect.xMax - 32f, rect.y, 32f, rect.height);
            rect.width -= 36f;
            string next = Widgets.TextField(rect, value ?? string.Empty);
            string hint = "SM_SearchPlaceholder".Translate();
            TooltipHandler.TipRegion(rect, hint);
            if (string.IsNullOrEmpty(next))
            {
                Color before = GUI.color;
                GUI.color = new Color(0.67f, 0.72f, 0.75f);
                Widgets.Label(new Rect(rect.x + 7f, rect.y + 3f, rect.width - 12f, 22f),
                    hint.Truncate(rect.width - 12f));
                GUI.color = before;
            }
            TooltipHandler.TipRegion(clear, "SM_ClearSearch".Translate());
            if (Widgets.ButtonText(clear, "\u00d7")) next = string.Empty;
            if (next != value) scroll = Vector2.zero;
            return next;
        }

        internal static bool Choice(Rect rect, string label, bool selected, string hint = null)
        {
            bool clicked = Widgets.ButtonText(rect, label.Truncate(rect.width - 10f));
            if (selected) Widgets.DrawBoxSolid(new Rect(rect.x, rect.yMax - 3f, rect.width, 3f),
                new Color(0.28f, 0.90f, 0.83f));
            TooltipHandler.TipRegion(rect, hint ?? label);
            return clicked;
        }

        internal static void Label(Rect rect, string label)
        {
            Widgets.Label(rect, label.Truncate(rect.width));
            TooltipHandler.TipRegion(rect, label);
        }
    }
}
