using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    internal sealed class SMSupplyQuotaScribe : IExposable
    {
        public string defName;
        public int targetCount;

        public SMSupplyQuotaScribe() { }

        public SMSupplyQuotaScribe(SMSupplyQuota q)
        {
            defName = q?.DefName ?? string.Empty;
            targetCount = q != null ? q.TargetCount : 0;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref defName, "defName", string.Empty);
            Scribe_Values.Look(ref targetCount, "targetCount", 0);
        }
    }

    internal sealed class SMSupplyCrateLedgerScribe : IExposable
    {
        public int crateId;
        public int mapId;
        public int intervalDays = SMSupplyCrateScheduleLogic.DefaultIntervalDays;
        public bool autoResupplyEnabled = true;
        public int lastDeliveredTick = -1;
        public int nextDueTick = -1;
        public int pendingOfflineDueTick = -1;
        public int offlineCyclesAccounted;
        public List<SMSupplyQuotaScribe> quotas;

        public SMSupplyCrateLedgerScribe() { }

        public SMSupplyCrateLedgerScribe(SMSupplyCrateLedgerEntry e)
        {
            if (e == null) return;
            crateId = e.CrateId;
            mapId = e.MapId;
            intervalDays = e.IntervalDays;
            autoResupplyEnabled = e.AutoResupplyEnabled;
            lastDeliveredTick = e.LastDeliveredTick;
            nextDueTick = e.NextDueTick;
            pendingOfflineDueTick = e.PendingOfflineDueTick;
            offlineCyclesAccounted = e.OfflineCyclesAccounted;
            quotas = new List<SMSupplyQuotaScribe>(e.Quotas.Count);
            for (int i = 0; i < e.Quotas.Count; i++) quotas.Add(new SMSupplyQuotaScribe(e.Quotas[i]));
        }

        public SMSupplyCrateLedgerEntry ToEntry()
        {
            SMSupplyCrateLedgerEntry e = new SMSupplyCrateLedgerEntry
            {
                CrateId = crateId,
                MapId = mapId,
                IntervalDays = intervalDays,
                AutoResupplyEnabled = autoResupplyEnabled,
                LastDeliveredTick = lastDeliveredTick,
                NextDueTick = nextDueTick,
                PendingOfflineDueTick = pendingOfflineDueTick,
                OfflineCyclesAccounted = offlineCyclesAccounted
            };
            if (quotas != null)
            {
                for (int i = 0; i < quotas.Count; i++)
                {
                    if (quotas[i] != null && !string.IsNullOrEmpty(quotas[i].defName))
                    {
                        e.Quotas.Add(new SMSupplyQuota(quotas[i].defName, quotas[i].targetCount));
                    }
                }
            }
            e.Sanitize();
            return e;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref crateId, "crateId", 0);
            Scribe_Values.Look(ref mapId, "mapId", -1);
            Scribe_Values.Look(ref intervalDays, "intervalDays", SMSupplyCrateScheduleLogic.DefaultIntervalDays);
            Scribe_Values.Look(ref autoResupplyEnabled, "auto", true);
            Scribe_Values.Look(ref lastDeliveredTick, "lastTick", -1);
            Scribe_Values.Look(ref nextDueTick, "nextDueTick", -1);
            Scribe_Values.Look(ref pendingOfflineDueTick, "pendingDueTick", -1);
            Scribe_Values.Look(ref offlineCyclesAccounted, "offlineCnt", 0);
            Scribe_Collections.Look(ref quotas, "quotas", LookMode.Deep);
        }
    }

    // World-level offline accounting and D0 resupply fulfillment for S31 SM_SupplyCrate.
    public sealed partial class WorldComponent_SMGlobalGrid
    {
        private readonly Dictionary<int, SMSupplyCrateLedgerEntry> crateLedger = new Dictionary<int, SMSupplyCrateLedgerEntry>();
        private List<SMSupplyCrateLedgerScribe> crateLedgerScribe;
        private int lastOfflineCrateTick = -1;

        public int RegisteredSupplyCrateCount => crateLedger.Count;

        public static bool IsValidSupplyCrateDef(ThingDef def)
        {
            return def != null &&
                   def.category == ThingCategory.Item &&
                   def.stackLimit > 1 &&
                   !def.IsCorpse &&
                   !def.IsBlueprint &&
                   !def.IsFrame;
        }

        internal void ExposeSupplyCrateLedgerData()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                crateLedgerScribe = new List<SMSupplyCrateLedgerScribe>(crateLedger.Count);
                foreach (KeyValuePair<int, SMSupplyCrateLedgerEntry> kv in crateLedger)
                {
                    if (kv.Value != null && kv.Key > 0)
                    {
                        kv.Value.Sanitize();
                        crateLedgerScribe.Add(new SMSupplyCrateLedgerScribe(kv.Value));
                    }
                }
            }

            Scribe_Collections.Look(ref crateLedgerScribe, "supplyCrateLedger", LookMode.Deep);

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                crateLedger.Clear();
                if (crateLedgerScribe != null)
                {
                    for (int i = 0; i < crateLedgerScribe.Count; i++)
                    {
                        SMSupplyCrateLedgerScribe rec = crateLedgerScribe[i];
                        if (rec == null || rec.crateId <= 0) continue;
                        crateLedger[rec.crateId] = rec.ToEntry();
                    }
                }
                crateLedgerScribe = null;
            }
            else if (Scribe.mode == LoadSaveMode.Saving)
            {
                crateLedgerScribe = null;
            }
        }

        public SMSupplyCrateLedgerEntry GetOrRegisterSupplyCrate(Building_SMSupplyCrate crate)
        {
            if (crate == null || crate.thingIDNumber <= 0) return null;
            if (!crateLedger.TryGetValue(crate.thingIDNumber, out SMSupplyCrateLedgerEntry entry) || entry == null)
            {
                entry = new SMSupplyCrateLedgerEntry
                {
                    CrateId = crate.thingIDNumber,
                    MapId = crate.Map != null ? crate.Map.uniqueID : -1,
                    IntervalDays = crate.IntervalDays,
                    AutoResupplyEnabled = crate.AutoResupplyEnabled,
                    LastDeliveredTick = crate.LastDeliveredTick,
                    NextDueTick = crate.NextDueTick
                };
                crateLedger[crate.thingIDNumber] = entry;
            }
            SyncCrateToLedger(crate, entry);
            return entry;
        }

        public void SyncCrateToLedger(Building_SMSupplyCrate crate, SMSupplyCrateLedgerEntry entry = null)
        {
            if (crate == null || crate.thingIDNumber <= 0) return;
            if (entry == null && !crateLedger.TryGetValue(crate.thingIDNumber, out entry)) return;
            if (entry == null) return;

            if (crate.Map != null) entry.MapId = crate.Map.uniqueID;
            entry.IntervalDays = SMSupplyCrateScheduleLogic.ClampIntervalDays(crate.IntervalDays);
            entry.AutoResupplyEnabled = crate.AutoResupplyEnabled && crate.SupplyMode == 0;
            if (crate.LastDeliveredTick > entry.LastDeliveredTick)
            {
                entry.LastDeliveredTick = crate.LastDeliveredTick;
            }
            if (crate.NextDueTick > entry.NextDueTick)
            {
                entry.NextDueTick = crate.NextDueTick;
            }
            entry.Quotas.Clear();
            IReadOnlyList<SMSupplyQuota> qList = crate.Quotas;
            for (int i = 0; i < qList.Count; i++)
            {
                SMSupplyQuota q = qList[i];
                if (q != null && !string.IsNullOrEmpty(q.DefName) && q.TargetCount > 0)
                {
                    entry.Quotas.Add(new SMSupplyQuota(q.DefName, q.TargetCount));
                }
            }
            entry.Sanitize();
        }

        public void UnregisterSupplyCrate(int crateId)
        {
            if (crateId > 0) crateLedger.Remove(crateId);
        }

        internal void TickSupplyCrateOfflineLedger()
        {
            if (crateLedger.Count == 0) return;
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (lastOfflineCrateTick >= 0 && now >= lastOfflineCrateTick && now - lastOfflineCrateTick < 600)
            {
                return;
            }
            lastOfflineCrateTick = now;

            if (GetWorldGridStatus(out _) != SMGridOfflineReason.None) return;

            foreach (KeyValuePair<int, SMSupplyCrateLedgerEntry> kv in crateLedger)
            {
                SMSupplyCrateLedgerEntry entry = kv.Value;
                if (entry == null || !entry.AutoResupplyEnabled || entry.Quotas.Count == 0) continue;
                if (IsMapCurrentlyLoaded(entry.MapId)) continue;
                SMSupplyCrateScheduleLogic.RecordOfflineTick(entry, now);
            }
        }

        private static bool IsMapCurrentlyLoaded(int mapId)
        {
            if (mapId < 0 || Find.Maps == null) return false;
            for (int i = 0; i < Find.Maps.Count; i++)
            {
                Map m = Find.Maps[i];
                if (m != null && !m.Disposed && m.uniqueID == mapId) return true;
            }
            return false;
        }

        // Single authoritative eligibility gate shared by fulfillment, UI, and inspect strings.
        public SMGridOfflineReason GetSupplyCrateLinkStatus(Building_SMSupplyCrate crate)
        {
            if (crate == null || crate.Destroyed || !crate.Spawned || crate.Map == null || crate.Map.Disposed)
            {
                return SMGridOfflineReason.MapUnloaded;
            }
            if (crate.Faction != Faction.OfPlayer)
            {
                return SMGridOfflineReason.MapLinkDisabled;
            }
            SMGridOfflineReason worldReason = GetWorldGridStatus(out _);
            if (worldReason != SMGridOfflineReason.None) return worldReason;

            MapComponent_StoragePool localPool = MapComponent_StoragePool.Get(crate.Map);
            if (localPool != null)
            {
                if (!localPool.GlobalGridMapEnabled) return SMGridOfflineReason.MapLinkDisabled;
                if (localPool.ReadinessMode == SMReadinessMode.EmergencySilent) return SMGridOfflineReason.MapEmergencySilent;
            }
            return SMGridOfflineReason.None;
        }

        // Pulls stackable quota supplies from linked Stage IV grid pools directly into
        // `crate.InnerContainer` via D0 atomic TryWithdrawToContainer (zero duplication).
        public int TryFulfillSupplyCrate(Building_SMSupplyCrate crate, out SMGridOfflineReason offlineReason)
        {
            if (crate != null && crate.SupplyMode != 0)
            {
                offlineReason = crate.LocalStatus();
                return crate.FillLocal(32);
            }
            offlineReason = GetSupplyCrateLinkStatus(crate);
            if (offlineReason != SMGridOfflineReason.None) return 0;

            List<SMGridNodeSnapshot> nodes = new List<SMGridNodeSnapshot>(4);
            CollectNodeSnapshots(nodes);
            nodes.Sort((a, b) =>
            {
                int roleCmp = ((int)b.Role).CompareTo((int)a.Role);
                if (roleCmp != 0) return roleCmp;
                bool aRemote = a.Map != crate.Map;
                bool bRemote = b.Map != crate.Map;
                return bRemote.CompareTo(aRemote);
            });

            int totalDelivered = 0;
            IReadOnlyList<SMSupplyQuota> quotas = crate.Quotas;
            for (int qIdx = 0; qIdx < quotas.Count; qIdx++)
            {
                SMSupplyQuota q = quotas[qIdx];
                if (q == null || string.IsNullOrEmpty(q.DefName) || q.TargetCount <= 0) continue;
                ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(q.DefName);
                if (!IsValidSupplyCrateDef(def)) continue;

                int deficit = SMSupplyCrateScheduleLogic.ComputeTopUpDeficit(q.TargetCount, crate.CountStoredOfDef(def));
                if (deficit <= 0) continue;

                for (int nIdx = 0; nIdx < nodes.Count && deficit > 0; nIdx++)
                {
                    SMGridNodeSnapshot node = nodes[nIdx];
                    if (!node.IsLinked || node.Pool == null || !node.Pool.AllowsAutoWithdraw) continue;
                    List<Thing> stacks = node.Pool.GetStacksOfDef(def);
                    if (stacks == null || stacks.Count == 0) continue;
                    List<Thing> snap = new List<Thing>(stacks);

                    for (int sIdx = 0; sIdx < snap.Count && deficit > 0; sIdx++)
                    {
                        if (crate.InnerContainer.Count >= SMSupplyCrateScheduleLogic.MaxCrateStacks) break;
                        Thing s = snap[sIdx];
                        if (s == null || s.Destroyed || s.stackCount <= 0 || SMThingLedgerItemOps.IsUniqueInstance(s)) continue;
                        if (!node.Pool.IsStackUsable(s, null)) continue;
                        int avail = node.Pool.AvailableToWithdraw(s, null);
                        if (avail <= 0) continue;

                        int ask = Math.Min(deficit, Math.Min(avail, def.stackLimit));
                        if (ask <= 0) continue;
                        int moved = node.Pool.TryWithdrawToContainer(crate, s, ask, crate.InnerContainer, out Thing delivered);
                        if (moved > 0 && delivered != null)
                        {
                            deficit -= moved;
                            totalDelivered += moved;
                            try
                            {
                                node.Pool.RecordAudit(SMAuditKind.SupplyCrateResupply, def.defName, moved, "crate#" + crate.thingIDNumber);
                            }
                            catch (Exception ex)
                            {
                                Log.Error("[StorageMechanism] SupplyCrate audit error: " + ex);
                            }
                        }
                    }
                }
            }

            if (totalDelivered > 0)
            {
                try
                {
                    gridRevision++;
                    crate.Map.resourceCounter?.UpdateResourceCounts();
                }
                catch (Exception postEx)
                {
                    Log.Error("[StorageMechanism] SupplyCrate post-commit refresh error: " + postEx);
                }
            }
            return totalDelivered;
        }
    }
}
