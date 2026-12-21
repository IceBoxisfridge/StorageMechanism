using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public class Building_SMStorageUnit : Building, IThingHolder
    {
        private const int CurrentSchemaVersion = 1;

        private static bool gravshipFieldProbed;
        private static FieldInfo generatingGravshipField;

        private int schemaVersion = CurrentSchemaVersion;
        private ThingOwner<Thing> innerContainer;
        private CompPowerTrader powerComp;
        private CompFlickable flickComp;
        private bool relocatingAcrossMaps;

        public ThingOwner<Thing> InnerContainer => innerContainer;

        // Set while an in-place upgrade swaps this building for its target def so the shared
        // pool does not evacuate the unit's contents during the atomic replacement.
        internal bool SuppressEvacuateOnDespawn { get; set; }

        public int BaseSlotCapacity => def?.GetModExtension<SMUnitExtension>()?.slotCapacity ?? 64;

        public int Tier => def?.GetModExtension<SMUnitExtension>()?.tier ?? 1;

        public int SlotCapacity
        {
            get
            {
                float mult = StorageMechanismMod.Settings != null
                    ? StorageMechanismMod.Settings.slotMultiplier
                    : SMCapacityMath.DefaultMultiplier;
                return SMCapacityMath.ComputeUnitSlots(BaseSlotCapacity, mult);
            }
        }

        public bool IsCore => def?.GetModExtension<SMUnitExtension>()?.isCore ?? false;

        public bool IsShipboard => def?.GetModExtension<SMUnitExtension>()?.isShipboard ?? false;

        public int UsedSlots => innerContainer != null ? innerContainer.Count : 0;

        public bool IsPowered => (powerComp == null || powerComp.PowerOn) && (flickComp == null || flickComp.SwitchIsOn);

        public bool IsActive => Spawned && !Destroyed && Faction == Faction.OfPlayer && IsPowered && !FireUtility.IsBurning(this);

        protected virtual IntVec3 VaultDropCell => Position;

        public Building_SMStorageUnit()
        {
            innerContainer = new ThingOwner<Thing>(this, false, LookMode.Deep)
            {
                dontTickContents = true
            };
        }

        public ThingOwner GetDirectlyHeldThings()
        {
            return innerContainer;
        }

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
            if (AllComps == null)
            {
                return;
            }
            for (int i = 0; i < AllComps.Count; i++)
            {
                ThingComp comp = AllComps[i];
                if (comp is IThingHolder holder)
                {
                    outChildren.Add(holder);
                }
            }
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

        internal static bool IsGeneratingGravship()
        {
            if (!gravshipFieldProbed)
            {
                gravshipFieldProbed = true;
                try
                {
                    Type util = typeof(Map).Assembly.GetType("RimWorld.GravshipUtility", false);
                    if (util != null)
                    {
                        generatingGravshipField = util.GetField("generatingGravship",
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                        if (generatingGravshipField == null || generatingGravshipField.FieldType != typeof(bool))
                        {
                            generatingGravshipField = null;
                            Log.WarningOnce("[StorageMechanism] GravshipUtility.generatingGravship field not found or non-bool; relying on PreSwapMap/PostSwapMap.", 8821703);
                        }
                    }
                }
                catch
                {
                    generatingGravshipField = null;
                }
            }
            if (generatingGravshipField == null)
            {
                return false;
            }
            try
            {
                object val = generatingGravshipField.GetValue(null);
                return val is bool b && b;
            }
            catch
            {
                return false;
            }
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            relocatingAcrossMaps = false;
            base.SpawnSetup(map, respawningAfterLoad);
            powerComp = GetComp<CompPowerTrader>();
            flickComp = GetComp<CompFlickable>();
            if (innerContainer != null)
            {
                innerContainer.dontTickContents = true;
            }
            MapComponent_StoragePool.Get(map)?.RegisterUnit(this);
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (!respawningAfterLoad && IsCore && Faction == Faction.OfPlayer && pool != null && !pool.OnboardingShown) { pool.MarkOnboardingShown(); Find.LetterStack.ReceiveLetter("SM_OnboardingTitle".Translate(), "SM_OnboardingBody".Translate(), LetterDefOf.PositiveEvent, this); }
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            Map prevMap = Map;
            IntVec3 prevPos = Position;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(prevMap);
            if (pool != null)
            {
                bool preserveForTransfer = SuppressEvacuateOnDespawn || relocatingAcrossMaps || IsGeneratingGravship();
                if (preserveForTransfer)
                {
                    pool.ReleaseClaimsForUnit(this);
                }
                pool.UnregisterUnit(this);
                if (!preserveForTransfer)
                {
                    if (mode == DestroyMode.KillFinalize || mode == DestroyMode.FailConstruction) pool.FreezeUnitToCryo(this, prevPos); else pool.EvacuateUnit(this, prevPos);
                }
            }
            base.DeSpawn(mode);
        }

        protected override void ReceiveCompSignal(string signal)
        {
            base.ReceiveCompSignal(signal);
            if (Spawned && Map != null &&
                (signal == "PowerTurnedOn" || signal == "PowerTurnedOff" || signal == "FlickedOn" || signal == "FlickedOff"))
            {
                MapComponent_StoragePool.Get(Map)?.MarkDirty();
                Map.resourceCounter?.UpdateResourceCounts();
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref schemaVersion, "schemaVersion", CurrentSchemaVersion);
            Scribe_Deep.Look(ref innerContainer, "innerContainer", this);
            if (innerContainer == null)
            {
                innerContainer = new ThingOwner<Thing>(this);
            }
            innerContainer.dontTickContents = true;
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                schemaVersion = CurrentSchemaVersion;
            }
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos())
            {
                yield return g;
            }
            if (Faction == Faction.OfPlayer)
            {
                yield return Building_SMTerminal.CreateOpenVaultGizmo(Map, VaultDropCell);
                if (IsCore && Map != null) yield return SMReadinessUI.CreateReadinessGizmo(Map);
                if (IsCore && Map != null && SMVoidVaultMigrator.HasMigratableItems(Map))
                {
                    yield return SMVoidVaultMigrator.CreateMigrateGizmo(Map);
                }
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
                if (Map != null && pool != null && pool.HasCryoItems) yield return SMCryoVault.CreateThawGizmo(Map);
            }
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
            if (pool != null && pool.ReadinessMode != SMReadinessMode.Normal) sb.AppendLine("SM_InspectReadinessBanner".Translate(SMReadinessLogic.GetLabelKey(pool.ReadinessMode).Translate()));
            if (pool != null && pool.HasCryoItems) sb.AppendLine("SM_CryoInspectBanner".Translate(pool.CryoVault.FrozenStackCount, SMFormat.Exact(pool.CryoVault.FrozenItemCount)));
            if (pool != null)
            {
                pool.GetTotalSlotStats(out long usedTotal, out long maxTotal);
                sb.Append("SM_InspectSlots".Translate(
                    SMFormat.Exact(UsedSlots),
                    SMFormat.Exact(SlotCapacity),
                    SMFormat.Exact(usedTotal),
                    SMFormat.Exact(maxTotal)));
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
