using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed class Dialog_SMStorageFilter : SMScrollableWindow
    {
        private static readonly StoragePriority[] ValidPriorities =
        {
            StoragePriority.Low,
            StoragePriority.Normal,
            StoragePriority.Preferred,
            StoragePriority.Important,
            StoragePriority.Critical
        };

        private readonly Map map;
        private readonly ThingFilterUI.UIState state = new ThingFilterUI.UIState();
        private readonly ThingFilter liveFilter;
        private StoragePriority currentPriority = StoragePriority.Important;
        private bool suppressSync;
        private bool dirty;

        public override Vector2 InitialSize => new Vector2(680f, 690f);

        public static Command_Action CreateFilterGizmo(Map map, Building_SMHopper hopper = null) => new Command_Action
        {
            defaultLabel = "SM_FilterGizmoMapLabel".Translate(),
            defaultDesc = (hopper == null ? "SM_FilterGizmoMapDesc" : "SM_FilterGizmoHopperDesc").Translate(),
            icon = ContentFinder<Texture2D>.Get("UI/Designators/ZoneCreate_Stockpile", false) ?? BaseContent.BadTex,
            action = () =>
            {
                if (map != null && !map.Disposed) Find.WindowStack.Add(new Dialog_SMStorageFilter(map));
            }
        };

        private static void ApplyResourcesOnlyPreset(ThingFilter filter)
        {
            filter.SetDisallowAll();
            string[] cats = { "ResourcesRaw", "Manufactured", "Textiles", "StoneBlocks", "Chunks", "Foods", "Medicine" };
            for (int i = 0; i < cats.Length; i++)
            {
                ThingCategoryDef cat = DefDatabase<ThingCategoryDef>.GetNamedSilentFail(cats[i]);
                if (cat != null) filter.SetAllow(cat, true);
            }
            SpecialThingFilterDef deadman = DefDatabase<SpecialThingFilterDef>.GetNamedSilentFail("AllowDeadmansApparel");
            if (deadman != null) filter.SetAllow(deadman, false);
            SpecialThingFilterDef rotten = DefDatabase<SpecialThingFilterDef>.GetNamedSilentFail("AllowRotten");
            if (rotten != null) filter.SetAllow(rotten, false);
        }

        private static void ExcludeCorpsesAndTainted(ThingFilter filter)
        {
            if (ThingCategoryDefOf.Corpses != null) filter.SetAllow(ThingCategoryDefOf.Corpses, false);
            SpecialThingFilterDef deadman = DefDatabase<SpecialThingFilterDef>.GetNamedSilentFail("AllowDeadmansApparel");
            if (deadman != null) filter.SetAllow(deadman, false);
            SpecialThingFilterDef rotten = DefDatabase<SpecialThingFilterDef>.GetNamedSilentFail("AllowRotten");
            if (rotten != null) filter.SetAllow(rotten, false);
            SpecialThingFilterDef biocoded = DefDatabase<SpecialThingFilterDef>.GetNamedSilentFail("AllowBiocodedWeapons");
            if (biocoded != null) filter.SetAllow(biocoded, false);
        }

        public Dialog_SMStorageFilter(Map map, Building_SMHopper hopper = null)
        {
            this.map = map;
            forcePause = true;
            absorbInputAroundWindow = true;
            doCloseX = true;
            draggable = true;
            liveFilter = new ThingFilter(OnFilterMutated);
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            suppressSync = true;
            try
            {
                ThingFilter source = pool?.IntakeFilter;
                if (source == null) liveFilter.SetAllowAll(null);
                else liveFilter.CopyAllowancesFrom(source);
            }
            finally { suppressSync = false; }
            currentPriority = pool != null ? pool.HopperPriority : StoragePriority.Important;
        }

        private void OnFilterMutated()
        {
            if (!suppressSync) dirty = true;
        }

        private void FlushLiveFilter(MapComponent_StoragePool pool)
        {
            if (!dirty || pool == null) return;
            dirty = false;
            ThingFilter snapshot = new ThingFilter();
            snapshot.CopyAllowancesFrom(liveFilter);
            pool.SetIntakeFilter(snapshot);
        }

        public override void PostClose()
        {
            base.PostClose();
            if (map != null && !map.Disposed)
                FlushLiveFilter(MapComponent_StoragePool.Get(map));
        }

        private void OpenPriorityMenu(MapComponent_StoragePool pool)
        {
            List<FloatMenuOption> opts = new List<FloatMenuOption>(ValidPriorities.Length);
            for (int i = 0; i < ValidPriorities.Length; i++)
            {
                StoragePriority prio = ValidPriorities[i];
                opts.Add(new FloatMenuOption(prio.Label().CapitalizeFirst(), () =>
                {
                    currentPriority = prio;
                    pool?.SetHopperPriority(prio);
                }));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        protected override void DrawContents(Rect rect)
        {
            if (map == null || map.Disposed)
            {
                Close();
                return;
            }
            var pool = MapComponent_StoragePool.Get(map);
            if (pool == null) { Close(); return; }
            currentPriority = pool.HopperPriority;

            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(rect.x, rect.y, rect.width - 270f, 34f), "SM_MapFilter".Translate());
            Text.Font = GameFont.Small;
            if (Widgets.ButtonText(new Rect(rect.xMax - 260f, rect.y + 2f, 124f, 28f), "SM_FilterLoadPreset".Translate()))
            {
                ThingFilter preset = SMDefaultIntakePreset.BuildDefaultFilter();
                if (preset != null)
                {
                    liveFilter.CopyAllowancesFrom(preset);
                    dirty = true;
                }
            }
            if (Widgets.ButtonText(new Rect(rect.xMax - 130f, rect.y + 2f, 130f, 28f), "SM_FilterSavePreset".Translate()))
            {
                if (SMDefaultIntakePreset.SaveAsDefaultPreset(liveFilter))
                {
                    Messages.Message("SM_FilterPresetSavedMsg".Translate(liveFilter.AllowedDefCount), MessageTypeDefOf.PositiveEvent, false);
                }
            }
            Widgets.Label(new Rect(rect.x, rect.y + 36f, rect.width, 44f), "SM_MapFilterHint".Translate());

            // 4 one-click quick preset buttons — take effect immediately like vanilla storage tab
            float qy = rect.y + 82f;
            float qw = (rect.width - 18f) / 4f;
            if (Widgets.ButtonText(new Rect(rect.x, qy, qw, 26f), "SM_FilterQuickAll".Translate()))
            {
                liveFilter.SetAllowAll(null);
                dirty = true;
            }
            if (Widgets.ButtonText(new Rect(rect.x + qw + 6f, qy, qw, 26f), "SM_FilterQuickNone".Translate()))
            {
                liveFilter.SetDisallowAll();
                dirty = true;
            }
            if (Widgets.ButtonText(new Rect(rect.x + (qw + 6f) * 2f, qy, qw, 26f), "SM_FilterQuickResources".Translate()))
            {
                ApplyResourcesOnlyPreset(liveFilter);
                dirty = true;
            }
            if (Widgets.ButtonText(new Rect(rect.x + (qw + 6f) * 3f, qy, qw, 26f), "SM_FilterQuickClean".Translate()))
            {
                ExcludeCorpsesAndTainted(liveFilter);
                dirty = true;
            }

            FloatRange prevHp = liveFilter.AllowedHitPointsPercents;
            QualityRange prevQuality = liveFilter.AllowedQualityLevels;
            ThingFilterUI.DoThingFilterConfigWindow(
                new Rect(rect.x, rect.y + 114f, rect.width, rect.height - 196f),
                state, liveFilter, null, map: map);
            if (prevHp != liveFilter.AllowedHitPointsPercents || prevQuality != liveFilter.AllowedQualityLevels)
                dirty = true;
            if (dirty) FlushLiveFilter(pool);

            float infoY = rect.yMax - 72f;
            string allowed = "SM_AllowedTypes".Translate(liveFilter.AllowedDefCount);
            SMDialogControls.Label(new Rect(rect.x, infoY + 4f, rect.width - 250f, 24f), allowed);
            if (Widgets.ButtonText(new Rect(rect.xMax - 244f, infoY, 244f, 28f),
                "SM_FilterHopperPriorityBtn".Translate(currentPriority.Label().CapitalizeFirst())))
            {
                OpenPriorityMenu(pool);
            }

            float y = rect.yMax - 36f;
            bool hasFilter = pool.IntakeFilter != null;
            if (hasFilter &&
                Widgets.ButtonText(new Rect(rect.x, y, 175f, 32f), "SM_FilterDisable".Translate()))
            {
                dirty = false;
                pool.SetIntakeFilter(null);
                Close();
                return;
            }
            float hintX = hasFilter ? rect.x + 185f : rect.x;
            float hintW = hasFilter ? rect.width - 325f : rect.width - 140f;
            Color prevColor = GUI.color;
            GUI.color = new Color(0.55f, 0.88f, 0.65f);
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(hintX, y, hintW, 32f), "SM_FilterAutoApplyHint".Translate());
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = prevColor;

            if (Widgets.ButtonText(new Rect(rect.xMax - 130f, y, 130f, 32f), "Close".Translate()))
            {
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

        internal static string Search(Rect rect, string value, ref Vector2 scroll, string controlName = null)
        {
            Rect clear = new Rect(rect.xMax - 32f, rect.y, 32f, rect.height);
            rect.width -= 36f;
            if (!string.IsNullOrEmpty(controlName)) GUI.SetNextControlName(controlName);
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
            if (Widgets.ButtonText(clear, "\u00d7")) { UI.UnfocusCurrentControl(); next = string.Empty; }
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
