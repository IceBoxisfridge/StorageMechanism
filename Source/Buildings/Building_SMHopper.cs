using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed class Building_SMHopper : Building_Storage
    {
        private CompPowerTrader powerComp;
        private CompFlickable flickComp;
        private bool pendingImmediateAbsorb;

        public bool IsPowered => (powerComp == null || powerComp.PowerOn) && (flickComp == null || flickComp.SwitchIsOn);

        public bool IsActive => Spawned && !Destroyed && Faction == Faction.OfPlayer && IsPowered && !this.IsForbidden(Faction.OfPlayer) && !FireUtility.IsBurning(this);

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            powerComp = GetComp<CompPowerTrader>();
            flickComp = GetComp<CompFlickable>();
            MapComponent_StoragePool.Get(map)?.RegisterHopper(this);
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            MapComponent_StoragePool.Get(Map)?.UnregisterHopper(this);
            base.DeSpawn(mode);
        }

        protected override void Tick()
        {
            base.Tick();
            if (!IsActive)
            {
                return;
            }
            int interval = StorageMechanismMod.Settings != null
                ? SMCapacityMath.ClampHopperTicks(StorageMechanismMod.Settings.hopperIntervalTicks)
                : SMCapacityMath.DefaultHopperTicks;
            if (!pendingImmediateAbsorb && !this.IsHashIntervalTick(interval))
            {
                return;
            }
            pendingImmediateAbsorb = false;
            AbsorbCellItems();
        }

        public override void Notify_ReceivedThing(Thing newItem)
        {
            base.Notify_ReceivedThing(newItem);
            // Defer DeSpawn/SplitOff to next Tick so vanilla's placement toil finishes cleanly without re-entrancy.
            if (IsActive && newItem != null)
            {
                pendingImmediateAbsorb = true;
            }
        }

        private void AbsorbCellItems()
        {
            Map map = Map;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null)
            {
                return;
            }
            List<IntVec3> cells = AllSlotCellsList();
            List<Thing> snapshot = new List<Thing>(8);
            for (int c = 0; c < cells.Count; c++)
            {
                List<Thing> cellThings = cells[c].GetThingList(map);
                snapshot.Clear();
                for (int i = 0; i < cellThings.Count; i++)
                {
                    Thing t = cellThings[i];
                    if (t != null && t.def.category == ThingCategory.Item)
                    {
                        snapshot.Add(t);
                    }
                }
                for (int i = 0; i < snapshot.Count; i++)
                {
                    TryAbsorbItem(snapshot[i]);
                }
            }
        }

        private void TryAbsorbItem(Thing item)
        {
            if (item == null || item.Destroyed || !item.Spawned || item.def.category != ThingCategory.Item)
            {
                return;
            }
            if (item.IsForbidden(Faction.OfPlayer))
            {
                return;
            }
            if (Map.reservationManager != null && Map.reservationManager.IsReservedByAnyoneOf(item, Faction.OfPlayer))
            {
                return;
            }
            if (Map.physicalInteractionReservationManager != null && Map.physicalInteractionReservationManager.IsReserved(item))
            {
                return;
            }
            StorageSettings s = GetStoreSettings();
            if (s != null && !s.AllowedToAccept(item))
            {
                return;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null || pool.IsProtectedFromReabsorb(item))
            {
                return;
            }
            pool.TryStoreSpawned(item);
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos())
            {
                yield return g;
            }
            if (Faction == Faction.OfPlayer)
            {
                yield return Building_SMTerminal.CreateOpenVaultGizmo(Map, Position);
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
            if (!IsActive)
            {
                sb.Append("SM_InspectOffline".Translate());
            }
            else
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
                if (pool != null)
                {
                    pool.GetTotalSlotStats(out long used, out long total);
                    sb.Append(total > 0 && used >= total
                        ? "SM_InspectHopperFull".Translate()
                        : "SM_InspectHopperReady".Translate());
                }
            }
            return sb.ToString().TrimEnd();
        }
    }
}
