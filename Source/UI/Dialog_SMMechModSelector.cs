using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // S26 Direct Void-Pool Equipment/Module Selector for SM_MechModBay.
    // Lets the player browse weapons, apparel/exosuit armor, and tech modules directly
    // from the map's void storage pool and enqueue D0-reserved modification orders (zero copies).
    public sealed class Dialog_SMMechModSelector : SMScrollableWindow
    {
        private sealed class PoolCandidate
        {
            public Thing Item;
            public SMMechModSlotKind SlotKind;
            public int AvailableCount;
            public string Label;
        }

        private readonly Building_SMMechModBay bay;
        private readonly List<PoolCandidate> candidates = new List<PoolCandidate>(64);

        private string searchQuery = string.Empty;
        private int filterMode = -1; // -1 = All, 0 = Weapon, 1 = Apparel/Armor, 2 = Module
        private bool onlyCompatible = true;
        private Vector2 leftScroll = Vector2.zero;
        private Vector2 rightScroll = Vector2.zero;
        private long cachedPoolRevision = -1L;
        private long cachedReservationRevision = -1L;
        private string cachedSearch = null;
        private int cachedFilter = -2;
        private bool cachedOnlyCompatible = true;
        private Pawn cachedDockedMech;

        public override Vector2 InitialSize => new Vector2(920f, 620f);

        public Dialog_SMMechModSelector(Building_SMMechModBay bay)
        {
            this.bay = bay;
            doCloseX = true;
            doCloseButton = true;
            absorbInputAroundWindow = true;
            closeOnClickedOutside = true;
        }

        protected override void DrawContents(Rect inRect)
        {
            if (bay == null || !bay.Spawned || bay.Destroyed)
            {
                Close();
                return;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(bay.Map);
            if (pool == null)
            {
                Close();
                return;
            }

            float y = inRect.y;

            // Title & concise purpose subtitle
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(inRect.x, y, inRect.width, 30f), "SM_MechBayDialogTitle".Translate(bay.LabelCap));
            Text.Font = GameFont.Tiny;
            GUI.color = SMInventoryVisuals.MutedText;
            Widgets.Label(new Rect(inRect.x, y + 28f, inRect.width, 18f), "SM_MechBayDialogPurposeHint".Translate());
            GUI.color = Color.white;
            Text.Font = GameFont.Small;
            y += 48f;

            Rect bannerRect = new Rect(inRect.x, y, inRect.width, 28f);
            if (bay.HasDockedMech)
            {
                Widgets.DrawBoxSolid(bannerRect, new Color(0.10f, 0.24f, 0.28f, 0.55f));
                Widgets.Label(
                    new Rect(bannerRect.x + 8f, bannerRect.y + 4f, bannerRect.width - 160f, 22f),
                    "SM_MechBayDialogDockedHeader".Translate(
                        bay.DockedMech.LabelShortCap,
                        bay.PendingOrderCount,
                        SMMechModBayRules.MaxQueuedOrders));
                Rect compatRect = new Rect(bannerRect.xMax - 148f, bannerRect.y + 2f, 142f, 24f);
                if (SMDialogControls.Choice(compatRect, "SM_MechBayOnlyCompatBtn".Translate(), onlyCompatible, "SM_MechBayOnlyCompatTip".Translate()))
                {
                    onlyCompatible = !onlyCompatible;
                    leftScroll = Vector2.zero;
                }
            }
            else
            {
                Widgets.DrawBoxSolid(bannerRect, new Color(0.32f, 0.20f, 0.08f, 0.55f));
                Widgets.Label(
                    new Rect(bannerRect.x + 8f, bannerRect.y + 4f, bannerRect.width - 16f, 22f),
                    "SM_MechBayDialogNoMechBanner".Translate());
            }
            y += 34f;

            // Search & category filter bar
            float filterH = 28f;
            float searchW = 240f;
            Widgets.Label(new Rect(inRect.x, y + 3f, 54f, filterH), "SM_MechBayDialogSearch".Translate());
            searchQuery = SMDialogControls.Search(new Rect(inRect.x + 56f, y, searchW, filterH), searchQuery, ref leftScroll);

            float btnX = inRect.x + 56f + searchW + 12f;
            float btnW = (inRect.xMax - btnX - 18f) / 4f;
            DrawFilterButton(new Rect(btnX, y, btnW, filterH), "SM_MechBayFilterAll".Translate(), -1);
            btnX += btnW + 6f;
            DrawFilterButton(new Rect(btnX, y, btnW, filterH), "SM_MechBaySlotWeapon".Translate(), (int)SMMechModSlotKind.PrimaryWeapon);
            btnX += btnW + 6f;
            DrawFilterButton(new Rect(btnX, y, btnW, filterH), "SM_MechBaySlotApparel".Translate(), (int)SMMechModSlotKind.ApparelOrModule);
            btnX += btnW + 6f;
            DrawFilterButton(new Rect(btnX, y, btnW, filterH), "SM_MechBaySlotModule".Translate(), (int)SMMechModSlotKind.UtilityOrImplant);
            y += filterH + 10f;

            RefreshCandidatesIfNeeded(pool);

            // Two-column split: Left = Void Pool Equipment (58%), Right = Pending Queue (42%)
            float contentH = inRect.yMax - y - 46f;
            float leftW = Mathf.Floor(inRect.width * 0.58f) - 6f;
            float rightW = inRect.width - leftW - 12f;

            Rect leftRect = new Rect(inRect.x, y, leftW, contentH);
            Rect rightRect = new Rect(leftRect.xMax + 12f, y, rightW, contentH);

            DrawPoolColumn(leftRect, pool);
            DrawQueueColumn(rightRect);
        }

        private void DrawFilterButton(Rect rect, string label, int mode)
        {
            bool active = filterMode == mode;
            Color prev = GUI.color;
            if (active)
            {
                GUI.color = new Color(0.55f, 0.95f, 1f);
            }
            if (Widgets.ButtonText(rect, label))
            {
                filterMode = mode;
                leftScroll = Vector2.zero;
            }
            GUI.color = prev;
        }

        private void RefreshCandidatesIfNeeded(MapComponent_StoragePool pool)
        {
            string q = searchQuery ?? string.Empty;
            Pawn curDocked = bay.HasDockedMech ? bay.DockedMech : null;
            if (cachedPoolRevision == pool.Revision &&
                cachedReservationRevision == pool.ReservationRevision &&
                cachedFilter == filterMode &&
                cachedOnlyCompatible == onlyCompatible &&
                ReferenceEquals(cachedDockedMech, curDocked) &&
                string.Equals(cachedSearch, q, StringComparison.Ordinal))
            {
                return;
            }
            cachedPoolRevision = pool.Revision;
            cachedReservationRevision = pool.ReservationRevision;
            cachedFilter = filterMode;
            cachedOnlyCompatible = onlyCompatible;
            cachedDockedMech = curDocked;
            cachedSearch = q;
            candidates.Clear();

            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
            if (indexed == null)
            {
                return;
            }

            string trimmed = q.Trim();
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                List<Thing> stacks = kv.Value;
                if (stacks == null)
                {
                    continue;
                }
                for (int i = 0; i < stacks.Count; i++)
                {
                    Thing item = stacks[i];
                    if (item == null || item.Destroyed || !pool.IsStackUsable(item, null))
                    {
                        continue;
                    }
                    if (!SMMechModBayRules.ClassifyPoolItem(item, out SMMechModSlotKind slotKind))
                    {
                        continue;
                    }
                    if (curDocked != null && onlyCompatible &&
                        !SMMechModSwapEngine.CanInstallForPreview(curDocked, item, slotKind, out _))
                    {
                        continue;
                    }
                    if (filterMode >= 0 && (int)slotKind != filterMode)
                    {
                        continue;
                    }
                    string label = item.LabelCapNoCount;
                    if (!string.IsNullOrEmpty(trimmed) &&
                        label.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) < 0 &&
                        (item.def == null || item.def.defName.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) < 0))
                    {
                        continue;
                    }
                    int avail = pool.AvailableToWithdraw(item, null);
                    candidates.Add(new PoolCandidate
                    {
                        Item = item,
                        SlotKind = slotKind,
                        AvailableCount = avail,
                        Label = label
                    });
                }
            }

            candidates.Sort(delegate (PoolCandidate a, PoolCandidate b)
            {
                int cmp = ((int)a.SlotKind).CompareTo((int)b.SlotKind);
                return cmp != 0 ? cmp : string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase);
            });
        }

        private void DrawPoolColumn(Rect rect, MapComponent_StoragePool pool)
        {
            Widgets.DrawMenuSection(rect);
            Rect inner = rect.ContractedBy(6f);

            Widgets.Label(new Rect(inner.x, inner.y, inner.width, 24f), "SM_MechBayPoolHeader".Translate(candidates.Count));
            Widgets.DrawLineHorizontal(inner.x, inner.y + 24f, inner.width);

            Rect listOut = new Rect(inner.x, inner.y + 28f, inner.width, inner.height - 28f);
            if (candidates.Count == 0)
            {
                GUI.color = Color.gray;
                Widgets.Label(listOut, (filterMode != -1 || !string.IsNullOrWhiteSpace(searchQuery) ? "SM_NoMatches" : "SM_MechBayPoolEmpty").Translate());
                GUI.color = Color.white;
                return;
            }

            float rowH = 34f;
            Rect viewRect = new Rect(0f, 0f, listOut.width - 16f, candidates.Count * rowH);
            Widgets.BeginScrollView(listOut, ref leftScroll, viewRect);

            for (int i = 0; i < candidates.Count; i++)
            {
                PoolCandidate c = candidates[i];
                Rect row = new Rect(0f, i * rowH, viewRect.width, rowH - 2f);
                if (i % 2 == 1)
                {
                    Widgets.DrawLightHighlight(row);
                }
                Widgets.DrawHighlightIfMouseover(row);

                Widgets.ThingIcon(new Rect(row.x + 2f, row.y + 2f, 28f, 28f), c.Item);

                float btnW = 92f;
                float tagW = 74f;
                float labelW = row.width - 36f - tagW - btnW - 12f;

                string countSuffix = c.AvailableCount > 1 ? (" x" + c.AvailableCount) : string.Empty;
                SMDialogControls.Label(new Rect(row.x + 34f, row.y + 5f, labelW, 24f), c.Label + countSuffix);

                GUI.color = new Color(0.68f, 0.84f, 0.92f);
                Widgets.Label(
                    new Rect(row.x + 34f + labelW + 4f, row.y + 5f, tagW, 24f),
                    SMMechModBayRules.GetSlotKindLabelKey(c.SlotKind).Translate());
                GUI.color = Color.white;

                Rect btnRect = new Rect(row.xMax - btnW - 2f, row.y + 3f, btnW, row.height - 6f);
                bool alreadyQueued = bay.IsItemAlreadyQueued(c.Item);
                if (alreadyQueued)
                {
                    GUI.color = Color.gray;
                    Widgets.ButtonText(btnRect, "SM_MechBayQueuedTag".Translate(), true, false, false);
                    GUI.color = Color.white;
                }
                else if (c.AvailableCount <= 0)
                {
                    GUI.color = Color.gray;
                    Widgets.ButtonText(btnRect, "SM_MechBayReservedTag".Translate(), true, false, false);
                    GUI.color = Color.white;
                }
                else if (Widgets.ButtonText(btnRect, "SM_MechBayQueueBtn".Translate()))
                {
                    if (bay.TryQueueOrder(c.Item, c.SlotKind, out string failReasonKey))
                    {
                        Messages.Message(
                            "SM_MechBayQueuedMsg".Translate(c.Label, bay.DockedMech.LabelShortCap),
                            bay,
                            MessageTypeDefOf.TaskCompletion,
                            false);
                        cachedReservationRevision = -1L;
                    }
                    else if (!string.IsNullOrEmpty(failReasonKey))
                    {
                        Messages.Message(
                            "SM_MechBayQueueFailMsg".Translate(failReasonKey.Translate()),
                            bay,
                            MessageTypeDefOf.RejectInput,
                            false);
                    }
                }
            }

            Widgets.EndScrollView();
        }

        private void DrawQueueColumn(Rect rect)
        {
            Widgets.DrawMenuSection(rect);
            Rect inner = rect.ContractedBy(6f);

            float headerBtnW = 86f;
            Widgets.Label(
                new Rect(inner.x, inner.y, inner.width - headerBtnW - 4f, 24f),
                "SM_MechBayQueueHeader".Translate(bay.PendingOrderCount, SMMechModBayRules.MaxQueuedOrders));

            if (bay.PendingOrderCount > 0 &&
                Widgets.ButtonText(new Rect(inner.xMax - headerBtnW, inner.y, headerBtnW, 22f), "SM_MechBayClearAllBtn".Translate()))
            {
                bay.ClearAllOrdersAndReleaseReservations();
                cachedReservationRevision = -1L;
            }
            Widgets.DrawLineHorizontal(inner.x, inner.y + 24f, inner.width);

            float hintH = 44f;
            Rect listOut = new Rect(inner.x, inner.y + 28f, inner.width, inner.height - 28f - hintH - 4f);
            IReadOnlyList<SMMechModOrder> orders = bay.PendingOrders;

            if (orders == null || orders.Count == 0)
            {
                GUI.color = Color.gray;
                Widgets.Label(listOut, "SM_MechBayQueueEmpty".Translate());
                GUI.color = Color.white;
            }
            else
            {
                float rowH = 38f;
                Rect viewRect = new Rect(0f, 0f, listOut.width - 16f, orders.Count * rowH);
                Widgets.BeginScrollView(listOut, ref rightScroll, viewRect);

                int cancelId = -1;
                for (int i = 0; i < orders.Count; i++)
                {
                    SMMechModOrder ord = orders[i];
                    if (ord == null)
                    {
                        continue;
                    }
                    Rect row = new Rect(0f, i * rowH, viewRect.width, rowH - 2f);
                    if (i % 2 == 1)
                    {
                        Widgets.DrawLightHighlight(row);
                    }
                    if (ord.targetItem != null && !ord.targetItem.Destroyed)
                    {
                        Widgets.ThingIcon(new Rect(row.x + 2f, row.y + 4f, 28f, 28f), ord.targetItem);
                    }

                    float cancelW = 54f;
                    float textW = row.width - 36f - cancelW - 6f;
                    SMDialogControls.Label(
                        new Rect(row.x + 34f, row.y + 2f, textW, 20f),
                        (i + 1) + ". " + ord.DisplayLabel);
                    Text.Font = GameFont.Tiny;
                    GUI.color = new Color(0.65f, 0.90f, 0.78f);
                    SMDialogControls.Label(
                        new Rect(row.x + 34f, row.y + 20f, textW, 16f),
                        SMMechModBayRules.GetSlotKindLabelKey(ord.slotKind).Translate() + " · " + "SM_MechBayReservedTag".Translate());
                    GUI.color = Color.white;
                    Text.Font = GameFont.Small;

                    if (Widgets.ButtonText(new Rect(row.xMax - cancelW - 2f, row.y + 5f, cancelW, 26f), "SM_MechBayCancelOrderBtn".Translate()))
                    {
                        cancelId = ord.orderId;
                    }
                }
                Widgets.EndScrollView();

                if (cancelId >= 0)
                {
                    bay.CancelOrder(cancelId);
                    cachedReservationRevision = -1L;
                }
            }

            Rect hintRect = new Rect(inner.x, inner.yMax - hintH, inner.width, hintH);
            Text.Font = GameFont.Tiny;
            GUI.color = Color.gray;
            Widgets.Label(hintRect, "SM_MechBayQueueHint".Translate());
            GUI.color = Color.white;
            Text.Font = GameFont.Small;
        }
    }
}
