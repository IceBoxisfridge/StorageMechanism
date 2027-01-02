using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public enum SMTerminalKind
    {
        Standing = 0,
        Wall = 1,
        FloorAnchor = 2,
        BulkheadPort = 3
    }

    public interface ISMTerminal
    {
        Building AsBuilding { get; }
        SMTerminalKind TerminalKind { get; }
        bool IsPowered { get; }
        bool IsActive { get; }
        PathEndMode AccessPathMode { get; }
        IntVec3 AccessCell { get; }
        bool IsAccessUsable { get; }
        IntVec3 DropCell { get; }
    }

    public sealed class SMTerminalExtension : DefModExtension
    {
        public SMTerminalKind terminalKind = SMTerminalKind.Standing;
    }

    public static class SMTerminalResolver
    {
        public static ISMTerminal Resolve(Thing thing)
        {
            if (thing == null) return null;
            if (thing is ISMTerminal direct) return direct;
            if (thing is ThingWithComps twc)
            {
                CompSMStorageEndpoint ep = twc.GetComp<CompSMStorageEndpoint>();
                if (ep != null && ep.IsTerminalEnabled) return ep;
            }
            return null;
        }
    }

    // Pure routing helpers for headless unit testing of Standing / Wall / FloorAnchor terminals.
    public static class SMTerminalRoutingLogic
    {
        public static PathEndMode ResolvePathEndMode(SMTerminalKind kind, bool hasInteractionCell)
        {
            if (kind == SMTerminalKind.FloorAnchor)
            {
                return PathEndMode.OnCell;
            }
            if (hasInteractionCell && (kind == SMTerminalKind.Standing || kind == SMTerminalKind.BulkheadPort))
            {
                return PathEndMode.InteractionCell;
            }
            return PathEndMode.Touch;
        }

        public static bool IsAccessCellStandable(SMTerminalKind kind, bool hasInteractionCell, bool interactionStandable, bool positionStandable)
        {
            return IsAccessUsable(kind, hasInteractionCell, interactionStandable, positionStandable, true);
        }

        public static bool IsAccessUsable(
            SMTerminalKind kind,
            bool hasInteractionCell,
            bool interactionStandable,
            bool positionStandable,
            bool hasAdjacentStandable)
        {
            if (kind == SMTerminalKind.BulkheadPort)
            {
                return hasAdjacentStandable;
            }
            if (kind == SMTerminalKind.FloorAnchor)
            {
                return positionStandable;
            }
            if (hasInteractionCell && kind == SMTerminalKind.Standing)
            {
                return interactionStandable;
            }
            return true;
        }

        // Pure helper: picks the first standable non-vacuum cardinal neighbor (pressurized interior).
        // Never falls back to a vacuum-exposed cell; returns -1 if no safe pressurized neighbor exists.
        public static int SelectBulkheadDropIndex(bool[] standable, bool[] inVacuum)
        {
            if (standable == null || standable.Length == 0)
            {
                return -1;
            }
            for (int i = 0; i < standable.Length; i++)
            {
                if (!standable[i])
                {
                    continue;
                }
                bool vacuum = inVacuum != null && i < inVacuum.Length && inVacuum[i];
                if (!vacuum)
                {
                    return i;
                }
            }
            return -1;
        }
    }

    public sealed class Building_SMTerminal : Building, ISMTerminal
    {
        private CompPowerTrader powerComp;
        private CompFlickable flickComp;

        public override Color DrawColor => SMVisualThemeService.ResolveBuildingTint(this, base.DrawColor);
        public Building AsBuilding => this;

        public SMTerminalKind TerminalKind => def?.GetModExtension<SMTerminalExtension>()?.terminalKind ?? SMTerminalKind.Standing;

        private bool IsPoweredByEmergencyBus => SMResilienceLogic.IsPoweredByEmergencyBus(this, powerComp);

        public bool IsPowered => (powerComp == null || powerComp.PowerOn || IsPoweredByEmergencyBus) && (flickComp == null || flickComp.SwitchIsOn);

        public bool IsActive => Spawned && !Destroyed && Faction == Faction.OfPlayer && IsPowered && !FireUtility.IsBurning(this);

        public PathEndMode AccessPathMode => SMTerminalRoutingLogic.ResolvePathEndMode(TerminalKind, def != null && def.hasInteractionCell);

        public IntVec3 AccessCell => def != null && def.hasInteractionCell && Map != null && InteractionCell.InBounds(Map)
            ? InteractionCell
            : Position;

        public bool IsAccessUsable
        {
            get
            {
                if (!Spawned || Map == null)
                {
                    return false;
                }
                bool hasInter = def != null && def.hasInteractionCell;
                bool interOk = hasInter && InteractionCell.InBounds(Map) && InteractionCell.Standable(Map);
                bool posOk = Position.InBounds(Map) && Position.Standable(Map);
                return SMTerminalRoutingLogic.IsAccessCellStandable(TerminalKind, hasInter, interOk, posOk);
            }
        }

        public IntVec3 DropCell
        {
            get
            {
                if (Map == null)
                {
                    return Position;
                }
                IntVec3 fallback = IntVec3.Invalid;
                if (def != null && def.hasInteractionCell && InteractionCell.InBounds(Map) && InteractionCell.Standable(Map))
                {
                    if (!SMSafeDropResolver.IsCellInVacuum(Map, InteractionCell)) return InteractionCell;
                    fallback = InteractionCell;
                }
                if (Position.InBounds(Map) && Position.Standable(Map))
                {
                    if (!SMSafeDropResolver.IsCellInVacuum(Map, Position)) return Position;
                    if (!fallback.IsValid) fallback = Position;
                }
                for (int i = 0; i < GenAdj.CardinalDirections.Length; i++)
                {
                    IntVec3 c = Position + GenAdj.CardinalDirections[i];
                    if (!c.InBounds(Map) || !c.Standable(Map)) continue;
                    if (!SMSafeDropResolver.IsCellInVacuum(Map, c)) return c;
                    if (!fallback.IsValid) fallback = c;
                }
                return fallback.IsValid ? fallback : Position;
            }
        }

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
                        Dialog_SMControlHub.Open(map, dropCell, SMHubSection.Inventory);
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
                if (Map != null) yield return Dialog_SMControlHub.CreateOpenHubGizmo(Map, DropCell);
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
                if (Map != null && pool != null && pool.HasCryoItems)
                {
                    yield return SMCryoVault.CreateThawGizmo(Map);
                }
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
            if (pool != null && pool.ReadinessMode != SMReadinessMode.Normal)
            {
                sb.AppendLine("SM_InspectReadinessBanner".Translate(SMReadinessLogic.GetLabelKey(pool.ReadinessMode).Translate()));
            }
            if (pool != null)
            {
                pool.GetTotalSlotStats(out long used, out long total);
                sb.Append("SM_InspectPool".Translate(
                    SMFormat.Exact(used),
                    SMFormat.Capacity(total, pool.HasInfiniteCapacity),
                    pool.ActiveUnitCount,
                    pool.ActiveTerminalCount));
            }
            if (!IsActive)
            {
                sb.AppendLine();
                sb.Append("SM_InspectOffline".Translate());
            }
            else if (!IsAccessUsable)
            {
                sb.AppendLine();
                sb.Append("SM_InspectTerminalBlocked".Translate());
            }
            return sb.ToString().TrimEnd();
        }
    }

    // Stage I-VI storage cores act as built-in touch-accessible withdrawal terminals
    // so early-game colonies can auto-withdraw immediately after building SM_ProtoCore.
    public partial class Building_SMStorageUnit : ISMTerminal
    {
        public Building AsBuilding => this;

        public virtual SMTerminalKind TerminalKind =>
            def?.GetModExtension<SMTerminalExtension>()?.terminalKind ?? SMTerminalKind.Standing;

        public virtual PathEndMode AccessPathMode =>
            SMTerminalRoutingLogic.ResolvePathEndMode(TerminalKind, def != null && def.hasInteractionCell);

        public virtual IntVec3 AccessCell => DropCell.IsValid ? DropCell : Position;

        public virtual bool IsAccessUsable
        {
            get
            {
                if (!Spawned || Map == null) return false;
                bool hasInter = def != null && def.hasInteractionCell;
                bool interOk = hasInter && InteractionCell.InBounds(Map) && InteractionCell.Standable(Map);
                bool posOk = Position.InBounds(Map) && Position.Standable(Map);
                bool hasAdj = false;
                foreach (IntVec3 c in GenAdj.CellsAdjacent8Way(this))
                {
                    if (c.InBounds(Map) && c.Standable(Map))
                    {
                        hasAdj = true;
                        break;
                    }
                }
                if (TerminalKind == SMTerminalKind.Standing && !hasInter)
                {
                    return hasAdj;
                }
                return SMTerminalRoutingLogic.IsAccessUsable(TerminalKind, hasInter, interOk, posOk, hasAdj);
            }
        }

        public virtual IntVec3 DropCell
        {
            get
            {
                if (!Spawned || Map == null) return IntVec3.Invalid;
                IntVec3 fallback = IntVec3.Invalid;
                foreach (IntVec3 c in GenAdj.CellsAdjacent8Way(this))
                {
                    if (!c.InBounds(Map) || !c.Standable(Map)) continue;
                    if (!SMSafeDropResolver.IsCellInVacuum(Map, c)) return c;
                    if (!fallback.IsValid) fallback = c;
                }
                return SMFeatureGate.Odyssey ? IntVec3.Invalid : fallback;
            }
        }
    }
}
