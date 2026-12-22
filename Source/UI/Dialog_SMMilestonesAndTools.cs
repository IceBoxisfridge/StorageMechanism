using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // S34 Unified Console: Milestones & Achievements, Visual Skin & Breathing-Light LED Tinting,
    // and Safe Batch Eject (pressurized non-vacuum drop + persistent reabsorb leases).
    public sealed class Dialog_SMMilestonesAndTools : Window
    {
        private readonly Map map;
        private readonly IntVec3 dropOrigin;

        private int activeTab; // 0 = Milestones, 1 = Skin & LED, 2 = Batch Eject
        private Vector2 msScroll;
        private Vector2 themeScroll;
        private Vector2 ejectScroll;

        // Custom LED RGB editor state
        private float ledR = 0.28f;
        private float ledG = 0.92f;
        private float ledB = 0.84f;
        private bool ledInitialized;

        // Batch eject filter state
        private SMBatchEjectCategory ejectCategory = SMBatchEjectCategory.All;
        private string ejectSearch = string.Empty;
        private int ejectMaxStacks = 10;
        private int ejectLeaseSeconds = 60;
        private bool ejectSkipProtected = true;

        private readonly List<Thing> ejectPreview = new List<Thing>(32);
        private long ejectPreviewTotalItems;
        private long cachedPoolRev = -1;
        private long cachedReserveRev = -1;
        private string cachedSearch;
        private SMBatchEjectCategory cachedCat = SMBatchEjectCategory.All;
        private bool cachedSkipProtected = true;

        private static readonly Color BgPanel = new Color(0.08f, 0.10f, 0.12f, 0.92f);
        private static readonly Color BorderCol = new Color(0.28f, 0.34f, 0.40f, 0.90f);
        private static readonly Color RowAlt = new Color(1f, 1f, 1f, 0.04f);
        private static readonly Color ColDone = new Color(0.32f, 0.82f, 0.48f);
        private static readonly Color ColWarn = new Color(0.95f, 0.72f, 0.24f);
        private static readonly Color ColMuted = new Color(0.65f, 0.68f, 0.72f);

        public override Vector2 InitialSize => new Vector2(860f, 640f);

        public Dialog_SMMilestonesAndTools(Map map, IntVec3 dropOrigin)
        {
            this.map = map;
            this.dropOrigin = dropOrigin;
            doCloseX = true;
            doCloseButton = true;
            draggable = true;
            resizeable = false;
            absorbInputAroundWindow = false;
        }

        public static Command_Action CreateOpenS34Gizmo(Map map, IntVec3 dropCell)
        {
            SMMilestoneProgressState st = SMVisualThemeService.GetState();
            int unlocked = st != null ? SMMilestoneLogic.CountUnlocked(st.UnlockedMask) : 0;
            return new Command_Action
            {
                defaultLabel = "SM_S34GizmoLabel".Translate(),
                defaultDesc = "SM_S34GizmoDesc".Translate(unlocked, SMMilestoneLogic.MilestoneCount),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_ArrayCore", false) ?? BaseContent.BadTex,
                action = delegate
                {
                    if (map != null) Find.WindowStack.Add(new Dialog_SMMilestonesAndTools(map, dropCell));
                }
            };
        }

        public override void DoWindowContents(Rect inRect)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            SMMilestoneProgressState st = SMVisualThemeService.GetState();
            if (map == null || map.Disposed || pool == null || st == null)
            {
                Close();
                return;
            }

            if (!ledInitialized)
            {
                SMVisualThemeService.SyncMapPeakCapacity(map);
                Color cur = st.UseCustomLedColor ? st.CustomLedColor : SMVisualThemeService.ResolveActiveLedColor(new Color(0.28f, 0.92f, 0.84f));
                ledR = cur.r;
                ledG = cur.g;
                ledB = cur.b;
                ledInitialized = true;
            }

            float y = inRect.y;
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(inRect.x, y, 480f, 32f), "SM_S34DialogTitle".Translate());
            Text.Font = GameFont.Small;

            int unlockedCount = SMMilestoneLogic.CountUnlocked(st.UnlockedMask);
            Text.Anchor = TextAnchor.MiddleRight;
            GUI.color = ColDone;
            Widgets.Label(new Rect(inRect.x + 480f, y, inRect.width - 480f, 28f),
                "SM_S34MilestoneSummary".Translate(unlockedCount, SMMilestoneLogic.MilestoneCount));
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = Color.white;
            y += 36f;

            // Tabs
            float tabW = 200f;
            if (DrawTabButton(new Rect(inRect.x, y, tabW, 28f), "SM_S34TabMilestones".Translate(), activeTab == 0)) activeTab = 0;
            if (DrawTabButton(new Rect(inRect.x + tabW + 8f, y, tabW, 28f), "SM_S34TabAppearance".Translate(), activeTab == 1)) activeTab = 1;
            if (DrawTabButton(new Rect(inRect.x + (tabW + 8f) * 2f, y, tabW, 28f), "SM_S34TabBatchEject".Translate(), activeTab == 2)) activeTab = 2;
            y += 36f;

            float contentH = Math.Max(140f, inRect.yMax - y - 42f);
            Rect contentRect = new Rect(inRect.x, y, inRect.width, contentH);
            DrawPanel(contentRect);

            if (activeTab == 0) DrawMilestonesTab(contentRect.ContractedBy(10f), st);
            else if (activeTab == 1) DrawAppearanceTab(contentRect.ContractedBy(10f), st);
            else DrawBatchEjectTab(contentRect.ContractedBy(10f), pool);
        }

        private void DrawMilestonesTab(Rect rect, SMMilestoneProgressState st)
        {
            SMMilestoneStats stats = st.GetStats();
            const float rowH = 58f;
            Rect viewRect = new Rect(0f, 0f, rect.width - 16f, SMMilestoneLogic.MilestoneCount * rowH);
            Widgets.BeginScrollView(rect, ref msScroll, viewRect);

            for (int i = 0; i < SMMilestoneLogic.MilestoneCount; i++)
            {
                SMMilestoneId id = (SMMilestoneId)i;
                SMMilestoneDefInfo info = SMMilestoneLogic.GetMilestoneInfo(id);
                SMVisualThemeSpec reward = SMMilestoneLogic.GetThemeSpec(info.RewardTheme);
                bool unlocked = SMMilestoneLogic.IsBitUnlocked(st.UnlockedMask, id);
                long curVal = SMMilestoneLogic.GetProgressValue(id, stats);
                float pct = info.Target > 0L ? Mathf.Clamp01((float)((double)curVal / info.Target)) : 1f;

                Rect row = new Rect(0f, i * rowH, viewRect.width, rowH - 4f);
                if (i % 2 == 1) Widgets.DrawBoxSolid(row, RowAlt);

                Rect swatch = new Rect(row.x + 8f, row.y + 10f, 16f, 34f);
                Widgets.DrawBoxSolid(swatch, new Color(reward.LedR, reward.LedG, reward.LedB, unlocked ? 1f : 0.3f));

                Text.Font = GameFont.Small;
                GUI.color = unlocked ? ColDone : Color.white;
                string statusTag = (unlocked ? "SM_S34UnlockedTag" : "SM_S34LockedTag").Translate();
                Widgets.Label(new Rect(row.x + 32f, row.y + 4f, 360f, 22f), info.TitleKey.Translate() + "  [" + statusTag + "]");
                GUI.color = ColMuted;
                Text.Font = GameFont.Tiny;
                Widgets.Label(new Rect(row.x + 32f, row.y + 26f, 440f, 22f),
                    info.DescKey.Translate() + "  |  " + "SM_S34RewardLabel".Translate(reward.LabelKey.Translate()));
                Text.Font = GameFont.Small;
                GUI.color = Color.white;

                Rect barRect = new Rect(row.xMax - 220f, row.y + 10f, 210f, 16f);
                Widgets.DrawBoxSolid(barRect, new Color(0.14f, 0.16f, 0.19f, 1f));
                if (pct > 0f) Widgets.DrawBoxSolid(new Rect(barRect.x, barRect.y, barRect.width * pct, barRect.height), unlocked ? ColDone : ColWarn);
                Widgets.DrawBox(barRect);

                Text.Font = GameFont.Tiny;
                Text.Anchor = TextAnchor.MiddleRight;
                Widgets.Label(new Rect(row.xMax - 220f, row.y + 28f, 210f, 18f),
                    SMFormat.Exact(Math.Min(curVal, info.Target)) + " / " + SMFormat.Exact(info.Target));
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = GameFont.Small;
            }
            Widgets.EndScrollView();
        }

        private void DrawAppearanceTab(Rect rect, SMMilestoneProgressState st)
        {
            float leftW = rect.width * 0.56f;
            Rect leftRect = new Rect(rect.x, rect.y, leftW - 8f, rect.height);
            Rect rightRect = new Rect(rect.x + leftW + 8f, rect.y, rect.width - leftW - 8f, rect.height);

            // Left: Skin & LED Theme Presets
            Widgets.Label(new Rect(leftRect.x, leftRect.y, leftRect.width, 24f), "SM_S34ThemeHeader".Translate());
            Rect listRect = new Rect(leftRect.x, leftRect.y + 28f, leftRect.width, leftRect.height - 28f);
            const float rowH = 48f;
            Rect viewRect = new Rect(0f, 0f, listRect.width - 16f, SMMilestoneLogic.ThemeCount * rowH);
            Widgets.BeginScrollView(listRect, ref themeScroll, viewRect);

            for (int i = 0; i < SMMilestoneLogic.ThemeCount; i++)
            {
                SMVisualThemeId tid = (SMVisualThemeId)i;
                SMVisualThemeSpec spec = SMMilestoneLogic.GetThemeSpec(tid);
                bool unlocked = SMMilestoneLogic.IsThemeUnlocked(tid, st.UnlockedMask);
                bool active = st.ActiveTheme == tid;

                Rect row = new Rect(0f, i * rowH, viewRect.width, rowH - 4f);
                if (active) Widgets.DrawBoxSolid(row, new Color(0.22f, 0.56f, 0.62f, 0.24f));
                else if (i % 2 == 1) Widgets.DrawBoxSolid(row, RowAlt);

                Widgets.DrawBoxSolid(new Rect(row.x + 6f, row.y + 8f, 16f, 28f), new Color(spec.LedR, spec.LedG, spec.LedB, 1f));
                Widgets.DrawBoxSolid(new Rect(row.x + 26f, row.y + 8f, 16f, 28f), new Color(spec.TintR, spec.TintG, spec.TintB, 1f));

                GUI.color = unlocked ? Color.white : ColMuted;
                Widgets.Label(new Rect(row.x + 48f, row.y + 4f, viewRect.width - 150f, 22f), spec.LabelKey.Translate());
                Text.Font = GameFont.Tiny;
                string sub = !spec.RequiresMilestone
                    ? "SM_S34ThemeDefaultHint".Translate()
                    : (unlocked ? "SM_S34UnlockedTag".Translate() : "SM_S34NeedMilestone".Translate(SMMilestoneLogic.GetMilestoneInfo(spec.RequiredMilestone).TitleKey.Translate()));
                Widgets.Label(new Rect(row.x + 48f, row.y + 24f, viewRect.width - 150f, 18f), sub);
                Text.Font = GameFont.Small;
                GUI.color = Color.white;

                Rect btnRect = new Rect(row.xMax - 92f, row.y + 8f, 86f, 28f);
                bool prev = GUI.enabled;
                GUI.enabled = prev && unlocked && !active;
                try
                {
                    if (Widgets.ButtonText(btnRect, (active ? "SM_S34ActiveBtn" : "SM_S34ApplyBtn").Translate()))
                    {
                        if (st.TrySetTheme(tid))
                        {
                            int n = SMVisualThemeService.RefreshAllLoadedMapsVisuals();
                            Messages.Message("SM_S34ThemeAppliedMsg".Translate(spec.LabelKey.Translate(), n), MessageTypeDefOf.PositiveEvent, false);
                        }
                    }
                }
                finally { GUI.enabled = prev; }
            }
            Widgets.EndScrollView();

            // Right: Custom Breathing-Light LED RGB Editor
            float ry = rightRect.y;
            Widgets.Label(new Rect(rightRect.x, ry, rightRect.width, 24f), "SM_S34CustomLedHeader".Translate());
            ry += 30f;

            Color previewColor = new Color(ledR, ledG, ledB, 1f);
            Rect previewBox = new Rect(rightRect.x, ry, rightRect.width, 46f);
            Widgets.DrawBoxSolid(previewBox, previewColor);
            Widgets.DrawBox(previewBox);
            ry += 56f;

            ledR = DrawRgbSlider(rightRect.x, ref ry, rightRect.width, "R", ledR);
            ledG = DrawRgbSlider(rightRect.x, ref ry, rightRect.width, "G", ledG);
            ledB = DrawRgbSlider(rightRect.x, ref ry, rightRect.width, "B", ledB);
            ry += 10f;

            if (Widgets.ButtonText(new Rect(rightRect.x, ry, rightRect.width, 32f), "SM_S34ApplyCustomLedBtn".Translate()))
            {
                st.SetCustomLedColor(new Color(ledR, ledG, ledB, 1f));
                SMVisualThemeService.RefreshAllLoadedMapsVisuals();
                Messages.Message("SM_S34CustomLedAppliedMsg".Translate(), MessageTypeDefOf.PositiveEvent, false);
            }
            ry += 38f;

            if (Widgets.ButtonText(new Rect(rightRect.x, ry, rightRect.width, 30f), "SM_S34ResetLedBtn".Translate()))
            {
                st.ClearCustomLedColor();
                Color themeLed = SMVisualThemeService.ResolveActiveLedColor(new Color(0.28f, 0.92f, 0.84f));
                ledR = themeLed.r; ledG = themeLed.g; ledB = themeLed.b;
                SMVisualThemeService.RefreshAllLoadedMapsVisuals();
                Messages.Message("SM_S34CustomLedResetMsg".Translate(), MessageTypeDefOf.NeutralEvent, false);
            }
            ry += 40f;

            GUI.color = ColMuted;
            Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(rightRect.x, ry, rightRect.width, 72f), "SM_S34AppearanceNote".Translate());
            Text.Font = GameFont.Small;
            GUI.color = Color.white;
        }

        private void DrawBatchEjectTab(Rect rect, MapComponent_StoragePool pool)
        {
            float y = rect.y;

            // Row 1: Category selector + Search
            float cx = rect.x;
            for (int c = 0; c < 8; c++)
            {
                SMBatchEjectCategory cat = (SMBatchEjectCategory)c;
                float bw = 68f;
                if (DrawTabButton(new Rect(cx, y, bw, 26f), GetCategoryKey(cat).Translate(), ejectCategory == cat))
                {
                    ejectCategory = cat;
                }
                cx += bw + 4f;
            }
            Rect searchRect = new Rect(rect.xMax - 190f, y, 190f, 26f);
            ejectSearch = Widgets.TextField(searchRect, ejectSearch ?? string.Empty);
            y += 32f;

            // Row 2: Batch limits + Lease duration + Skip Unique/Quest toggle
            Widgets.Label(new Rect(rect.x, y + 3f, 110f, 24f), "SM_S34BatchLimitLabel".Translate(ejectMaxStacks));
            if (Widgets.ButtonText(new Rect(rect.x + 112f, y, 42f, 26f), "5")) ejectMaxStacks = 5;
            if (Widgets.ButtonText(new Rect(rect.x + 158f, y, 42f, 26f), "10")) ejectMaxStacks = 10;
            if (Widgets.ButtonText(new Rect(rect.x + 204f, y, 42f, 26f), "20")) ejectMaxStacks = 20;
            if (Widgets.ButtonText(new Rect(rect.x + 250f, y, 42f, 26f), "50")) ejectMaxStacks = 50;

            Widgets.Label(new Rect(rect.x + 306f, y + 3f, 115f, 24f), "SM_S34LeaseLabel".Translate(ejectLeaseSeconds));
            if (Widgets.ButtonText(new Rect(rect.x + 422f, y, 48f, 26f), "30s")) ejectLeaseSeconds = 30;
            if (Widgets.ButtonText(new Rect(rect.x + 474f, y, 48f, 26f), "60s")) ejectLeaseSeconds = 60;
            if (Widgets.ButtonText(new Rect(rect.x + 526f, y, 52f, 26f), "180s")) ejectLeaseSeconds = 180;

            Widgets.CheckboxLabeled(new Rect(rect.x + 590f, y + 2f, rect.width - 590f, 24f),
                "SM_S34SkipProtectedLabel".Translate(), ref ejectSkipProtected);
            y += 34f;

            RefreshEjectPreviewIfNeeded(pool);

            // Summary + Execute button
            int willEjectStacks = Math.Min(ejectPreview.Count, ejectMaxStacks);
            Widgets.Label(new Rect(rect.x, y + 4f, rect.width - 230f, 24f),
                "SM_S34EjectPreviewSummary".Translate(ejectPreview.Count, SMFormat.Exact(ejectPreviewTotalItems), willEjectStacks));

            bool prev = GUI.enabled;
            GUI.enabled = prev && ejectPreview.Count > 0;
            try
            {
                if (Widgets.ButtonText(new Rect(rect.xMax - 220f, y, 220f, 30f), "SM_S34ExecuteEjectBtn".Translate(willEjectStacks)))
                {
                    SMBatchEjectFilter filter = BuildCurrentFilter();
                    SMBatchEjectReport rep = SMBatchEjectEngine.ExecuteBatchEject(map, dropOrigin, filter);
                    cachedPoolRev = -1;
                    if (rep.ItemsEjected > 0)
                    {
                        string msg = rep.StoppedByNoSafeCell
                            ? "SM_S34EjectPartialMsg".Translate(rep.StacksEjected, SMFormat.Exact(rep.ItemsEjected))
                            : "SM_S34EjectDoneMsg".Translate(rep.StacksEjected, SMFormat.Exact(rep.ItemsEjected), ejectLeaseSeconds);
                        Messages.Message(msg, rep.StoppedByNoSafeCell ? MessageTypeDefOf.CautionInput : MessageTypeDefOf.PositiveEvent, false);
                    }
                    else
                    {
                        string errKey = !string.IsNullOrEmpty(rep.FailReasonKey) ? rep.FailReasonKey : "SM_DumpErrNoSafeCell";
                        Messages.Message(errKey.Translate(), MessageTypeDefOf.RejectInput, false);
                    }
                }
            }
            finally { GUI.enabled = prev; }
            y += 36f;

            // Preview list
            Rect listRect = new Rect(rect.x, y, rect.width, Math.Max(80f, rect.yMax - y));
            if (ejectPreview.Count == 0)
            {
                GUI.color = ColMuted;
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(listRect, "SM_S34EjectEmpty".Translate());
                Text.Anchor = TextAnchor.UpperLeft;
                GUI.color = Color.white;
                return;
            }

            const float rowH = 30f;
            Rect viewRect = new Rect(0f, 0f, listRect.width - 16f, ejectPreview.Count * rowH);
            Widgets.BeginScrollView(listRect, ref ejectScroll, viewRect);
            for (int i = 0; i < ejectPreview.Count; i++)
            {
                Thing t = ejectPreview[i];
                if (t == null || t.Destroyed) continue;
                Rect row = new Rect(0f, i * rowH, viewRect.width, rowH);
                if (i % 2 == 1) Widgets.DrawBoxSolid(row, RowAlt);
                Widgets.ThingIcon(new Rect(row.x + 4f, row.y + 2f, 26f, 26f), t);
                GUI.color = i < willEjectStacks ? Color.white : ColMuted;
                Widgets.Label(new Rect(row.x + 36f, row.y + 4f, viewRect.width - 160f, 22f), t.LabelCapNoCount);
                Text.Anchor = TextAnchor.MiddleRight;
                Widgets.Label(new Rect(row.xMax - 120f, row.y + 4f, 112f, 22f), "×" + pool.AvailableToWithdraw(t, null));
                Text.Anchor = TextAnchor.UpperLeft;
                GUI.color = Color.white;
            }
            Widgets.EndScrollView();
        }

        private SMBatchEjectFilter BuildCurrentFilter()
        {
            return new SMBatchEjectFilter
            {
                Category = ejectCategory,
                SearchText = ejectSearch,
                MaxStacks = ejectMaxStacks,
                MaxTotalItems = 0,
                LeaseSeconds = ejectLeaseSeconds,
                IncludeUniqueItems = !ejectSkipProtected
            };
        }

        private void RefreshEjectPreviewIfNeeded(MapComponent_StoragePool pool)
        {
            string q = (ejectSearch ?? string.Empty).Trim();
            if (cachedPoolRev == pool.Revision && cachedReserveRev == pool.ReservationRevision &&
                cachedCat == ejectCategory && cachedSkipProtected == ejectSkipProtected &&
                string.Equals(cachedSearch, q, StringComparison.Ordinal))
            {
                return;
            }
            cachedPoolRev = pool.Revision;
            cachedReserveRev = pool.ReservationRevision;
            cachedCat = ejectCategory;
            cachedSkipProtected = ejectSkipProtected;
            cachedSearch = q;
            SMBatchEjectEngine.CollectPreviewCandidates(map, BuildCurrentFilter(), ejectPreview, out ejectPreviewTotalItems);
        }

        private static float DrawRgbSlider(float x, ref float y, float width, string label, float value)
        {
            Widgets.Label(new Rect(x, y, 52f, 22f), label + ": " + Mathf.RoundToInt(value * 255f));
            float next = Widgets.HorizontalSlider(new Rect(x + 56f, y + 3f, width - 56f, 18f), value, 0f, 1f);
            y += 28f;
            return SMMilestoneLogic.ClampChannel(next);
        }

        private static string GetCategoryKey(SMBatchEjectCategory cat)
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

        private static void DrawPanel(Rect rect)
        {
            Widgets.DrawBoxSolid(rect, BgPanel);
            GUI.color = BorderCol;
            Widgets.DrawBox(rect);
            GUI.color = Color.white;
        }

        private static bool DrawTabButton(Rect rect, string label, bool selected)
        {
            if (selected) Widgets.DrawBoxSolid(rect, new Color(0.22f, 0.56f, 0.62f, 0.35f));
            return Widgets.ButtonText(rect, label);
        }
    }
}
