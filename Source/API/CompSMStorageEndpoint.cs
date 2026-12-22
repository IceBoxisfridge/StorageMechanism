using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    /// <summary>
    /// Pure XML endpoint CompProperties: add
    /// &lt;li Class="StorageMechanism.CompProperties_SMStorageEndpoint" /&gt;
    /// to any building's &lt;comps&gt; to connect it to the map's void storage pool
    /// (terminal access, optional D0 auto-refuel, and optional D0 ground intake).
    /// </summary>
    public sealed class CompProperties_SMStorageEndpoint : CompProperties
    {
        public bool enableTerminal = true;
        public SMTerminalKind terminalKind = SMTerminalKind.Standing;
        public bool enableAutoRefuel = false;
        public float refuelThreshold = 0.5f;
        public bool enableGroundIntake = false;
        public int intakeRadius = 0;
        public int workIntervalTicks = 120;
        public bool requirePower = true;
        // When requirePower=true and the host building has no CompPowerTrader, default false allows
        // non-electric buildings (e.g. WoodFiredGenerator) to link with 1-line XML; set true for strict fail-closed.
        public bool failClosedIfNoPowerComp = false;
        public bool showOpenVaultGizmo = true;
        public bool respectReadinessMode = true;

        public CompProperties_SMStorageEndpoint()
        {
            compClass = typeof(CompSMStorageEndpoint);
        }
    }

    public sealed class CompSMStorageEndpoint : ThingComp, ISMTerminal
    {
        private CompPowerTrader powerComp;
        private CompFlickable flickComp;
        private CompRefuelable refuelComp;
        private bool registeredAsTerminal;
        private Map registeredMap;
        private int totalRefueledItems;
        private int totalAbsorbedItems;

        public CompProperties_SMStorageEndpoint Props => (CompProperties_SMStorageEndpoint)props;
        public bool IsTerminalEnabled => Props != null && Props.enableTerminal;
        public Building AsBuilding => parent as Building;
        public SMTerminalKind TerminalKind => Props != null ? Props.terminalKind : SMTerminalKind.Standing;

        private bool IsPoweredByEmergencyBus =>
            parent != null && parent.Spawned && !parent.Destroyed && parent.Map != null &&
            powerComp != null && powerComp.PowerNet != null &&
            SMResilienceLogic.IsSolarFlareActive(parent.Map) &&
            (MapComponent_StoragePool.Get(parent.Map)?.HasActiveSupercapBackupOnNet(powerComp.PowerNet) ?? false);

        public bool IsPowered
        {
            get
            {
                if (Props == null || !Props.requirePower) return true;
                if (powerComp == null && Props.failClosedIfNoPowerComp) return false;
                bool powerOk = powerComp == null || powerComp.PowerOn || IsPoweredByEmergencyBus;
                bool flickOk = flickComp == null || flickComp.SwitchIsOn;
                return powerOk && flickOk;
            }
        }

        public bool IsActive =>
            parent is Building b &&
            b.Spawned &&
            !b.Destroyed &&
            b.Map != null &&
            b.Faction == Faction.OfPlayer &&
            IsPowered &&
            !FireUtility.IsBurning(b);

        public PathEndMode AccessPathMode =>
            SMTerminalRoutingLogic.ResolvePathEndMode(TerminalKind, parent?.def != null && parent.def.hasInteractionCell);

        private bool TryGetSafeBulkheadCell(out IntVec3 safeCell)
        {
            safeCell = IntVec3.Invalid;
            if (parent == null || !parent.Spawned || parent.Map == null) return false;
            Map map = parent.Map;
            for (int i = 0; i < GenAdj.CardinalDirections.Length; i++)
            {
                IntVec3 c = parent.Position + GenAdj.CardinalDirections[i];
                if (c.InBounds(map) && c.Standable(map) && !SMSafeDropResolver.IsCellInVacuum(map, c))
                {
                    safeCell = c;
                    return true;
                }
            }
            return false;
        }

        public IntVec3 AccessCell
        {
            get
            {
                if (parent == null) return IntVec3.Invalid;
                if (TerminalKind == SMTerminalKind.BulkheadPort)
                {
                    return TryGetSafeBulkheadCell(out IntVec3 safeCell) ? safeCell : IntVec3.Invalid;
                }
                if (parent.def != null && parent.def.hasInteractionCell && parent.Map != null && parent.InteractionCell.InBounds(parent.Map))
                {
                    return parent.InteractionCell;
                }
                return parent.Position;
            }
        }

        public bool IsAccessUsable
        {
            get
            {
                if (parent == null || !parent.Spawned || parent.Map == null) return false;
                bool hasInter = parent.def != null && parent.def.hasInteractionCell;
                bool interOk = hasInter && parent.InteractionCell.InBounds(parent.Map) && parent.InteractionCell.Standable(parent.Map);
                bool posOk = parent.Position.InBounds(parent.Map) && parent.Position.Standable(parent.Map);
                bool hasAdj = TerminalKind == SMTerminalKind.BulkheadPort && TryGetSafeBulkheadCell(out _);
                return SMTerminalRoutingLogic.IsAccessUsable(TerminalKind, hasInter, interOk, posOk, hasAdj);
            }
        }

        public IntVec3 DropCell
        {
            get
            {
                if (parent == null) return IntVec3.Invalid;
                Map map = parent.Map;
                if (map == null) return parent.Position;
                if (TerminalKind == SMTerminalKind.BulkheadPort)
                {
                    return TryGetSafeBulkheadCell(out IntVec3 safeCell) ? safeCell : IntVec3.Invalid;
                }
                if (parent.def != null && parent.def.hasInteractionCell && parent.InteractionCell.InBounds(map) && parent.InteractionCell.Standable(map))
                {
                    return parent.InteractionCell;
                }
                if (parent.Position.InBounds(map) && parent.Position.Standable(map))
                {
                    return parent.Position;
                }
                for (int i = 0; i < GenAdj.CardinalDirections.Length; i++)
                {
                    IntVec3 c = parent.Position + GenAdj.CardinalDirections[i];
                    if (c.InBounds(map) && c.Standable(map))
                    {
                        return c;
                    }
                }
                return parent.Position;
            }
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            powerComp = parent.GetComp<CompPowerTrader>();
            flickComp = parent.GetComp<CompFlickable>();
            refuelComp = parent.GetComp<CompRefuelable>();

            if (IsTerminalEnabled && parent is Building && !(parent is ISMTerminal) && parent.Map != null)
            {
                MapComponent_StoragePool.Get(parent.Map)?.RegisterTerminal(this);
                registeredAsTerminal = true;
                registeredMap = parent.Map;
            }
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            if (registeredAsTerminal)
            {
                MapComponent_StoragePool.Get(registeredMap ?? map)?.UnregisterTerminal(this);
                registeredAsTerminal = false;
                registeredMap = null;
            }
            base.PostDeSpawn(map, mode);
        }

        public override void ReceiveCompSignal(string signal)
        {
            base.ReceiveCompSignal(signal);
            if (registeredAsTerminal && parent != null && parent.Spawned && parent.Map != null &&
                (signal == "PowerTurnedOn" || signal == "PowerTurnedOff" || signal == "FlickedOn" || signal == "FlickedOff"))
            {
                MapComponent_StoragePool.Get(parent.Map)?.MarkDirty();
            }
        }

        public override void CompTick()
        {
            base.CompTick();
            if (Props == null || (!Props.enableAutoRefuel && !Props.enableGroundIntake)) return;
            if (!IsActive) return;

            int interval = SMStorageApiLogic.ClampIntervalTicks(Props.workIntervalTicks);
            int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if ((tick + parent.thingIDNumber) % interval != 0) return;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(parent.Map);
            if (pool == null || pool.ActiveUnitCount <= 0) return;

            if (Props.enableAutoRefuel)
            {
                TryAutoRefuel(pool);
            }
            if (Props.enableGroundIntake)
            {
                TryGroundIntake(pool);
            }
        }

        private void TryAutoRefuel(MapComponent_StoragePool pool)
        {
            if (parent.IsForbidden(Faction.OfPlayer)) return;
            if (refuelComp == null)
            {
                if (!Props.respectReadinessMode || pool.AllowsAutoWithdraw)
                {
                    int vehConsumed = SMVehicleAndFactoryBridge.TryRefuelNearbyVehicles(pool, parent.Position, 6.9f, this, Props.refuelThreshold);
                    if (vehConsumed > 0) totalRefueledItems += vehConsumed;
                }
                return;
            }
            if (refuelComp.Props?.fuelFilter == null) return;
            if (!SMStorageApiLogic.ShouldEndpointAutoRefuel(
                    Props.enableAutoRefuel,
                    IsActive,
                    Props.respectReadinessMode,
                    pool.ReadinessMode,
                    refuelComp.Fuel,
                    refuelComp.Props.fuelCapacity,
                    Props.refuelThreshold))
            {
                return;
            }

            int needed = refuelComp.GetFuelCountToFullyRefuel();
            if (needed <= 0) return;
            bool atomic = refuelComp.Props.atomicFueling;

            List<Thing> candidates = new List<Thing>(4);
            ThingFilter fuelFilter = refuelComp.Props.fuelFilter;
            IReadOnlyDictionary<ThingDef, List<Thing>> index = pool.GetIndexedStacks();
            long preAvailable = 0L;
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in index)
            {
                if (kv.Key == null || !fuelFilter.Allows(kv.Key)) continue;
                List<Thing> bucket = kv.Value;
                for (int i = 0; i < bucket.Count; i++)
                {
                    Thing s = bucket[i];
                    if (s == null || s.Destroyed || s.stackCount <= 0) continue;
                    if (!pool.IsStackUsable(s, null) || !fuelFilter.Allows(s)) continue;
                    int avail = pool.AvailableToWithdraw(s, this);
                    if (avail > 0)
                    {
                        candidates.Add(s);
                        preAvailable += avail;
                    }
                }
            }
            if (candidates.Count == 0 || (atomic && preAvailable < needed)) return;

            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep) { dontTickContents = true };
            List<Thing> staged = new List<Thing>(4);
            int gathered = 0;
            string firstDefName = null;

            for (int i = 0; i < candidates.Count && gathered < needed; i++)
            {
                Thing cand = candidates[i];
                int avail = pool.AvailableToWithdraw(cand, this);
                int stackCap = cand.def != null && cand.def.stackLimit > 0 ? cand.def.stackLimit : 1;
                int want = Math.Min(needed - gathered, Math.Min(avail, stackCap));
                if (want <= 0) continue;

                int moved = pool.TryWithdrawToContainer(this, cand, want, temp, out Thing recv);
                if (moved > 0 && recv != null && !recv.Destroyed)
                {
                    if (firstDefName == null) firstDefName = recv.def?.defName;
                    staged.Add(recv);
                    gathered += recv.stackCount;
                }
            }

            if (gathered <= 0 || (atomic && gathered < needed))
            {
                ReturnAllResiduals(pool, temp, staged);
                return;
            }

            float prevFuel = refuelComp.Fuel;
            bool threw = false;
            try
            {
                refuelComp.Refuel(staged);
            }
            catch (Exception ex)
            {
                threw = true;
                Bootstrap.ReportError("Endpoint.Refuel", ex);
            }

            int remaining = 0;
            for (int i = 0; i < staged.Count; i++)
            {
                Thing s = staged[i];
                if (s != null && !s.Destroyed && s.stackCount > 0) remaining += s.stackCount;
            }
            int consumed = Math.Max(0, gathered - remaining);
            if (threw && consumed == 0)
            {
                // Roll back fuel mutation ONLY when no items were destroyed, preventing both loss and duplication.
                float deltaFuel = refuelComp.Fuel - prevFuel;
                if (deltaFuel > 0.001f)
                {
                    refuelComp.ConsumeFuel(deltaFuel);
                }
            }
            ReturnAllResiduals(pool, temp, staged);

            if (consumed > 0)
            {
                totalRefueledItems += consumed;
                pool.RecordAudit(SMAuditKind.EndpointSupply, firstDefName, consumed, parent.LabelShort);
            }
        }

        private void ReturnAllResiduals(MapComponent_StoragePool pool, ThingOwner<Thing> temp, List<Thing> staged)
        {
            IntVec3 fallback = parent != null ? parent.Position : IntVec3.Invalid;
            for (int i = staged.Count - 1; i >= 0; i--)
            {
                Thing s = staged[i];
                if (s == null || s.Destroyed || s.stackCount <= 0) continue;
                if (temp.Contains(s))
                {
                    pool.TryStoreFromOwner(temp, s, s.stackCount);
                    if (temp.Contains(s) && !s.Destroyed && s.stackCount > 0)
                    {
                        temp.Remove(s);
                        pool.RescueOrphan(s, fallback);
                    }
                }
                else if (s.holdingOwner == null && !s.Spawned)
                {
                    pool.RescueOrphan(s, fallback);
                }
            }
            if (temp.Count > 0)
            {
                pool.RescueAllFromTempOwner(temp, fallback);
            }
        }

        private void TryGroundIntake(MapComponent_StoragePool pool)
        {
            if (parent.IsForbidden(Faction.OfPlayer)) return;
            int radius = SMStorageApiLogic.ClampIntakeRadius(Props.intakeRadius);
            if (!SMStorageApiLogic.AllowsEndpointGroundIntake(
                    Props.enableGroundIntake,
                    IsActive,
                    Props.respectReadinessMode,
                    pool.ReadinessMode,
                    radius))
            {
                return;
            }

            Map map = parent.Map;
            int absorbedThisCycle = 0;
            const int MaxPerCycle = 4;

            if (radius == 0)
            {
                absorbedThisCycle += AbsorbCell(map, pool, parent.Position, MaxPerCycle);
                if (absorbedThisCycle < MaxPerCycle && parent.def != null && parent.def.hasInteractionCell && parent.InteractionCell != parent.Position)
                {
                    absorbedThisCycle += AbsorbCell(map, pool, parent.InteractionCell, MaxPerCycle - absorbedThisCycle);
                }
            }
            else
            {
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(parent.Position, radius, true))
                {
                    if (absorbedThisCycle >= MaxPerCycle) break;
                    if (!cell.InBounds(map) || cell.Fogged(map)) continue;
                    if (cell != parent.Position)
                    {
                        SMForeignStorageDetector.ClassifyRangeCell(map, cell, null, out bool isForeign, out bool isOccupied);
                        if (isForeign || isOccupied) continue;
                    }
                    absorbedThisCycle += AbsorbCell(map, pool, cell, MaxPerCycle - absorbedThisCycle);
                }
            }

            if (absorbedThisCycle > 0)
            {
                totalAbsorbedItems += absorbedThisCycle;
            }
        }

        private int AbsorbCell(Map map, MapComponent_StoragePool pool, IntVec3 cell, int budget)
        {
            if (budget <= 0 || map == null || !cell.InBounds(map) || cell.Fogged(map)) return 0;
            if (SMSafeDropResolver.IsCellInVacuum(map, cell)) return 0;
            if (cell != parent.Position)
            {
                SMForeignStorageDetector.ClassifyRangeCell(map, cell, null, out bool isForeign, out bool isOccupied);
                if (isForeign || isOccupied) return 0;
            }
            List<Thing> things = cell.GetThingList(map);
            if (things == null || things.Count == 0) return 0;

            int absorbedStacks = 0;
            for (int i = things.Count - 1; i >= 0 && absorbedStacks < budget; i--)
            {
                Thing t = things[i];
                if (t == null || t.Destroyed || !t.Spawned || t.stackCount <= 0) continue;
                if (t.def == null || t.def.category != ThingCategory.Item) continue;
                if (t is Pawn || t is Corpse) continue;
                if (t.IsForbidden(Faction.OfPlayer) || pool.IsProtectedFromReabsorb(t)) continue;
                if (map.reservationManager != null && map.reservationManager.IsReservedByAnyoneOf(t, Faction.OfPlayer)) continue;
                if (map.physicalInteractionReservationManager != null && map.physicalInteractionReservationManager.IsReserved(t)) continue;

                int stored = pool.TryStoreSpawned(t);
                if (stored > 0)
                {
                    absorbedStacks++;
                }
            }
            return absorbedStacks;
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            if (Props == null || !Props.showOpenVaultGizmo) yield break;
            if (parent == null || parent.Faction != Faction.OfPlayer || parent.Map == null) yield break;
            if (parent is Building_SMTerminal || parent is Building_SMStorageUnit || parent is Building_SMHopper || parent is Building_SMAmmoPylon)
            {
                yield break;
            }
            yield return Building_SMTerminal.CreateOpenVaultGizmo(parent.Map, DropCell);
        }

        public override string CompInspectStringExtra()
        {
            if (parent == null || !parent.Spawned || parent.Map == null) return null;
            if (!IsActive)
            {
                return "SM_EndpointInspectOffline".Translate();
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(parent.Map);
            if (pool == null) return null;
            pool.GetTotalSlotStats(out long used, out long total);
            return "SM_EndpointInspectLinked".Translate(SMFormat.Exact(used), SMFormat.Capacity(total, pool.HasInfiniteCapacity));
        }
    }
}
