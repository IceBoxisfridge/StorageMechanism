using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed class Building_SMTerminal : Building
    {
        private CompPowerTrader powerComp;
        private CompFlickable flickComp;

        public bool IsPowered => (powerComp == null || powerComp.PowerOn) && (flickComp == null || flickComp.SwitchIsOn);

        public bool IsActive => Spawned && !Destroyed && Faction == Faction.OfPlayer && IsPowered && !FireUtility.IsBurning(this);

        public PathEndMode AccessPathMode => def.hasInteractionCell
            ? PathEndMode.InteractionCell
            : PathEndMode.Touch;

        public IntVec3 DropCell => def.hasInteractionCell && InteractionCell.InBounds(Map)
            ? InteractionCell
            : Position;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            powerComp = GetComp<CompPowerTrader>();
            flickComp = GetComp<CompFlickable>();
            MapComponent_StoragePool.Get(map)?.RegisterTerminal(this);
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            MapComponent_StoragePool.Get(Map)?.UnregisterTerminal(this);
            base.DeSpawn(mode);
        }

        protected override void ReceiveCompSignal(string signal)
        {
            base.ReceiveCompSignal(signal);
            if (Spawned && Map != null &&
                (signal == "PowerTurnedOn" || signal == "PowerTurnedOff" || signal == "FlickedOn" || signal == "FlickedOff"))
            {
                MapComponent_StoragePool.Get(Map)?.MarkDirty();
            }
        }

        public static Command_Action CreateOpenVaultGizmo(Map map, IntVec3 dropCell)
        {
            return new Command_Action
            {
                defaultLabel = "SM_OpenVaultLabel".Translate(),
                defaultDesc = "SM_OpenVaultDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/VaultInventory", false) ?? BaseContent.BadTex,
                action = delegate
                {
                    if (map != null)
                    {
                        Find.WindowStack.Add(new Dialog_SMInventory(map, dropCell));
                    }
                }
            };
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos())
            {
                yield return g;
            }
            if (Faction == Faction.OfPlayer)
            {
                yield return CreateOpenVaultGizmo(Map, DropCell);
                if (Map != null) yield return SMReadinessUI.CreateReadinessGizmo(Map);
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
            if (pool != null)
            {
                pool.GetTotalSlotStats(out long used, out long total);
                sb.Append("SM_InspectPool".Translate(
                    SMFormat.Exact(used),
                    SMFormat.Exact(total),
                    pool.ActiveUnitCount,
                    pool.ActiveTerminalCount));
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
