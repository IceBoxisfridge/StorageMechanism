using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Stage II armored decoy core (2x2, 2,200 HP, 40W).
    // Emits a simulated storage-core electromagnetic signature and implements IAttackTarget
    // so hostile raiders prioritize attacking this heavily armored decoy over real cores.
    // Holds zero items and adds zero slots to the void pool.
    public sealed class Building_SMDecoyCore : Building, IAttackTarget
    {
        private const int CurrentSchemaVersion = 1;
        public const float DefaultLureRadius = 28f;

        private int schemaVersion = CurrentSchemaVersion;
        private CompPowerTrader powerComp;
        private CompFlickable flickComp;
        private bool broadcastEnabled = true;

        public float LureRadius => DefaultLureRadius;
        public bool BroadcastEnabled => broadcastEnabled;
        public bool IsPowered => (powerComp == null || powerComp.PowerOn) && (flickComp == null || flickComp.SwitchIsOn);
        public bool IsActive => Spawned && !Destroyed && Faction == Faction.OfPlayer && IsPowered && !FireUtility.IsBurning(this);
        public bool IsTaunting => IsActive && broadcastEnabled;

        // IAttackTarget: neutral priority factor here so distance-gated priority is applied
        // strictly within LureRadius by Patch_RaiderShootingAggroScore.
        public Thing Thing => this;
        public LocalTargetInfo TargetCurrentlyAimingAt => LocalTargetInfo.Invalid;
        public float TargetPriorityFactor => 1f;

        public bool ThreatDisabled(IAttackTargetSearcher disabledFor)
        {
            if (!IsTaunting) return true;
            Thing searcher = disabledFor?.Thing;
            if (searcher != null && !searcher.HostileTo(this)) return true;
            return false;
        }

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
            Scribe_Values.Look(ref broadcastEnabled, "broadcastEnabled", true);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                schemaVersion = CurrentSchemaVersion;
            }
        }

        public override void DrawExtraSelectionOverlays()
        {
            base.DrawExtraSelectionOverlays();
            GenDraw.DrawRadiusRing(Position, LureRadius);
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos()) yield return g;
            if (Faction != Faction.OfPlayer) yield break;

            yield return new Command_Toggle
            {
                defaultLabel = "SM_DecoyBroadcastLabel".Translate(),
                defaultDesc = "SM_DecoyBroadcastDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_DecoyCore", false) ?? BaseContent.BadTex,
                isActive = () => broadcastEnabled,
                toggleAction = delegate { broadcastEnabled = !broadcastEnabled; }
            };
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!string.IsNullOrEmpty(baseStr)) sb.AppendLine(baseStr);

            if (IsTaunting)
            {
                sb.Append("SM_DecoyInspectActive".Translate((int)LureRadius));
            }
            else if (!IsActive)
            {
                sb.Append("SM_DecoyInspectOffline".Translate());
            }
            else
            {
                sb.Append("SM_DecoyInspectStandby".Translate());
            }
            return sb.ToString().TrimEnd();
        }
    }
}
