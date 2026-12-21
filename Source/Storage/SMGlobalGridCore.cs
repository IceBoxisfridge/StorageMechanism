using System;
using System.Collections.Generic;

namespace StorageMechanism
{
    public enum SMGridNodeRole
    {
        None = 0,
        ShipRelay = 1,
        SingularityHub = 2
    }

    public enum SMGridOfflineReason
    {
        None = 0,
        Tier4NotResearched = 1,
        GlobalDisabled = 2,
        NoActiveHubCore = 3,
        GravshipInTransit = 4,
        MapUnloaded = 5,
        MapLinkDisabled = 6,
        MapNoGridCore = 7,
        MapEmergencySilent = 8
    }

    public enum SMGridTransferStatus
    {
        Success = 0,
        PartialSuccess = 1,
        GridOffline = 2,
        SameMap = 3,
        InvalidSource = 4,
        InvalidDestination = 5,
        DestFull = 6,
        NothingAvailable = 7,
        ReentrantBlocked = 8,
        RolledBack = 9
    }

    public struct SMGridNodeFacts
    {
        public int MapId;
        public bool MapLoaded;
        public bool MapLinkEnabled;
        public bool HasActiveHubCore;
        public bool HasActiveShipCore;
        public bool IsEmergencySilent;
        public bool HasAcceptingUnits;
        public long UsedSlots;
        public long TotalSlots;
        public int ActiveUnitCount;
    }

    public struct SMGridTransferResult
    {
        public SMGridTransferStatus Status;
        public SMGridOfflineReason OfflineReason;
        public int RequestedCount;
        public int TransferredCount;
        public int ReturnedToSourceCount;
        public int RescuedCount;

        public bool Succeeded => Status == SMGridTransferStatus.Success || Status == SMGridTransferStatus.PartialSuccess;
    }

    // Pure, runtime-free eligibility & routing logic for S30 Tier IV cross-map grid.
    public static class SMGlobalGridLogic
    {
        public const int HubCoreRequiredTier = 4;

        public static SMGridNodeRole ClassifyRole(bool hasActiveHubCore, bool hasActiveShipCore)
        {
            if (hasActiveHubCore) return SMGridNodeRole.SingularityHub;
            if (hasActiveShipCore) return SMGridNodeRole.ShipRelay;
            return SMGridNodeRole.None;
        }

        public static SMGridOfflineReason EvaluateWorldGrid(
            bool tier4Researched,
            bool globalGridEnabled,
            bool gravshipInTransit,
            int activeLinkedHubCount)
        {
            if (!tier4Researched) return SMGridOfflineReason.Tier4NotResearched;
            if (!globalGridEnabled) return SMGridOfflineReason.GlobalDisabled;
            if (gravshipInTransit) return SMGridOfflineReason.GravshipInTransit;
            if (activeLinkedHubCount <= 0) return SMGridOfflineReason.NoActiveHubCore;
            return SMGridOfflineReason.None;
        }

        public static bool IsHubAnchor(SMGridNodeFacts node)
        {
            return node.MapLoaded &&
                   node.MapLinkEnabled &&
                   node.HasActiveHubCore &&
                   !node.IsEmergencySilent;
        }

        public static SMGridOfflineReason EvaluateNodeLink(
            SMGridNodeFacts node,
            bool tier4Researched,
            bool globalGridEnabled,
            bool gravshipInTransit,
            int activeLinkedHubCount)
        {
            SMGridOfflineReason worldReason = EvaluateWorldGrid(
                tier4Researched, globalGridEnabled, gravshipInTransit, activeLinkedHubCount);
            if (worldReason != SMGridOfflineReason.None) return worldReason;
            if (!node.MapLoaded) return SMGridOfflineReason.MapUnloaded;
            if (!node.MapLinkEnabled) return SMGridOfflineReason.MapLinkDisabled;
            if (node.IsEmergencySilent) return SMGridOfflineReason.MapEmergencySilent;
            if (ClassifyRole(node.HasActiveHubCore, node.HasActiveShipCore) == SMGridNodeRole.None)
            {
                return SMGridOfflineReason.MapNoGridCore;
            }
            return SMGridOfflineReason.None;
        }

