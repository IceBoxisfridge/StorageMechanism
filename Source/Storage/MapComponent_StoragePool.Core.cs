using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // Core state of the map-wide storage pool: persistent fields, container/unit
    // registration, evacuation & rescue, and deposit/intake paths.
    public sealed partial class MapComponent_StoragePool : MapComponent, IThingHolder
    {
        private const int CurrentSchemaVersion = 1;
        private const int ReservationTimeoutTicks = 15000;
        private const int RecoveryDropBatchSize = 8;

        private sealed class OutgoingClaim
        {
            public object Owner;
            public Thing Stack;
            public int Count;
            public int ExpiryTick;
        }

        private int schemaVersion = CurrentSchemaVersion;
        private ThingOwner<Thing> recoveryContainer;
        private IntVec3 lastEvacuateCell = IntVec3.Invalid;

        private readonly List<Building_SMStorageUnit> units = new List<Building_SMStorageUnit>();
        private readonly List<Building_SMTerminal> terminals = new List<Building_SMTerminal>();
        private readonly List<Building_SMHopper> hoppers = new List<Building_SMHopper>();

        private readonly List<OutgoingClaim> claims = new List<OutgoingClaim>();
        private readonly Dictionary<Thing, int> reservedTotals = new Dictionary<Thing, int>();

        private bool indexDirty = true;
        private readonly Dictionary<ThingDef, List<Thing>> stacksByDef = new Dictionary<ThingDef, List<Thing>>();
        private readonly Dictionary<ThingDef, long> countsByDef = new Dictionary<ThingDef, long>();

        public long Revision { get; private set; } = 1;

        public IThingHolder ParentHolder => map;
        public IReadOnlyList<Building_SMStorageUnit> Units => units;
        public IReadOnlyList<Building_SMTerminal> Terminals => terminals;

        public MapComponent_StoragePool(Map map) : base(map)
        {
            recoveryContainer = new ThingOwner<Thing>(this, false, LookMode.Deep)
            {
                dontTickContents = true
            };
        }

        public static MapComponent_StoragePool Get(Map map)
        {
            return map != null ? map.GetComponent<MapComponent_StoragePool>() : null;
        }

        public ThingOwner GetDirectlyHeldThings()
        {
            return recoveryContainer;
        }

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref schemaVersion, "schemaVersion", CurrentSchemaVersion);
            Scribe_Values.Look(ref lastEvacuateCell, "lastEvacuateCell", IntVec3.Invalid);
            Scribe_Deep.Look(ref recoveryContainer, "recoveryContainer", this, false, LookMode.Deep);
            if (recoveryContainer == null)
            {
                recoveryContainer = new ThingOwner<Thing>(this, false, LookMode.Deep);
            }
            recoveryContainer.dontTickContents = true;
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                schemaVersion = CurrentSchemaVersion;
                MarkDirty();
            }
        }

        public void MarkDirty()
        {
            indexDirty = true;
            Revision++;
        }

        public void RegisterUnit(Building_SMStorageUnit unit)
        {
            if (unit != null && !units.Contains(unit))
            {
                units.Add(unit);
                units.Sort((a, b) => a.thingIDNumber.CompareTo(b.thingIDNumber));
                MarkDirty();
            }
        }

        public void UnregisterUnit(Building_SMStorageUnit unit)
        {
            if (unit != null && units.Remove(unit))
            {
                MarkDirty();
            }
        }

        public void RegisterTerminal(Building_SMTerminal terminal)
        {
            if (terminal != null && !terminals.Contains(terminal))
            {
                terminals.Add(terminal);
                Revision++;
            }
        }

        public void UnregisterTerminal(Building_SMTerminal terminal)
        {
            if (terminal != null && terminals.Remove(terminal))
            {
                Revision++;
            }
        }

        public void RegisterHopper(Building_SMHopper hopper)
        {
            if (hopper != null && !hoppers.Contains(hopper))
            {
                hoppers.Add(hopper);
            }
        }

        public void UnregisterHopper(Building_SMHopper hopper)
        {
            if (hopper != null)
            {
                hoppers.Remove(hopper);
            }
        }

        public void EvacuateUnit(Building_SMStorageUnit unit, IntVec3 dropOrigin)
        {
            if (unit == null)
            {
                return;
            }
            ThingOwner<Thing> src = unit.InnerContainer;
            if (src == null || src.Count == 0)
            {
                return;
            }
            if (dropOrigin.IsValid)
            {
                lastEvacuateCell = dropOrigin;
            }
            for (int i = src.Count - 1; i >= 0; i--)
            {
                Thing item = src[i];
                if (item == null || item.Destroyed)
                {
                    continue;
                }
                ReleaseClaimsForStack(item);
                src.TryTransferToContainer(item, recoveryContainer, item.stackCount, false);
            }
            MarkDirty();
        }

        public void RescueOrphan(Thing item, IntVec3 preferredCell)
        {
            if (item == null || item.Destroyed || item.stackCount <= 0)
            {
                return;
            }
            item.holdingOwner?.Remove(item);
            if (preferredCell.IsValid)
            {
                lastEvacuateCell = preferredCell;
            }
            if (recoveryContainer.TryAdd(item, false))
            {
                return;
            }
            IntVec3 cell = preferredCell.IsValid && map != null && preferredCell.InBounds(map)
                ? preferredCell
                : GetFallbackDropCell();
            if (map != null && cell.IsValid && cell.InBounds(map))
            {
                GenPlace.TryPlaceThing(item, cell, map, ThingPlaceMode.Near);
            }
        }

        public void RescueAllFromTempOwner(ThingOwner temp, IntVec3 preferredCell)
        {
            if (temp == null || temp.Count == 0)
            {
                return;
            }
            for (int i = temp.Count - 1; i >= 0; i--)
            {
                Thing t = temp[i];
                temp.Remove(t);
                RescueOrphan(t, preferredCell);
            }
        }

        private IntVec3 GetFallbackDropCell()
        {
            for (int i = 0; i < terminals.Count; i++)
            {
                if (terminals[i] != null && terminals[i].Spawned)
                {
                    return terminals[i].DropCell;
                }
            }
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] != null && units[i].Spawned)
                {
                    return units[i].Position;
                }
            }
            return map != null ? map.Center : IntVec3.Invalid;
        }

        public int TryStoreSpawned(Thing item)
        {
            if (item == null || item.Destroyed || !item.Spawned || item.stackCount <= 0 || item is Pawn || item is Corpse)
            {
                return 0;
            }
            int remaining = item.stackCount;
            int totalStored = 0;

            // Pass 1: merge into existing partial stacks in active units.
            for (int u = 0; u < units.Count && remaining > 0 && !item.Destroyed; u++)
            {
                Building_SMStorageUnit unit = units[u];
                if (unit == null || !unit.IsActive || unit.IsForbidden(Faction.OfPlayer))
                {
                    continue;
                }
                ThingOwner<Thing> cont = unit.InnerContainer;
                for (int i = 0; i < cont.Count && remaining > 0 && !item.Destroyed; i++)
                {
                    Thing existing = cont[i];
                    if (existing == null || existing.Destroyed)
                    {
                        continue;
                    }
                    int space = existing.def.stackLimit - existing.stackCount;
                    if (space <= 0 || !existing.CanStackWith(item))
                    {
                        continue;
                    }
                    int take = Math.Min(space, remaining);
                    Thing part = item.SplitOff(take);
                    if (part != null)
                    {
                        if (existing.TryAbsorbStack(part, true))
                        {
                            remaining -= take;
                            totalStored += take;
                        }
                        else if (!part.Spawned)
                        {
                            GenPlace.TryPlaceThing(part, unit.Position, map, ThingPlaceMode.Near);
                        }
                    }
                }
            }

            // Pass 2: place into free slots in active units.
            for (int u = 0; u < units.Count && remaining > 0 && !item.Destroyed; u++)
            {
                Building_SMStorageUnit unit = units[u];
                if (unit == null || !unit.IsActive || unit.IsForbidden(Faction.OfPlayer))
                {
                    continue;
                }
                while (remaining > 0 && !item.Destroyed && unit.UsedSlots < unit.SlotCapacity)
                {
                    int take = Math.Min(item.def.stackLimit, remaining);
                    if (take == item.stackCount)
                    {
                        item.DeSpawn(DestroyMode.Vanish);
                        if (unit.InnerContainer.TryAdd(item, false))
                        {
                            totalStored += take;
                            remaining = 0;
                        }
                        else
                        {
                            GenPlace.TryPlaceThing(item, unit.Position, map, ThingPlaceMode.Near);
                        }
                        break;
                    }
                    else
                    {
                        Thing part = item.SplitOff(take);
                        if (part == null)
                        {
                            break;
                        }
                        if (unit.InnerContainer.TryAdd(part, false))
                        {
                            totalStored += take;
                            remaining -= take;
                        }
                        else
                        {
                            GenPlace.TryPlaceThing(part, unit.Position, map, ThingPlaceMode.Near);
                            break;
                        }
                    }
                }
            }

            if (totalStored > 0)
            {
                MarkDirty();
                map?.resourceCounter?.UpdateResourceCounts();
            }
            return totalStored;
        }

        public int TryStoreFromOwner(ThingOwner source, Thing item, int count)
        {
            if (source == null || item == null || item.Destroyed || count <= 0 || !source.Contains(item) || item is Pawn || item is Corpse)
            {
                return 0;
            }
            int remaining = Math.Min(count, item.stackCount);
            int totalStored = 0;

            for (int u = 0; u < units.Count && remaining > 0 && !item.Destroyed && source.Contains(item); u++)
            {
                Building_SMStorageUnit unit = units[u];
                if (unit == null || !unit.IsActive || unit.IsForbidden(Faction.OfPlayer))
                {
                    continue;
                }
                ThingOwner<Thing> cont = unit.InnerContainer;
                for (int i = 0; i < cont.Count && remaining > 0 && !item.Destroyed && source.Contains(item); i++)
                {
                    Thing existing = cont[i];
                    if (existing == null || existing.Destroyed)
                    {
                        continue;
                    }
                    int space = existing.def.stackLimit - existing.stackCount;
                    if (space <= 0 || !existing.CanStackWith(item))
                    {
                        continue;
                    }
                    int take = Math.Min(space, remaining);
                    Thing part = source.Take(item, take);
                    if (part != null)
                    {
                        if (existing.TryAbsorbStack(part, true))
                        {
                            totalStored += take;
                            remaining -= take;
                        }
                        else
                        {
                            if (!source.TryAdd(part, true))
                            {
                                RescueOrphan(part, unit.Position);
                            }
                        }
                    }
                }
                while (remaining > 0 && !item.Destroyed && source.Contains(item) && unit.UsedSlots < unit.SlotCapacity)
                {
                    int take = Math.Min(item.def.stackLimit, remaining);
                    int moved = source.TryTransferToContainer(item, cont, take, false);
                    if (moved <= 0)
                    {
                        break;
                    }
                    totalStored += moved;
                    remaining -= moved;
                }
            }

            if (totalStored > 0)
            {
                MarkDirty();
                map?.resourceCounter?.UpdateResourceCounts();
            }
            return totalStored;
        }
    }
}
