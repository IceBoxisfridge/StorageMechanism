using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // Stage III 1x1 tactical auto-resupply pylon (1,200 HP, 60W).
    // Automatically feeds nearby friendly turrets (vanilla CompRefuelable, mortars via
    // CompChangeableProjectile, DMS/VFE turrets) directly from the map void pool via D0
    // atomic transactions, while yielding to active Turret Pipelines and obeying the
    // global Readiness Gate (active in Normal and CombatDefense, paused in EmergencySilent).
    public sealed class Building_SMAmmoPylon : Building
    {
        private const int CurrentSchemaVersion = 1;

        private int schemaVersion = CurrentSchemaVersion;
        private CompPowerTrader powerComp;
        private CompFlickable flickComp;
        private float refillThreshold = SMAmmoPylonLogic.DefaultThreshold;
        private bool yieldToPipeline = true;
        private int totalRefills;
        private int lastScanYielded;
        private int lastScanSupplied;

        public float SupplyRadius => SMAmmoPylonLogic.DefaultSupplyRadius;
        public float RefillThreshold => SMAmmoPylonLogic.ClampThreshold(refillThreshold);
        public bool YieldToPipeline => yieldToPipeline;
        private bool IsPoweredByEmergencyBus =>
            Spawned && !Destroyed && Map != null &&
            powerComp != null && powerComp.PowerNet != null &&
            SMResilienceLogic.IsSolarFlareActive(Map) &&
            (MapComponent_StoragePool.Get(Map)?.HasActiveSupercapBackupOnNet(powerComp.PowerNet) ?? false);

        public bool IsPowered => (powerComp == null || powerComp.PowerOn || IsPoweredByEmergencyBus) && (flickComp == null || flickComp.SwitchIsOn);
        public bool IsActive => Spawned && !Destroyed && Faction == Faction.OfPlayer && IsPowered && !FireUtility.IsBurning(this) && !this.IsForbidden(Faction.OfPlayer);

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            powerComp = GetComp<CompPowerTrader>();
            flickComp = GetComp<CompFlickable>();
            refillThreshold = SMAmmoPylonLogic.ClampThreshold(refillThreshold);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref schemaVersion, "schemaVersion", CurrentSchemaVersion);
            Scribe_Values.Look(ref refillThreshold, "refillThreshold", SMAmmoPylonLogic.DefaultThreshold);
            Scribe_Values.Look(ref yieldToPipeline, "yieldToPipeline", true);
            Scribe_Values.Look(ref totalRefills, "totalRefills", 0);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                schemaVersion = CurrentSchemaVersion;
                refillThreshold = SMAmmoPylonLogic.ClampThreshold(refillThreshold);
            }
        }

        protected override void Tick()
        {
            base.Tick();
            if (!IsActive || Map == null) return;
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if ((now + Math.Abs(thingIDNumber)) % SMAmmoPylonLogic.ScanIntervalTicks != 0) return;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null || !pool.AllowsAmmoAndCombatMed || pool.ActiveUnitCount <= 0) return;

            try
            {
                ScanAndSupplyTurrets(pool);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("AmmoPylon.Tick", ex);
            }
        }

        private static bool IsTurretOperational(Building turret, Faction pylonFaction)
        {
            if (turret == null || turret.Destroyed || !turret.Spawned || turret.Faction != pylonFaction) return false;
            if (turret.IsForbidden(pylonFaction) || FireUtility.IsBurning(turret)) return false;
            CompFlickable flick = turret.GetComp<CompFlickable>();
            if (flick != null && !flick.SwitchIsOn) return false;
            CompPowerTrader power = turret.GetComp<CompPowerTrader>();
            if (power != null && !power.PowerOn) return false;
            return true;
        }

        private void ScanAndSupplyTurrets(MapComponent_StoragePool pool)
        {
            lastScanSupplied = 0;
            lastScanYielded = 0;
            List<Building> buildings = Map.listerBuildings?.allBuildingsColonist;
            if (buildings == null || buildings.Count == 0) return;

            float radiusSq = SupplyRadius * SupplyRadius;
            for (int i = 0; i < buildings.Count && lastScanSupplied < SMAmmoPylonLogic.MaxRefillsPerScan; i++)
            {
                Building b = buildings[i];
                if (b == this || !(b is Building_Turret) || !IsTurretOperational(b, Faction)) continue;
                if (b.Position.DistanceToSquared(Position) > radiusSq) continue;

                bool hasPipe = yieldToPipeline && SMTurretPipelineDetector.HasActiveAmmoPipeline(b);
                bool supplied = false;
                bool yieldedThisTurret = false;

                CompRefuelable refuel = b.GetComp<CompRefuelable>();
                if (refuel != null && refuel.allowAutoRefuel)
                {
                    int needed = refuel.GetFuelCountToFullyRefuel();
                    if (SMAmmoPylonLogic.ShouldSupplyRefuelable(refuel.FuelPercentOfTarget, RefillThreshold, refuel.IsFull, needed, hasPipe, yieldToPipeline))
                    {
                        supplied = TrySupplyRefuelable(pool, b, refuel, needed);
                    }
                    else if (hasPipe && !refuel.IsFull && needed > 0 && refuel.FuelPercentOfTarget < RefillThreshold)
                    {
                        yieldedThisTurret = true;
                    }
                }

                if (!supplied && b is Building_TurretGun gunTurret)
                {
                    CompChangeableProjectile shellComp = gunTurret.GunCompEq?.parent?.GetComp<CompChangeableProjectile>();
                    if (shellComp != null)
                    {
                        if (SMAmmoPylonLogic.ShouldSupplyMortar(shellComp.Loaded, hasPipe, yieldToPipeline))
                        {
                            supplied = TrySupplyMortar(pool, b, shellComp);
                        }
                        else if (hasPipe && !shellComp.Loaded)
                        {
                            yieldedThisTurret = true;
                        }
                    }
                }

                if (!supplied && !hasPipe && SMAmmoCompatRegistry.TrySupplyExtra(pool, b, out int extraCount) && extraCount > 0)
                {
                    supplied = true;
                    totalRefills++;
                    lastScanSupplied++;
                    pool.RecordAudit(SMAuditKind.AmmoSupply, null, extraCount, b.LabelShort);
                }

                if (!supplied && yieldedThisTurret)
                {
                    lastScanYielded++;
                }
            }
        }

        private bool TrySupplyRefuelable(MapComponent_StoragePool pool, Building turret, CompRefuelable comp, int needed)
        {
            ThingFilter filter = comp.Props?.fuelFilter;
            if (filter == null || needed <= 0) return false;
            bool atomic = comp.Props.atomicFueling;

            List<Thing> candidates = CollectEligibleAmmoStacks(pool, def => filter.Allows(def), s => filter.Allows(s));
            if (candidates.Count == 0) return false;

            // Pre-check total available for atomicFueling (supports multi-stack / >stackLimit).
            long totalAvail = 0L;
            for (int i = 0; i < candidates.Count; i++) totalAvail += pool.AvailableToWithdraw(candidates[i], this);
            if (totalAvail <= 0L || (atomic && totalAvail < needed)) return false;

            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            List<Thing> staged = new List<Thing>(4);
            int gathered = 0;
            string firstDefName = null;

            for (int i = 0; i < candidates.Count && gathered < needed; i++)
            {
                Thing cand = candidates[i];
                int avail = pool.AvailableToWithdraw(cand, this);
                int want = Math.Min(needed - gathered, Math.Min(avail, cand.def.stackLimit));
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
                return false;
            }

            float prevFuel = comp.Fuel;
            try
            {
                comp.Refuel(staged);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("AmmoPylon.Refuel", ex);
                // Roll back any partial fuel mutation before refunding staged stacks to prevent duplication.
                float deltaFuel = comp.Fuel - prevFuel;
                if (deltaFuel > 0.001f)
                {
                    comp.ConsumeFuel(deltaFuel);
                }
                ReturnAllResiduals(pool, temp, staged);
                return false;
            }

            int remaining = 0;
            for (int i = 0; i < staged.Count; i++)
            {
                Thing s = staged[i];
                if (s != null && !s.Destroyed && s.stackCount > 0) remaining += s.stackCount;
            }
            ReturnAllResiduals(pool, temp, staged);

            int consumed = Math.Max(0, gathered - remaining);
            if (consumed <= 0) return false;

            totalRefills++;
            lastScanSupplied++;
            pool.RecordAudit(SMAuditKind.AmmoSupply, firstDefName, consumed, turret.LabelShort);
            return true;
        }

        private bool TrySupplyMortar(MapComponent_StoragePool pool, Building turret, CompChangeableProjectile comp)
        {
            StorageSettings settings = comp.GetStoreSettings();
            if (settings == null) return false;

            List<Thing> candidates = CollectEligibleAmmoStacks(pool, def => settings.AllowedToAccept(def), s => settings.AllowedToAccept(s));
            if (candidates.Count == 0) return false;

            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            int moved = pool.TryWithdrawToContainer(this, candidates[0], 1, temp, out Thing received);
            if (moved <= 0 || received == null || received.Destroyed)
            {
                pool.RescueAllFromTempOwner(temp, Position);
                return false;
            }

            string defName = received.def?.defName;
            bool wasLoaded = comp.Loaded;
            try
            {
                comp.LoadShell(received.def, 1);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("AmmoPylon.LoadShell", ex);
                if (!wasLoaded && comp.Loaded)
                {
                    Thing loaded = comp.RemoveShell();
                    if (loaded != null && !loaded.Destroyed) loaded.Destroy(DestroyMode.Vanish);
                }
                ReturnAllResiduals(pool, temp, new List<Thing> { received });
                return false;
            }

            if (!comp.Loaded)
            {
                ReturnAllResiduals(pool, temp, new List<Thing> { received });
                return false;
            }
            temp.Remove(received);
            received.Destroy(DestroyMode.Vanish);
            totalRefills++;
            lastScanSupplied++;
            pool.RecordAudit(SMAuditKind.AmmoSupply, defName, 1, turret.LabelShort);
            return true;
        }

        private List<Thing> CollectEligibleAmmoStacks(MapComponent_StoragePool pool, Predicate<ThingDef> defFilter, Predicate<Thing> stackFilter)
        {
            List<Thing> result = new List<Thing>(4);
            IReadOnlyDictionary<ThingDef, List<Thing>> index = pool.GetIndexedStacks();
            if (index == null || index.Count == 0) return result;
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in index)
            {
                if (kv.Key == null || !defFilter(kv.Key) || kv.Value == null) continue;
                List<Thing> bucket = kv.Value;
                for (int i = 0; i < bucket.Count; i++)
                {
                    Thing s = bucket[i];
                    if (pool.IsStackUsable(s, null) && stackFilter(s) && pool.AvailableToWithdraw(s, this) > 0)
                    {
                        result.Add(s);
                    }
                }
            }
            return result;
        }

        private void ReturnAllResiduals(MapComponent_StoragePool pool, ThingOwner<Thing> temp, List<Thing> staged)
        {
            if (staged != null)
            {
                for (int i = 0; i < staged.Count; i++)
                {
                    Thing r = staged[i];
                    if (r != null && !r.Destroyed && r.stackCount > 0 && temp.Contains(r))
                    {
                        pool.TryStoreFromOwner(temp, r, r.stackCount);
                    }
                }
            }
            if (temp != null && temp.Count > 0)
            {
                pool.RescueAllFromTempOwner(temp, Position);
            }
        }

        public override void DrawExtraSelectionOverlays()
        {
            base.DrawExtraSelectionOverlays();
            GenDraw.DrawRadiusRing(Position, SupplyRadius);
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos()) yield return g;
            if (Faction != Faction.OfPlayer) yield break;

            yield return Building_SMTerminal.CreateOpenVaultGizmo(Map, Position);
            if (Map != null) yield return SMReadinessUI.CreateReadinessGizmo(Map);

            int pct = Mathf.RoundToInt(RefillThreshold * 100f);
            yield return new Command_Action
            {
                defaultLabel = "SM_AmmoPylonThresholdLabel".Translate(pct),
                defaultDesc = "SM_AmmoPylonThresholdDesc".Translate(pct),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_AmmoPylon", false) ?? BaseContent.BadTex,
                action = delegate { refillThreshold = SMAmmoPylonLogic.NextThreshold(RefillThreshold); }
            };
            if (!SMFeatureGate.AmmoPipeline) yield break;
            yield return new Command_Toggle
            {
                defaultLabel = "SM_AmmoPylonYieldPipeLabel".Translate(),
                defaultDesc = "SM_AmmoPylonYieldPipeDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_AmmoPylon", false) ?? BaseContent.BadTex,
                isActive = () => yieldToPipeline,
                toggleAction = delegate { yieldToPipeline = !yieldToPipeline; }
            };
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!string.IsNullOrEmpty(baseStr)) sb.AppendLine(baseStr);

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool != null && pool.ReadinessMode != SMReadinessMode.Normal)
            {
                sb.AppendLine("SM_InspectReadinessBanner".Translate(SMReadinessLogic.GetLabelKey(pool.ReadinessMode).Translate()));
            }
            int pct = Mathf.RoundToInt(RefillThreshold * 100f);
            sb.Append("SM_AmmoPylonInspect".Translate(pct, totalRefills, lastScanYielded));
            if (!IsActive)
            {
                sb.AppendLine();
                sb.Append("SM_InspectOffline".Translate());
            }
            else if (pool != null && !pool.AllowsAmmoAndCombatMed)
            {
                sb.AppendLine();
                sb.Append("SM_AmmoPylonPausedSilent".Translate());
            }
            return sb.ToString().TrimEnd();
        }
    }
}