        public static int CountActiveHubAnchors(IReadOnlyList<SMGridNodeFacts> nodes)
        {
            if (nodes == null || nodes.Count == 0) return 0;
            HashSet<int> seen = new HashSet<int>();
            int hubs = 0;
            for (int i = 0; i < nodes.Count; i++)
            {
                SMGridNodeFacts n = nodes[i];
                if (!seen.Add(n.MapId)) continue;
                if (IsHubAnchor(n)) hubs++;
            }
            return hubs;
        }

        public static int ComputeTransferCount(int requested, int available, int stackCount, int destAcceptable, bool isUniqueInstance)
        {
            if (requested <= 0 || available <= 0 || stackCount <= 0 || destAcceptable <= 0) return 0;
            if (isUniqueInstance)
            {
                return (available == stackCount && requested >= stackCount && destAcceptable >= stackCount) ? stackCount : 0;
            }
            int availClamped = available < stackCount ? available : stackCount;
            int want = requested < availClamped ? requested : availClamped;
            return want < destAcceptable ? want : destAcceptable;
        }

        public static void AggregateLinkedTotals(
            IReadOnlyList<SMGridNodeFacts> nodes,
            bool tier4Researched,
            bool globalGridEnabled,
            bool gravshipInTransit,
            out int linkedMapCount,
            out long totalUsedSlots,
            out long totalCapacitySlots)
        {
            linkedMapCount = 0;
            totalUsedSlots = 0L;
            totalCapacitySlots = 0L;
            if (nodes == null || nodes.Count == 0) return;

            int hubs = CountActiveHubAnchors(nodes);
            HashSet<int> seen = new HashSet<int>();
            for (int i = 0; i < nodes.Count; i++)
            {
                SMGridNodeFacts n = nodes[i];
                if (!seen.Add(n.MapId)) continue;
                if (EvaluateNodeLink(n, tier4Researched, globalGridEnabled, gravshipInTransit, hubs) != SMGridOfflineReason.None)
                {
                    continue;
                }
                linkedMapCount++;
                totalUsedSlots = SMCapacityMath.SafeAdd(totalUsedSlots, n.UsedSlots < 0L ? 0L : n.UsedSlots);
                totalCapacitySlots = SMCapacityMath.SafeAdd(totalCapacitySlots, n.TotalSlots < 0L ? 0L : n.TotalSlots);
            }
        }
    }

    // Pure, headless-testable two-phase cross-map transfer coordinator verifying zero-loss
    // conservation, unique-instance identity, rollback to source, and orphan rescue.
    public sealed class SMCrossMapTransferCoordinator<TItem> where TItem : class
    {
        public delegate int WithdrawDelegate(int srcMapId, TItem item, int count, List<TItem> transit);
        public delegate int DepositDelegate(int dstMapId, List<TItem> transit, TItem item, int count);
        public delegate bool RescueDelegate(int srcMapId, TItem item);

        private bool inProgress;

