using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // Stage III 1x1 tactical pod/shuttle catapult loader (600 HP, 60W).
    // Scans nearby friendly CompTransporter buildings within 10.9 cells, strictly pre-validates
    // 100% real original Mass against capacity, and fills pending leftToLoad manifests via D0
    // atomic transactions directly from the map void pool.
    public sealed class Building_SMPodLoader : Building
    {
        private const int CurrentSchemaVersion = 1;

        private int schemaVersion = CurrentSchemaVersion;
        private CompPowerTrader powerComp;
        private CompFlickable flickComp;
        private bool autoLoadEnabled = true;
        private int totalItemsLoaded;
        private float totalMassLoadedKg;
        private int lastBlockedOverweightCount;

        public float ScanRadius => SMPodLoaderLogic.DefaultScanRadius;
        public bool AutoLoadEnabled => autoLoadEnabled;
        public int TotalItemsLoaded => totalItemsLoaded;
        public float TotalMassLoadedKg => totalMassLoadedKg;
        public int LastBlockedOverweightCount => lastBlockedOverweightCount;

        private bool IsPoweredByEmergencyBus =>
            Spawned && !Destroyed && Map != null &&
            powerComp != null && powerComp.PowerNet != null &&
            SMResilienceLogic.IsSolarFlareActive(Map) &&
            (MapComponent_StoragePool.Get(Map)?.HasActiveSupercapBackupOnNet(powerComp.PowerNet) ?? false);

        public bool IsPowered =>
            (powerComp == null || powerComp.PowerOn || IsPoweredByEmergencyBus) &&
            (flickComp == null || flickComp.SwitchIsOn);

        public bool IsActive =>
            Spawned && !Destroyed && Faction == Faction.OfPlayer &&
            IsPowered && !FireUtility.IsBurning(this) && !this.IsForbidden(Faction.OfPlayer);

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            powerComp = GetComp<CompPowerTrader>();
            flickComp = GetComp<CompFlickable>();
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref schemaVersion, "schemaVersion", CurrentSchemaVersion);
            Scribe_Values.Look(ref autoLoadEnabled, "autoLoadEnabled", true);
            Scribe_Values.Look(ref totalItemsLoaded, "totalItemsLoaded", 0);
            Scribe_Values.Look(ref totalMassLoadedKg, "totalMassLoadedKg", 0f);
            Scribe_Values.Look(ref lastBlockedOverweightCount, "lastBlockedOverweightCount", 0);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                schemaVersion = CurrentSchemaVersion;
                if (!SMPodLoaderLogic.IsFiniteNonNegative(totalMassLoadedKg))
                {
                    totalMassLoadedKg = 0f;
                }
            }
        }

        protected override void Tick()
        {
            base.Tick();
            if (!IsActive || !autoLoadEnabled || Map == null) return;

            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if ((now + Math.Abs(thingIDNumber)) % SMPodLoaderLogic.ScanIntervalTicks != 0) return;

            try
            {
                RunScanPass(notifyUser: false);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("PodLoader.Tick", ex);
            }
        }

        public SMLoadOutcome RunScanPass(bool notifyUser)
        {
            SMLoadOutcome aggregate = default(SMLoadOutcome);
            if (!IsActive || Map == null) return aggregate;
            if (!SMPodLoaderEngine.IsPoolReadyForLogistics(Map, out MapComponent_StoragePool pool))
            {
                if (notifyUser)
                {
                    Messages.Message("SM_PodLoaderNeedCore".Translate(), this, MessageTypeDefOf.RejectInput, false);
                }
                return aggregate;
            }

            List<Building> buildings = Map.listerBuildings?.allBuildingsColonist;
            if (buildings == null || buildings.Count == 0) return aggregate;

            float radiusSq = ScanRadius * ScanRadius;
            int budget = SMPodLoaderLogic.MaxTransfersPerScan;
            for (int i = 0; i < buildings.Count && budget > 0; i++)
            {
                Building b = buildings[i];
                if (b == null || b == this || b.Destroyed || !b.Spawned || b.Faction != Faction) continue;
                if (b.Position.DistanceToSquared(Position) > radiusSq) continue;

                CompTransporter tr = b.GetComp<CompTransporter>();
                if (!SMFeatureGate.AllowsTransporter(tr)) continue;
                if (!SMPodLoaderLogic.ShouldAutoLoadTransporter(
                    b.Faction == Faction.OfPlayer,
                    tr.LoadingInProgressOrReadyToLaunch,
                    tr.AnythingLeftToLoad,
                    tr.OverMassCapacity))
                {
                    continue;
                }

                SMLoadOutcome step = SMPodLoaderEngine.AutoFillTransporterManifest(pool, this, tr, Position, budget);
                aggregate.ItemsLoaded += step.ItemsLoaded;
                aggregate.TransfersDone += step.TransfersDone;
                aggregate.MassLoadedKg += step.MassLoadedKg;
                aggregate.BlockedByMass += step.BlockedByMass;
                aggregate.BlockedByOther += step.BlockedByOther;
                aggregate.RolledBack |= step.RolledBack;
                aggregate.RollbackIncomplete |= step.RollbackIncomplete;
                budget -= step.TransfersDone;
            }

            totalItemsLoaded += aggregate.ItemsLoaded;
            totalMassLoadedKg += aggregate.MassLoadedKg;
            lastBlockedOverweightCount = aggregate.BlockedByMass;

            if (notifyUser)
            {
                if (aggregate.ItemsLoaded > 0)
                {
                    Messages.Message(
                        "SM_PodLoaderScanLoadedMsg".Translate(aggregate.ItemsLoaded, aggregate.MassLoadedKg.ToString("0.0", CultureInfo.InvariantCulture)),
                        this,
                        MessageTypeDefOf.PositiveEvent,
                        false);
                }
                else
                {
                    Messages.Message(
                        "SM_PodLoaderScanBlockedMsg".Translate(aggregate.BlockedByMass),
                        this,
                        MessageTypeDefOf.NeutralEvent,
                        false);
                }
            }

            return aggregate;
        }

        public override void DrawExtraSelectionOverlays()
        {
            base.DrawExtraSelectionOverlays();
            GenDraw.DrawRadiusRing(Position, ScanRadius);
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos())
            {
                yield return g;
            }
            if (Faction != Faction.OfPlayer) yield break;

            Texture2D icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_PodLoader", false) ?? BaseContent.BadTex;

            yield return new Command_Toggle
            {
                defaultLabel = "SM_PodLoaderAutoLabel".Translate((autoLoadEnabled ? "SM_SupplyCrateAutoOn" : "SM_SupplyCrateAutoOff").Translate()),
                defaultDesc = "SM_PodLoaderAutoDesc".Translate(),
                icon = icon,
                isActive = () => autoLoadEnabled,
                toggleAction = () => autoLoadEnabled = !autoLoadEnabled
            };

            Command_Action scanNow = new Command_Action
            {
                defaultLabel = "SM_PodLoaderScanNowLabel".Translate(),
                defaultDesc = "SM_PodLoaderScanNowDesc".Translate(),
                icon = icon,
                action = () => RunScanPass(notifyUser: true)
            };
            if (!IsActive)
            {
                scanNow.Disable("SM_InspectOffline".Translate());
            }
            yield return scanNow;

            yield return Dialog_SMPodAndCaravanLoad.CreateOpenDialogGizmo(Map, Position);
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!string.IsNullOrEmpty(baseStr))
            {
                sb.AppendLine(baseStr);
            }
            string autoState = (autoLoadEnabled ? "SM_SupplyCrateAutoOn" : "SM_SupplyCrateAutoOff").Translate();
            sb.Append("SM_PodLoaderInspectAuto".Translate(
                autoState,
                ScanRadius.ToString("0.0", CultureInfo.InvariantCulture),
                SMFormat.Exact(totalItemsLoaded),
                totalMassLoadedKg.ToString("0.0", CultureInfo.InvariantCulture)));
            if (lastBlockedOverweightCount > 0)
            {
                sb.AppendLine();
                sb.Append("SM_PodLoaderInspectOverweight".Translate(lastBlockedOverweightCount));
            }
            if (!IsActive)
            {
                sb.AppendLine();
                sb.Append("SM_InspectOffline".Translate());
            }
            return sb.ToString().TrimEnd();
        }
    }
}
