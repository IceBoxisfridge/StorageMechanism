using System;
using System.Collections.Generic;
using System.Globalization;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace StorageMechanism
{
    // Tactical Pod/Shuttle instant-load and Caravan instant-dispatch console.
    // Displays live 100% real original Mass pre-validation and hard-blocks overweight loading.
    [StaticConstructorOnStartup]
    public sealed partial class Dialog_SMPodAndCaravanLoad : SMScrollableWindow
    {
        private enum ConsoleTab { Pods = 0, Caravan = 1 }
        private enum CaravanSubMode { Forming = 0, QuickForm = 1 }

        private static Texture2D cachedBarFillTex;
        private static Texture2D BarFillTex => cachedBarFillTex ?? (cachedBarFillTex = SolidColorMaterials.NewSolidColorTexture(new Color(0.22f, 0.58f, 0.78f, 0.85f)));

        private readonly Map map;
        private IntVec3 fallbackCell;
        internal void UpdateDropCell(IntVec3 cell) => fallbackCell = cell;
        private int lastDrawFrame = -1;
        private long cachedRevision = -1, cachedReservations = -1;
        private ConsoleTab activeTab = ConsoleTab.Pods;
        private CaravanSubMode caravanMode = CaravanSubMode.Forming;

        private string searchFilter = string.Empty;
        private Vector2 leftScroll = Vector2.zero;
        private Vector2 rightScroll = Vector2.zero;

        private CompTransporter selectedTransporter;
        private Lord selectedCaravanLord;
        private readonly HashSet<Pawn> selectedQuickPawns = new HashSet<Pawn>();
        private readonly Dictionary<Thing, int> stagedCounts = new Dictionary<Thing, int>();

        private readonly List<CompTransporter> cachedTransporters = new List<CompTransporter>();
        private readonly List<Lord> cachedFormingLords = new List<Lord>();
        private readonly List<Pawn> cachedEligiblePawns = new List<Pawn>();
        private readonly List<Thing> cachedPoolStacks = new List<Thing>();

        public override Vector2 InitialSize => new Vector2(960f, 680f);

        public Dialog_SMPodAndCaravanLoad(Map map, IntVec3 fallbackCell)
        {
            this.map = map;
            this.fallbackCell = fallbackCell;
            forcePause = true;
            doCloseX = true;
            absorbInputAroundWindow = true;
            closeOnClickedOutside = false;
            RefreshCaches();
        }

        public static Command_Action CreateOpenDialogGizmo(Map map, IntVec3 fallbackCell)
        {
            Command_Action cmd = new Command_Action
            {
                defaultLabel = "SM_PodLoaderOpenDialogLabel".Translate(),
                defaultDesc = "SM_PodLoaderOpenDialogDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_PodLoader", false) ?? BaseContent.BadTex,
                action = () =>
                {
                    if (map != null)
                    {
                        Find.WindowStack.Add(new Dialog_SMPodAndCaravanLoad(map, fallbackCell));
                    }
                }
            };
            if (map == null || !SMPodLoaderLogic.IsPodConsoleUnlocked(map))
            {
                cmd.Disable("SM_PodLoaderNeedTier3".Translate());
            }
            else if (!SMPodLoaderEngine.IsPoolReadyForLogistics(map, out _))
            {
                cmd.Disable("SM_PodLoaderNeedCore".Translate());
            }
            return cmd;
        }

        private void RefreshCaches()
        {
            cachedTransporters.Clear();
            cachedFormingLords.Clear();
            cachedEligiblePawns.Clear();
            cachedPoolStacks.Clear();
            if (map == null) return;

            List<Building> buildings = map.listerBuildings?.allBuildingsColonist;
            if (buildings != null)
            {
                for (int i = 0; i < buildings.Count; i++)
                {
                    Building b = buildings[i];
                    if (b == null || b.Destroyed || !b.Spawned || b.Faction != Faction.OfPlayer) continue;
                    CompTransporter tr = b.GetComp<CompTransporter>();
                    if (SMFeatureGate.AllowsTransporter(tr)) cachedTransporters.Add(tr);
                }
            }
            if (selectedTransporter == null || !cachedTransporters.Contains(selectedTransporter))
            {
                if (activeTab == ConsoleTab.Pods) stagedCounts.Clear();
                selectedTransporter = cachedTransporters.Count > 0 ? cachedTransporters[0] : null;
            }

            cachedFormingLords.AddRange(SMCaravanDispatchEngine.CollectFormingCaravanLords(map));
            if (selectedCaravanLord == null || !cachedFormingLords.Contains(selectedCaravanLord))
            {
                if (activeTab == ConsoleTab.Caravan && caravanMode == CaravanSubMode.Forming) stagedCounts.Clear();
                selectedCaravanLord = cachedFormingLords.Count > 0 ? cachedFormingLords[0] : null;
            }
            if (cachedFormingLords.Count == 0 && caravanMode == CaravanSubMode.Forming)
            {
                caravanMode = CaravanSubMode.QuickForm;
            }

            cachedEligiblePawns.AddRange(SMCaravanDispatchEngine.CollectEligibleCaravanPawns(map));
            selectedQuickPawns.RemoveWhere(p => p == null || !cachedEligiblePawns.Contains(p));

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            cachedRevision = pool?.Revision ?? -1;
            cachedReservations = pool?.ReservationRevision ?? -1;
            if (pool != null && pool.HasActiveCore)
            {
                IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
                if (indexed != null)
                {
                    foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
                    {
                        List<Thing> list = kv.Value;
                        if (list == null) continue;
                        for (int i = 0; i < list.Count; i++)
                        {
                            Thing t = list[i];
                            if (t == null || t.Destroyed || t is Pawn || t is Corpse) continue;
                            if (!pool.IsStackUsable(t, null)) continue;
                            if (pool.AvailableToWithdraw(t, this) <= 0) continue;
                            cachedPoolStacks.Add(t);
                        }
                    }
                }
            }
            PruneStagedCounts(pool);
        }

        private void PruneStagedCounts(MapComponent_StoragePool pool)
        {
            if (stagedCounts.Count == 0) return;
            List<Thing> keys = new List<Thing>(stagedCounts.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                Thing t = keys[i];
                int avail = pool != null && pool.IsStackUsable(t, null) ? pool.AvailableToWithdraw(t, this) : 0;
                if (t == null || t.Destroyed || avail <= 0) stagedCounts.Remove(t);
                else if (stagedCounts[t] > avail) stagedCounts[t] = avail;
            }
        }

        protected override void DrawContents(Rect inRect)
        {
            if (map == null || !SMPodLoaderEngine.IsPoolReadyForLogistics(map, out MapComponent_StoragePool pool))
            {
                cachedRevision = -1;
                Text.Font = GameFont.Medium;
                Widgets.Label(inRect, "SM_PodLoaderNeedCore".Translate());
                Text.Font = GameFont.Small;
                return;
            }

            int frame = Time.frameCount;
            if (frame > lastDrawFrame + 1 || cachedRevision != pool.Revision || cachedReservations != pool.ReservationRevision ||
                (lastDrawFrame != frame && frame % 60 == 0))
                RefreshCaches();
            lastDrawFrame = frame;

            float y = inRect.y;
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(inRect.x, y, inRect.width - 36f, 32f), "SM_PodDialogTitle".Translate());
            Text.Font = GameFont.Small;
            y += 38f;

            Rect tabPodsRect = new Rect(inRect.x, y, 220f, 30f);
            Rect tabCaravanRect = new Rect(inRect.x + 228f, y, 220f, 30f);
            DrawTabButton(tabPodsRect, "SM_PodDialogTabPods".Translate(), activeTab == ConsoleTab.Pods, () => { activeTab = ConsoleTab.Pods; stagedCounts.Clear(); RefreshCaches(); });
            DrawTabButton(tabCaravanRect, "SM_PodDialogTabCaravan".Translate(), activeTab == ConsoleTab.Caravan, () => { activeTab = ConsoleTab.Caravan; stagedCounts.Clear(); RefreshCaches(); });
            y += 38f;

            Rect bodyRect = new Rect(inRect.x, y, inRect.width, inRect.yMax - y);
            if (activeTab == ConsoleTab.Pods) DrawPodsTab(bodyRect, pool);
            else DrawCaravanTab(bodyRect, pool);
        }

        private void DrawTabButton(Rect rect, string label, bool selected, Action onClick)
        {
            Color prev = GUI.color;
            GUI.color = selected ? new Color(0.55f, 0.88f, 1f) : Color.white;
            if (SMDialogControls.Choice(rect, label, selected) && !selected)
            {
                leftScroll = rightScroll = Vector2.zero;
                onClick?.Invoke();
            }
            GUI.color = prev;
        }

        private void DrawPodsTab(Rect rect, MapComponent_StoragePool pool)
        {
            float leftW = Mathf.Clamp(rect.width - 330f, 200f, 300f);
            Rect leftRect = new Rect(rect.x, rect.y, leftW, rect.height);
            Rect rightRect = new Rect(rect.x + leftW + 12f, rect.y, rect.width - leftW - 12f, rect.height);

            Widgets.DrawMenuSection(leftRect);
            Rect leftInner = leftRect.ContractedBy(8f);
            if (cachedTransporters.Count == 0)
            {
                Widgets.Label(leftInner, "SM_PodDialogNoTransporters".Translate());
            }
            else
            {
                Rect view = new Rect(0f, 0f, leftInner.width - 16f, cachedTransporters.Count * 54f);
                Widgets.BeginScrollView(leftInner, ref leftScroll, view);
                for (int i = 0; i < cachedTransporters.Count; i++)
                {
                    CompTransporter tr = cachedTransporters[i];
                    Rect row = new Rect(0f, i * 54f, view.width, 50f);
                    if (tr == selectedTransporter) Widgets.DrawHighlightSelected(row);
                    else if (Mouse.IsOver(row)) Widgets.DrawHighlight(row);

                    if (Widgets.ButtonInvisible(row) && selectedTransporter != tr)
                    {
                        selectedTransporter = tr;
                        stagedCounts.Clear();
                    }

                    string label = tr.parent?.LabelCap ?? "Pod";
                    string massStr = string.Format(CultureInfo.InvariantCulture, "{0:0.0} / {1:0.0} kg", tr.MassUsage, tr.MassCapacity);
                    Widgets.Label(new Rect(row.x + 6f, row.y + 4f, row.width - 12f, 22f), label);
                    Widgets.Label(new Rect(row.x + 6f, row.y + 25f, row.width - 12f, 20f), massStr);
                }
                Widgets.EndScrollView();
            }

            if (selectedTransporter == null) return;

            float curMass = selectedTransporter.MassUsage;
            float maxCap = selectedTransporter.MassCapacity;
            bool remValid = SMPodLoaderEngine.TryGetTransporterRemainingMass(selectedTransporter, map, out float effRem);
            ComputeStagedStats(out int stagedItems, out float stagedMass);
            bool overweight = !remValid ||
                              SMPodLoaderLogic.WouldExceedMassCapacity(0f, effRem, stagedMass, stagedItems > 0 ? 1 : 0) ||
                              SMPodLoaderLogic.WouldExceedMassCapacity(curMass, maxCap, stagedMass, stagedItems > 0 ? 1 : 0);

            float y = DrawMassHeader(rightRect, curMass, maxCap, stagedMass, overweight);
            bool wrap = rightRect.width < 471f;
            float footerHeight = wrap ? 72f : 36f;
            Rect listRect = new Rect(rightRect.x, y, rightRect.width, rightRect.yMax - y - footerHeight - 6f);
            DrawPoolItemPicker(listRect, pool, remValid ? Math.Max(0f, effRem - stagedMass) : 0f, remValid, selectedTransporter.Shuttle);

            Rect footer = new Rect(rightRect.x, rightRect.yMax - footerHeight, rightRect.width, footerHeight);
            float btnW = 165f;
            if (selectedTransporter.LoadingInProgressOrReadyToLaunch && selectedTransporter.AnythingLeftToLoad)
            {
                if (Widgets.ButtonText(new Rect(footer.x, footer.y, btnW, 32f), "SM_PodDialogFillManifestBtn".Translate()))
                {
                    CompTransporter target = selectedTransporter;
                    RefreshCaches();
                    if (target != null && cachedTransporters.Contains(target))
                    {
                        SMLoadOutcome res = SMPodLoaderEngine.AutoFillTransporterManifest(pool, this, target, fallbackCell, 64);
                        ShowLoadToast(res, target.parent?.LabelShort ?? "Pod");
                    }
                    stagedCounts.Clear();
                    RefreshCaches();
                }
            }

            if (Widgets.ButtonText(new Rect(footer.x + btnW + 8f, footer.y, 90f, 32f), "SM_PodDialogClearSelBtn".Translate()))
            {
                stagedCounts.Clear();
            }

            Rect loadBtn = new Rect(footer.xMax - 200f, footer.y + (wrap ? 36f : 0f), 200f, 32f);
            bool canExec = stagedItems > 0 && !overweight;
            Color prev = GUI.color;
            GUI.color = canExec ? new Color(0.55f, 0.95f, 0.65f) : Color.gray;
            if (Widgets.ButtonText(loadBtn, "SM_PodDialogDirectLoadBtn".Translate(stagedItems), active: canExec) && canExec)
            {
                CompTransporter target = selectedTransporter;
                List<KeyValuePair<Thing, int>> plan = BuildPlan();
                RefreshCaches();
                if (target != null && cachedTransporters.Contains(target))
                {
                    SMLoadOutcome res = SMPodLoaderEngine.DirectLoadToTransporter(pool, this, target, plan, fallbackCell);
                    ShowLoadToast(res, target.parent?.LabelShort ?? "Pod");
                }
                stagedCounts.Clear();
                RefreshCaches();
            }
            GUI.color = prev;
        }

        private float DrawMassHeader(Rect rect, float curMass, float maxCap, float stagedMass, bool overweight)
        {
            float y = rect.y;
            searchFilter = SMDialogControls.Search(new Rect(rect.x, y, rect.width, 26f), searchFilter, ref rightScroll);
            y += 32f;

            Rect barRect = new Rect(rect.x, y, rect.width, 24f);
            float fillPct = maxCap > 0.001f ? Mathf.Clamp01((curMass + stagedMass) / maxCap) : 1f;
            Widgets.FillableBar(barRect, fillPct, overweight ? BaseContent.BadTex : BarFillTex);
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(barRect, "SM_PodDialogMassBar".Translate(
                (curMass + stagedMass).ToString("0.0", CultureInfo.InvariantCulture),
                maxCap.ToString("0.0", CultureInfo.InvariantCulture),
                stagedMass.ToString("0.0", CultureInfo.InvariantCulture)));
            Text.Anchor = TextAnchor.UpperLeft;
            y += 28f;

            if (overweight)
            {
                Color prev = GUI.color;
                GUI.color = new Color(1f, 0.35f, 0.35f);
                Widgets.Label(new Rect(rect.x, y, rect.width, 22f), "SM_PodDialogOverweightWarn".Translate());
                GUI.color = prev;
                y += 24f;
            }
            return y;
        }

        private void SetStaged(Thing t, int count)
        {
            if (t == null || count <= 0) stagedCounts.Remove(t);
            else stagedCounts[t] = count;
        }

        private void ComputeStagedStats(out int totalItems, out float totalMassKg)
        {
            totalItems = 0;
            totalMassKg = 0f;
            List<SMMassBatchEntry> entries = new List<SMMassBatchEntry>(stagedCounts.Count);
            foreach (KeyValuePair<Thing, int> kv in stagedCounts)
            {
                if (kv.Key == null || kv.Key.Destroyed || kv.Value <= 0) continue;
                totalItems += kv.Value;
                entries.Add(new SMMassBatchEntry(SMPodLoaderLogic.GetRealThingUnitMass(kv.Key), kv.Value));
            }
            if (!SMPodLoaderLogic.TryComputeBatchTotalMass(entries, out totalMassKg))
            {
                totalMassKg = float.PositiveInfinity;
            }
        }

        private List<KeyValuePair<Thing, int>> BuildPlan()
        {
            List<KeyValuePair<Thing, int>> plan = new List<KeyValuePair<Thing, int>>(stagedCounts.Count);
            foreach (KeyValuePair<Thing, int> kv in stagedCounts)
            {
                if (kv.Key != null && !kv.Key.Destroyed && kv.Value > 0) plan.Add(kv);
            }
            return plan;
        }

        private static void ShowLoadToast(SMLoadOutcome res, string targetLabel)
        {
            if (res.ItemsLoaded > 0 && res.BlockedByMass == 0 && res.BlockedByOther == 0)
            {
                Messages.Message("SM_PodDialogDirectLoadedMsg".Translate(res.ItemsLoaded, res.MassLoadedKg.ToString("0.0", CultureInfo.InvariantCulture), targetLabel), MessageTypeDefOf.PositiveEvent, false);
            }
            else
            {
                Messages.Message("SM_PodDialogDirectBlockedMsg".Translate(res.ItemsLoaded), MessageTypeDefOf.RejectInput, false);
            }
        }

        private static void ShowCaravanToast(SMLoadOutcome res, int pawnCount, bool departed)
        {
            if (res.RollbackIncomplete)
            {
                Messages.Message("SM_CaravanRollbackIncomplete".Translate(), MessageTypeDefOf.RejectInput, false);
            }
            else if (res.RolledBack || (departed && !res.Dispatched))
            {
                Messages.Message("SM_CaravanDepartFailedMsg".Translate(), MessageTypeDefOf.RejectInput, false);
            }
            else if (res.Dispatched)
            {
                Messages.Message("SM_CaravanDepartedMsg".Translate(pawnCount, res.ItemsLoaded, res.MassLoadedKg.ToString("0.0", CultureInfo.InvariantCulture)), MessageTypeDefOf.PositiveEvent, false);
            }
            else if (res.ItemsLoaded > 0)
            {
                Messages.Message("SM_CaravanLoadedMsg".Translate(res.ItemsLoaded, res.MassLoadedKg.ToString("0.0", CultureInfo.InvariantCulture)), MessageTypeDefOf.PositiveEvent, false);
            }
            else
            {
                Messages.Message("SM_PodDialogDirectBlockedMsg".Translate(0), MessageTypeDefOf.RejectInput, false);
            }
        }
    }
}
