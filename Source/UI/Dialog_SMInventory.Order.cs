using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed partial class Dialog_SMInventory
    {
        // Window-local only. Never keep references to withdrawn stacks in empty slots.
        private bool holdRowOrder;
        private readonly List<DisplayRow> incomingRows = new List<DisplayRow>();
        private readonly Dictionary<string, int> slotByKey = new Dictionary<string, int>(StringComparer.Ordinal);

        private void HoldForWithdrawal(DisplayRow row)
        {
            holdRowOrder = true;
            selectedRowKey = row.RowKey;
        }

        internal void ResetRowOrder()
        {
            holdRowOrder = false;
            cachedRevision = -1;
            scrollPos = Vector2.zero;
        }

        // Reconcile by the same identity as selection. Replacing the whole row preserves
        // snapshots held by open dialogs and refreshes every available count and stack.
        private void MergeRowsInPlace()
        {
            slotByKey.Clear();
            for (int i = 0; i < rows.Count; i++) slotByKey.Add(rows[i].RowKey, i);
            foreach (DisplayRow next in incomingRows)
            {
                if (slotByKey.TryGetValue(next.RowKey, out int index))
                {
                    rows[index] = next;
                    slotByKey.Remove(next.RowKey);
                }
                else rows.Add(next);
            }
            foreach (int index in slotByKey.Values)
            {
                DisplayRow old = rows[index];
                if (old.Def != null)
                    rows[index] = new DisplayRow { RowKey = old.RowKey, Label = old.Label };
            }
            incomingRows.Clear();
            slotByKey.Clear();
        }

        private static void DrawEmptySlot(Rect rect, string label)
        {
            Color previous = GUI.color;
            TextAnchor anchor = Text.Anchor;
            GUI.color = SMInventoryVisuals.MutedText;
            Text.Anchor = TextAnchor.MiddleLeft;
            SMDialogControls.Label(new Rect(rect.x + 62f, rect.y, Mathf.Max(0f, rect.width - 166f), rect.height), label);
            Text.Anchor = TextAnchor.MiddleRight;
            Widgets.Label(new Rect(rect.xMax - 100f, rect.y, 94f, rect.height), "SM_InvRowEmpty".Translate());
            Text.Anchor = anchor;
            GUI.color = previous;
        }

        private void DrawOrderFooter(Rect rect)
        {
            Color previous = GUI.color;
            GameFont font = Text.Font;
            Text.Font = GameFont.Tiny;
            GUI.color = holdRowOrder ? SMInventoryVisuals.AccentCyan : SMInventoryVisuals.MutedText;
            Rect hint = new Rect(rect.x + 2f, rect.y, rect.width - (holdRowOrder ? 112f : 4f), rect.height);
            string legendKey = holdRowOrder ? "SM_InvOrderHeld" : (IsViewGrid ? "SM_InvGridLegendBar" : "SM_InvLegendBar");
            SMDialogControls.Label(hint, legendKey.Translate());
            GUI.color = previous;
            if (holdRowOrder)
            {
                Rect button = new Rect(rect.xMax - 104f, rect.y, 104f, rect.height);
                TooltipHandler.TipRegion(button, "SM_InvResortHint".Translate());
                if (Widgets.ButtonText(button, "SM_InvResort".Translate()))
                {
                    UI.UnfocusCurrentControl();
                    ResetRowOrder();
                }
            }
            Text.Font = font;
        }
    }
}
