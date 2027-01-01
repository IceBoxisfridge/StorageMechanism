using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // S31 Stage IV Power-Free Cross-Map Tactical Supply Crate (1x2, 800HP):
    // Pulls configured stackable supply quotas from linked Stage IV Singularity hubs via D0
    // atomic withdrawal on a fixed day interval, with unloaded-map offline accounting and
    // absolute-timestamp idempotent anti-re-spawn protection.
    public sealed partial class Building_SMSupplyCrate : Building, IThingHolder
    {
        private const int CheckIntervalTicks = 120;

        private ThingOwner<Thing> innerContainer;
        private int intervalDays = SMSupplyCrateScheduleLogic.DefaultIntervalDays;
        private bool autoResupplyEnabled = true;
        private int lastDeliveredTick = -1;
        private int nextDueTick = -1;
        private readonly List<SMSupplyQuota> quotas = new List<SMSupplyQuota>(8);
        private List<SMSupplyQuotaScribe> quotasScribe;
        private bool relocatingAcrossMaps;
        private Map lastKnownMap;
        private IntVec3 lastKnownPos = IntVec3.Invalid;

        public ThingOwner<Thing> InnerContainer
        {
            get
            {
                if (innerContainer == null)
                {
                    innerContainer = new ThingOwner<Thing>(this, false, LookMode.Deep) { dontTickContents = true };
                }
                return innerContainer;
            }
        }

        public int IntervalDays => intervalDays;
        public bool AutoResupplyEnabled => autoResupplyEnabled;
        public int LastDeliveredTick => lastDeliveredTick;
        public int NextDueTick => nextDueTick;
        public IReadOnlyList<SMSupplyQuota> Quotas => quotas;
        public bool IsAutoResupplyActive => Spawned && !Destroyed && autoResupplyEnabled && quotas.Count > 0;

        public Building_SMSupplyCrate()
        {
            innerContainer = new ThingOwner<Thing>(this, false, LookMode.Deep) { dontTickContents = true };
        }

        public ThingOwner GetDirectlyHeldThings() => InnerContainer;

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
        }

        public override void PreSwapMap()
        {
            relocatingAcrossMaps = true;
            base.PreSwapMap();
        }

        public override void PostSwapMap()
        {
            base.PostSwapMap();
            relocatingAcrossMaps = false;
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            relocatingAcrossMaps = false;
            base.SpawnSetup(map, respawningAfterLoad);
            lastKnownMap = map;
            lastKnownPos = Position;
            if (innerContainer != null) innerContainer.dontTickContents = true;

            WorldComponent_SMGlobalGrid grid = WorldComponent_SMGlobalGrid.Get();
            if (grid != null)
            {
                SMSupplyCrateLedgerEntry entry = grid.GetOrRegisterSupplyCrate(this);
                if (entry != null)
                {
                    if (entry.LastDeliveredTick > lastDeliveredTick) lastDeliveredTick = entry.LastDeliveredTick;
                    if (entry.NextDueTick > nextDueTick) nextDueTick = entry.NextDueTick;
                }
            }
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            Map prevMap = Map;
            IntVec3 prevPos = Position;
            if (prevMap != null)
            {
                lastKnownMap = prevMap;
                lastKnownPos = prevPos;
            }
            bool preserve = relocatingAcrossMaps || Building_SMStorageUnit.IsGeneratingGravship();
            if (!preserve && prevMap != null && innerContainer != null && innerContainer.Count > 0)
            {
                DropContentsSafely(prevMap, prevPos, allowRecoveryFallback: true);
            }
            base.DeSpawn(mode);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            if (innerContainer != null && innerContainer.Count > 0)
            {
                Map rescueMap = Map ?? lastKnownMap;
                IntVec3 rescuePos = Map != null ? Position : lastKnownPos;
                if (rescueMap != null && !rescueMap.Disposed)
                {
                    DropContentsSafely(rescueMap, rescuePos, allowRecoveryFallback: true);
                }
            }
            WorldComponent_SMGlobalGrid.Get()?.UnregisterSupplyCrate(thingIDNumber);
            base.Destroy(mode);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref innerContainer, "innerContainer", this);
            if (innerContainer == null)
            {
                innerContainer = new ThingOwner<Thing>(this, false, LookMode.Deep);
            }
            innerContainer.dontTickContents = true;

            Scribe_Values.Look(ref supplyMode, "smSupplyMode", 0);
            if (supplyMode < 0 || supplyMode > 2) supplyMode = 0;
            Scribe_Values.Look(ref intervalDays, "intervalDays", SMSupplyCrateScheduleLogic.DefaultIntervalDays);
            Scribe_Values.Look(ref autoResupplyEnabled, "autoResupplyEnabled", true);
            Scribe_Values.Look(ref lastDeliveredTick, "lastDeliveredTick", -1);
            Scribe_Values.Look(ref nextDueTick, "nextDueTick", -1);

            if (Scribe.mode == LoadSaveMode.Saving)
            {
                quotasScribe = new List<SMSupplyQuotaScribe>(quotas.Count);
                for (int i = 0; i < quotas.Count; i++) quotasScribe.Add(new SMSupplyQuotaScribe(quotas[i]));
            }
            Scribe_Collections.Look(ref quotasScribe, "quotas", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                intervalDays = SMSupplyCrateScheduleLogic.ClampIntervalDays(intervalDays);
                if (lastDeliveredTick < -1) lastDeliveredTick = -1;
                if (nextDueTick < -1) nextDueTick = -1;
                quotas.Clear();
                if (quotasScribe != null)
                {
                    HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < quotasScribe.Count && quotas.Count < SMSupplyCrateScheduleLogic.MaxQuotaEntries; i++)
                    {
                        SMSupplyQuotaScribe s = quotasScribe[i];
                        if (s == null || string.IsNullOrEmpty(s.defName) || !seen.Add(s.defName)) continue;
                        ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(s.defName);
                        if (!WorldComponent_SMGlobalGrid.IsValidSupplyCrateDef(def)) continue;
                        int cnt = SMSupplyCrateScheduleLogic.ClampQuotaCount(s.targetCount);
                        if (cnt > 0) quotas.Add(new SMSupplyQuota(s.defName, cnt));
                    }
                }
                quotasScribe = null;
            }
            else if (Scribe.mode == LoadSaveMode.Saving)
            {
                quotasScribe = null;
            }
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Destroyed || Map == null || Faction != Faction.OfPlayer) return;
            if (!this.IsHashIntervalTick(CheckIntervalTicks)) return;
            if (supplyMode == 0) TryRunScheduledSettlement();
            else if (autoResupplyEnabled && this.IsHashIntervalTick(600) &&
                (supplyMode == 1 || MapComponent_StoragePool.Get(Map)?.ReadinessMode == SMReadinessMode.CombatDefense))
                FillLocal(4);
        }

        private void TryRunScheduledSettlement()
        {
            if (!autoResupplyEnabled || quotas.Count == 0) return;
            WorldComponent_SMGlobalGrid grid = WorldComponent_SMGlobalGrid.Get();
            if (grid == null) return;

            SMSupplyCrateLedgerEntry entry = grid.GetOrRegisterSupplyCrate(this);
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (!SMSupplyCrateScheduleLogic.ShouldDeliverNow(
                entry, lastDeliveredTick, nextDueTick, autoResupplyEnabled, quotas.Count, now))
            {
                return;
            }

            int delivered = grid.TryFulfillSupplyCrate(this, out SMGridOfflineReason offlineReason);
            if (offlineReason != SMGridOfflineReason.None)
            {
                return;
            }

            if (delivered > 0 || !HasUnmetQuota())
            {
                SMSupplyCrateScheduleLogic.MarkDelivered(entry, ref lastDeliveredTick, ref nextDueTick, intervalDays, now);
                if (delivered > 0)
                {
                    Messages.Message("SM_SupplyCrateAutoDeliveredMsg".Translate(LabelCap, SMFormat.Exact(delivered)), this, MessageTypeDefOf.PositiveEvent, false);
                }
            }
            else
            {
                // Online but source hubs had zero deliverable stock for unmet quotas: retry in 6h instead of burning full intervalDays.
                const int RetryDelayTicks = 15000;
                int retryTick = (int)Math.Min(int.MaxValue, (long)now + RetryDelayTicks);
                nextDueTick = retryTick;
                if (entry != null) entry.NextDueTick = retryTick;
            }
        }

        private bool HasUnmetQuota()
        {
            for (int i = 0; i < quotas.Count; i++)
            {
                SMSupplyQuota q = quotas[i];
                if (q == null || q.TargetCount <= 0) continue;
                ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(q.DefName);
                if (def != null && CountStoredOfDef(def) < q.TargetCount) return true;
            }
            return false;
        }

        public int TryManualResupply(out SMGridOfflineReason offlineReason)
        {
            if (supplyMode != 0) { offlineReason = LocalStatus(); return FillLocal(32); }
            offlineReason = SMGridOfflineReason.None;
            WorldComponent_SMGlobalGrid grid = WorldComponent_SMGlobalGrid.Get();
            if (grid == null)
            {
                offlineReason = SMGridOfflineReason.GlobalDisabled;
                return 0;
            }
            if (quotas.Count == 0) return 0;

            int delivered = grid.TryFulfillSupplyCrate(this, out offlineReason);
            if (offlineReason == SMGridOfflineReason.None)
            {
                int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
                SMSupplyCrateLedgerEntry entry = grid.GetOrRegisterSupplyCrate(this);
                SMSupplyCrateScheduleLogic.MarkDelivered(entry, ref lastDeliveredTick, ref nextDueTick, intervalDays, now);
            }
            return delivered;
        }

        public int TryUnloadAllSupplies()
        {
            if (!Spawned || Map == null || innerContainer == null || innerContainer.Count == 0) return 0;
            return DropContentsSafely(Map, Position, allowRecoveryFallback: false);
        }

        // Strict vacuum-safe evacuation: manual unload retains items if no safe pressurized cell
        // exists; despawn/destroy rescues remaining items into persistent RecoveryContainer/CryoVault.
        private int DropContentsSafely(Map targetMap, IntVec3 origin, bool allowRecoveryFallback)
        {
            int droppedItems = 0;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(targetMap);
            IntVec3 safeOrigin = origin.IsValid && targetMap != null && origin.InBounds(targetMap) ? origin : targetMap.Center;

            for (int i = innerContainer.Count - 1; i >= 0; i--)
            {
                Thing t = innerContainer[i];
                if (t == null || t.Destroyed || t.stackCount <= 0)
                {
                    if (t != null) innerContainer.Remove(t);
                    continue;
                }
                if (SMSafeDropResolver.TryResolveDropCell(targetMap, safeOrigin, t, out IntVec3 safeCell, out _, requireCurrentMap: false))
                {
                    if (innerContainer.TryDrop(t, safeCell, targetMap, ThingPlaceMode.Direct, out _, (dropped, amount) =>
                    {
                        pool?.GrantReabsorbLease(dropped);
                        droppedItems = SMCapacityMath.ClampToInt((long)droppedItems + amount);
                    }))
                    {
                        continue;
                    }
                }
                if (allowRecoveryFallback && pool != null)
                {
                    if (!pool.TryRescueOrphan(t, safeOrigin) && pool.CryoVault != null)
                    {
                        pool.CryoVault.SealFromOwner(innerContainer, out _);
                        break;
                    }
                }
            }
            return droppedItems;
        }

        public int CountStoredOfDef(ThingDef def)
        {
            if (def == null || innerContainer == null || innerContainer.Count == 0) return 0;
            long total = 0;
            for (int i = 0; i < innerContainer.Count; i++)
            {
                Thing t = innerContainer[i];
                if (t != null && !t.Destroyed && t.def == def) total += t.stackCount;
            }
            return SMCapacityMath.ClampToInt(total);
        }

        public long TotalStoredItems()
        {
            if (innerContainer == null || innerContainer.Count == 0) return 0L;
            long total = 0L;
            for (int i = 0; i < innerContainer.Count; i++)
            {
                Thing t = innerContainer[i];
                if (t != null && !t.Destroyed && t.stackCount > 0) total += t.stackCount;
            }
            return total;
        }

        public void SetIntervalDays(int days)
        {
            intervalDays = SMSupplyCrateScheduleLogic.ClampIntervalDays(days);
            WorldComponent_SMGlobalGrid grid = WorldComponent_SMGlobalGrid.Get();
            SMSupplyCrateLedgerEntry entry = grid?.GetOrRegisterSupplyCrate(this);
            SMSupplyCrateScheduleLogic.ReconcileIntervalChange(entry, ref lastDeliveredTick, ref nextDueTick, intervalDays);
            grid?.SyncCrateToLedger(this, entry);
        }

        public void SetAutoResupply(bool enabled)
        {
            autoResupplyEnabled = enabled;
            WorldComponent_SMGlobalGrid.Get()?.SyncCrateToLedger(this);
        }

        public bool SetOrAddQuota(string defName, int targetCount)
        {
            if (string.IsNullOrEmpty(defName)) return false;
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
            if (!WorldComponent_SMGlobalGrid.IsValidSupplyCrateDef(def)) return false;

            int clamped = SMSupplyCrateScheduleLogic.ClampQuotaCount(targetCount);
            for (int i = 0; i < quotas.Count; i++)
            {
                if (string.Equals(quotas[i].DefName, defName, StringComparison.Ordinal))
                {
                    if (clamped <= 0) quotas.RemoveAt(i);
                    else quotas[i].TargetCount = clamped;
                    WorldComponent_SMGlobalGrid.Get()?.SyncCrateToLedger(this);
                    return true;
                }
            }
            if (clamped <= 0 || quotas.Count >= SMSupplyCrateScheduleLogic.MaxQuotaEntries) return false;
            quotas.Add(new SMSupplyQuota(defName, clamped));
            WorldComponent_SMGlobalGrid.Get()?.SyncCrateToLedger(this);
            return true;
        }

        public void RemoveQuota(string defName)
        {
            for (int i = quotas.Count - 1; i >= 0; i--)
            {
                if (string.Equals(quotas[i].DefName, defName, StringComparison.Ordinal)) quotas.RemoveAt(i);
            }
            WorldComponent_SMGlobalGrid.Get()?.SyncCrateToLedger(this);
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos()) yield return g;
            if (Faction != Faction.OfPlayer) yield break;

            yield return new Command_Action
            {
                defaultLabel = "SM_SupplyCrateConfigLabel".Translate(),
                defaultDesc = "SM_SupplyCrateConfigDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_SupplyCrate", false) ?? BaseContent.BadTex,
                action = delegate { Find.WindowStack.Add(new Dialog_SMSupplyCrateConfig(this)); }
            };

            yield return new Command_Toggle
            {
                defaultLabel = "SM_LogAuto".Translate(),
                defaultDesc = (supplyMode == 0 ? "SM_SupplyCrateAutoToggleDesc" : supplyMode == 1 ? "SM_LogKeepHint" : "SM_LogDefenseHint").Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_Singularity", false) ?? BaseContent.BadTex,
                isActive = () => autoResupplyEnabled,
                toggleAction = delegate { SetAutoResupply(!autoResupplyEnabled); }
            };

            yield return new Command_Action
            {
                defaultLabel = "SM_SupplyCrateResupplyNowLabel".Translate(),
                defaultDesc = "SM_SupplyCrateResupplyNowDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/VaultInventory", false) ?? BaseContent.BadTex,
                action = delegate
                {
                    if (quotas.Count == 0)
                    {
                        Messages.Message("SM_SupplyCrateNoQuotasMsg".Translate(), this, MessageTypeDefOf.RejectInput, false);
                        return;
                    }
                    int got = TryManualResupply(out SMGridOfflineReason reason);
                    if (reason != SMGridOfflineReason.None)
                    {
                        Messages.Message("SM_SupplyCrateOfflineMsg".Translate(Dialog_SMGlobalGrid.FormatOfflineReasonPublic(reason)), this, MessageTypeDefOf.RejectInput, false);
                    }
                    else if (got > 0)
                    {
                        Messages.Message("SM_SupplyCrateManualDoneMsg".Translate(SMFormat.Exact(got)), this, MessageTypeDefOf.PositiveEvent, false);
                    }
                    else
                    {
                        Messages.Message("SM_SupplyCrateManualNoneMsg".Translate(), this, MessageTypeDefOf.NeutralEvent, false);
                    }
                }
            };

            if (innerContainer != null && innerContainer.Count > 0)
            {
                yield return new Command_Action
                {
                    defaultLabel = "SM_SupplyCrateUnloadLabel".Translate(),
                    defaultDesc = "SM_SupplyCrateUnloadDesc".Translate(),
                    icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_Hopper", false) ?? BaseContent.BadTex,
                    action = delegate
                    {
                        int dropped = TryUnloadAllSupplies();
                        if (dropped > 0)
                        {
                            Messages.Message("SM_SupplyCrateUnloadedMsg".Translate(SMFormat.Exact(dropped)), this, MessageTypeDefOf.PositiveEvent, false);
                        }
                    }
                };
            }
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!string.IsNullOrEmpty(baseStr)) sb.AppendLine(baseStr);

            sb.AppendLine("SM_SupplyCrateInspectStored".Translate(
                innerContainer != null ? innerContainer.Count : 0,
                SMSupplyCrateScheduleLogic.MaxCrateStacks,
                SMFormat.Exact(TotalStoredItems())));

            if (supplyMode != 0)
            {
                sb.Append(SupplyKey(supplyMode).Translate()).Append("  ")
                  .Append((autoResupplyEnabled ? "SM_SupplyCrateAutoOn" : "SM_SupplyCrateAutoOff").Translate());
                if (LocalStatus() != SMGridOfflineReason.None) sb.Append("  ").Append("SM_GlobalGridStatusOffline".Translate());
                return sb.ToString().TrimEnd();
            }
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            float hrs = SMSupplyCrateScheduleLogic.TicksUntilNextDue(now, nextDueTick, intervalDays) / 2500f;
            sb.AppendLine("SM_SupplyCrateInspectSchedule".Translate(
                intervalDays,
                (autoResupplyEnabled ? "SM_SupplyCrateAutoOn" : "SM_SupplyCrateAutoOff").Translate(),
                hrs.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)));

            WorldComponent_SMGlobalGrid grid = WorldComponent_SMGlobalGrid.Get();
            SMGridOfflineReason reason = grid != null ? grid.GetSupplyCrateLinkStatus(this) : SMGridOfflineReason.GlobalDisabled;
            if (reason == SMGridOfflineReason.None)
            {
                sb.Append("SM_SupplyCrateInspectOnline".Translate(quotas.Count));
            }
            else
            {
                sb.Append("SM_SupplyCrateInspectOffline".Translate(Dialog_SMGlobalGrid.FormatOfflineReasonPublic(reason)));
            }
            return sb.ToString().TrimEnd();
        }
    }
}
