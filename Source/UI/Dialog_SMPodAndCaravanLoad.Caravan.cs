using System;
using System.Collections.Generic;
using System.Globalization;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace StorageMechanism
{
    // Caravan tab and shared pool item picker for Dialog_SMPodAndCaravanLoad.
    public sealed partial class Dialog_SMPodAndCaravanLoad
    {
        private void DrawCaravanTab(Rect rect, MapComponent_StoragePool pool)
        {
            float leftW = Mathf.Clamp(rect.width - 330f, 200f, 310f);
            Rect leftRect = new Rect(rect.x, rect.y, leftW, rect.height);
            Rect rightRect = new Rect(rect.x + leftW + 12f, rect.y, rect.width - leftW - 12f, rect.height);

            Rect subRow = new Rect(leftRect.x, leftRect.y, leftRect.width, 28f);
            float tabWidth = (leftW - 4f) / 2f;
            DrawTabButton(new Rect(subRow.x, subRow.y, tabWidth, 26f), "SM_CaravanModeForming".Translate(cachedFormingLords.Count), caravanMode == CaravanSubMode.Forming, () => { caravanMode = CaravanSubMode.Forming; stagedCounts.Clear(); RefreshCaches(); });
            DrawTabButton(new Rect(subRow.x + tabWidth + 4f, subRow.y, tabWidth, 26f), "SM_CaravanModeQuick".Translate(), caravanMode == CaravanSubMode.QuickForm, () => { caravanMode = CaravanSubMode.QuickForm; stagedCounts.Clear(); RefreshCaches(); });

            Rect leftBody = new Rect(leftRect.x, leftRect.y + 34f, leftRect.width, leftRect.height - 34f);
            Widgets.DrawMenuSection(leftBody);
            Rect leftInner = leftBody.ContractedBy(8f);

            List<Pawn> activePawns = new List<Pawn>();
            if (caravanMode == CaravanSubMode.Forming)
            {
                if (cachedFormingLords.Count == 0)
                {
                    Widgets.Label(leftInner, "SM_CaravanNoForming".Translate());
                }
                else
                {
                    Rect view = new Rect(0f, 0f, leftInner.width - 16f, cachedFormingLords.Count * 46f);
                    Widgets.BeginScrollView(leftInner, ref leftScroll, view);
                    for (int i = 0; i < cachedFormingLords.Count; i++)
                    {
                        Lord l = cachedFormingLords[i];
                        Rect row = new Rect(0f, i * 46f, view.width, 42f);
                        if (l == selectedCaravanLord) Widgets.DrawHighlightSelected(row);
                        else if (Mouse.IsOver(row)) Widgets.DrawHighlight(row);
                        if (Widgets.ButtonInvisible(row) && selectedCaravanLord != l)
                        {
                            selectedCaravanLord = l;
                            stagedCounts.Clear();
                        }
                        SMCaravanDispatchEngine.TryComputePawnGroupMassStats(l.ownedPawns, out float u, out float c);
                        Widgets.Label(new Rect(row.x + 6f, row.y + 10f, row.width - 12f, 24f),
                            string.Format(CultureInfo.InvariantCulture, "#{0} ({1}p)  {2:0.0}/{3:0.0} kg", i + 1, l.ownedPawns.Count, u, c));
                    }
                    Widgets.EndScrollView();
                    if (selectedCaravanLord?.ownedPawns != null) activePawns.AddRange(selectedCaravanLord.ownedPawns);
                }
            }
            else
            {
                SMCaravanDispatchEngine.TryComputePawnGroupMassStats(new List<Pawn>(selectedQuickPawns), out _, out float selCap);
                Widgets.Label(new Rect(leftInner.x, leftInner.y, leftInner.width, 24f),
                    "SM_CaravanSelectPawnsHeader".Translate(selectedQuickPawns.Count, selCap.ToString("0.0", CultureInfo.InvariantCulture)));
                Rect listArea = new Rect(leftInner.x, leftInner.y + 28f, leftInner.width, leftInner.height - 28f);
                Rect view = new Rect(0f, 0f, listArea.width - 16f, cachedEligiblePawns.Count * 28f);
                Widgets.BeginScrollView(listArea, ref leftScroll, view);
                for (int i = 0; i < cachedEligiblePawns.Count; i++)
                {
                    Pawn p = cachedEligiblePawns[i];
                    Rect row = new Rect(0f, i * 28f, view.width, 26f);
                    bool check = selectedQuickPawns.Contains(p);
                    string label = string.Format(CultureInfo.InvariantCulture, "{0} ({1:0.0} kg)", p.LabelShortCap, MassUtility.FreeSpace(p));
                    Widgets.CheckboxLabeled(row, label, ref check);
                    if (check) selectedQuickPawns.Add(p);
                    else selectedQuickPawns.Remove(p);
                }
                Widgets.EndScrollView();
                activePawns.AddRange(selectedQuickPawns);
            }

            float curMass = 0f;
            float maxCap = 0f;
            float freeRem = 0f;
            bool statsValid = activePawns.Count > 0 && SMCaravanDispatchEngine.TryComputePawnGroupMassStats(activePawns, out curMass, out maxCap);
            if (!statsValid) { curMass = 0f; maxCap = 0f; }
            ComputeStagedStats(out int stagedItems, out float stagedMass);
            bool remValid = statsValid && SMPodLoaderLogic.TryComputeRemainingCapacity(curMass, maxCap, out freeRem);
            if (!remValid) freeRem = 0f;
            bool overweight = activePawns.Count > 0 && (!remValid || SMPodLoaderLogic.WouldExceedMassCapacity(curMass, maxCap, stagedMass, stagedItems > 0 ? 1 : 0));

            float y = DrawMassHeader(rightRect, curMass, maxCap, stagedMass, overweight);
            bool forming = caravanMode == CaravanSubMode.Forming && selectedCaravanLord != null;
            bool wrap = forming && rightRect.width < 561f;
            float footerHeight = wrap ? 72f : 36f;
            Rect pickerRect = new Rect(rightRect.x, y, rightRect.width, rightRect.yMax - y - footerHeight - 6f);
            DrawPoolItemPicker(pickerRect, pool, remValid ? Math.Max(0f, freeRem - stagedMass) : 0f, remValid, null);

            Rect footer = new Rect(rightRect.x, rightRect.yMax - footerHeight, rightRect.width, footerHeight);
            if (Widgets.ButtonText(new Rect(footer.x, footer.y, 82f, 32f), "SM_PodDialogClearSelBtn".Translate()))
            {
                stagedCounts.Clear();
            }

            if (forming)
            {
                if (Widgets.ButtonText(new Rect(footer.x + 90f, footer.y, 150f, 32f), "SM_CaravanFillManifestBtn".Translate()))
                {
                    SMLoadOutcome res = SMCaravanDispatchEngine.FillFormingCaravanManifest(pool, this, selectedCaravanLord, fallbackCell);
                    ShowCaravanToast(res, activePawns.Count, departed: false);
                    stagedCounts.Clear();
                    RefreshCaches();
                }

                bool canLoad = activePawns.Count > 0 && stagedItems > 0 && !overweight;
                if (Widgets.ButtonText(new Rect(footer.x + (wrap ? 0f : 248f), footer.y + (wrap ? 36f : 0f), 165f, 32f), "SM_CaravanLoadOnlyBtn".Translate(stagedItems), active: canLoad) && canLoad)
                {
                    SMLoadOutcome res = SMCaravanDispatchEngine.LoadItemsIntoCaravanPawns(pool, this, activePawns, BuildPlan(), fallbackCell, departImmediately: false, map: map);
                    ShowCaravanToast(res, activePawns.Count, departed: false);
                    stagedCounts.Clear();
                    RefreshCaches();
                }

                bool canForce = remValid && !overweight && (double)curMass <= (double)maxCap;
                if (Widgets.ButtonText(new Rect(footer.xMax - 140f, footer.y + (wrap ? 36f : 0f), 140f, 32f), "SM_CaravanForceDepartBtn".Translate(), active: canForce) && canForce)
                {
                    CaravanFormingUtility.ForceCaravanDepart(selectedCaravanLord);
                    Close();
                }
            }
            else
            {
                int capableColonists = 0;
                for (int i = 0; i < activePawns.Count; i++)
                {
                    if (activePawns[i].IsFreeColonist && !activePawns[i].InMentalState) capableColonists++;
                }

                bool canDepart = remValid && SMPodLoaderLogic.CanInstantDispatchCaravan(
                    pool.HasActiveCore, pool.AllowsAutoWithdraw, WorldComponent_SMGlobalGrid.IsGravshipInTransit(),
                    capableColonists, curMass, stagedMass, maxCap);

                Rect departBtn = new Rect(footer.xMax - 250f, footer.y, 250f, 32f);
                Color prev = GUI.color;
                GUI.color = canDepart ? new Color(0.55f, 0.95f, 0.65f) : Color.gray;
                if (Widgets.ButtonText(departBtn, "SM_CaravanInstantDepartBtn".Translate(activePawns.Count, stagedItems)))
                {
                    if (capableColonists <= 0)
                    {
                        Messages.Message("SM_CaravanNoPawnsSelected".Translate(), MessageTypeDefOf.RejectInput, false);
                    }
                    else if (canDepart)
                    {
                        List<KeyValuePair<Thing, int>> plan = BuildPlan();
                        List<Pawn> pawnSnap = new List<Pawn>(activePawns);
                        RefreshCaches();
                        SMLoadOutcome res = SMCaravanDispatchEngine.LoadItemsIntoCaravanPawns(pool, this, pawnSnap, plan, fallbackCell, departImmediately: true, map: map);
                        ShowCaravanToast(res, pawnSnap.Count, departed: true);
                        if (res.Dispatched)
                        {
                            Close();
                        }
                        else
                        {
                            stagedCounts.Clear();
                            RefreshCaches();
                        }
                    }
                }
                GUI.color = prev;
            }
        }

        private void DrawPoolItemPicker(Rect rect, MapComponent_StoragePool pool, float remainingFreeKg, bool capacityValid, CompShuttle shuttle)
        {
            Widgets.DrawMenuSection(rect);
            Rect inner = rect.ContractedBy(6f);

            List<Thing> filtered = new List<Thing>(cachedPoolStacks.Count);
            string needle = searchFilter != null ? searchFilter.Trim() : string.Empty;
            for (int i = 0; i < cachedPoolStacks.Count; i++)
            {
                Thing t = cachedPoolStacks[i];
                if (t == null || t.Destroyed) continue;
                if (shuttle != null && !shuttle.IsAllowedNow(t)) continue;
                if (needle.Length > 0 && t.LabelCap.IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0 &&
                    t.def.defName.IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0) continue;
                filtered.Add(t);
            }

            if (filtered.Count == 0)
            {
                Widgets.Label(inner, (cachedPoolStacks.Count == 0 ? "SM_EmptyVault" : "SM_NoMatches").Translate());
                return;
            }
            Rect view = new Rect(0f, 0f, inner.width - 16f, filtered.Count * 30f);
            Widgets.BeginScrollView(inner, ref rightScroll, view);
            for (int i = 0; i < filtered.Count; i++)
            {
                Thing t = filtered[i];
                Rect row = new Rect(0f, i * 30f, view.width, 28f);
                if (i % 2 == 1) Widgets.DrawLightHighlight(row);

                int avail = pool.AvailableToWithdraw(t, this);
                stagedCounts.TryGetValue(t, out int sel);
                float unitMass = SMPodLoaderLogic.GetRealThingUnitMass(t);
                string massTag = SMPodLoaderLogic.IsFiniteNonNegative(unitMass)
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0.##} kg", unitMass)
                    : "INF";

                Widgets.ThingIcon(new Rect(row.x + 2f, row.y + 2f, 24f, 24f), t);
                SMDialogControls.Label(new Rect(row.x + 30f, row.y + 4f, row.width - 290f, 22f),
                    string.Format(CultureInfo.InvariantCulture, "{0} ({1} | {2})", t.LabelNoCount, avail, massTag));

                float bx = row.xMax - 252f;
                if (Widgets.ButtonText(new Rect(bx, row.y + 2f, 34f, 24f), "0")) { stagedCounts.Remove(t); }
                if (Widgets.ButtonText(new Rect(bx + 36f, row.y + 2f, 34f, 24f), "-1") && sel > 0) { SetStaged(t, sel - 1); }
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(new Rect(bx + 72f, row.y + 3f, 44f, 22f), sel.ToString(CultureInfo.InvariantCulture));
                Text.Anchor = TextAnchor.UpperLeft;
                if (Widgets.ButtonText(new Rect(bx + 118f, row.y + 2f, 36f, 24f), "+1")) { SetStaged(t, Math.Min(avail, sel + 1)); }
                if (Widgets.ButtonText(new Rect(bx + 156f, row.y + 2f, 42f, 24f), "+10")) { SetStaged(t, Math.Min(avail, sel + 10)); }
                if (Widgets.ButtonText(new Rect(bx + 200f, row.y + 2f, 50f, 24f), "SM_PodDialogMaxByMassBtn".Translate()))
                {
                    int addMax = SMPodLoaderLogic.ComputeMaxCountByMass(capacityValid, remainingFreeKg, unitMass, avail - sel);
                    SetStaged(t, Math.Min(avail, sel + Math.Max(0, addMax)));
                }
            }
            Widgets.EndScrollView();
        }
    }
}
