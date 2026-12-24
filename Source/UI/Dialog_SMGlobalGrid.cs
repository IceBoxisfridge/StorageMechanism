using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // S30 Stage IV Cross-Map Global Grid Panel:
    // Displays loaded colony/gravship grid nodes, link toggles, and federated remote inventory
    // with one-click D0 atomic cross-map pull (zero cross-map double-counting).
    public sealed class Dialog_SMGlobalGrid : SMScrollableWindow
    {
        private sealed class RemoteItemRow
        {
            public Map SourceMap;
            public string SourceMapLabel;
            public Thing Representative;
            public ThingDef Def;
            public bool IsUnique;
            public string Label;
            public long AvailableCount;
            public int StackLimit;
            public readonly List<Thing> Stacks = new List<Thing>(4);
        }

        private readonly Map localMap;
        private readonly List<SMGridNodeSnapshot> nodes = new List<SMGridNodeSnapshot>(8);
        private readonly List<RemoteItemRow> remoteRows = new List<RemoteItemRow>(32);

        private string searchText = string.Empty;
        private string cachedSearch = null;
        private int filterMapId = -1;
        private int cachedFilterMapId = -2;
        private long cachedGridRev = -1;
        private long cachedPoolRevHash = -1;
        private int lastRefreshTick = -1000;
        private Vector2 nodeScroll;
        private Vector2 itemScroll;

        private static readonly Color BgPanel = new Color(0.08f, 0.10f, 0.12f, 0.92f);
        private static readonly Color BorderCol = new Color(0.28f, 0.34f, 0.40f, 0.90f);
        private static readonly Color RowAlt = new Color(1f, 1f, 1f, 0.04f);
        private static readonly Color RowSel = new Color(0.22f, 0.68f, 0.72f, 0.18f);
        private static readonly Color ColOnline = new Color(0.36f, 0.84f, 0.48f);
        private static readonly Color ColWarn = new Color(0.95f, 0.72f, 0.24f);
        private static readonly Color ColOffline = new Color(0.95f, 0.36f, 0.34f);
        private static readonly Color ColMuted = new Color(0.65f, 0.68f, 0.72f);

        public override Vector2 InitialSize => new Vector2(860f, 620f);

        public Dialog_SMGlobalGrid(Map localMap)
        {
            this.localMap = localMap;
            doCloseX = true;
            doCloseButton = true;
            draggable = true;
            resizeable = true;
            absorbInputAroundWindow = false;
        }

        public static Command_Action CreateOpenGridGizmo(Map map)
        {
            return new Command_Action
            {
                defaultLabel = "SM_GlobalGridGizmoLabel".Translate(),
                defaultDesc = "SM_GlobalGridGizmoDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_Singularity", false) ?? BaseContent.BadTex,
                action = delegate
                {
                    if (map != null) Find.WindowStack.Add(new Dialog_SMGlobalGrid(map));
                }
            };
        }

        protected override void DrawContents(Rect inRect)
        {
            WorldComponent_SMGlobalGrid grid = WorldComponent_SMGlobalGrid.Get();
            MapComponent_StoragePool localPool = MapComponent_StoragePool.Get(localMap);
            if (grid == null || localPool == null || localMap == null || localMap.Disposed)
            {
                Close();
                return;
            }

            RefreshIfNeeded(grid, force: false);

            float y = inRect.y;
            SMGridOfflineReason localStatus = grid.GetMapLinkStatus(localMap);
            bool localLinked = localStatus == SMGridOfflineReason.None;

            // Header
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(inRect.x, y, inRect.width - 220f, 32f), "SM_GlobalGridTitle".Translate());
            Text.Font = GameFont.Small;

            string badge = localLinked ? "SM_GlobalGridStatusOnline".Translate() : "SM_GlobalGridStatusOffline".Translate();
            DrawColoredLabel(new Rect(inRect.xMax - 210f, y + 4f, 180f, 24f), badge, localLinked ? ColOnline : ColOffline, TextAnchor.MiddleRight);
            y += 36f;

            // Toggles row
            bool worldOn = grid.GlobalGridEnabled;
            Widgets.CheckboxLabeled(new Rect(inRect.x, y, 250f, 24f), "SM_GlobalGridWorldToggle".Translate(), ref worldOn);
            if (worldOn != grid.GlobalGridEnabled)
            {
                grid.SetGlobalGridEnabled(worldOn);
                RefreshIfNeeded(grid, force: true);
            }

            bool mapOn = localPool.GlobalGridMapEnabled;
            Widgets.CheckboxLabeled(new Rect(inRect.x + 266f, y, 250f, 24f), "SM_GlobalGridMapToggle".Translate(), ref mapOn);
            if (mapOn != localPool.GlobalGridMapEnabled)
            {
                localPool.SetGlobalGridMapEnabled(mapOn);
                RefreshIfNeeded(grid, force: true);
            }

            DrawLinkedSummary(new Rect(inRect.x + 526f, y, inRect.width - 526f, 24f), grid);
            y += 28f;

            // Offline reason banner if not linked
            if (!localLinked)
            {
                Rect banner = new Rect(inRect.x, y, inRect.width, 28f);
                Widgets.DrawBoxSolid(banner, new Color(0.32f, 0.14f, 0.12f, 0.85f));
                DrawColoredLabel(banner.ContractedBy(6f, 2f), "SM_GlobalGridOfflineBanner".Translate(FormatOfflineReason(localStatus)), ColWarn, TextAnchor.MiddleLeft);
                y += 34f;
            }

            // Section 1: Grid Nodes Overview
            Widgets.Label(new Rect(inRect.x, y, inRect.width, 22f), "SM_GlobalGridNodesHeader".Translate(nodes.Count));
            y += 24f;

            Rect nodesRect = new Rect(inRect.x, y, inRect.width, 122f);
            DrawNodesPanel(nodesRect, grid);
            y += 130f;

            // Section 2: Remote Federated Inventory
            float searchH = 28f;
            Widgets.Label(new Rect(inRect.x, y + 3f, 70f, 24f), "SM_GlobalGridSearch".Translate());
            searchText = SMDialogControls.Search(new Rect(inRect.x + 72f, y, 240f, searchH), searchText, ref itemScroll);

            if (Widgets.ButtonText(new Rect(inRect.x + 320f, y, 132f, searchH), "SM_GlobalGridAllRemoteBtn".Translate()))
            {
                itemScroll = Vector2.zero;
                filterMapId = -1;
                RefreshIfNeeded(grid, force: true);
            }
            if (Widgets.ButtonText(new Rect(inRect.xMax - 110f, y, 110f, searchH), "SM_GlobalGridRefreshBtn".Translate()))
            {
                RefreshIfNeeded(grid, force: true);
            }
            y += 34f;

            float listHeight = Math.Max(120f, inRect.yMax - y - 44f);
            DrawRemoteItemsPanel(new Rect(inRect.x, y, inRect.width, listHeight), grid, localLinked);
        }

        private void DrawLinkedSummary(Rect rect, WorldComponent_SMGlobalGrid grid)
        {
            List<SMGridNodeFacts> facts = new List<SMGridNodeFacts>(nodes.Count);
            for (int i = 0; i < nodes.Count; i++) facts.Add(nodes[i].Facts);
            SMGlobalGridLogic.AggregateLinkedTotals(
                facts,
                WorldComponent_SMGlobalGrid.IsTier4Researched(),
                grid.GlobalGridEnabled,
                WorldComponent_SMGlobalGrid.IsGravshipInTransit(),
                out int linkedCount,
                out long usedSlots,
                out long totalSlots);

            string text = "SM_GlobalGridSummary".Translate(linkedCount, SMFormat.Compact(usedSlots), totalSlots == long.MaxValue ? "∞" : SMFormat.Compact(totalSlots));
            DrawColoredLabel(rect, text, ColMuted, TextAnchor.MiddleRight);
        }

        private void DrawNodesPanel(Rect rect, WorldComponent_SMGlobalGrid grid)
        {
            Widgets.DrawBoxSolid(rect, BgPanel);
            GUI.color = BorderCol;
            Widgets.DrawBox(rect, 1);
            GUI.color = Color.white;

            Rect inner = rect.ContractedBy(4f);
            float rowH = 26f;
            Rect view = new Rect(0f, 0f, inner.width - 16f, Math.Max(inner.height, nodes.Count * rowH));
            Widgets.BeginScrollView(inner, ref nodeScroll, view);
            for (int i = 0; i < nodes.Count; i++)
            {
                SMGridNodeSnapshot n = nodes[i];
                Rect row = new Rect(0f, i * rowH, view.width, rowH);
                bool isLocal = n.Map == localMap;
                bool isFiltered = filterMapId == n.Facts.MapId;
                if (isFiltered) Widgets.DrawBoxSolid(row, RowSel);
                else if (i % 2 == 1) Widgets.DrawBoxSolid(row, RowAlt);
                Widgets.DrawHighlightIfMouseover(row);
                if (!isLocal && Widgets.ButtonInvisible(row))
                {
                    itemScroll = Vector2.zero;
                    filterMapId = isFiltered ? -1 : n.Facts.MapId;
                    RefreshIfNeeded(grid, force: true);
                }

                string name = isLocal ? "SM_GlobalGridLocalTag".Translate(n.MapLabel).ToString() : n.MapLabel;
                string role = FormatRole(n.Role);
                string status = n.IsLinked ? "SM_GlobalGridNodeLinked".Translate().ToString() : FormatOfflineReason(n.LinkStatus);
                string slots = SMFormat.Exact(n.Facts.UsedSlots) + " / " + SMFormat.Capacity(n.Facts.TotalSlots, n.Facts.TotalSlots == long.MaxValue);

                DrawColoredLabel(new Rect(6f, row.y, 240f, rowH), name, isLocal ? ColOnline : Color.white, TextAnchor.MiddleLeft);
                DrawColoredLabel(new Rect(250f, row.y, 130f, rowH), role, ColMuted, TextAnchor.MiddleLeft);
                DrawColoredLabel(new Rect(384f, row.y, 220f, rowH), status, n.IsLinked ? ColOnline : ColOffline, TextAnchor.MiddleLeft);
                DrawColoredLabel(new Rect(608f, row.y, view.width - 614f, rowH), slots, Color.white, TextAnchor.MiddleRight);
            }
            Widgets.EndScrollView();
        }

        private void DrawRemoteItemsPanel(Rect rect, WorldComponent_SMGlobalGrid grid, bool localLinked)
        {
            Widgets.DrawBoxSolid(rect, BgPanel);
            GUI.color = BorderCol;
            Widgets.DrawBox(rect, 1);
            GUI.color = Color.white;

            Rect inner = rect.ContractedBy(4f);
            if (!localLinked || remoteRows.Count == 0)
            {
                DrawColoredLabel(inner, (localLinked && !string.IsNullOrWhiteSpace(searchText) ? "SM_NoMatches" : "SM_GlobalGridNoRemoteItems").Translate(), ColMuted, TextAnchor.MiddleCenter);
                return;
            }

            float rowH = 32f;
            Rect view = new Rect(0f, 0f, inner.width - 16f, remoteRows.Count * rowH);
            Widgets.BeginScrollView(inner, ref itemScroll, view);
            for (int i = 0; i < remoteRows.Count; i++)
            {
                RemoteItemRow r = remoteRows[i];
                Rect row = new Rect(0f, i * rowH, view.width, rowH);
                if (i % 2 == 1) Widgets.DrawBoxSolid(row, RowAlt);
                Widgets.DrawHighlightIfMouseover(row);

                if (r.Representative != null && !r.Representative.Destroyed)
                {
                    Widgets.ThingIcon(new Rect(4f, row.y + 4f, 24f, 24f), r.Representative);
                }
                DrawColoredLabel(new Rect(34f, row.y, 270f, rowH), r.Label, Color.white, TextAnchor.MiddleLeft);
                DrawColoredLabel(new Rect(308f, row.y, 160f, rowH), r.SourceMapLabel, ColMuted, TextAnchor.MiddleLeft);
                DrawColoredLabel(new Rect(472f, row.y, 90f, rowH), "x" + SMFormat.Exact(r.AvailableCount), Color.white, TextAnchor.MiddleRight);

                float bx = view.width - 210f;
                if (r.IsUnique)
                {
                    if (DrawPullButton(new Rect(bx + 130f, row.y + 3f, 76f, 26f), "SM_GlobalGridPullOneBtn".Translate(), localLinked)) ExecutePull(grid, r, 1);
                }
                else
                {
                    if (DrawPullButton(new Rect(bx, row.y + 3f, 56f, 26f), "SM_GlobalGridPull1Btn".Translate(), localLinked)) ExecutePull(grid, r, 1);
                    int stackAmt = (int)Math.Min(r.AvailableCount, Math.Max(1, r.StackLimit));
                    if (DrawPullButton(new Rect(bx + 62f, row.y + 3f, 72f, 26f), "SM_GlobalGridPullStackBtn".Translate(stackAmt), localLinked)) ExecutePull(grid, r, stackAmt);
                    int allAmt = SMCapacityMath.ClampToInt(r.AvailableCount);
                    if (DrawPullButton(new Rect(bx + 140f, row.y + 3f, 66f, 26f), "SM_GlobalGridPullAllBtn".Translate(), localLinked)) ExecutePull(grid, r, allAmt);
                }
            }
            Widgets.EndScrollView();
        }

        private void ExecutePull(WorldComponent_SMGlobalGrid grid, RemoteItemRow row, int count)
        {
            SMGridTransferResult res;
            if (row.IsUnique)
            {
                res = grid.TryTransferStack(row.SourceMap, localMap, row.Representative, row.Representative != null ? row.Representative.stackCount : 1);
            }
            else
            {
                res = new SMGridTransferResult { RequestedCount = count };
                int remaining = count;
                SMGridTransferStatus lastFail = SMGridTransferStatus.NothingAvailable;
                for (int i = 0; i < row.Stacks.Count && remaining > 0; i++)
                {
                    Thing s = row.Stacks[i];
                    if (s == null || s.Destroyed || SMThingLedgerItemOps.IsUniqueInstance(s)) continue;
                    SMGridTransferResult step = grid.TryTransferStack(row.SourceMap, localMap, s, remaining);
                    if (step.TransferredCount > 0)
                    {
                        res.TransferredCount += step.TransferredCount;
                        remaining -= step.TransferredCount;
                    }
                    res.ReturnedToSourceCount += step.ReturnedToSourceCount;
                    res.RescuedCount += step.RescuedCount;
                    if (!step.Succeeded) { lastFail = step.Status; res.OfflineReason = step.OfflineReason; }
                }
                res.Status = res.TransferredCount >= count
                    ? SMGridTransferStatus.Success
                    : (res.TransferredCount > 0 ? SMGridTransferStatus.PartialSuccess : lastFail);
            }

            if (res.Succeeded)
            {
                Messages.Message("SM_GlobalGridPullSuccessMsg".Translate(SMFormat.Exact(res.TransferredCount), row.Label, row.SourceMapLabel), MessageTypeDefOf.PositiveEvent, false);
            }
            else if (res.Status == SMGridTransferStatus.DestFull)
            {
                Messages.Message("SM_GlobalGridPullDestFullMsg".Translate(), MessageTypeDefOf.RejectInput, false);
            }
            else if (res.Status == SMGridTransferStatus.GridOffline)
            {
                Messages.Message("SM_GlobalGridOfflineBanner".Translate(FormatOfflineReason(res.OfflineReason)), MessageTypeDefOf.RejectInput, false);
            }
            else
            {
                Messages.Message("SM_GlobalGridPullFailedMsg".Translate(res.Status.ToString()), MessageTypeDefOf.RejectInput, false);
            }
            RefreshIfNeeded(grid, force: true);
        }

        private static bool DrawPullButton(Rect rect, string label, bool enabled)
        {
            if (!enabled)
            {
                Color prev = GUI.color;
                GUI.color = new Color(0.5f, 0.5f, 0.5f, 0.6f);
                Widgets.ButtonText(rect, label, active: false);
                GUI.color = prev;
                return false;
            }
            return Widgets.ButtonText(rect, label);
        }

        private static long ComputeAllPoolRevHash()
        {
            long hash = 17L;
            List<Map> maps = Find.Maps;
            if (maps == null) return hash;
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m == null || m.Disposed) continue;
                MapComponent_StoragePool p = MapComponent_StoragePool.Get(m);
                if (p == null) continue;
                unchecked
                {
                    hash = hash * 31L + p.Revision;
                    hash = hash * 31L + p.ReservationRevision;
                    hash = hash * 31L + (int)p.ReadinessMode;
                }
            }
            return hash;
        }

        private void RefreshIfNeeded(WorldComponent_SMGlobalGrid grid, bool force)
        {
            // Isolation check runs BEFORE cache hit so disconnecting/EmergencySilent immediately clears remote view.
            bool localLinkedNow = grid.GetMapLinkStatus(localMap) == SMGridOfflineReason.None;
            if (!localLinkedNow && remoteRows.Count > 0)
            {
                remoteRows.Clear();
            }

            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            bool periodic = now < lastRefreshTick || (now - lastRefreshTick >= 60);
            long poolRevHash = ComputeAllPoolRevHash();
            if (!force && !periodic && cachedGridRev == grid.GridRevision && cachedPoolRevHash == poolRevHash && cachedSearch == searchText && cachedFilterMapId == filterMapId)
            {
                return;
            }

            cachedGridRev = grid.GridRevision;
            cachedPoolRevHash = poolRevHash;
            cachedSearch = searchText;
            cachedFilterMapId = filterMapId;
            lastRefreshTick = now;

            grid.CollectNodeSnapshots(nodes);
            remoteRows.Clear();

            if (!localLinkedNow)
            {
                return;
            }

            string needle = string.IsNullOrWhiteSpace(searchText) ? null : searchText.Trim().ToLowerInvariant();
            for (int i = 0; i < nodes.Count; i++)
            {
                SMGridNodeSnapshot n = nodes[i];
                if (!n.IsLinked || n.Map == localMap || n.Pool == null) continue;
                if (filterMapId >= 0 && n.Facts.MapId != filterMapId) continue;

                List<RemoteItemRow> mapStackableRows = new List<RemoteItemRow>(16);
                IReadOnlyDictionary<ThingDef, List<Thing>> indexed = n.Pool.GetIndexedStacks();
                foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
                {
                    ThingDef def = kv.Key;
                    List<Thing> bucket = kv.Value;
                    if (def == null || bucket == null) continue;
                    for (int j = 0; j < bucket.Count; j++)
                    {
                        Thing s = bucket[j];
                        if (s == null || s.Destroyed || s.stackCount <= 0 || !n.Pool.IsStackUsable(s, null)) continue;
                        int avail = n.Pool.AvailableToWithdraw(s, null);
                        if (avail <= 0) continue;

                        bool unique = SMThingLedgerItemOps.IsUniqueInstance(s);
                        if (unique)
                        {
                            if (avail != s.stackCount) continue;
                            string lbl = s.LabelCap;
                            if (needle != null && (lbl + " " + def.defName).ToLowerInvariant().IndexOf(needle, StringComparison.Ordinal) < 0) continue;
                            RemoteItemRow uRow = new RemoteItemRow
                            {
                                SourceMap = n.Map,
                                SourceMapLabel = n.MapLabel,
                                Representative = s,
                                Def = def,
                                IsUnique = true,
                                Label = lbl,
                                AvailableCount = avail,
                                StackLimit = 1
                            };
                            uRow.Stacks.Add(s);
                            remoteRows.Add(uRow);
                        }
                        else
                        {
                            RemoteItemRow match = null;
                            for (int r = 0; r < mapStackableRows.Count; r++)
                            {
                                RemoteItemRow cand = mapStackableRows[r];
                                if (cand.Def == def && cand.Representative != null && cand.Representative.CanStackWith(s))
                                {
                                    match = cand;
                                    break;
                                }
                            }
                            if (match == null)
                            {
                                string lbl = s.LabelCapNoCount;
                                if (needle != null && (lbl + " " + def.defName).ToLowerInvariant().IndexOf(needle, StringComparison.Ordinal) < 0) continue;
                                match = new RemoteItemRow
                                {
                                    SourceMap = n.Map,
                                    SourceMapLabel = n.MapLabel,
                                    Representative = s,
                                    Def = def,
                                    IsUnique = false,
                                    Label = lbl,
                                    StackLimit = def.stackLimit > 0 ? def.stackLimit : 75
                                };
                                mapStackableRows.Add(match);
                                remoteRows.Add(match);
                            }
                            match.Stacks.Add(s);
                            match.AvailableCount = SMCapacityMath.SafeAdd(match.AvailableCount, avail);
                        }
                    }
                }
            }

            remoteRows.Sort((a, b) =>
            {
                int cmp = b.AvailableCount.CompareTo(a.AvailableCount);
                return cmp != 0 ? cmp : string.Compare(a.Label, b.Label, StringComparison.CurrentCultureIgnoreCase);
            });
        }

        private static void DrawColoredLabel(Rect rect, string text, Color color, TextAnchor anchor)
        {
            TextAnchor prevA = Text.Anchor;
            Color prevC = GUI.color;
            Text.Anchor = anchor;
            GUI.color = color;
            SMDialogControls.Label(rect, text);
            GUI.color = prevC;
            Text.Anchor = prevA;
        }

        private static string FormatRole(SMGridNodeRole role)
        {
            if (role == SMGridNodeRole.SingularityHub) return "SM_GlobalGridRoleHub".Translate();
            if (role == SMGridNodeRole.ShipRelay) return "SM_GlobalGridRoleRelay".Translate();
            return "SM_GlobalGridRoleNone".Translate();
        }

        public static string FormatOfflineReasonPublic(SMGridOfflineReason reason) => FormatOfflineReason(reason);

        private static string FormatOfflineReason(SMGridOfflineReason reason)
        {
            switch (reason)
            {
                case SMGridOfflineReason.Tier4NotResearched: return "SM_GlobalGridReasonNoTier4".Translate();
                case SMGridOfflineReason.GlobalDisabled: return "SM_GlobalGridReasonGlobalOff".Translate();
                case SMGridOfflineReason.NoActiveHubCore: return "SM_GlobalGridReasonNoHub".Translate();
                case SMGridOfflineReason.GravshipInTransit: return "SM_GlobalGridReasonTransit".Translate();
                case SMGridOfflineReason.MapLinkDisabled: return "SM_GlobalGridReasonMapOff".Translate();
                case SMGridOfflineReason.MapNoGridCore: return "SM_GlobalGridReasonNoCore".Translate();
                case SMGridOfflineReason.MapEmergencySilent: return "SM_GlobalGridReasonSilent".Translate();
                case SMGridOfflineReason.MapUnloaded: return "SM_GlobalGridReasonUnloaded".Translate();
                default: return string.Empty;
            }
        }
    }
}
