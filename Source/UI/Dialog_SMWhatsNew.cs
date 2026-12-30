using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed class Dialog_SMWhatsNew : Window
    {
        private static readonly Color Accent = new Color(0.25f, 0.89f, 0.85f);
        private static readonly Color Amber = new Color(0.95f, 0.70f, 0.25f);
        private static readonly Color CardBg = new Color(0.08f, 0.12f, 0.16f, 0.90f);
        private static readonly Color CardAltBg = new Color(0.10f, 0.15f, 0.20f, 0.92f);
        private static readonly Color BannerBg = new Color(0.06f, 0.10f, 0.14f, 0.96f);
        private static readonly Color BadgeBg = new Color(0.09f, 0.24f, 0.28f, 0.96f);
        private static readonly Color Muted = new Color(0.66f, 0.75f, 0.80f);
        private static readonly Color BorderDim = new Color(0.22f, 0.34f, 0.40f, 0.85f);

        private static readonly string[][] PageIconPaths =
        {
            new[]
            {
                "StorageMechanism/UI/SM_CraftServer",
                "StorageMechanism/UI/SM_NutrientSynthesizer",
                "StorageMechanism/UI/SM_EternityCore",
                "StorageMechanism/UI/SM_Hopper",
                "StorageMechanism/UI/SM_PhaseMatrix"
            },
            new[]
            {
                "StorageMechanism/UI/SM_ProtoCore",
                "StorageMechanism/UI/SM_Hopper",
                "StorageMechanism/UI/SM_Terminal",
                "StorageMechanism/UI/SM_CraftTerminal",
                "StorageMechanism/UI/SM_NutrientSynthesizer"
            },
            new[]
            {
                "StorageMechanism/UI/VaultInventory",
                "StorageMechanism/UI/SM_WallTerminal",
                "StorageMechanism/UI/SM_FloorAnchor",
                "StorageMechanism/UI/SM_BlackboxPod",
                "StorageMechanism/UI/SM_SupplyCrate"
            }
        };

        private readonly Vector2[] offsets = new Vector2[3];
        private readonly string[][] entries = new string[3][];
        private string[] historyEntries;
        private int page;
        private bool dontShowThisVersion = true;
        private bool neverShowAutomatically;

        public override Vector2 InitialSize => new Vector2(
            Mathf.Min(780f, UI.screenWidth - 28f), Mathf.Min(596f, UI.screenHeight - 28f));

        public Dialog_SMWhatsNew() : this(false) { }

        public Dialog_SMWhatsNew(bool autoTriggered)
        {
            doCloseX = doCloseButton = closeOnCancel = true;
            forcePause = absorbInputAroundWindow = true;
            closeOnClickedOutside = false;
            StorageMechanismSettings settings = StorageMechanismMod.Settings;
            dontShowThisVersion = autoTriggered || settings == null || settings.lastReleaseSeen == StorageMechanismMod.Version;
            neverShowAutomatically = settings != null && !settings.showReleaseNotes;
        }

        public override void PostClose()
        {
            base.PostClose();
            SMReleaseNotice.CommitDismissal(dontShowThisVersion, neverShowAutomatically);
        }

        public override void DoWindowContents(Rect inRect)
        {
            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            Color oldColor = GUI.color;
            bool oldWrap = Text.WordWrap;
            try
            {
                float w = inRect.width;
                DrawBanner(new Rect(0f, 0f, w, 62f));
                DrawTabBar(new Rect(0f, 70f, w, 32f));

                Text.WordWrap = true;
                Text.Anchor = TextAnchor.UpperLeft;
                float listTop = 110f;
                float footerTop = inRect.height - 92f;
                DrawCards(new Rect(0f, listTop, w, Mathf.Max(60f, footerTop - listTop - 8f)));
                DrawDismissControls(new Rect(0f, footerTop, w, 36f));
            }
            finally
            {
                GUI.color = oldColor;
                Text.WordWrap = oldWrap;
                Text.Anchor = oldAnchor;
                Text.Font = oldFont;
            }
        }

        private void DrawBanner(Rect r)
        {
            Widgets.DrawBoxSolid(r, BannerBg);
            Widgets.DrawBoxSolid(new Rect(r.x, r.y, 4f, r.height), Accent);
            GUI.color = BorderDim;
            Widgets.DrawBox(r, 1);
            GUI.color = Color.white;

            Texture2D icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_EternityCore", false);
            if (icon != null) GUI.DrawTexture(new Rect(r.x + 14f, r.y + 9f, 44f, 44f), icon);

            bool canOpenHub = Current.ProgramState == ProgramState.Playing && Find.CurrentMap != null && !Find.CurrentMap.Disposed;
            float badgeW = 152f;
            float hubW = canOpenHub ? 108f : 0f;
            float rightReserve = badgeW + (canOpenHub ? hubW + 22f : 18f);

            Text.WordWrap = false;
            Text.Anchor = TextAnchor.MiddleLeft;
            Text.Font = GameFont.Medium;
            SMDialogControls.Label(new Rect(r.x + 68f, r.y + 6f, Mathf.Max(80f, r.width - 74f - rightReserve), 30f), "SM_ModName".Translate());

            Text.Font = GameFont.Tiny;
            GUI.color = Muted;
            SMDialogControls.Label(new Rect(r.x + 68f, r.y + 36f, Mathf.Max(80f, r.width - 74f - rightReserve), 18f), "SM_WhatsNewSubtitle".Translate());
            GUI.color = Color.white;

            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            Rect badge = new Rect(r.xMax - badgeW - 12f, r.y + 17f, badgeW, 28f);
            Widgets.DrawBoxSolid(badge, BadgeBg);
            GUI.color = Accent;
            Widgets.DrawBox(badge, 1);
            Widgets.Label(badge, "v" + StorageMechanismMod.Version + "  |  " + StorageMechanismMod.ReleaseDate);
            GUI.color = Color.white;

            if (canOpenHub)
            {
                Text.Font = GameFont.Small;
                Rect hubBtn = new Rect(badge.x - hubW - 8f, r.y + 17f, hubW, 28f);
                if (Widgets.ButtonText(hubBtn, "SM_WhatsNewOpenHub".Translate()))
                {
                    Map map = Find.CurrentMap;
                    Close();
                    if (map != null && !map.Disposed) Dialog_SMControlHub.Open(map, IntVec3.Invalid);
                }
            }
        }

        private void DrawTabBar(Rect r)
        {
            float gap = 6f;
            float tabW = (r.width - gap * 2f) / 3f;
            if (SMDialogControls.Choice(new Rect(r.x, r.y, tabW, r.height), "SM_WhatsNewNotes".Translate(), page == 0))
                page = 0;
            if (SMDialogControls.Choice(new Rect(r.x + tabW + gap, r.y, tabW, r.height), "SM_WhatsNewGuide".Translate(), page == 1))
                page = 1;
            if (SMDialogControls.Choice(new Rect(r.x + (tabW + gap) * 2f, r.y, tabW, r.height), "SM_WhatsNewTips".Translate(), page == 2))
                page = 2;
        }

        private void DrawCards(Rect outer)
        {
            if (entries[page] == null)
            {
                string key = page == 0 ? "SM_WhatsNewHighlights"
                           : page == 1 ? "SM_WhatsNewSteps"
                           : "SM_WhatsNewTipsBody";
                entries[page] = SplitLines(key.Translate().ToString());
            }
            if (page == 0 && historyEntries == null)
                historyEntries = SplitLines("SM_WhatsNewHistory".Translate().ToString());

            string[] rows = entries[page];
            float width = outer.width - 18f;
            float bodyX = 62f;
            float bodyW = Mathf.Max(120f, width - bodyX - 14f);
            float cardGap = 7f;

            float[] heights = new float[rows.Length];
            float contentHeight = page == 0 ? 30f : 0f;
            for (int i = 0; i < rows.Length; i++)
            {
                SplitEntry(rows[i], out string title, out string body);
                heights[i] = MeasureCardHeight(title, body, bodyW);
                contentHeight += heights[i] + cardGap;
            }

            float[] histHeights = null;
            if (page == 0 && historyEntries != null && historyEntries.Length > 0)
            {
                contentHeight += 34f;
                histHeights = new float[historyEntries.Length];
                float histW = Mathf.Max(140f, width - 28f);
                for (int i = 0; i < historyEntries.Length; i++)
                {
                    SplitEntry(historyEntries[i], out string ht, out string hb);
                    histHeights[i] = MeasureHistoryHeight(ht, hb, histW);
                    contentHeight += histHeights[i] + 6f;
                }
            }

            Widgets.BeginScrollView(outer, ref offsets[page], new Rect(0f, 0f, width, Mathf.Max(outer.height, contentHeight)));
            try
            {
                float y = 0f;
                if (page == 0)
                {
                    DrawSectionBar(new Rect(0f, y, width, 24f),
                        "SM_WhatsNewCurrentRelease".Translate(StorageMechanismMod.Version, StorageMechanismMod.ReleaseDate), Accent);
                    y += 30f;
                }

                string[] icons = PageIconPaths[Mathf.Clamp(page, 0, PageIconPaths.Length - 1)];
                Color stripeColor = page == 1 ? Amber : Accent;
                for (int i = 0; i < rows.Length; i++)
                {
                    SplitEntry(rows[i], out string title, out string body);
                    DrawFeatureCard(new Rect(0f, y, width, heights[i]), i, title, body, bodyX, bodyW, stripeColor, icons);
                    y += heights[i] + cardGap;
                }

                if (page == 0 && histHeights != null)
                {
                    y += 4f;
                    DrawSectionBar(new Rect(0f, y, width, 24f), "SM_WhatsNewHistoryHeading".Translate(), Amber);
                    y += 30f;
                    for (int i = 0; i < historyEntries.Length; i++)
                    {
                        SplitEntry(historyEntries[i], out string ht, out string hb);
                        DrawHistoryCard(new Rect(0f, y, width, histHeights[i]), i, ht, hb);
                        y += histHeights[i] + 6f;
                    }
                }
            }
            finally { Widgets.EndScrollView(); }
        }

        private static void DrawSectionBar(Rect r, string label, Color color)
        {
            Widgets.DrawBoxSolid(new Rect(r.x, r.y + 2f, 4f, r.height - 4f), color);
            Text.Font = GameFont.Small;
            Text.WordWrap = false;
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = color;
            SMDialogControls.Label(new Rect(r.x + 12f, r.y, r.width - 14f, r.height), label);
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.WordWrap = true;
        }

        private static void DrawFeatureCard(Rect card, int i, string title, string body, float bodyX, float bodyW, Color stripeColor, string[] icons)
        {
            Widgets.DrawBoxSolid(card, i % 2 == 0 ? CardBg : CardAltBg);
            Widgets.DrawBoxSolid(new Rect(card.x, card.y, 3f, card.height), stripeColor);
            GUI.color = BorderDim;
            Widgets.DrawBox(card, 1);
            GUI.color = Color.white;

            string iconPath = icons != null && i < icons.Length ? icons[i] : null;
            Texture2D tex = !string.IsNullOrEmpty(iconPath) ? ContentFinder<Texture2D>.Get(iconPath, false) : null;
            if (tex != null)
            {
                GUI.DrawTexture(new Rect(14f, card.y + 10f, 34f, 34f), tex);
            }
            else
            {
                Rect numBox = new Rect(14f, card.y + 12f, 34f, 26f);
                Widgets.DrawBoxSolid(numBox, BadgeBg);
                GUI.color = stripeColor;
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(numBox, (i + 1).ToString("00"));
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
            }

            if (!string.IsNullOrEmpty(title))
            {
                Text.Font = GameFont.Small;
                GUI.color = stripeColor;
                Text.WordWrap = false;
                SMDialogControls.Label(new Rect(bodyX, card.y + 8f, bodyW, 22f), (i + 1).ToString("00") + "  " + title);
                Text.WordWrap = true;
                GUI.color = Color.white;
                Widgets.Label(new Rect(bodyX, card.y + 32f, bodyW, card.height - 38f), body);
            }
            else
            {
                Text.Font = GameFont.Small;
                Text.WordWrap = true;
                Widgets.Label(new Rect(bodyX, card.y + 10f, bodyW, card.height - 16f), body);
            }
        }

        private static void DrawHistoryCard(Rect card, int i, string title, string body)
        {
            Widgets.DrawBoxSolid(card, i % 2 == 0 ? CardBg : CardAltBg);
            Widgets.DrawBoxSolid(new Rect(card.x, card.y, 3f, card.height), Amber);
            GUI.color = BorderDim;
            Widgets.DrawBox(card, 1);
            GUI.color = Color.white;

            Text.Font = GameFont.Small;
            if (!string.IsNullOrEmpty(title))
            {
                GUI.color = Amber;
                Text.WordWrap = false;
                SMDialogControls.Label(new Rect(card.x + 12f, card.y + 6f, card.width - 24f, 22f), title);
                GUI.color = Muted;
                Text.WordWrap = true;
                Widgets.Label(new Rect(card.x + 12f, card.y + 28f, card.width - 24f, card.height - 34f), body);
                GUI.color = Color.white;
            }
            else
            {
                GUI.color = Muted;
                Text.WordWrap = true;
                Widgets.Label(new Rect(card.x + 12f, card.y + 8f, card.width - 24f, card.height - 14f), body);
                GUI.color = Color.white;
            }
        }

        private void DrawDismissControls(Rect r)
        {
            Widgets.DrawBoxSolid(r, BannerBg);
            GUI.color = BorderDim;
            Widgets.DrawBox(r, 1);
            GUI.color = Color.white;

            float half = (r.width - 24f) * 0.5f;
            Text.Font = GameFont.Small;
            Text.WordWrap = false;

            Rect left = new Rect(r.x + 10f, r.y + 5f, half, 26f);
            bool prevNever = neverShowAutomatically;
            Widgets.CheckboxLabeled(left, "SM_WhatsNewDontShowAgain".Translate(), ref dontShowThisVersion);

            Rect right = new Rect(left.xMax + 10f, r.y + 5f, half - 4f, 26f);
            Widgets.CheckboxLabeled(right, "SM_WhatsNewNeverAuto".Translate(), ref neverShowAutomatically);
            if (neverShowAutomatically && !prevNever) dontShowThisVersion = true;
            Text.WordWrap = true;
        }

        private static string[] SplitLines(string raw)
        {
            return raw.Replace("\\n", "\n").Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static void SplitEntry(string raw, out string title, out string body)
        {
            int sep = raw.IndexOfAny(new[] { '|', '\uFF5C' });
            if (sep > 0 && sep < raw.Length - 1)
            {
                title = raw.Substring(0, sep).Trim();
                body = raw.Substring(sep + 1).Trim();
            }
            else
            {
                title = string.Empty;
                body = raw.Trim();
            }
        }

        private static float MeasureCardHeight(string title, string body, float bodyW)
        {
            Text.Font = GameFont.Small;
            Text.WordWrap = true;
            float bodyH = Text.CalcHeight(body, bodyW);
            return string.IsNullOrEmpty(title) ? Mathf.Max(54f, bodyH + 20f) : Mathf.Max(66f, bodyH + 44f);
        }

        private static float MeasureHistoryHeight(string title, string body, float bodyW)
        {
            Text.Font = GameFont.Small;
            Text.WordWrap = true;
            float bodyH = Text.CalcHeight(body, bodyW);
            return string.IsNullOrEmpty(title) ? Mathf.Max(34f, bodyH + 16f) : Mathf.Max(52f, bodyH + 36f);
        }
    }
}
