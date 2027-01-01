using System;
using System.Collections.Generic;
using System.Globalization;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed partial class Dialog_SMInventory
    {
        private sealed class CartEntry
        {
            public string RowKey;
            public ThingDef Def;
            public string Label;
            public int SingleThingId;
            public HashSet<int> AllowedThingIds;
            public int Count;
        }

        private const float StepperTotalWidth = 172f;
        private readonly Dictionary<string, CartEntry> cartByRowKey = new Dictionary<string, CartEntry>(StringComparer.Ordinal);
        private readonly List<string> cartOrder = new List<string>(16);
        private readonly Dictionary<string, string> qtyBuffers = new Dictionary<string, string>(StringComparer.Ordinal);

        internal int CartKindCount => cartByRowKey.Count;
        internal int VisibleRowCount => rows.Count;

        internal void RefreshRowsForTest(MapComponent_StoragePool pool)
        {
            cachedRevision = -1;
            RebuildRowsIfNeeded(pool);
        }

        internal bool SetCartByDefForTest(ThingDef def, int count)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i]?.Def == def) { SetCartCount(rows[i], count); return true; }
            }
            return false;
        }

        internal long CartTotalItems
        {
            get
            {
                long total = 0;
                for (int i = 0; i < cartOrder.Count; i++)
                {
                    if (cartByRowKey.TryGetValue(cartOrder[i], out CartEntry e) && e.Count > 0)
                        total += e.Count;
                }
                return total;
            }
        }

        internal int GetCartCount(string rowKey)
            => !string.IsNullOrEmpty(rowKey) && cartByRowKey.TryGetValue(rowKey, out CartEntry e) ? e.Count : 0;

        private void SetCartCount(DisplayRow row, int count)
        {
            if (row == null || string.IsNullOrEmpty(row.RowKey) || row.Def == null) return;
            int clamped = SMInventoryCartLogic.ClampCartQuantity(0, count, row.AvailableTotal);
            if (clamped <= 0)
            {
                cartByRowKey.Remove(row.RowKey);
                cartOrder.Remove(row.RowKey);
                qtyBuffers[row.RowKey] = "0";
                return;
            }
            if (!cartByRowKey.TryGetValue(row.RowKey, out CartEntry entry))
            {
                entry = new CartEntry
                {
                    RowKey = row.RowKey,
                    Def = row.Def,
                    Label = row.Label,
                    SingleThingId = separateStacks && row.Representative != null ? row.Representative.thingIDNumber : 0,
                    AllowedThingIds = new HashSet<int>()
                };
                cartByRowKey[row.RowKey] = entry;
                cartOrder.Add(row.RowKey);
            }
            else
            {
                entry.Def = row.Def;
                entry.Label = row.Label;
                entry.SingleThingId = separateStacks && row.Representative != null ? row.Representative.thingIDNumber : 0;
                if (entry.AllowedThingIds == null) entry.AllowedThingIds = new HashSet<int>();
                else entry.AllowedThingIds.Clear();
            }
            for (int k = 0; k < row.Stacks.Count; k++)
            {
                Thing s = row.Stacks[k];
                if (s != null && !s.Destroyed) entry.AllowedThingIds.Add(s.thingIDNumber);
            }
            entry.Count = clamped;
            qtyBuffers[row.RowKey] = clamped.ToString(CultureInfo.InvariantCulture);
        }

        private void AddCartDelta(DisplayRow row, int delta)
        {
            if (row == null || row.AvailableTotal <= 0) return;
            int cur = GetCartCount(row.RowKey);
            SetCartCount(row, SMInventoryCartLogic.ClampCartQuantity(cur, delta, row.AvailableTotal));
        }

        internal void ClearCart()
        {
            cartByRowKey.Clear();
            cartOrder.Clear();
            qtyBuffers.Clear();
        }

        internal void SelectAllVisibleToCart(bool oneStackEach)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                DisplayRow r = rows[i];
                if (r == null || r.Def == null || r.AvailableTotal <= 0) continue;
                int target = oneStackEach
                    ? (int)Math.Min(Math.Max(1, r.Def.stackLimit), r.AvailableTotal)
                    : (int)Math.Min(int.MaxValue, r.AvailableTotal);
                SetCartCount(r, target);
            }
        }

        private void ReconcileCartWithLiveRows(MapComponent_StoragePool pool)
        {
            if (cartByRowKey == null || cartByRowKey.Count == 0 || pool == null) return;
            for (int i = cartOrder.Count - 1; i >= 0; i--)
            {
                string key = cartOrder[i];
                if (!cartByRowKey.TryGetValue(key, out CartEntry entry) || entry == null || entry.Def == null)
                {
                    cartByRowKey.Remove(key);
                    cartOrder.RemoveAt(i);
                    qtyBuffers?.Remove(key);
                    continue;
                }
                long liveAvail = 0L;
                List<Thing> liveStacks = pool.GetStacksOfDef(entry.Def);
                if (liveStacks != null)
                {
                    for (int s = 0; s < liveStacks.Count; s++)
                    {
                        Thing t = liveStacks[s];
                        if (t == null || t.Destroyed || t.stackCount <= 0) continue;
                        if (entry.SingleThingId > 0)
                        {
                            if (t.thingIDNumber != entry.SingleThingId) continue;
                        }
                        else if (entry.AllowedThingIds != null && entry.AllowedThingIds.Count > 0)
                        {
                            if (!entry.AllowedThingIds.Contains(t.thingIDNumber)) continue;
                        }
                        else if (!string.Equals(t.LabelCapNoCount, entry.Label, StringComparison.Ordinal))
                        {
                            continue;
                        }
                        int av = pool.AvailableToWithdraw(t, null);
                        if (av > 0) liveAvail += av;
                    }
                }
                int cap = (int)Math.Min(int.MaxValue, liveAvail);
                if (cap <= 0)
                {
                    cartByRowKey.Remove(key);
                    cartOrder.RemoveAt(i);
                    qtyBuffers?.Remove(key);
                }
                else if (entry.Count > cap)
                {
                    entry.Count = cap;
                    if (qtyBuffers != null) qtyBuffers[key] = cap.ToString(CultureInfo.InvariantCulture);
                }
            }
        }

        private void DrawInlineQuantityStepper(Rect rect, DisplayRow row, ref DisplayRow selectedRow)
        {
            int cur = GetCartCount(row.RowKey);
            int maxAvail = (int)Math.Min(int.MaxValue, Math.Max(0L, row.AvailableTotal));
            bool canAct = maxAvail > 0;
            int stackStep = row.Def != null && row.Def.stackLimit > 0 ? row.Def.stackLimit : 1;

            float x = rect.x;
            float y = rect.y;
            float h = rect.height;

            Rect bigDownRect = new Rect(x, y, 26f, h); x += 28f;
            Rect downRect = new Rect(x, y, 24f, h); x += 26f;
            Rect fieldRect = new Rect(x, y, 64f, h); x += 66f;
            Rect upRect = new Rect(x, y, 24f, h); x += 26f;
            Rect bigUpRect = new Rect(x, y, 26f, h);

            TooltipHandler.TipRegion(bigDownRect, "SM_StepperBigDownTip".Translate(stackStep));
            TooltipHandler.TipRegion(downRect, "SM_StepperStepTip".Translate());
            TooltipHandler.TipRegion(fieldRect, "SM_StepperInputTip".Translate(SMFormat.Exact(maxAvail)));
            TooltipHandler.TipRegion(upRect, "SM_StepperStepTip".Translate());
            TooltipHandler.TipRegion(bigUpRect, "SM_StepperBigUpTip".Translate(stackStep));

            bool shift = Event.current != null && Event.current.shift;
            int mult = GenUI.CurrentAdjustmentMultiplier();

            if (Widgets.ButtonText(bigDownRect, "<<", active: cur > 0))
            {
                UI.UnfocusCurrentControl();
                selectedRowKey = row.RowKey;
                selectedRow = row;
                SetCartCount(row, SMInventoryCartLogic.ComputeBigStepDown(cur, stackStep, shift));
            }
            if (Widgets.ButtonText(downRect, "-", active: cur > 0))
            {
                UI.UnfocusCurrentControl();
                selectedRowKey = row.RowKey;
                selectedRow = row;
                int step = SMInventoryCartLogic.ComputeStepDelta(1, mult);
                SetCartCount(row, SMInventoryCartLogic.ClampCartQuantity(cur, -step, maxAvail));
            }

            string ctrlName = "SM_Qty_" + row.RowKey;
            bool isFocused = GUI.GetNameOfFocusedControl() == ctrlName;
            if (!qtyBuffers.TryGetValue(row.RowKey, out string buf) || (!isFocused && buf != cur.ToString(CultureInfo.InvariantCulture)))
            {
                buf = cur.ToString(CultureInfo.InvariantCulture);
                qtyBuffers[row.RowKey] = buf;
            }

            Color prevColor = GUI.color;
            if (cur > 0)
            {
                Widgets.DrawBoxSolid(fieldRect, new Color(0.12f, 0.34f, 0.36f, 0.55f));
                GUI.color = SMInventoryVisuals.AccentCyan;
                Widgets.DrawBox(fieldRect, 1);
                GUI.color = Color.white;
            }
            else if (!canAct)
            {
                GUI.color = SMInventoryVisuals.MutedText;
            }

            GUI.SetNextControlName(ctrlName);
            string edited = Widgets.TextField(fieldRect, buf);
            GUI.color = prevColor;

            if (edited != buf)
            {
                selectedRowKey = row.RowKey;
                selectedRow = row;
                string trimmed = edited.Trim();
                if (trimmed.Length == 0)
                {
                    cartByRowKey.Remove(row.RowKey);
                    cartOrder.Remove(row.RowKey);
                    qtyBuffers[row.RowKey] = string.Empty;
                }
                else if (int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
                {
                    int clamped = SMInventoryCartLogic.ClampCartQuantity(0, parsed, maxAvail);
                    if (clamped <= 0)
                    {
                        cartByRowKey.Remove(row.RowKey);
                        cartOrder.Remove(row.RowKey);
                        qtyBuffers[row.RowKey] = "0";
                    }
                    else
                    {
                        SetCartCount(row, clamped);
                        if (parsed <= maxAvail) qtyBuffers[row.RowKey] = trimmed;
                    }
                }
            }

            if (isFocused && Event.current != null && Event.current.type == EventType.KeyDown &&
                (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter))
            {
                UI.UnfocusCurrentControl();
                Event.current.Use();
            }

            if (Widgets.ButtonText(upRect, "+", active: canAct && cur < maxAvail))
            {
                UI.UnfocusCurrentControl();
                selectedRowKey = row.RowKey;
                selectedRow = row;
                int step = SMInventoryCartLogic.ComputeStepDelta(1, mult);
                SetCartCount(row, SMInventoryCartLogic.ClampCartQuantity(cur, step, maxAvail));
            }
            if (Widgets.ButtonText(bigUpRect, ">>", active: canAct && cur < maxAvail))
            {
                UI.UnfocusCurrentControl();
                selectedRowKey = row.RowKey;
                selectedRow = row;
                SetCartCount(row, SMInventoryCartLogic.ComputeBigStepUp(cur, stackStep, maxAvail, shift));
            }
        }

        private void DrawCartFooter(Rect rect, MapComponent_StoragePool pool, ref bool refreshNeeded)
        {
            int kinds = CartKindCount;
            long totalItems = CartTotalItems;
            bool hasItems = kinds > 0 && totalItems > 0;

            Widgets.DrawBoxSolid(rect, hasItems
                ? new Color(0.06f, 0.14f, 0.17f, 0.94f)
                : new Color(0.04f, 0.06f, 0.08f, 0.85f));
            Color prev = GUI.color;
            GUI.color = hasItems ? SMInventoryVisuals.AccentCyan : new Color(0.24f, 0.30f, 0.36f, 0.80f);
            Widgets.DrawBox(rect, 1);
            GUI.color = prev;

            Rect inner = rect.ContractedBy(4f);
            float right = inner.xMax;
            float btnH = inner.height;

            // [Withdraw All Selected] button
            float execW = 132f;
            right -= execW;
            Rect execRect = new Rect(right, inner.y, execW, btnH);
            if (hasItems) GUI.color = SMInventoryVisuals.AccentCyan;
            if (Widgets.ButtonText(execRect, "SM_CartWithdrawBtn".Translate(), active: hasItems))
            {
                UI.UnfocusCurrentControl();
                ExecuteCartWithdraw(pool);
                refreshNeeded = true;
            }
            GUI.color = prev;

            // [Forbid on Withdraw] checkbox
            right -= 126f;
            Rect forbidRect = new Rect(right, inner.y, 120f, btnH);
            bool forbid = StorageMechanismMod.Settings?.vaultForbidOnWithdraw == true;
            bool nextForbid = forbid;
            TooltipHandler.TipRegion(forbidRect, "SM_CartForbidTip".Translate());
            Widgets.CheckboxLabeled(forbidRect, "SM_CartForbidLabel".Translate(), ref nextForbid);
            if (nextForbid != forbid && StorageMechanismMod.Settings != null)
            {
                StorageMechanismMod.Settings.vaultForbidOnWithdraw = nextForbid;
                StorageMechanismMod.Settings.Write();
            }

            // [Clear] button
            right -= 66f;
            if (Widgets.ButtonText(new Rect(right, inner.y, 60f, btnH), "SM_CartClearBtn".Translate(), active: hasItems))
            {
                UI.UnfocusCurrentControl();
                ClearCart();
            }

            // [Select All Visible] button
            right -= 114f;
            Rect selAllRect = new Rect(right, inner.y, 108f, btnH);
            TooltipHandler.TipRegion(selAllRect, "SM_CartSelectAllTip".Translate());
            if (Widgets.ButtonText(selAllRect, "SM_CartSelectAllBtn".Translate(), active: rows.Count > 0))
            {
                UI.UnfocusCurrentControl();
                bool shift = Event.current != null && Event.current.shift;
                SelectAllVisibleToCart(oneStackEach: shift);
            }

            // Summary text on left
            Rect sumRect = new Rect(inner.x + 4f, inner.y, Mathf.Max(60f, right - inner.x - 10f), btnH);
            TextAnchor prevAnchor = Text.Anchor;
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = hasItems ? SMInventoryVisuals.AccentCyan : SMInventoryVisuals.MutedText;
            string sumText = hasItems
                ? "SM_CartSummaryActive".Translate(kinds, SMFormat.Exact(totalItems)).ToString()
                : "SM_CartSummaryEmpty".Translate().ToString();
            SMDialogControls.Label(sumRect, sumText);
            Text.Anchor = prevAnchor;
            GUI.color = prev;
        }

        internal int ExecuteCartWithdraw(MapComponent_StoragePool pool)
        {
            if (pool == null || cartOrder.Count == 0 || map == null || map.Disposed) return 0;
            bool forbid = StorageMechanismMod.Settings?.vaultForbidOnWithdraw == true;
            holdRowOrder = true;

            int totalDumped = 0;
            int kindsDone = 0;
            int kindsPartial = 0;
            string lastFailKey = null;

            List<string> keysSnapshot = new List<string>(cartOrder);
            for (int i = 0; i < keysSnapshot.Count; i++)
            {
                string key = keysSnapshot[i];
                if (!cartByRowKey.TryGetValue(key, out CartEntry entry) || entry == null || entry.Def == null || entry.Count <= 0)
                {
                    cartByRowKey.Remove(key);
                    cartOrder.Remove(key);
                    qtyBuffers.Remove(key);
                    continue;
                }

                int dumped = 0;
                string failKey = null;
                List<Thing> liveStacks = pool.GetStacksOfDef(entry.Def);
                if (liveStacks != null && liveStacks.Count > 0)
                {
                    if (entry.SingleThingId > 0)
                    {
                        Thing exact = null;
                        for (int s = 0; s < liveStacks.Count; s++)
                        {
                            if (liveStacks[s] != null && liveStacks[s].thingIDNumber == entry.SingleThingId)
                            {
                                exact = liveStacks[s];
                                break;
                            }
                        }
                        if (exact != null && !exact.Destroyed && pool.IsStackUsable(exact, null))
                        {
                            dumped = forbid
                                ? pool.TryDumpToSafeGroundWithOptions(exact, entry.Count, dropCell, out failKey, 1800, true, true)
                                : pool.TryDumpToSafeGround(exact, entry.Count, dropCell, out failKey, 1800, true);
                        }
                    }
                    else
                    {
                        List<Thing> snap = new List<Thing>(liveStacks.Count);
                        for (int s = 0; s < liveStacks.Count; s++)
                        {
                            Thing t = liveStacks[s];
                            if (t == null || t.Destroyed) continue;
                            if (entry.AllowedThingIds != null && entry.AllowedThingIds.Count > 0 && !entry.AllowedThingIds.Contains(t.thingIDNumber))
                                continue;
                            snap.Add(t);
                        }
                        dumped = pool.TryDumpSnapshotWithOptions(entry.Def, snap, entry.Count, dropCell, out failKey, 1800, entry.Label, forbid);
                    }
                }

                if (dumped > 0)
                {
                    totalDumped = SMCapacityMath.ClampToInt((long)totalDumped + dumped);
                    if (dumped >= entry.Count)
                    {
                        kindsDone++;
                        cartByRowKey.Remove(key);
                        cartOrder.Remove(key);
                        qtyBuffers[key] = "0";
                    }
                    else
                    {
                        kindsPartial++;
                        entry.Count -= dumped;
                        qtyBuffers[key] = entry.Count.ToString(CultureInfo.InvariantCulture);
                        if (!string.IsNullOrEmpty(failKey)) lastFailKey = failKey;
                    }
                }
                else
                {
                    kindsPartial++;
                    if (!string.IsNullOrEmpty(failKey)) lastFailKey = failKey;
                }
            }

            cachedRevision = -1;
            if (totalDumped <= 0)
            {
                string key = !string.IsNullOrEmpty(lastFailKey) ? lastFailKey : "SM_DumpErrReserved";
                Messages.Message(key.Translate(), MessageTypeDefOf.RejectInput, false);
                return 0;
            }
            if (kindsPartial > 0)
            {
                Messages.Message("SM_CartWithdrawPartial".Translate(kindsDone, SMFormat.Exact(totalDumped), kindsPartial),
                    MessageTypeDefOf.CautionInput, false);
            }
            else
            {
                Messages.Message("SM_CartWithdrawDone".Translate(kindsDone, SMFormat.Exact(totalDumped)),
                    MessageTypeDefOf.PositiveEvent, false);
            }
            return totalDumped;
        }
    }
}
