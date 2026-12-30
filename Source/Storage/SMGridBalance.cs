using System;
using System.Collections.Generic;
using Verse;

namespace StorageMechanism
{
    internal static class SMGridBalance
    {
        // Both sides opt into each item. A shared import ceiling and export floor
        // prevent a newly received shipment being exported by the next pass.
        internal static int Quota(long available, SMStockRule src, long stored, SMStockRule dst, int limit)
        {
            if (src == null || dst == null || !src.send || !dst.receive || src.item != dst.item ||
                string.IsNullOrEmpty(src.item) || src.target < 1 || dst.target < 1 || limit < 1 ||
                available <= src.target || stored < 0 || stored >= dst.target) return 0;
            return (int)Math.Min(limit, Math.Min(available - src.target, dst.target - stored));
        }

        internal static Thing Pick(MapComponent_StoragePool pool, ThingDef def, MapComponent_StoragePool dest, out int avail)
        {
            avail = 0;
            var stacks = pool?.GetStacksOfDef(def);
            if (stacks == null) return null;
            foreach (Thing t in stacks)
            {
                if (!pool.IsStackUsable(t, null) || SMThingLedgerItemOps.IsUniqueInstance(t)) continue;
                int free = pool.AvailableToWithdraw(t);
                if (free <= 0) continue;
                int capacity = dest == null ? t.stackCount : dest.ComputeAcceptableCount(t);
                int transferable = SMGlobalGridLogic.ComputeTransferCount(free, free, t.stackCount, capacity, false);
                if (transferable <= 0) continue;
                avail = transferable;
                return t;
            }
            return null;
        }

        internal static long Free(MapComponent_StoragePool pool, ThingDef def, long stop = long.MaxValue)
        {
            var stacks = pool?.GetStacksOfDef(def);
            long free = 0;
            if (stacks != null)
                foreach (Thing t in stacks)
                {
                    if (!pool.IsStackUsable(t, null) || SMThingLedgerItemOps.IsUniqueInstance(t)) continue;
                    free += pool.AvailableToWithdraw(t);
                    if (free >= stop) break;
                }
            return free;
        }
        internal sealed class SMGridPreviewRow
        {
            public string DestLabel;
            public string SourceLabel;
            public string ItemLabel;
            public int Deficit;
            public int Transferable;
            public string StatusKey;
        }

        // Pure read-only dry-run of automatic cross-map transfers (zero inventory mutation).
        internal static List<SMGridPreviewRow> PreviewTransfers(WorldComponent_SMGlobalGrid grid)
        {
            var rows = new List<SMGridPreviewRow>();
            if (grid == null) return rows;
            var nodes = new List<SMGridNodeSnapshot>();
            grid.CollectNodeSnapshots(nodes);
            foreach (var dst in nodes)
            {
                if (dst?.Pool == null) continue;
                foreach (var wanted in dst.Pool.Logistics.rules)
                {
                    if (!wanted.receive) continue;
                    ThingDef def = wanted.Def;
                    if (!WorldComponent_SMGlobalGrid.IsValidSupplyCrateDef(def)) continue;
                    long stored = dst.Pool.GetTotalCount(def);
                    int deficit = SMCapacityMath.ClampToInt(Math.Max(0L, wanted.target - stored));
                    if (deficit <= 0) continue;
                    string reason = !dst.IsLinked ? "SM_PreviewDestOffline"
                        : !dst.Pool.Logistics.autoBalance ? "SM_PreviewAutoOff"
                        : dst.Pool.Ops.EvacActive ? "SM_PreviewEvacActive"
                        : !dst.Facts.HasAcceptingUnits ? "SM_PreviewDestFull" : null;
                    if (reason != null)
                    {
                        rows.Add(new SMGridPreviewRow { DestLabel = dst.MapLabel, SourceLabel = "—", ItemLabel = def.LabelCap, Deficit = deficit, Transferable = 0, StatusKey = reason });
                        continue;
                    }
                    int bestSend = 0;
                    string bestSrc = "—";
                    string blockKey = "SM_PreviewNoDonor";
                    foreach (var src in nodes)
                    {
                        if (src == dst || src?.Pool == null) continue;
                        var offer = src.Pool.Logistics.rules.Find(r => r.item == wanted.item && r.send);
                        if (offer == null) continue;
                        string reasonForSource = !src.IsLinked || !src.Pool.Logistics.autoBalance ? "SM_PreviewDonorOffline"
                            : src.Pool.ReadinessMode != SMReadinessMode.Normal || !src.Pool.AllowsAutoWithdraw ? "SM_PreviewDonorReadiness"
                            : src.Pool.Ops.EvacActive ? "SM_PreviewEvacActive" : null;
                        if (reasonForSource != null)
                        {
                            if (bestSend == 0) { bestSrc = src.MapLabel; blockKey = reasonForSource; }
                            continue;
                        }
                        long avail = Free(src.Pool, def, (long)offer.target + def.stackLimit);
                        int ask = Quota(avail, offer, stored, wanted, def.stackLimit);
                        if (ask > 0) ask = Math.Min(ask, src.Pool.Surplus(def));
                        if (ask <= 0 || Pick(src.Pool, def, dst.Pool, out int free) == null)
                        {
                            if (bestSend == 0)
                            {
                                bestSrc = src.MapLabel;
                                blockKey = ask <= 0 ? "SM_PreviewDonorReserve" : "SM_PreviewDestBlocked";
                            }
                            continue;
                        }
                        int can = Math.Min(free, ask);
                        if (can > bestSend) { bestSend = can; bestSrc = src.MapLabel; blockKey = "SM_PreviewReady"; }
                    }
                    rows.Add(new SMGridPreviewRow { DestLabel = dst.MapLabel, SourceLabel = bestSrc, ItemLabel = def.LabelCap, Deficit = deficit, Transferable = bestSend, StatusKey = blockKey });
                }
            }
            return rows;
        }
    }

