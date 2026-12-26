using System;
using System.Globalization;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    internal static class SMInventoryInput
    {
        // MapComponentOnGUI runs before selected gizmos. Leave their shared key untouched.
        internal static bool UseVaultKey(bool shift, bool overlapsPower, bool flickableSelected)
            => shift || !overlapsPower || !flickableSelected;

        internal static bool ShouldHandle()
        {
            Event ev = Event.current;
            if (ev == null || ev.type != EventType.KeyDown || ev.control || ev.alt || ev.command ||
                GUIUtility.keyboardControl != 0 || Find.WindowStack == null || Find.WindowStack.WindowsForcePause ||
                SMKeyBindingDefOf.SM_OpenVaultHotkey?.KeyDownEvent != true) return false;

            bool overlap = KeyBindingDefOf.Command_TogglePower?.KeyDownEvent == true;
            if (Find.WindowStack.WindowOfType<Dialog_SMInventory>() != null) return true;
            bool flickable = false;
            if (overlap && !ev.shift && Find.Selector != null)
            {
                foreach (object selected in Find.Selector.SelectedObjects)
                {
                    if (selected is ThingWithComps t && t.Spawned && t.Faction == Faction.OfPlayer &&
                        t.GetComp<CompFlickable>() != null) { flickable = true; break; }
                }
            }
            return UseVaultKey(ev.shift, overlap, flickable);
        }

        internal static void Toggle(MapComponent_StoragePool pool, IntVec3 origin)
        {
            Dialog_SMInventory open = Find.WindowStack.WindowOfType<Dialog_SMInventory>();
            if (open != null)
            {
                bool sameMap = open.InventoryMap == pool.map;
                open.Close();
                if (sameMap) { Event.current.Use(); return; }
            }
            if (pool.ActiveUnitCount == 0 && pool.ActiveTerminalCount == 0 && !pool.HasCryoItems) return;
            Find.WindowStack.Add(new Dialog_SMInventory(pool.map, origin));
            Event.current.Use();
        }

        internal static bool Matches(string label, string defName, string search)
            => string.IsNullOrEmpty(search) || label.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                || defName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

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
}
