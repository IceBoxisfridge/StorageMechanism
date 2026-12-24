using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // Core state of the map-wide storage pool: persistent fields, container/unit
    // registration, evacuation & rescue, and deposit/intake paths.
    public sealed partial class MapComponent_StoragePool : MapComponent, IThingHolder
    {
        private const int CurrentSchemaVersion = 1;
        private const int ReservationTimeoutTicks = 15000;
        private const int RecoveryDropBatchSize = 8;

        private sealed class OutgoingClaim
        {
            public object Owner;
            public Thing Stack;
            public int Count;
            public int ExpiryTick;
        }

        private int schemaVersion = CurrentSchemaVersion;
        private ThingOwner<Thing> recoveryContainer;
        private ThingOwner<Thing> txStaging;
        private SMTransactionJournal txJournal = new SMTransactionJournal();
        private SMReabsorbLeaseTable reabsorbLeases = new SMReabsorbLeaseTable();
        private SMCryoVault cryoVault;
        private SMAuditLog auditLog = new SMAuditLog();
        private SMSelfHealReport lastSelfHealReport = new SMSelfHealReport();
        private bool onboardingShown;
        private readonly SMLedgerEngine<Thing, Building_SMStorageUnit> ledger;
        private int txActiveDepth;
        private SMReadinessMode readinessMode = SMReadinessMode.Normal;
        private IntVec3 lastEvacuateCell = IntVec3.Invalid;

        private readonly List<Building_SMStorageUnit> units = new List<Building_SMStorageUnit>();
        private readonly List<ISMTerminal> terminals = new List<ISMTerminal>();
        private readonly List<Building_SMHopper> hoppers = new List<Building_SMHopper>();

        private readonly List<OutgoingClaim> claims = new List<OutgoingClaim>();
        private readonly Dictionary<Thing, int> reservedTotals = new Dictionary<Thing, int>();

        private bool indexDirty = true;
        private readonly Dictionary<ThingDef, List<Thing>> stacksByDef = new Dictionary<ThingDef, List<Thing>>();
        private readonly Dictionary<ThingDef, long> countsByDef = new Dictionary<ThingDef, long>();

        public long Revision { get; private set; } = 1;
        public SMReadinessMode ReadinessMode => readinessMode;
        public SMCryoVault CryoVault => cryoVault;
        public bool HasCryoItems => cryoVault != null && cryoVault.HasFrozenItems;
        public SMAuditLog AuditLog => auditLog;
        public SMSelfHealReport LastSelfHealReport => lastSelfHealReport;
        public bool OnboardingShown => onboardingShown;
        public int ActiveClaimCount => claims.Count;
        public int ActiveHopperCount { get { int n = 0; foreach (Building_SMHopper h in hoppers) if (h != null && h.Spawned && !h.Destroyed) n++; return n; } }
        public bool AllowsHopperContactAbsorb => SMReadinessLogic.AllowsHopperContactAbsorb(readinessMode);
        public bool AllowsHopperRangeAbsorb => SMReadinessLogic.AllowsHopperRangeAbsorb(readinessMode);
        public bool AllowsAutoWithdraw => SMReadinessLogic.AllowsAutoWithdraw(readinessMode);
        public bool AllowsAmmoAndCombatMed => SMReadinessLogic.AllowsAmmoAndCombatMed(readinessMode);

        public int SetReadinessMode(SMReadinessMode next)
        {
            readinessMode = SMReadinessLogic.Clamp((int)next);
            int released = readinessMode == SMReadinessMode.EmergencySilent ? ReleaseAllOutgoing() : 0;
            MarkDirty();
            RecordAudit(SMAuditKind.ReadinessChange, null, released, readinessMode.ToString());
            return released;
        }

        public IThingHolder ParentHolder => map;
        public IReadOnlyList<Building_SMStorageUnit> Units => units;
        public IReadOnlyList<ISMTerminal> Terminals => terminals;
        public int CommittedTxCount => txJournal != null ? txJournal.CommittedCount : 0;
        public int RolledBackTxCount => txJournal != null ? txJournal.RolledBackCount : 0;
        public int PendingTxCount => txJournal != null ? txJournal.PendingCount : 0;
        public int TxStagingCount => txStaging != null ? txStaging.Count : 0;
        internal ThingOwner<Thing> RecoveryContainer => recoveryContainer;
        internal ThingOwner<Thing> TxStaging => txStaging;
        public int ActiveReabsorbLeaseCount => reabsorbLeases != null ? reabsorbLeases.ActiveCount : 0;

        public MapComponent_StoragePool(Map map) : base(map)
        {
            recoveryContainer = new ThingOwner<Thing>(this, false, LookMode.Deep)
            {
                dontTickContents = true
            };
            txStaging = new ThingOwner<Thing>(this, false, LookMode.Deep)
            {
                dontTickContents = true
            };
            ledger = new SMLedgerEngine<Thing, Building_SMStorageUnit>(new SMThingLedgerItemOps(), new SMThingLedgerUnitOps());
            cryoVault = new SMCryoVault(this);
        }

        public static MapComponent_StoragePool Get(Map map)
        {
            return map != null ? map.GetComponent<MapComponent_StoragePool>() : null;
        }

        public ThingOwner GetDirectlyHeldThings()
        {
            return recoveryContainer;
        }

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
            if (txStaging != null)
            {
                ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, txStaging);
            }
            if (cryoVault != null) outChildren.Add(cryoVault);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref intakeFilter, "smIntakeFilter"); Scribe_Values.Look(ref intakeFilterConfigured, "smIntakeFilterConfigured", intakeFilter != null);
            Scribe_Values.Look(ref schemaVersion, "schemaVersion", CurrentSchemaVersion);
            Scribe_Values.Look(ref lastEvacuateCell, "lastEvacuateCell", IntVec3.Invalid);
            Scribe_Values.Look(ref readinessMode, "readinessMode", SMReadinessMode.Normal);
            Scribe_Deep.Look(ref recoveryContainer, "recoveryContainer", this);
            if (recoveryContainer == null)
            {
                recoveryContainer = new ThingOwner<Thing>(this);
            }
            recoveryContainer.dontTickContents = true;
            // Deep (not reference) serialization keeps mid-transaction items alive across a
            // save/load, exactly like recoveryContainer.
            Scribe_Deep.Look(ref txStaging, "txStaging", this);
            if (txStaging == null)
            {
                txStaging = new ThingOwner<Thing>(this);
            }
            txStaging.dontTickContents = true;
            Scribe_Deep.Look(ref txJournal, "txJournal");
            if (txJournal == null)
            {
                txJournal = new SMTransactionJournal();
            }
            Scribe_Deep.Look(ref reabsorbLeases, "reabsorbLeases");
            if (reabsorbLeases == null)
            {
                reabsorbLeases = new SMReabsorbLeaseTable();
            }
            Scribe_Deep.Look(ref cryoVault, "cryoVault", this);
            if (cryoVault == null) cryoVault = new SMCryoVault(this); else cryoVault.SetParentHolder(this);
            Scribe_Deep.Look(ref auditLog, "auditLog");
            if (auditLog == null) auditLog = new SMAuditLog();
            Scribe_Deep.Look(ref lastSelfHealReport, "lastSelfHealReport");
            if (lastSelfHealReport == null) lastSelfHealReport = new SMSelfHealReport();
            Scribe_Values.Look(ref onboardingShown, "onboardingShown", false); ExposeResilienceData();
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                schemaVersion = CurrentSchemaVersion;
                readinessMode = SMReadinessLogic.Clamp((int)readinessMode);
                MarkDirty();
            }
        }

        public void MarkDirty()
        {
            indexDirty = true;
            Revision++;
        }

        public override void FinalizeInit() { base.FinalizeInit(); EnsureDefaultIntakeFilter(); SMGhostSelfHealer.RunStagedSelfHeal(this); }

        public override void MapComponentOnGUI()
        {
            base.MapComponentOnGUI();
            UnityEngine.Event ev = UnityEngine.Event.current;
            if (ev == null || ev.type != UnityEngine.EventType.KeyDown || ev.control || ev.alt || ev.command) return;
            if (Find.CurrentMap != map || SMKeyBindingDefOf.SM_OpenVaultHotkey == null) return;
            if (UnityEngine.GUIUtility.keyboardControl != 0 || (Find.WindowStack != null && Find.WindowStack.WindowsForcePause)) return;
            if (!SMKeyBindingDefOf.SM_OpenVaultHotkey.KeyDownEvent) return;
            Dialog_SMInventory open = Find.WindowStack.Windows.OfType<Dialog_SMInventory>().FirstOrDefault();
            if (open != null) { open.Close(); ev.Use(); return; }
            if (ActiveUnitCount > 0 || ActiveTerminalCount > 0 || HasCryoItems) { Find.WindowStack.Add(new Dialog_SMInventory(map, GetFallbackDropCell())); ev.Use(); }
        }

        public void RecordAudit(SMAuditKind kind, string defName, int count, string detail)
        {
            try { if (auditLog == null) auditLog = new SMAuditLog(); int t = NowTick(); auditLog.Record(t, kind, defName, count, detail); SMVisualThemeService.NotifyAuditProgress(map, kind, count, detail); DispatchOrDeferAuditEvent(t, kind, defName, count, detail); }
            catch (Exception ex) { Bootstrap.ReportError("RecordAudit", ex); }
        }

        public void MarkOnboardingShown() { onboardingShown = true; }
        internal void SetSelfHealReport(SMSelfHealReport report) { lastSelfHealReport = report ?? new SMSelfHealReport(); }

        public void FreezeUnitToCryo(Building_SMStorageUnit unit, IntVec3 origin)
        {
            if (unit?.InnerContainer == null || cryoVault == null) return;
            for (int i = unit.InnerContainer.Count - 1; i >= 0; i--) ReleaseClaimsForStack(unit.InnerContainer[i]);
            bool vacuumBiome = SMFeatureGate.Odyssey && map != null && map.Biome != null && map.Biome.inVacuum;
            if (SMFeatureGate.Odyssey && SMBlackboxLogic.ShouldDeployBlackbox(unit.IsShipboard, vacuumBiome, ActiveUnitCount, unit.UsedSlots)
                && Building_SMBlackboxPod.TryDeployFromUnit(map, unit, origin, out _) && unit.InnerContainer.Count == 0)
            { MarkDirty(); map?.resourceCounter?.UpdateResourceCounts(); return; }
            int stacks = cryoVault.SealFromOwner(unit.InnerContainer, out long items);
            if (unit.InnerContainer.Count > 0) EvacuateUnit(unit, origin);
            if (stacks <= 0) return;
            MarkDirty();
            map?.resourceCounter?.UpdateResourceCounts();
            RecordAudit(SMAuditKind.FreezeCryo, null, (int)Math.Min(int.MaxValue, items), unit.LabelCap);
            Messages.Message("SM_CryoSealedMsg".Translate(unit.LabelCap, stacks, SMFormat.Exact(items)), MessageTypeDefOf.CautionInput, false);
        }

        public int ThawCryoVaultWithFeedback()
        {
            if (cryoVault == null) return 0;
            int stacks = cryoVault.ThawAllToPool(this, out long items, out int remain);
            if (stacks > 0) RecordAudit(SMAuditKind.ThawCryo, null, (int)Math.Min(int.MaxValue, items), "thawed");
            MarkDirty();
            map?.resourceCounter?.UpdateResourceCounts();
            if (stacks == 0) Messages.Message("SM_CryoThawNoneFull".Translate(remain), MessageTypeDefOf.RejectInput, false);
            else if (remain == 0) Messages.Message("SM_CryoThawSuccessAll".Translate(stacks, SMFormat.Exact(items)), MessageTypeDefOf.PositiveEvent, false);
            else Messages.Message("SM_CryoThawPartial".Translate(stacks, SMFormat.Exact(items), remain), MessageTypeDefOf.PositiveEvent, false);
            return stacks;
        }
        internal int FlushStagingForSelfHeal() { int before = txStaging != null ? txStaging.Count : 0; FlushStagingIfIdle(); return before; }
        internal int PruneStaleClaimsAndLeasesForSelfHeal() { int before = claims.Count; for (int i = claims.Count - 1; i >= 0; i--) { Thing t = claims[i].Stack; if (t == null || t.Destroyed || !(t.holdingOwner?.Owner is Building_SMStorageUnit u) || !u.IsActive) { if (t != null) AdjustReservedTotal(t, -claims[i].Count); claims.RemoveAt(i); } } reabsorbLeases?.PruneExpired(NowTick()); return before - claims.Count; }

        public bool IsProtectedFromReabsorb(Thing item)
        {
            if (item == null || reabsorbLeases == null)
            {
                return false;
            }
            int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            return reabsorbLeases.IsProtected(item, tick);
        }

        public void GrantReabsorbLease(Thing item, int durationTicks = 1800)
        {
            if (reabsorbLeases == null)
            {
                reabsorbLeases = new SMReabsorbLeaseTable();
            }
            int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            reabsorbLeases.GrantLease(item, tick, durationTicks);
        }

        public float GetReabsorbLeaseSeconds(Thing item)
        {
            if (item == null || reabsorbLeases == null)
            {
                return 0f;
            }
            int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            return reabsorbLeases.RemainingSeconds(item, tick);
        }

        public void RegisterUnit(Building_SMStorageUnit unit)
        {
            if (unit != null && !units.Contains(unit))
            {
                units.Add(unit);
                units.Sort((a, b) => a.thingIDNumber.CompareTo(b.thingIDNumber));
                MarkDirty(); SMVisualThemeService.SyncMapPeakCapacity(map);
            }
        }

        public void UnregisterUnit(Building_SMStorageUnit unit)
        {
            if (unit != null && units.Remove(unit))
            {
                MarkDirty();
            }
        }

        public void RegisterTerminal(ISMTerminal terminal)
        {
            if (terminal != null && !terminals.Contains(terminal))
            {
                terminals.Add(terminal);
                Revision++;
            }
        }

        public void UnregisterTerminal(ISMTerminal terminal)
        {
            if (terminal != null && terminals.Remove(terminal))
            {
                Revision++;
            }
        }

        public void RegisterHopper(Building_SMHopper hopper)
        {
            if (hopper != null && !hoppers.Contains(hopper))
            {
                hoppers.Add(hopper);
            }
        }

        public void UnregisterHopper(Building_SMHopper hopper)
        {
            if (hopper != null)
            {
                hoppers.Remove(hopper);
            }
        }

        public void ReleaseClaimsForUnit(Building_SMStorageUnit unit)
        {
            ThingOwner<Thing> src = unit?.InnerContainer;
            if (src == null) return;
            for (int i = src.Count - 1; i >= 0; i--) ReleaseClaimsForStack(src[i]);
        }

        public void EvacuateUnit(Building_SMStorageUnit unit, IntVec3 dropOrigin)
        {
            if (unit == null)
            {
                return;
            }
            ThingOwner<Thing> src = unit.InnerContainer;
            if (src == null || src.Count == 0)
            {
                return;
            }
            if (dropOrigin.IsValid)
            {
                lastEvacuateCell = dropOrigin;
            }
            for (int i = src.Count - 1; i >= 0; i--)
            {
                Thing item = src[i];
                if (item == null || item.Destroyed)
                {
                    continue;
                }
                ReleaseClaimsForStack(item);
                src.TryTransferToContainer(item, recoveryContainer, item.stackCount, false);
            }
            MarkDirty();
        }

        public void RescueOrphan(Thing item, IntVec3 preferredCell)
        {
            if (item == null || item.Spawned || item.Destroyed || item.stackCount <= 0)
            {
                return;
            }
            item.holdingOwner?.Remove(item);
            if (preferredCell.IsValid)
            {
                lastEvacuateCell = preferredCell;
            }
            if (recoveryContainer.TryAdd(item, false))
            {
                return;
            }
            IntVec3 cell = preferredCell.IsValid && map != null && preferredCell.InBounds(map)
                ? preferredCell
                : GetFallbackDropCell();
            if (map != null && SMSafeDropResolver.TryResolveDropCell(map, cell, item, out IntVec3 safeCell, out _))
            {
                GenPlace.TryPlaceThing(item, safeCell, map, ThingPlaceMode.Direct, LeasePlacement);
            }
        }

        public void RescueAllFromTempOwner(ThingOwner temp, IntVec3 preferredCell)
        {
            if (temp == null || temp.Count == 0)
            {
                return;
            }
            for (int i = temp.Count - 1; i >= 0; i--)
            {
                Thing t = temp[i];
                temp.Remove(t);
                RescueOrphan(t, preferredCell);
            }
        }

        private IntVec3 GetFallbackDropCell()
        {
            for (int i = 0; i < terminals.Count; i++)
            {
                if (terminals[i] != null && terminals[i].AsBuilding != null && terminals[i].AsBuilding.Spawned)
                {
                    return terminals[i].DropCell;
                }
            }
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] != null && units[i].Spawned)
                {
                    return units[i].Position;
                }
            }
            return map != null ? map.Center : IntVec3.Invalid;
        }

        public int TryStoreSpawned(Thing item)
        {
            if (item == null || item.Destroyed || !item.Spawned || item.Map != map || item.stackCount <= 0 || item.def == null || item.def.category != ThingCategory.Item || item is Pawn || item is Corpse) return 0;
            List<Building_SMStorageUnit> active = CollectActiveUnits();
            if (active.Count == 0 || !CanAcceptAnyOf(item))
            {
                return 0;
            }
            IntVec3 origin = item.Position;
            // Root the exact Thing inside the D0 staging container before touching units.
            item.DeSpawn(DestroyMode.Vanish);
            if (txStaging == null || !txStaging.TryAdd(item, false))
            {
                if (!GenPlace.TryPlaceThing(item, origin, map, ThingPlaceMode.Near, LeasePlacement) && !item.Spawned && !item.Destroyed && item.stackCount > 0)
                {
                    RescueOrphan(item, origin);
                }
                return 0;
            }
            return ExecuteStagedDeposit(item, active, "map", origin);
        }

        public int TryStoreSpawnedCount(Thing item, int maxCount)
        {
            if (item == null || item.Destroyed || !item.Spawned || item.Map != map || item.stackCount <= 0 || maxCount <= 0 || item.def == null || item.def.category != ThingCategory.Item || item is Pawn || item is Corpse) return 0;
            if (SMThingLedgerItemOps.IsUniqueInstance(item)) return maxCount >= item.stackCount ? TryStoreSpawned(item) : 0;
            if (maxCount >= item.stackCount) return TryStoreSpawned(item);
            List<Building_SMStorageUnit> active = CollectActiveUnits();
            if (active.Count == 0) return 0;
            int acceptable = ComputeAcceptableCount(item);
            int take = Math.Min(maxCount, Math.Min(item.stackCount, acceptable));
            if (take <= 0) return 0;
            if (take >= item.stackCount) return TryStoreSpawned(item);
            IntVec3 origin = item.Position;
            Thing split = item.SplitOff(take);
            if (split == null || split.Destroyed || split.stackCount <= 0) return 0;
            if (txStaging == null || !txStaging.TryAdd(split, false))
            {
                if (!GenPlace.TryPlaceThing(split, origin, map, ThingPlaceMode.Near, LeasePlacement) && !split.Spawned && !split.Destroyed && split.stackCount > 0)
                {
                    RescueOrphan(split, origin);
                }
                return 0;
            }
            return ExecuteStagedDeposit(split, active, "map", origin);
        }

        public int TryStoreFromOwner(ThingOwner source, Thing item, int count)
        {
            if (source == null || item == null || item.Destroyed || count <= 0 || !source.Contains(item) || item.def == null || item.def.category != ThingCategory.Item || item is Pawn || item is Corpse) return 0;
            if (SMThingLedgerItemOps.IsUniqueInstance(item) && count < item.stackCount) return 0;
            int want = Math.Min(count, item.stackCount);
            List<Building_SMStorageUnit> active = CollectActiveUnits();
            if (want <= 0 || active.Count == 0 || !CanAcceptAnyOf(item))
            {
                return 0;
            }
            IntVec3 fallback = item.Spawned ? item.Position : GetFallbackDropCell();
            Thing taken = source.Take(item, want);
            if (taken == null)
            {
                return 0;
            }
            bool stagedOk = false;
            try
            {
                stagedOk = txStaging != null && txStaging.TryAdd(taken, false);
            }
            catch (Exception ex)
            {
                Log.Error("[StorageMechanism] TryStoreFromOwner staging failed: " + ex);
                stagedOk = false;
            }
            if (!stagedOk)
            {
                bool restored = false;
                try
                {
                    if (!taken.Destroyed && taken.stackCount > 0 && !ReferenceEquals(taken.holdingOwner, source))
                    {
                        taken.holdingOwner?.Remove(taken);
                        restored = source.TryAdd(taken, true);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("[StorageMechanism] TryStoreFromOwner restore to source failed: " + ex);
                }
                if (!restored && !taken.Destroyed && taken.stackCount > 0 && taken.holdingOwner == null && !taken.Spawned)
                {
                    RescueOrphan(taken, fallback);
                }
                return 0;
            }
            return ExecuteStagedDeposit(taken, active, "owner", fallback, source);
        }
    }
}
