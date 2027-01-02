using System;
using System.Globalization;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    internal static class SMInventoryInput
    {
        private static int lastToggleFrame = -1;

        // Preserved for legacy callers & tests.
        internal static bool UseVaultKey(bool shift, bool overlapsPower, bool flickableSelected)
            => shift || !overlapsPower || !flickableSelected;

        public static bool ShouldYieldToSelectedGizmo(bool shift, bool hasConflictingGizmo)
            => !shift && hasConflictingGizmo;

        internal static bool IsBlockingModal(Window w, Window openHub, Window openInv)
            => w != null && w != openHub && w != openInv &&
               (w.absorbInputAroundWindow || w is FloatMenu || (w.layer == WindowLayer.Dialog && w.forcePause));

        private static bool HasBlockingModalAbove(Window openHub, Window openInv)
        {
            var stack = Find.WindowStack;
            if (stack == null) return false;
            var list = stack.Windows;
            for (int i = 0; i < list.Count; i++)
            {
                if (IsBlockingModal(list[i], openHub, openInv)) return true;
            }
            return false;
        }

        internal static bool TryCloseWindowOnHotkey(Window self)
        {
            if (self == null || Time.frameCount == lastToggleFrame) return false;
            Event ev = Event.current;
            if (ev == null || ev.type != EventType.KeyDown || ev.control || ev.alt || ev.command ||
                GUIUtility.keyboardControl != 0 || SMKeyBindingDefOf.SM_OpenVaultHotkey?.KeyDownEvent != true)
                return false;
            if (HasBlockingModalAbove(self, null)) return false;
            lastToggleFrame = Time.frameCount;
            self.Close();
            ev.Use();
            return true;
        }

        internal static bool ShouldHandle()
        {
            if (Time.frameCount == lastToggleFrame) return false;
            Event ev = Event.current;
            if (ev == null || ev.type != EventType.KeyDown || ev.control || ev.alt || ev.command ||
                GUIUtility.keyboardControl != 0 || Find.WindowStack == null ||
                SMKeyBindingDefOf.SM_OpenVaultHotkey?.KeyDownEvent != true) return false;

            Dialog_SMControlHub openHub = Find.WindowStack.WindowOfType<Dialog_SMControlHub>();
            Dialog_SMInventory openInv = Find.WindowStack.WindowOfType<Dialog_SMInventory>();
            if (openHub != null || openInv != null)
            {
                // Allow toggling closed even if the hub itself has Auto-Pause enabled,
                // unless another modal popup (e.g., confirmation or number dialog) is open.
                return !HasBlockingModalAbove(openHub, openInv);
            }

            if (Find.WindowStack.WindowsForcePause) return false;
            return !ShouldYieldToSelectedGizmo(ev.shift, HasConflictingSelectedGizmo());
        }

        private static bool HasConflictingSelectedGizmo()
        {
            if (Find.Selector == null || Find.Selector.NumSelected == 0) return false;
            var selected = Find.Selector.SelectedObjects;
            for (int i = 0; i < selected.Count; i++)
            {
                if (selected[i] is ISelectable selectable)
                {
                    foreach (Gizmo g in selectable.GetGizmos())
                    {
                        if (g is Command cmd && cmd.Visible && cmd.hotKey != null && cmd.hotKey.KeyDownEvent)
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        internal static void Toggle(MapComponent_StoragePool pool, IntVec3 origin)
        {
            if (pool == null) return;
            Dialog_SMInventory legacyInv = Find.WindowStack.WindowOfType<Dialog_SMInventory>();
            if (legacyInv != null)
            {
                bool sameMap = legacyInv.InventoryMap == pool.map;
                lastToggleFrame = Time.frameCount;
                legacyInv.Close();
                if (sameMap) { Event.current?.Use(); return; }
            }
            Dialog_SMControlHub openHub = Find.WindowStack.WindowOfType<Dialog_SMControlHub>();
            if (openHub != null)
            {
                bool sameMap = openHub.HubMap == pool.map;
                lastToggleFrame = Time.frameCount;
                openHub.Close();
                if (sameMap) { Event.current?.Use(); return; }
            }
            if (pool.ActiveUnitCount == 0 && pool.ActiveTerminalCount == 0 && !pool.HasCryoItems) return;
            lastToggleFrame = Time.frameCount;
            Dialog_SMControlHub.Open(pool.map, origin, SMHubSection.Inventory);
            Event.current?.Use();
        }

        internal static bool Matches(string label, string defName, string search)
            => string.IsNullOrEmpty(search) || label.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                || defName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

        // Multi-token AND search supporting label/defName/quality/stuff/category, -negation, hp<N/耐久<N, locked/已鎖定, rotting/即將腐敗.
        internal static bool MatchesRich(Thing item, string label, ThingDef def, string search)
            => MatchesRich(item, label, def, search, false);

        internal static bool MatchesRich(Thing item, string label, ThingDef def, string search, bool isLocked)
        {
            if (string.IsNullOrEmpty(search)) return true;
            string[] tokens = search.Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries);
            for (int t = 0; t < tokens.Length; t++)
            {
                string tok = tokens[t];
                if (tok.Length > 1 && tok[0] == '-')
                {
                    if (MatchesSingleToken(item, label, def, tok.Substring(1), isLocked)) return false;
                }
                else if (!MatchesSingleToken(item, label, def, tok, isLocked)) return false;
            }
            return true;
        }

        private static bool TryMatchHpFilter(Thing item, string tok, out bool matched)
        {
            matched = false;
            int prefixLen = 0;
            if (tok.StartsWith("hp", StringComparison.OrdinalIgnoreCase)) prefixLen = 2;
            else if (tok.StartsWith("耐久", StringComparison.Ordinal)) prefixLen = 2;
            if (prefixLen == 0 || tok.Length <= prefixLen + 1) return false;
            char op = tok[prefixLen];
            if (op != '<' && op != '>') return false;
            int numStart = prefixLen + 1;
            bool inclusive = numStart < tok.Length && tok[numStart] == '=';
            if (inclusive) numStart++;
            string raw = tok.Substring(numStart).TrimEnd('%');
            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float threshold)) return false;
            if (item == null || item.def == null || !item.def.useHitPoints || item.MaxHitPoints <= 0)
            {
                matched = false;
                return true;
            }
            float pct = item.HitPoints * 100f / item.MaxHitPoints;
            matched = op == '<' ? (inclusive ? pct <= threshold : pct < threshold)
                                : (inclusive ? pct >= threshold : pct > threshold);
            return true;
        }

        private static bool MatchesSingleToken(Thing item, string label, ThingDef def, string tok, bool isLocked)
        {
            if (tok.Equals("已鎖定", StringComparison.Ordinal) || tok.Equals("已锁定", StringComparison.Ordinal) ||
                tok.Equals("locked", StringComparison.OrdinalIgnoreCase))
                return isLocked;
            if (tok.Equals("即將腐敗", StringComparison.Ordinal) || tok.Equals("即将腐败", StringComparison.Ordinal) ||
                tok.Equals("rotting", StringComparison.OrdinalIgnoreCase))
            {
                CompRottable rot = item?.TryGetComp<CompRottable>();
                return rot != null && rot.Stage == RotStage.Fresh && rot.TicksUntilRotAtCurrentTemp < 120000;
            }
            if (TryMatchHpFilter(item, tok, out bool hpMatch)) return hpMatch;
            if (!string.IsNullOrEmpty(label) && label.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (def != null && !string.IsNullOrEmpty(def.defName) && def.defName.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (item != null)
            {
                if (item.Stuff != null && !string.IsNullOrEmpty(item.Stuff.label) &&
                    item.Stuff.label.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (item.TryGetQuality(out QualityCategory q))
                {
                    string qLabel = q.GetLabel();
                    if (!string.IsNullOrEmpty(qLabel) && qLabel.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    if (q.ToString().IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
            }
            if (def?.thingCategories != null)
            {
                for (int i = 0; i < def.thingCategories.Count; i++)
                {
                    string cl = def.thingCategories[i]?.label;
                    if (!string.IsNullOrEmpty(cl) && cl.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
            }
            return false;
        }

        internal static bool TryAmount(string raw, int max, out int value)
            => int.TryParse(raw?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value)
                && value > 0 && value <= max;
    }

    // An integer field is authoritative even when a large pile exceeds slider precision.
    public sealed class Dialog_SMWithdrawAmount : Window
    {
        private readonly string title;
        private readonly int max;
        private readonly int stack;
        private readonly Action<int> submit;
        private string buffer;
        private int previous;
        private bool completed;

        public override Vector2 InitialSize => new Vector2(440f, 204f);

        public Dialog_SMWithdrawAmount(string title, int max, int stack, Action<int> submit)
        {
            this.title = title;
            this.max = max;
            this.stack = stack;
            this.submit = submit;
            SetAmount(stack);
            forcePause = true;
            absorbInputAroundWindow = true;
            closeOnClickedOutside = true;
        }

        private void SetAmount(int value)
        {
            previous = value;
            buffer = value.ToString(CultureInfo.InvariantCulture);
        }

        private void Confirm()
        {
            if (completed || !SMInventoryInput.TryAmount(buffer, max, out int count)) return;
            completed = true;
            Close();
            submit(count);
        }

        public override void OnAcceptKeyPressed()
        {
            Event.current.Use();
            Confirm();
        }

        public override void DoWindowContents(Rect rect)
        {
            float w = rect.width;
            SMDialogControls.Label(new Rect(0, 0, w, 25f), title);
            if (max > 1)
            {
                // Preserve exact typed amounts when no drag occurred, including near int.MaxValue.
                float fraction = (previous - 1f) / (max - 1f);
                float next = Widgets.HorizontalSlider(new Rect(0, 32f, w, 23f), fraction, 0f, 1f);
                if (next != fraction)
                    SetAmount(1 + (int)Math.Round((double)Mathf.Clamp01(next) * (max - 1)));
            }
            buffer = Widgets.TextField(new Rect(0, 62f, w - 244f, 30f), buffer);
            if (Widgets.ButtonText(new Rect(w - 237f, 62f, 48f, 30f), "1")) SetAmount(1);
            if (Widgets.ButtonText(new Rect(w - 182f, 62f, 99f, 30f), "SM_OneStack".Translate())) SetAmount(stack);
            if (Widgets.ButtonText(new Rect(w - 76f, 62f, 76f, 30f), "SM_GlobalGridPullAllBtn".Translate())) SetAmount(max);
            bool valid = SMInventoryInput.TryAmount(buffer, max, out int value);
            if (valid) previous = value;
            else Widgets.Label(new Rect(0, 94f, w, 24f), "SM_AmountBounds".Translate(SMFormat.Exact(max)));
            float half = (w - 8f) * 0.5f;
            if (Widgets.ButtonText(new Rect(0, 124f, half, 32f), "CancelButton".Translate())) { Close(); return; }
            if (Widgets.ButtonText(new Rect(half + 8f, 124f, half, 32f), "SM_DumpButton".Translate(), active: valid))
                Confirm();
        }
    }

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

        private static readonly Color QualityAwful = new Color(0.84f, 0.54f, 0.50f);
        private static readonly Color QualityPoor = new Color(0.78f, 0.68f, 0.56f);
        private static readonly Color QualityGood = new Color(0.74f, 0.96f, 0.78f);
        private static readonly Color QualityExcellent = new Color(0.46f, 0.86f, 1.00f);
        private static readonly Color QualityMasterwork = new Color(0.80f, 0.64f, 1.00f);
        private static readonly Color QualityLegendary = new Color(1.00f, 0.80f, 0.30f);

        private static readonly Color BarBg = new Color(0.08f, 0.11f, 0.14f, 0.92f);
        private static readonly Color BarBorder = new Color(0.28f, 0.36f, 0.44f, 0.85f);

        public static Color GetQualityColor(QualityCategory quality)
        {
            switch (quality)
            {
                case QualityCategory.Awful: return QualityAwful;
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
