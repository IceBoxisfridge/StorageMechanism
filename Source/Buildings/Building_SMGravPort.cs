using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Ensures SM_GravPort's dedicated interior standing cell sits on ship Substructure
    // and is not covered by an impassable building or blueprint.
    public sealed class PlaceWorker_SMGravPortInterior : PlaceWorker
    {
        public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map, Thing thingToIgnore = null, Thing thing = null)
        {
            ThingDef def = checkingDef as ThingDef;
            if (def == null || !def.hasInteractionCell || map == null) return true;
            IntVec3 spot = ThingUtility.InteractionCellWhenAt(def, loc, rot, map);
            if (!spot.InBounds(map)) return "SM_GravPortSpotBlocked".Translate();

            List<Thing> things = spot.GetThingList(map);
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t == null || t == thingToIgnore || t == thing) continue;
                ThingDef built = GenConstruct.BuiltDefOf(t.def) as ThingDef;
                if (built != null && built.category == ThingCategory.Building &&
                    (built.passability == Traversability.Impassable || built.Fillage == FillCategory.Full))
                {
                    return "SM_GravPortSpotBlocked".Translate();
                }
            }

            TerrainAffordanceDef sub = DefDatabase<TerrainAffordanceDef>.GetNamedSilentFail("Substructure");
            if (sub != null)
            {
                TerrainDef terrain = spot.GetTerrain(map);
                if (terrain == null || terrain.affordances == null || !terrain.affordances.Contains(sub))
                {
                    return "SM_GravPortSpotMustBeShipInterior".Translate();
                }
            }
            return true;
        }
    }

    // Stage III shipboard airtight bulkhead port (Substructure-only, 900 HP, 80W, 256 slots, no 8h supercap):
    // acts simultaneously as a mini shipboard core, a directional withdrawal terminal, and a zero-clutter
    // hand-off intake chute using a dedicated interior standing cell.
    public sealed class Building_SMGravPort : Building_SMStorageUnit
    {
        private bool intakeEnabled = true;
        private int lastCabinSweepTick = -10000;

        public bool IntakeEnabled => intakeEnabled;

        public override SMTerminalKind TerminalKind =>
            def?.GetModExtension<SMTerminalExtension>()?.terminalKind ?? SMTerminalKind.BulkheadPort;

        public override PathEndMode AccessPathMode =>
            SMTerminalRoutingLogic.ResolvePathEndMode(TerminalKind, def != null && def.hasInteractionCell);

        public override IntVec3 AccessCell => DropCell;

        protected override IntVec3 VaultDropCell => DropCell.IsValid ? DropCell : Position;

        public override bool IsAccessUsable
        {
            get
            {
                if (!Spawned || Map == null) return false;
                bool hasInter = def != null && def.hasInteractionCell;
                bool interOk = hasInter && InteractionCell.InBounds(Map) && InteractionCell.Standable(Map);
                bool posOk = Position.InBounds(Map) && Position.Standable(Map);
                return SMTerminalRoutingLogic.IsAccessUsable(TerminalKind, hasInter, interOk, posOk, DropCell.IsValid);
            }
        }

        public override IntVec3 DropCell
        {
            get
            {
                if (!Spawned || Map == null) return IntVec3.Invalid;
                if (def != null && def.hasInteractionCell)
                {
                    IntVec3 spot = InteractionCell;
                    return spot.InBounds(Map) && spot.Standable(Map) && !SMSafeDropResolver.IsCellInVacuum(Map, spot)
                        ? spot : IntVec3.Invalid;
                }
                int len = GenAdj.CardinalDirections.Length;
                bool[] standable = new bool[len];
                bool[] inVacuum = new bool[len];
                for (int i = 0; i < len; i++)
                {
                    IntVec3 c = Position + GenAdj.CardinalDirections[i];
                    if (c.InBounds(Map) && c.Standable(Map))
                    {
                        standable[i] = true;
                        inVacuum[i] = SMSafeDropResolver.IsCellInVacuum(Map, c);
                    }
                }
                int chosen = SMTerminalRoutingLogic.SelectBulkheadDropIndex(standable, inVacuum);
                return chosen >= 0 ? Position + GenAdj.CardinalDirections[chosen] : IntVec3.Invalid;
            }
        }

        public bool AllowsDepositItem(Thing item, MapComponent_StoragePool pool)
        {
            if (!IsActive || !intakeEnabled || !IsAccessUsable || pool == null) return false;
            if (!pool.AllowsHopperContactAbsorb) return false;
            if (item == null || item.Destroyed || !item.Spawned || item.stackCount <= 0) return false;
            if (item.def == null || item.def.category != ThingCategory.Item || item is Pawn || item is Corpse) return false;
            if (item.IsForbidden(Faction.OfPlayer) || item.IsBurning()) return false;
            if (!pool.AllowsIntake(item) || pool.IsProtectedFromReabsorb(item)) return false;
            return pool.CanAcceptAnyOf(item);
        }

        protected override void Tick()
        {
            base.Tick();
            if (!IsActive || !intakeEnabled || !IsAccessUsable || !this.IsHashIntervalTick(60)) return;
            IntVec3 spot = DropCell;
            if (!spot.IsValid || Map == null) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null || !pool.AllowsHopperContactAbsorb) return;

            // Keep the dedicated standing cell spotless by sweeping unreserved, unleased stray items.
            List<Thing> things = spot.GetThingList(Map);
            for (int i = things.Count - 1; i >= 0; i--)
            {
                Thing t = things[i];
                if (!AllowsDepositItem(t, pool)) continue;
                if (Map.reservationManager != null && Map.reservationManager.IsReservedByAnyoneOf(t, Faction.OfPlayer)) continue;
                if (Map.physicalInteractionReservationManager != null && Map.physicalInteractionReservationManager.IsReserved(t)) continue;
                pool.TryStoreSpawned(t);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref intakeEnabled, "smGravIntakeEnabled", true);
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos()) yield return g;
            if (Faction == Faction.OfPlayer)
            {
                yield return new Command_Toggle
                {
                    defaultLabel = "SM_GravPortIntakeLabel".Translate(),
                    defaultDesc = "SM_GravPortIntakeDesc".Translate(),
                    icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_Hopper", false) ?? BaseContent.BadTex,
                    isActive = () => intakeEnabled,
                    toggleAction = () => { intakeEnabled = !intakeEnabled; }
                };
                yield return new Command_Action
                {
                    defaultLabel = "SM_GravPortSweepLabel".Translate(),
                    defaultDesc = "SM_GravPortSweepDesc".Translate(),
                    icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_GravPort", false) ?? BaseContent.BadTex,
                    action = SweepShipCabin
                };
                if (Map != null)
                {
                    yield return new Command_Action
                    {
                        defaultLabel = "SM_GravPortSupplyLabel".Translate(),
                        defaultDesc = "SM_GravPortSupplyDesc".Translate(),
                        icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_SupplyCrate", false) ?? BaseContent.BadTex,
                        action = () => Dialog_SMControlHub.Open(Map, VaultDropCell, SMHubSection.Logistics, 0)
                    };
                }
            }
        }

        private void SweepShipCabin()
        {
            if (Map == null || !IsActive) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null || !pool.AllowsHopperContactAbsorb) return;
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (now - lastCabinSweepTick < 300 && now >= lastCabinSweepTick)
            {
                Messages.Message("SM_SweepCooldownMsg".Translate(Math.Max(1, (300 - (now - lastCabinSweepTick) + 59) / 60)), this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            TerrainAffordanceDef sub = DefDatabase<TerrainAffordanceDef>.GetNamedSilentFail("Substructure");
            int stacks = 0, items = 0;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(Position, 32f, true))
            {
                if (!c.InBounds(Map) || c.Fogged(Map)) continue;
                if (sub != null)
                {
                    TerrainDef terr = c.GetTerrain(Map);
                    if (terr?.affordances == null || !terr.affordances.Contains(sub)) continue;
                }
                List<Thing> things = c.GetThingList(Map);
                for (int i = things.Count - 1; i >= 0; i--)
                {
                    Thing t = things[i];
                    if (!Designator_SMVoidSweep.IsSweepable(t, Map, pool)) continue;
                    int moved = pool.TryStoreSpawned(t);
                    if (moved > 0) { stacks++; items += moved; }
                }
            }
            if (stacks > 0)
            {
                lastCabinSweepTick = now;
                Messages.Message("SM_GravPortSweepDoneMsg".Translate(stacks, SMFormat.Exact(items)), this, MessageTypeDefOf.PositiveEvent, false);
            }
            else
            {
                Messages.Message("SM_SweepNothingMsg".Translate(), this, MessageTypeDefOf.RejectInput, false);
            }
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!string.IsNullOrEmpty(baseStr)) sb.AppendLine(baseStr);
            sb.Append("SM_InspectGravPortRole".Translate());
            sb.Append(" | ");
            sb.Append((intakeEnabled ? "SM_GravPortIntakeOn" : "SM_GravPortIntakeOff").Translate());
            if (IsActive && !IsAccessUsable)
            {
                sb.AppendLine();
                sb.Append("SM_InspectTerminalBlocked".Translate());
            }
            return sb.ToString().TrimEnd();
        }
    }
}
