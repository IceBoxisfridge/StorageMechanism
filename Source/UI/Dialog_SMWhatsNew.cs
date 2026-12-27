using System;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed class Dialog_SMWhatsNew : Window
    {
        private static readonly Color Accent = new Color(.45f, .91f, .85f);
        private static readonly Color Stripe = new Color(1f, 1f, 1f, .045f);
        private static readonly Color Badge = new Color(.09f, .23f, .26f);
        private readonly Vector2[] offsets = new Vector2[2];
        private readonly string[][] entries = new string[2][];
        private int page;
        private bool dontShowThisVersion = true;

        public override Vector2 InitialSize => new Vector2(
            Mathf.Min(640f, UI.screenWidth - 24f), Mathf.Min(532f, UI.screenHeight - 24f));

        public Dialog_SMWhatsNew() : this(false) { }

        public Dialog_SMWhatsNew(bool autoTriggered)
        {
            doCloseX = doCloseButton = closeOnCancel = true;
            forcePause = absorbInputAroundWindow = true;
            closeOnClickedOutside = false;
            var settings = StorageMechanismMod.Settings;
            dontShowThisVersion = autoTriggered || settings == null || settings.lastReleaseSeen == StorageMechanismMod.Version;
        }

        public override void PostClose()
        {
            base.PostClose();
            SMReleaseNotice.CommitDismissal(dontShowThisVersion);
        }

        public override void DoWindowContents(Rect inRect)
        {
            var oldFont = Text.Font;
            var oldAnchor = Text.Anchor;
            var oldColor = GUI.color;
            bool oldWrap = Text.WordWrap;
            try
            {
                float w = inRect.width;
                Text.Anchor = TextAnchor.MiddleLeft;
                Text.Font = GameFont.Medium;
                Text.WordWrap = false;
                SMDialogControls.Label(new Rect(0f, 0f, w - 138f, 36f), "SM_ModName".Translate());
                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.MiddleCenter;
                Rect badge = new Rect(w - 128f, 4f, 94f, 28f);
                Widgets.DrawBoxSolid(badge, Badge);
                GUI.color = Accent;
                Widgets.Label(badge, "v" + StorageMechanismMod.Version);
                GUI.color = oldColor;

                float tabWidth = (w - 6f) * .5f;
                if (SMDialogControls.Choice(new Rect(0, 45f, tabWidth, 32f), "SM_WhatsNewNotes".Translate(), page == 0))
                    page = 0;
                if (SMDialogControls.Choice(new Rect(tabWidth + 6f, 45f, tabWidth, 32f), "SM_WhatsNewGuide".Translate(), page == 1))
                    page = 1;

                Text.WordWrap = true;
                Text.Anchor = TextAnchor.UpperLeft;
                // Keep the Achtung!-style dismiss checkbox and Close button outside the scroll view.
                DrawList(new Rect(0, 87f, w, Mathf.Max(1f, inRect.height - 172f)));
                Widgets.CheckboxLabeled(
                    new Rect(4f, inRect.height - 78f, w - 8f, 26f),
                    "SM_WhatsNewDontShowAgain".Translate(),
                    ref dontShowThisVersion);
            }
            finally
            {
                GUI.color = oldColor;
                Text.WordWrap = oldWrap;
                Text.Anchor = oldAnchor;
                Text.Font = oldFont;
            }
        }

        private void DrawList(Rect outer)
        {
            if (entries[page] == null)
            {
                string value = page == 0 ? "SM_WhatsNewHighlights".Translate().ToString()
                                         : "SM_WhatsNewSteps".Translate().ToString();
                entries[page] = value.Replace("\\n", "\n").Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            }
            var rows = entries[page];
            float width = outer.width - 18f;
            float bodyWidth = Mathf.Max(1f, width - 64f);
            float Height(string line) => Mathf.Max(46f, Text.CalcHeight(line, bodyWidth) + 20f);
            float contentHeight = 0f;
            foreach (string line in rows) contentHeight += Height(line);

            Widgets.BeginScrollView(outer, ref offsets[page], new Rect(0, 0, width, contentHeight));
            try
            {
                float y = 0f;
                for (int i = 0; i < rows.Length; i++)
                {
                    float h = Height(rows[i]);
                    if (i % 2 == 0) Widgets.DrawBoxSolid(new Rect(0f, y, width, h), Stripe);
                    Rect number = new Rect(9f, y + 10f, 31f, 26f);
                    Widgets.DrawBoxSolid(number, Badge);
                    var color = GUI.color;
                    GUI.color = Accent;
                    Text.Anchor = TextAnchor.MiddleCenter;
                    Widgets.Label(number, (i + 1).ToString("00"));
                    GUI.color = color;
                    Text.Anchor = TextAnchor.UpperLeft;
                    Widgets.Label(new Rect(51f, y + 9f, bodyWidth, h - 14f), rows[i]);
                    y += h;
                }
            }
            finally { Widgets.EndScrollView(); }
        }
    }
}