        public SMGridTransferResult Execute(
            SMGridNodeFacts srcNode,
            SMGridNodeFacts dstNode,
            bool tier4Researched,
            bool globalGridEnabled,
            bool gravshipInTransit,
            int activeLinkedHubCount,
            TItem item,
            int requestedCount,
            int availableCount,
            int stackCount,
            int destAcceptableCount,
            bool isUniqueInstance,
            Func<TItem, int> getCount,
            WithdrawDelegate withdrawFromSource,
            DepositDelegate depositToDest,
            DepositDelegate returnToSource,
            RescueDelegate rescueOrphan)
        {
            SMGridTransferResult res = new SMGridTransferResult { RequestedCount = requestedCount };
            if (inProgress)
            {
                res.Status = SMGridTransferStatus.ReentrantBlocked;
                return res;
            }
            if (srcNode.MapId == dstNode.MapId)
            {
                res.Status = SMGridTransferStatus.SameMap;
                return res;
            }

            SMGridOfflineReason srcReason = SMGlobalGridLogic.EvaluateNodeLink(
                srcNode, tier4Researched, globalGridEnabled, gravshipInTransit, activeLinkedHubCount);
            if (srcReason != SMGridOfflineReason.None)
            {
                res.Status = SMGridTransferStatus.GridOffline;
                res.OfflineReason = srcReason;
                return res;
            }

            SMGridOfflineReason dstReason = SMGlobalGridLogic.EvaluateNodeLink(
                dstNode, tier4Researched, globalGridEnabled, gravshipInTransit, activeLinkedHubCount);
            if (dstReason != SMGridOfflineReason.None)
            {
                res.Status = SMGridTransferStatus.GridOffline;
                res.OfflineReason = dstReason;
                return res;
            }

            if (!dstNode.HasAcceptingUnits)
            {
                res.Status = SMGridTransferStatus.InvalidDestination;
                return res;
            }
            if (item == null || requestedCount <= 0 || availableCount <= 0 || stackCount <= 0)
            {
                res.Status = SMGridTransferStatus.NothingAvailable;
                return res;
            }

            int want = SMGlobalGridLogic.ComputeTransferCount(requestedCount, availableCount, stackCount, destAcceptableCount, isUniqueInstance);
            if (want <= 0)
            {
                res.Status = SMGridTransferStatus.DestFull;
                return res;
            }

            List<TItem> transit = new List<TItem>(2);
            int movedTotal = 0;
            int returnedTotal = 0;
            int rescuedTotal = 0;
            bool withdrewAny = false;
            inProgress = true;
            try
            {
                int withdrawn = 0;
                try
                {
                    withdrawn = withdrawFromSource(srcNode.MapId, item, want, transit);
                }
                catch
                {
                    withdrawn = 0;
                }

                if (withdrawn > 0 && transit.Count > 0)
                {
                    withdrewAny = true;
                    for (int i = transit.Count - 1; i >= 0; i--)
                    {
                        TItem t = transit[i];
                        int cnt = t != null ? getCount(t) : 0;
                        if (t == null || cnt <= 0)
                        {
                            transit.RemoveAt(i);
                            continue;
                        }
                        try
                        {
                            int stored = depositToDest(dstNode.MapId, transit, t, cnt);
                            if (stored > 0) movedTotal += stored;
                        }
                        catch
                        {
                            // Only confirmed deposit counts increment movedTotal; any remainder in transit rolls back in finally.
                        }
                    }
                }
            }
            finally
            {
                try
                {
                    for (int i = transit.Count - 1; i >= 0; i--)
                    {
                        TItem rem = transit[i];
                        int remCnt = rem != null ? getCount(rem) : 0;
                        if (rem == null || remCnt <= 0)
                        {
                            transit.RemoveAt(i);
                            continue;
                        }
                        int back = 0;
                        try
                        {
                            back = returnToSource != null ? returnToSource(srcNode.MapId, transit, rem, remCnt) : 0;
                        }
                        catch
                        {
                            back = 0;
                        }
                        if (back > 0) returnedTotal += back;

                        if (transit.Contains(rem))
                        {
                            int stillLeft = getCount(rem);
                            if (stillLeft > 0 && rescueOrphan != null)
                            {
                                bool ok = false;
                                try { ok = rescueOrphan(srcNode.MapId, rem); }
                                catch { ok = false; }
                                if (ok)
                                {
                                    transit.Remove(rem);
                                    rescuedTotal += stillLeft;
                                }
                            }
                            else
                            {
                                transit.Remove(rem);
                            }
                        }
                    }
                }
                finally
                {
                    inProgress = false;
                }
            }

            res.TransferredCount = movedTotal;
            res.ReturnedToSourceCount = returnedTotal;
            res.RescuedCount = rescuedTotal;
            if (!withdrewAny && movedTotal == 0 && returnedTotal == 0 && rescuedTotal == 0)
            {
                res.Status = SMGridTransferStatus.NothingAvailable;
            }
            else if (movedTotal > 0 && returnedTotal == 0 && rescuedTotal == 0)
            {
                res.Status = SMGridTransferStatus.Success;
            }
            else if (movedTotal > 0)
            {
                res.Status = SMGridTransferStatus.PartialSuccess;
            }
            else
            {
                res.Status = SMGridTransferStatus.RolledBack;
            }
            return res;
        }
    }
}
