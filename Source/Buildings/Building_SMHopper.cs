using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed class Building_SMHopper : Building_Storage
    {
        private const int MaxDiagnosticsEntries = 12;

        private SMHopperFilterConfig filterConfig = new SMHopperFilterConfig();
        private readonly List<SMHopperRejectEntry> lastRejections = new List<SMHopperRejectEntry>(MaxDiagnosticsEntries);
        private readonly List<IntVec3> scanCellsBuffer = new List<IntVec3>(81);
        private readonly HashSet<IntVec3> ownCellsSet = new HashSet<IntVec3>();
        private readonly List<Thing> cellSnapshot = new List<Thing>(16);
        private readonly Dictionary<ThingDef, int> groundTotalsByDef = new Dictionary<ThingDef, int>();

        private CompPowerTrader powerComp;
        private CompFlickable flickComp;
        private bool pendingImmediateAbsorb;

        public SMHopperFilterConfig FilterConfig => filterConfig;

        public IReadOnlyList<SMHopperRejectEntry> LastRejections => lastRejections;

        public static bool IsRangeAbsorbUnlocked
        {
            get
            {
                ResearchProjectDef proj = DefDatabase<ResearchProjectDef>.GetNamedSilentFail("SM_Research_Tier2");
                return proj != null && proj.IsFinished;
            }
        }

        public int EffectiveAbsorbRadius => SMHopperFilterEvaluator.EffectiveRadius(
            filterConfig != null ? filterConfig.absorbRadius : 0,
            IsRangeAbsorbUnlocked);

        private bool IsPoweredByEmergencyBus =>
            Spawned && !Destroyed && Map != null &&
            powerComp != null && powerComp.PowerNet != null &&
            SMResilienceLogic.IsSolarFlareActive(Map) &&
            (MapComponent_StoragePool.Get(Map)?.HasActiveSupercapBackupOnNet(powerComp.PowerNet) ?? false);

        public bool IsPowered => (powerComp == null || powerComp.PowerOn || IsPoweredByEmergencyBus) && (flickComp == null || flickComp.SwitchIsOn);

        public bool IsActive => Spawned && !Destroyed && Faction == Faction.OfPlayer && IsPowered && !this.IsForbidden(Faction.OfPlayer) && !FireUtility.IsBurning(this);

        public bool AllowsHaulItem(Thing item, MapComponent_StoragePool pool)
            => SMHopperHaulGuard.AllowsHaulItem(this, filterConfig, item, pool);

        public void SyncFromMapFilter(ThingFilter mapFilter)
        {
            StorageSettings ss = GetStoreSettings();
            if (ss?.filter == null) return;
            if (mapFilter == null) ss.filter.SetAllowAll(GetParentStoreSettings()?.filter);
            else if (!ReferenceEquals(mapFilter, ss.filter)) ss.filter.CopyAllowancesFrom(mapFilter);
            if (Spawned && Map != null) Notify_SettingsChanged();
        }

        public void SyncPriorityFromMap(StoragePriority priority)
        {
            StorageSettings ss = GetStoreSettings();
            if (ss != null && ss.Priority != priority) ss.Priority = priority;
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            powerComp = GetComp<CompPowerTrader>();
            flickComp = GetComp<CompFlickable>();
            if (filterConfig == null) filterConfig = new SMHopperFilterConfig();
            filterConfig.Clamp();
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            pool?.RegisterHopper(this);
            if (pool != null)
            {
                SyncFromMapFilter(pool.IntakeFilter);
                SyncPriorityFromMap(pool.HopperPriority);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref filterConfig, "smFilterConfig");
            if (filterConfig == null) filterConfig = new SMHopperFilterConfig();
            filterConfig.Clamp();
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            MapComponent_StoragePool.Get(Map)?.UnregisterHopper(this);
            lastRejections.Clear();
            base.DeSpawn(mode);
        }

        protected override void Tick()
        {
            base.Tick();
            if (!IsActive) return;
            int interval = StorageMechanismMod.Settings != null
                ? SMCapacityMath.ClampHopperTicks(StorageMechanismMod.Settings.hopperIntervalTicks)
                : SMCapacityMath.DefaultHopperTicks;
            MapComponent_StoragePool throttlePool = MapComponent_StoragePool.Get(Map);
            if (throttlePool != null && throttlePool.IsOverloadThrottled) interval *= 3;
            if (!pendingImmediateAbsorb && !this.IsHashIntervalTick(interval)) return;
            pendingImmediateAbsorb = false;
            AbsorbCellItems();
        }

        public override void Notify_ReceivedThing(Thing newItem)
        {
            base.Notify_ReceivedThing(newItem);
            // Defer DeSpawn/SplitOff to next Tick so vanilla's placement toil finishes cleanly without re-entrancy.
            if (IsActive && newItem != null) pendingImmediateAbsorb = true;
        }

        private void CollectScanCells(Map map, int radius)
        {
            scanCellsBuffer.Clear();
            ownCellsSet.Clear();
            List<IntVec3> own = AllSlotCellsList();
            for (int i = 0; i < own.Count; i++)
            {
                IntVec3 c = own[i];
                if (c.InBounds(map) && !c.Fogged(map) && ownCellsSet.Add(c))
                {
                    scanCellsBuffer.Add(c);
                }
            }
            if (radius > 0)
            {
                foreach (IntVec3 c in GenRadial.RadialCellsAround(Position, radius, true))
                {
                    if (c.InBounds(map) && !c.Fogged(map) && !ownCellsSet.Contains(c))
                    {
                        scanCellsBuffer.Add(c);
                    }
                }
            }
        }

        private void PrecomputeGroundTotals(Map map)
        {
            groundTotalsByDef.Clear();
            for (int c = 0; c < scanCellsBuffer.Count; c++)
            {
                IntVec3 cell = scanCellsBuffer[c];
                bool isRange = !ownCellsSet.Contains(cell);
                if (isRange)
                {
                    SMForeignStorageDetector.ClassifyRangeCell(map, cell, this, out bool isForeign, out bool isBldg);
                    if (isForeign || isBldg) continue;
                }
                List<Thing> things = cell.GetThingList(map);
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t == null || t.Destroyed || !t.Spawned || t.def == null || t.def.category != ThingCategory.Item) continue;
                    if (t is Pawn || t is Corpse || t.IsForbidden(Faction.OfPlayer)) continue;
                    groundTotalsByDef.TryGetValue(t.def, out int cur);
                    long sum = (long)cur + t.stackCount;
                    groundTotalsByDef[t.def] = sum > int.MaxValue ? int.MaxValue : (int)sum;
                }
            }
        }

        private void AbsorbCellItems()
        {
            Map map = Map;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (map == null || pool == null) return;
            if (filterConfig == null) filterConfig = new SMHopperFilterConfig();
            filterConfig.Clamp();

            lastRejections.Clear();
            CollectScanCells(map, EffectiveAbsorbRadius);

            bool trackKeepStock = filterConfig.keepStockCount > 0;
            if (trackKeepStock) PrecomputeGroundTotals(map);

            SMReadinessMode mode = pool.ReadinessMode;
            StorageSettings storeSettings = GetStoreSettings();

            for (int c = 0; c < scanCellsBuffer.Count; c++)
            {
                IntVec3 cell = scanCellsBuffer[c];
                bool isRange = !ownCellsSet.Contains(cell);
                bool isForeign = false;
                bool isBuilding = false;
                if (isRange) SMForeignStorageDetector.ClassifyRangeCell(map, cell, this, out isForeign, out isBuilding);

                List<Thing> cellThings = cell.GetThingList(map);
                cellSnapshot.Clear();
                for (int i = 0; i < cellThings.Count; i++)
                {
                    Thing t = cellThings[i];
                    if (t != null && !t.Destroyed && t.Spawned && t.def != null && t.def.category == ThingCategory.Item
                        && !(t is Pawn) && !(t is Corpse))
                    {
                        cellSnapshot.Add(t);
                    }
                }

                for (int i = 0; i < cellSnapshot.Count; i++)
                {
                    ProcessCandidateItem(cellSnapshot[i], cell, isRange, isForeign, isBuilding, mode, storeSettings, pool, trackKeepStock);
                }
            }
        }

        private void ProcessCandidateItem(
            Thing item,
            IntVec3 cell,
            bool isRange,
            bool isForeign,
            bool isBuilding,
            SMReadinessMode mode,
            StorageSettings storeSettings,
            MapComponent_StoragePool pool,
            bool trackKeepStock)
        {
            if (item == null || item.Destroyed || !item.Spawned || item.stackCount <= 0) return;

            bool isReserved = (Map.reservationManager != null && Map.reservationManager.IsReservedByAnyoneOf(item, Faction.OfPlayer))
                || (Map.physicalInteractionReservationManager != null && Map.physicalInteractionReservationManager.IsReserved(item));

            bool isTainted = item is Apparel ap && ap.WornByCorpse;
            bool isBiocoded = CompBiocodable.IsBiocoded(item);
            bool isBiocodedWhitelisted = isBiocoded && SMBiocodedWhitelist.IsWhitelisted(item);

            bool hasQuality = item.TryGetQuality(out QualityCategory quality);
            bool usesHp = item.def.useHitPoints && item.MaxHitPoints > 0;
            float hpPct = usesHp ? (float)item.HitPoints / item.MaxHitPoints : 1f;

            bool allowedByStore = storeSettings == null || storeSettings.AllowedToAccept(item) || (isBiocodedWhitelisted && pool.AllowsIntake(item) && (GetParentStoreSettings()?.AllowedToAccept(item) ?? true));
            bool hasLease = pool.IsProtectedFromReabsorb(item);
            int leaseSec = hasLease ? Mathf.CeilToInt(pool.GetReabsorbLeaseSeconds(item)) : 0;

            int groundTotal = item.stackCount;
            if (trackKeepStock && item.def != null && groundTotalsByDef.TryGetValue(item.def, out int tracked))
            {
                groundTotal = tracked;
            }

            // Avoid calling ComputeAcceptableCount unless earlier cheap gates pass.
            SMHopperItemFacts facts = new SMHopperItemFacts
            {
                IsRangeCell = isRange,
                IsForeignStorageCell = isForeign,
                IsBuildingOccupiedCell = isBuilding,
                IsForbidden = item.IsForbidden(Faction.OfPlayer),
                IsReservedByPawn = isReserved,
                IsTaintedApparel = isTainted,
                IsBiocoded = isBiocoded,
                IsBiocodedWhitelisted = isBiocodedWhitelisted,
                HasQuality = hasQuality,
                Quality = quality,
                UsesHitPoints = usesHp,
                HitPointsPct = hpPct,
                AllowedByStorageFilter = allowedByStore,
                HasReabsorbLease = hasLease,
                LeaseSecondsRemaining = leaseSec,
                StackCount = item.stackCount,
                GroundDefTotal = groundTotal,
                PoolAcceptableCount = item.stackCount
            };

            SMHopperFilterConfig effectiveCfg = filterConfig.ForCoreDelegation();
            SMHopperEvalResult preEval = SMHopperFilterEvaluator.Evaluate(effectiveCfg, mode, facts);
            if (!preEval.Accepted)
            {
                RecordRejection(item, cell, preEval.Reason, preEval.DetailInt);
                return;
            }

            if (!pool.AllowsIntake(item))
            {
                RecordRejection(item, cell, SMHopperRejectReason.MapFilterDisallowed, 0);
                return;
            }
            facts.PoolAcceptableCount = pool.ComputeAcceptableCount(item);
            SMHopperEvalResult eval = SMHopperFilterEvaluator.Evaluate(effectiveCfg, mode, facts);
            if (!eval.Accepted)
            {
                RecordRejection(item, cell, eval.Reason, eval.DetailInt);
                return;
            }

            int stored = pool.TryStoreSpawnedCount(item, eval.AbsorbCount);
            if (stored > 0)
            {
                if (trackKeepStock && item.def != null && groundTotalsByDef.TryGetValue(item.def, out int prev))
                {
                    groundTotalsByDef[item.def] = Math.Max(0, prev - stored);
                }
                if (trackKeepStock && !item.Destroyed && item.Spawned && item.stackCount > 0)
                {
                    RecordRejection(item, cell, SMHopperRejectReason.KeepStockReserved, filterConfig.keepStockCount);
                }
            }
            else
            {
                RecordRejection(item, cell, SMHopperRejectReason.PoolFull, 0);
            }
        }

        private void RecordRejection(Thing item, IntVec3 cell, SMHopperRejectReason reason, int detailInt)
        {
            if (reason == SMHopperRejectReason.None || lastRejections.Count >= MaxDiagnosticsEntries || item == null) return;
            string label = item.LabelShortCap;
            for (int i = 0; i < lastRejections.Count; i++)
            {
                SMHopperRejectEntry existing = lastRejections[i];
                if (existing.Cell == cell && existing.Reason == reason && existing.ItemLabel == label) return;
            }
            lastRejections.Add(new SMHopperRejectEntry
            {
                ItemLabel = label,
                Reason = reason,
                DetailInt = detailInt,
                Cell = cell
            });
        }

        public override void DrawExtraSelectionOverlays()
        {
            base.DrawExtraSelectionOverlays();
            int radius = EffectiveAbsorbRadius;
            if (radius <= 0 || !Spawned || Map == null) return;
            List<IntVec3> cells = new List<IntVec3>(81);
            foreach (IntVec3 c in GenRadial.RadialCellsAround(Position, radius, true))
            {
                if (c.InBounds(Map) && !c.Fogged(Map)) cells.Add(c);
            }
            if (cells.Count == 0) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            SMReadinessMode mode = pool != null ? pool.ReadinessMode : SMReadinessMode.Normal;
            Color edgeColor = mode == SMReadinessMode.EmergencySilent
                ? new Color(0.92f, 0.28f, 0.25f, 0.85f)
                : (mode == SMReadinessMode.CombatDefense
                    ? new Color(0.96f, 0.65f, 0.18f, 0.85f)
                    : new Color(0.28f, 0.90f, 0.86f, 0.85f));
            GenDraw.DrawFieldEdges(cells, edgeColor);
        }

        public override void DrawGUIOverlay()
        {
            base.DrawGUIOverlay();
            if (!Spawned || Map == null || Find.CurrentMap != Map) return;
            if (Find.CameraDriver == null || Find.CameraDriver.CurrentZoom > CameraZoomRange.Middle) return;
            if (Find.Selector == null || !Find.Selector.IsSelected(this) || lastRejections.Count == 0) return;
            try
            {
                IntVec3 mouseCell = UI.MouseCell();
                if (!mouseCell.InBounds(Map)) return;
                for (int i = 0; i < lastRejections.Count; i++)
                {
                    SMHopperRejectEntry entry = lastRejections[i];
                    if (entry != null && entry.Cell == mouseCell)
                    {
                        string reasonText = SMHopperFilterEvaluator.FormatReason(entry.Reason, entry.DetailInt);
                        GenMapUI.DrawThingLabel(GenMapUI.LabelDrawPosFor(mouseCell),
                            "SM_HoverRejectLabel".Translate(reasonText), new Color(1f, 0.78f, 0.35f, 0.95f));
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("HopperDrawGUIOverlay", ex);
            }
        }

        private Command_Action CreateRangeGizmo()
        {
            bool unlocked = IsRangeAbsorbUnlocked;
            int eff = EffectiveAbsorbRadius;
            Command_Action cmd = new Command_Action
            {
                defaultLabel = eff > 0
                    ? "SM_HopperRangeGizmoLabel".Translate(eff)
                    : "SM_HopperRangeGizmoContact".Translate(),
                defaultDesc = "SM_HopperRangeGizmoDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_Hopper", false) ?? BaseContent.BadTex,
                action = delegate
                {
                    List<FloatMenuOption> opts = new List<FloatMenuOption>(6);
                    for (int r = SMHopperFilterConfig.MinRadius; r <= SMHopperFilterConfig.MaxRadius; r++)
                    {
                        int radiusChoice = r;
                        string optLabel = radiusChoice == 0
                            ? "SM_HopperRangeOptionContact".Translate().ToString()
                            : "SM_HopperRangeOptionCells".Translate(radiusChoice).ToString();
                        opts.Add(new FloatMenuOption(optLabel, delegate
                        {
                            filterConfig.absorbRadius = radiusChoice;
                            filterConfig.Clamp();
                        }));
                    }
                    Find.WindowStack.Add(new FloatMenu(opts));
                }
            };
            if (!unlocked) cmd.Disable("SM_HopperRangeNeedTier2".Translate());
            return cmd;
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            string copyZoneLabel = "CommandCopyZoneSettingsLabel".Translate();
            string pasteZoneLabel = "CommandPasteZoneSettingsLabel".Translate();
            Texture2D copyTex = ContentFinder<Texture2D>.Get("UI/Commands/CopySettings", false);
            Texture2D pasteTex = ContentFinder<Texture2D>.Get("UI/Commands/PasteSettings", false);
            foreach (Gizmo g in base.GetGizmos())
            {
                if (g is Command_Action ca && (ca.defaultLabel == copyZoneLabel || ca.defaultLabel == pasteZoneLabel || (copyTex != null && ca.icon == copyTex) || (pasteTex != null && ca.icon == pasteTex))) continue;
                yield return g;
            }
            if (Faction != Faction.OfPlayer) yield break;
            yield return Building_SMTerminal.CreateOpenVaultGizmo(Map, Position);
            if (Map != null) yield return SMReadinessUI.CreateReadinessGizmo(Map);
            yield return CreateRangeGizmo();
            yield return Dialog_SMStorageFilter.CreateFilterGizmo(Map);
            yield return new Command_Action
            {
                defaultLabel = "SM_HopperConfigGizmoLabel".Translate(),
                defaultDesc = "SM_HopperConfigGizmoDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_Hopper", false) ?? BaseContent.BadTex,
                action = () => Find.WindowStack.Add(new Dialog_SMHopperConfig(this))
            };
            yield return SMHopperClipboard.CreateCopyGizmo(this);
            if (SMHopperClipboard.HasData) yield return SMHopperClipboard.CreatePasteGizmo(this);
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!string.IsNullOrEmpty(baseStr))
            {
                sb.AppendLine(baseStr);
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (!IsActive)
            {
                sb.AppendLine("SM_InspectOffline".Translate());
            }
            else if (pool != null)
            {
                pool.GetTotalSlotStats(out long used, out long total);
                sb.AppendLine(total > 0 && used >= total
                    ? "SM_InspectHopperFull".Translate()
                    : "SM_InspectHopperReady".Translate());
            }
            if (pool != null && pool.ReadinessMode != SMReadinessMode.Normal)
            {
                sb.AppendLine("SM_InspectReadinessBanner".Translate(
                    SMReadinessLogic.GetLabelKey(pool.ReadinessMode).Translate()));
            }
            int eff = EffectiveAbsorbRadius;
            sb.Append(eff > 0
                ? "SM_InspectHopperRange".Translate(eff)
                : "SM_InspectHopperContactOnly".Translate());
            if (filterConfig != null && filterConfig.keepStockCount > 0)
            {
                sb.Append(" | ");
                sb.Append("SM_InspectHopperKeepStock".Translate(filterConfig.keepStockCount));
            }
            if (lastRejections.Count > 0)
            {
                sb.AppendLine();
                StringBuilder diag = new StringBuilder();
                int shown = Math.Min(3, lastRejections.Count);
                for (int i = 0; i < shown; i++)
                {
                    if (i > 0)
                    {
                        diag.Append("; ");
                    }
                    SMHopperRejectEntry e = lastRejections[i];
                    diag.Append(e.ItemLabel)
                        .Append(" (")
                        .Append(SMHopperFilterEvaluator.FormatReason(e.Reason, e.DetailInt))
                        .Append(')');
                }
                sb.Append("SM_InspectHopperRejectHeader".Translate(diag.ToString()));
            }
            return sb.ToString().TrimEnd();
        }
    }
}