    public sealed partial class WorldComponent_SMGlobalGrid
    {
        private int balanceCursor;
        private int donorCursor;
        private readonly List<SMGridNodeSnapshot> balanceNodes = new List<SMGridNodeSnapshot>();
        private readonly List<(SMGridNodeSnapshot node, SMStockRule rule)> requests =
            new List<(SMGridNodeSnapshot, SMStockRule)>();

        internal void TickBalance()
        {
            if (!globalGridEnabled || transferInProgress || Find.TickManager == null ||
                Find.TickManager.TicksGame % 600 != 0 || Find.Maps == null || Find.Maps.Count < 2) return;
            int enabled = 0;
            foreach (Map m in Find.Maps)
                if (m != null && !m.Disposed && MapComponent_StoragePool.Get(m)?.Logistics.autoBalance == true) enabled++;
            if (enabled < 2) return;
            try
            {
                CollectNodeSnapshots(balanceNodes);
                foreach (var node in balanceNodes)
                {
                    if (node.Pool.Ops.EvacActive || !node.IsLinked || !node.Pool.Logistics.autoBalance || !node.Facts.HasAcceptingUnits) continue;
                    foreach (var rule in node.Pool.Logistics.rules)
                        if (rule.receive) requests.Add((node, rule));
                }
                // Cap work per pass and advance the cursor even on a blocked request.
                int budget = Math.Min(8, requests.Count), deliveries = 0;
                while (budget-- > 0 && deliveries < 3)
                {
                    if (balanceCursor >= requests.Count) balanceCursor = 0;
                    var request = requests[balanceCursor++];
                    if (SupplyOne(request.node, request.rule)) deliveries++;
                }
            }
            finally
            {
                requests.Clear();
                balanceNodes.Clear();
            }
        }

        private bool SupplyOne(SMGridNodeSnapshot dst, SMStockRule wanted)
        {
            ThingDef def = wanted.Def;
            if (!IsValidSupplyCrateDef(def)) return false;
            // Count physical goods, including reservations, on the receiving end.
            long stored = dst.Pool.GetTotalCount(def);
            if (stored >= wanted.target) return false;
            for (int i = 0; i < balanceNodes.Count; i++)
            {
                if (donorCursor >= balanceNodes.Count) donorCursor = 0;
                var src = balanceNodes[donorCursor++];
                if (src.Pool.Ops.EvacActive || src == dst || !src.IsLinked || !src.Pool.Logistics.autoBalance || !src.Pool.AllowsAutoWithdraw ||
                    src.Pool.ReadinessMode != SMReadinessMode.Normal) continue;
                var offer = src.Pool.Logistics.rules.Find(r => r.item == wanted.item && r.send);
                if (offer == null) continue;
                long available = SMGridBalance.Free(src.Pool, def, (long)offer.target + def.stackLimit);
                int ask = SMGridBalance.Quota(available, offer, stored, wanted, def.stackLimit);
                if (ask > 0) ask = Math.Min(ask, src.Pool.Surplus(def));
                if (ask < 1) continue;
                Thing stack = SMGridBalance.Pick(src.Pool, def, dst.Pool, out int free);
                if (stack == null) continue;
                var result = TryTransferStack(src.Map, dst.Map, stack, Math.Min(free, ask));
                if (result.TransferredCount > 0 || result.RescuedCount > 0) return true;
            }
            return false;
        }
    }
}
