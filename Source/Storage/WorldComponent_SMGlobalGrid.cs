using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace StorageMechanism
{
    public sealed class SMGridNodeSnapshot
    {
        public Map Map;
        public MapComponent_StoragePool Pool;
        public string MapLabel;
        public SMGridNodeFacts Facts;
        public SMGridNodeRole Role;
        public SMGridOfflineReason LinkStatus;
        public bool IsLinked => LinkStatus == SMGridOfflineReason.None;
    }

    // S30 Stage IV World-level cross-map void storage grid coordinator.
    // Single source of truth stays in each map's MapComponent_StoragePool (zero cross-map
    // double-counting); transfers run two-phase D0 Withdraw -> Deposit with atomic rollback.
    public sealed partial class WorldComponent_SMGlobalGrid : WorldComponent
    {
        private static ResearchProjectDef cachedTier4Def;
        private static bool gravshipTypeProbed;
        private static bool gravshipTypeExists;
        private static System.Reflection.FieldInfo gravshipGenField;

        private bool globalGridEnabled = true;
        private long totalCrossMapTransfers;
        private long totalCrossMapItems;
        private long gridRevision = 1;
        private bool transferInProgress;
        public bool GlobalGridEnabled => globalGridEnabled;
        public long TotalCrossMapTransfers => totalCrossMapTransfers;
        public long TotalCrossMapItems => totalCrossMapItems;
        public long GridRevision => gridRevision;

        public WorldComponent_SMGlobalGrid(World world) : base(world) { }

        public static WorldComponent_SMGlobalGrid Get()
        {
            return Find.World != null ? Find.World.GetComponent<WorldComponent_SMGlobalGrid>() : null;
        }

        public void BumpGridRevision() => gridRevision++;

        public void SetGlobalGridEnabled(bool enabled)
        {
            if (globalGridEnabled == enabled) return;
            globalGridEnabled = enabled;
            gridRevision++;
        }

        public static bool IsTier4Researched()
        {
            if (cachedTier4Def == null) cachedTier4Def = DefDatabase<ResearchProjectDef>.GetNamedSilentFail("SM_Research_Tier4");
            return cachedTier4Def != null && cachedTier4Def.IsFinished;
        }

        // Fail-closed gravship transit lock: blocks cross-map transfers whenever any storage unit
        // is mid-PreSwapMap/PostSwapMap, when GravshipUtility.generatingGravship is true, OR if
        // Odyssey's GravshipUtility exists but generatingGravship cannot be reliably read.
        public static bool IsGravshipInTransit()
        {
            if (!SMFeatureGate.Odyssey) return false;
            if (Building_SMStorageUnit.HasRelocatingUnits) return true;
            if (!gravshipTypeProbed)
            {
                gravshipTypeProbed = true;
                try
                {
                    Type util = typeof(Map).Assembly.GetType("RimWorld.GravshipUtility", false);
                    if (util != null)
                    {
                        gravshipTypeExists = true;
                        System.Reflection.FieldInfo f = util.GetField("generatingGravship",
                            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                        gravshipGenField = (f != null && f.FieldType == typeof(bool)) ? f : null;
                    }
                }
                catch
                {
                    gravshipTypeExists = true;
                    gravshipGenField = null;
                }
            }
            if (!gravshipTypeExists) return false;
            if (gravshipGenField == null) return true; // Fail-closed in gravship environment
            try
            {
                object val = gravshipGenField.GetValue(null);
                return !(val is bool b) || b;
            }
            catch
            {
                return true; // Fail-closed on reflection read failure
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref globalGridEnabled, "globalGridEnabled", true);
            Scribe_Values.Look(ref totalCrossMapTransfers, "totalCrossMapTransfers", 0L);
            Scribe_Values.Look(ref totalCrossMapItems, "totalCrossMapItems", 0L);
            ExposeSupplyCrateLedgerData();
            ExposeMilestoneData();
            ExposePockets();
        }

        public override void WorldComponentTick()
        {
            base.WorldComponentTick();
            TickSupplyCrateOfflineLedger();
            TickBalance();
            try { TickPockets(); }
            catch (Exception ex) { Bootstrap.ReportError("TickPockets", ex); }
        }

        public void CollectNodeSnapshots(List<SMGridNodeSnapshot> dest)
        {
            if (dest == null) return;
            dest.Clear();
            List<Map> maps = Find.Maps;
            if (maps == null || maps.Count == 0) return;

            List<SMGridNodeFacts> factsList = new List<SMGridNodeFacts>(maps.Count);
            List<Map> validMaps = new List<Map>(maps.Count);
            List<MapComponent_StoragePool> validPools = new List<MapComponent_StoragePool>(maps.Count);
            HashSet<int> seenIds = new HashSet<int>();

            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m == null || m.Disposed || !seenIds.Add(m.uniqueID)) continue;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(m);
                if (pool == null) continue;
                if (pool.Units.Count == 0 && pool.Terminals.Count == 0) continue;

                validMaps.Add(m);
                validPools.Add(pool);
                factsList.Add(pool.BuildGridNodeFacts());
            }

            bool tier4 = IsTier4Researched();
            bool transit = IsGravshipInTransit();
            int hubs = SMGlobalGridLogic.CountActiveHubAnchors(factsList);

            for (int i = 0; i < validMaps.Count; i++)
            {
                Map m = validMaps[i];
                SMGridNodeFacts f = factsList[i];
                SMGridOfflineReason status = SMGlobalGridLogic.EvaluateNodeLink(f, tier4, globalGridEnabled, transit, hubs);
                dest.Add(new SMGridNodeSnapshot
                {
                    Map = m,
                    Pool = validPools[i],
                    MapLabel = FormatMapLabel(m),
                    Facts = f,
                    Role = SMGlobalGridLogic.ClassifyRole(f.HasActiveHubCore, f.HasActiveShipCore),
                    LinkStatus = status
                });
            }
        }

        public SMGridOfflineReason GetWorldGridStatus(out int activeHubCount)
        {
            List<SMGridNodeFacts> all = CollectAllLoadedFacts();
            activeHubCount = SMGlobalGridLogic.CountActiveHubAnchors(all);
            return SMGlobalGridLogic.EvaluateWorldGrid(IsTier4Researched(), globalGridEnabled, IsGravshipInTransit(), activeHubCount);
        }

        public SMGridOfflineReason GetMapLinkStatus(Map map)
        {
            if (map == null || map.Disposed || Find.Maps == null || !Find.Maps.Contains(map))
            {
                return SMGridOfflineReason.MapUnloaded;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null) return SMGridOfflineReason.MapNoGridCore;

            List<SMGridNodeFacts> all = CollectAllLoadedFacts();
            int hubs = SMGlobalGridLogic.CountActiveHubAnchors(all);
            return SMGlobalGridLogic.EvaluateNodeLink(
                pool.BuildGridNodeFacts(), IsTier4Researched(), globalGridEnabled, IsGravshipInTransit(), hubs);
        }

        public bool IsMapLinked(Map map)
        {
            return GetMapLinkStatus(map) == SMGridOfflineReason.None;
        }

        // Executes a D0 two-phase atomic cross-map transfer:
        // Source pool D0 Withdraw -> transit ThingOwner -> Dest pool D0 Deposit.
        // Any deposit failure or partial remainder rolls back to source (or rescues via RecoveryContainer).
        public SMGridTransferResult TryTransferStack(Map srcMap, Map dstMap, Thing stack, int requestedCount)
        {
            SMGridTransferResult result = new SMGridTransferResult { RequestedCount = requestedCount };
            if (transferInProgress)
            {
                result.Status = SMGridTransferStatus.ReentrantBlocked;
                return result;
            }
            if (srcMap == null || dstMap == null || srcMap == dstMap || srcMap.uniqueID == dstMap.uniqueID)
            {
                result.Status = SMGridTransferStatus.SameMap;
                return result;
            }
            if (Find.Maps == null || srcMap.Disposed || !Find.Maps.Contains(srcMap))
            {
                result.Status = SMGridTransferStatus.GridOffline;
                result.OfflineReason = SMGridOfflineReason.MapUnloaded;
                return result;
            }
            if (dstMap.Disposed || !Find.Maps.Contains(dstMap))
            {
                result.Status = SMGridTransferStatus.GridOffline;
                result.OfflineReason = SMGridOfflineReason.MapUnloaded;
                return result;
            }

            List<SMGridNodeFacts> all = CollectAllLoadedFacts();
            int hubs = SMGlobalGridLogic.CountActiveHubAnchors(all);
            bool tier4 = IsTier4Researched();
            bool transitFlag = IsGravshipInTransit();

            MapComponent_StoragePool srcPool = MapComponent_StoragePool.Get(srcMap);
            MapComponent_StoragePool dstPool = MapComponent_StoragePool.Get(dstMap);
            if (srcPool == null)
            {
                result.Status = SMGridTransferStatus.InvalidSource;
                return result;
            }
            if (dstPool == null)
            {
                result.Status = SMGridTransferStatus.InvalidDestination;
                return result;
            }

            SMGridNodeFacts srcFacts = srcPool.BuildGridNodeFacts();
            SMGridNodeFacts dstFacts = dstPool.BuildGridNodeFacts();

            SMGridOfflineReason srcReason = SMGlobalGridLogic.EvaluateNodeLink(srcFacts, tier4, globalGridEnabled, transitFlag, hubs);
            if (srcReason != SMGridOfflineReason.None)
            {
                result.Status = SMGridTransferStatus.GridOffline;
                result.OfflineReason = srcReason;
                return result;
            }
            SMGridOfflineReason dstReason = SMGlobalGridLogic.EvaluateNodeLink(dstFacts, tier4, globalGridEnabled, transitFlag, hubs);
            if (dstReason != SMGridOfflineReason.None)
            {
                result.Status = SMGridTransferStatus.GridOffline;
                result.OfflineReason = dstReason;
                return result;
            }
            if (!dstFacts.HasAcceptingUnits)
            {
                result.Status = SMGridTransferStatus.InvalidDestination;
                return result;
            }

            if (stack == null || stack.Destroyed || stack.stackCount <= 0 || stack is Pawn || stack is Corpse)
            {
                result.Status = SMGridTransferStatus.NothingAvailable;
                return result;
            }
            Building_SMStorageUnit ownerUnit = stack.holdingOwner?.Owner as Building_SMStorageUnit;
            if (ownerUnit == null || !ownerUnit.IsActive || ownerUnit.Map != srcMap || !srcPool.IsStackUsable(stack, null))
            {
                result.Status = SMGridTransferStatus.NothingAvailable;
                return result;
            }

            int avail = srcPool.AvailableToWithdraw(stack, null);
            int acceptable = dstPool.ComputeAcceptableCount(stack);
            bool unique = SMThingLedgerItemOps.IsUniqueInstance(stack);
            int want = SMGlobalGridLogic.ComputeTransferCount(requestedCount, avail, stack.stackCount, acceptable, unique);
            if (avail <= 0 || (unique && avail != stack.stackCount))
            {
                result.Status = SMGridTransferStatus.NothingAvailable;
                return result;
            }
            if (want <= 0)
            {
                result.Status = SMGridTransferStatus.DestFull;
                return result;
            }

            ThingOwner<Thing> transit = new ThingOwner<Thing>(srcPool, false, LookMode.Deep) { dontTickContents = true };
            string defName = stack.def?.defName;
            IntVec3 srcFallback = ownerUnit.Position;
            int movedTotal = 0;
            int returnedTotal = 0;
            int rescuedTotal = 0;
            bool withdrewAny = false;
            transferInProgress = true;
            try
            {
                int withdrawn = srcPool.TryWithdrawToContainer(this, stack, want, transit, out Thing inTransit);
                if (withdrawn > 0 && inTransit != null && transit.Count > 0)
                {
                    withdrewAny = true;
                    for (int i = transit.Count - 1; i >= 0; i--)
                    {
                        Thing t = transit[i];
                        if (t == null || t.Destroyed || t.stackCount <= 0)
                        {
                            if (t != null) transit.Remove(t);
                            continue;
                        }
                        int beforeCnt = t.stackCount;
                        try
                        {
                            int stored = dstPool.TryStoreFromCrossMapTransit(transit, t, beforeCnt, srcPool, srcFallback, out int rescuedDuringDeposit);
                            if (stored > 0) movedTotal += stored;
                            if (rescuedDuringDeposit > 0) rescuedTotal += rescuedDuringDeposit;
                        }
                        catch (Exception ex)
                        {
                            Log.Error("[StorageMechanism] Cross-map deposit threw; rolling back remainder to source: " + ex);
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
                        Thing rem = transit[i];
                        if (rem == null || rem.Destroyed || rem.stackCount <= 0)
                        {
                            if (rem != null) transit.Remove(rem);
                            continue;
                        }
                        int back = 0;
                        try
                        {
                            back = srcPool.TryStoreFromOwner(transit, rem, rem.stackCount);
                        }
                        catch (Exception ex)
                        {
                            Log.Error("[StorageMechanism] Cross-map rollback to source threw: " + ex);
                        }
                        if (back > 0) returnedTotal += back;

                        if (transit.Contains(rem) && !rem.Destroyed && rem.stackCount > 0)
                        {
                            int left = rem.stackCount;
                            if (srcPool.TryRescueOrphan(rem, srcFallback))
                            {
                                rescuedTotal += left;
                            }
                            else if (dstPool.TryRescueOrphan(rem, dstMap != null ? dstMap.Center : IntVec3.Invalid))
                            {
                                rescuedTotal += left;
                            }
                            else if (srcPool.CryoVault != null && srcPool.CryoVault.SealFromOwner(transit, out long sealedItems) > 0)
                            {
                                rescuedTotal += SMCapacityMath.ClampToInt(sealedItems);
                            }
                        }
                    }
                }
                catch (Exception cleanupEx)
                {
                    Log.Error("[StorageMechanism] Cross-map finally cleanup error: " + cleanupEx);
                }
                finally
                {
                    transferInProgress = false;
                }
            }

            result.TransferredCount = movedTotal;
            result.ReturnedToSourceCount = returnedTotal;
            result.RescuedCount = rescuedTotal;
            if (!withdrewAny && movedTotal == 0 && returnedTotal == 0 && rescuedTotal == 0) result.Status = SMGridTransferStatus.NothingAvailable;
            else if (movedTotal > 0 && returnedTotal == 0 && rescuedTotal == 0) result.Status = SMGridTransferStatus.Success;
            else if (movedTotal > 0) result.Status = SMGridTransferStatus.PartialSuccess;
            else result.Status = SMGridTransferStatus.RolledBack;

            if (movedTotal > 0)
            {
                try
                {
                    totalCrossMapTransfers++;
                    totalCrossMapItems = SMCapacityMath.SafeAdd(totalCrossMapItems, movedTotal);
                    gridRevision++;
                    string srcLbl = FormatMapLabel(srcMap);
                    string dstLbl = FormatMapLabel(dstMap);
                    srcPool.RecordAudit(SMAuditKind.CrossMapTransfer, defName, movedTotal, "out->" + dstLbl);
                    dstPool.RecordAudit(SMAuditKind.CrossMapTransfer, defName, movedTotal, "in<-" + srcLbl);
                    srcMap.resourceCounter?.UpdateResourceCounts();
                    dstMap.resourceCounter?.UpdateResourceCounts();
                }
                catch (Exception postEx)
                {
                    Log.Error("[StorageMechanism] Cross-map post-commit bookkeeping error: " + postEx);
                }
            }
            return result;
        }

        // Pulls up to `requestedCount` of `def` from remote linked maps into `dstMap`.
        public SMGridTransferResult TryPullDefToMap(Map dstMap, ThingDef def, int requestedCount, Map specificSourceMap = null)
        {
            SMGridTransferResult totalRes = new SMGridTransferResult { RequestedCount = requestedCount };
            if (dstMap == null || def == null || requestedCount <= 0)
            {
                totalRes.Status = SMGridTransferStatus.NothingAvailable;
                return totalRes;
            }
            SMGridOfflineReason dstReason = GetMapLinkStatus(dstMap);
            if (dstReason != SMGridOfflineReason.None)
            {
                totalRes.Status = SMGridTransferStatus.GridOffline;
                totalRes.OfflineReason = dstReason;
                return totalRes;
            }

            List<SMGridNodeSnapshot> nodes = new List<SMGridNodeSnapshot>(4);
            CollectNodeSnapshots(nodes);

            int remaining = requestedCount;
            SMGridTransferStatus lastFail = SMGridTransferStatus.NothingAvailable;
            for (int i = 0; i < nodes.Count && remaining > 0; i++)
            {
                SMGridNodeSnapshot node = nodes[i];
                if (!node.IsLinked || node.Map == dstMap) continue;
                if (specificSourceMap != null && node.Map != specificSourceMap) continue;

                List<Thing> stacks = node.Pool.GetStacksOfDef(def);
                if (stacks == null || stacks.Count == 0) continue;
                List<Thing> snap = new List<Thing>(stacks);
                for (int j = 0; j < snap.Count && remaining > 0; j++)
                {
                    Thing s = snap[j];
                    if (s == null || s.Destroyed) continue;
                    int ask = SMThingLedgerItemOps.IsUniqueInstance(s) ? s.stackCount : remaining;
                    if (ask > remaining) continue;
                    SMGridTransferResult step = TryTransferStack(node.Map, dstMap, s, ask);
                    if (step.TransferredCount > 0)
                    {
                        totalRes.TransferredCount += step.TransferredCount;
                        remaining -= step.TransferredCount;
                    }
                    totalRes.ReturnedToSourceCount += step.ReturnedToSourceCount;
                    totalRes.RescuedCount += step.RescuedCount;
                    if (!step.Succeeded) lastFail = step.Status;
                }
            }

            if (totalRes.TransferredCount >= requestedCount)
            {
                totalRes.Status = SMGridTransferStatus.Success;
            }
            else if (totalRes.TransferredCount > 0)
            {
                totalRes.Status = SMGridTransferStatus.PartialSuccess;
            }
            else
            {
                totalRes.Status = lastFail;
            }
            return totalRes;
        }

        private List<SMGridNodeFacts> CollectAllLoadedFacts()
        {
            List<SMGridNodeFacts> list = new List<SMGridNodeFacts>(4);
            List<Map> maps = Find.Maps;
            if (maps == null) return list;
            HashSet<int> seen = new HashSet<int>();
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m == null || m.Disposed || !seen.Add(m.uniqueID)) continue;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(m);
                if (pool != null) list.Add(pool.BuildGridNodeFacts());
            }
            return list;
        }

        public static string FormatMapLabel(Map map)
        {
            if (map == null) return "?";
            if (map.Parent != null && !string.IsNullOrEmpty(map.Parent.LabelCap))
            {
                return map.Parent.LabelCap;
            }
            return "Map #" + map.uniqueID;
        }
    }
}
