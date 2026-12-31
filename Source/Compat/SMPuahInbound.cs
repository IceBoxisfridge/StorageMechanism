using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed partial class MapComponent_StoragePool
    {
        private static FieldInfo puahInventoryField;
        private static bool puahInventoryUnavailable;

        private bool HasPuahInbound(Pawn requester, Pawn hauler, ThingDef def, List<Thing> found, ShelfRequest request)
        {
            Job job = hauler.CurJob;
            if (job?.def == JobDefOf.Wait_MaintainPosture && hauler.jobs.jobQueue.Count > 0)
                job = hauler.jobs.jobQueue[0].job;

            string name = job?.def?.defName;
            bool loading = name == "HaulToInventory";
            if (!loading && name != "UnloadYourHauledInventory") return false;

            bool Candidate(Thing item) =>
                item?.def == def && !item.Destroyed && item.stackCount > 0 && !found.Contains(item);

            SlotGroup ReservedSlot(Thing item, LocalTargetInfo candidate)
            {
                if (!candidate.IsValid || candidate.HasThing || !candidate.Cell.InBounds(map) ||
                    !map.reservationManager.ReservedBy(candidate, hauler, job)) return null;
                IntVec3 cell = candidate.Cell;
                var group = cell.GetSlotGroup(map);
                return group != null && group.parent.HaulDestinationEnabled && !cell.IsForbidden(hauler) &&
                       cell.IsValidStorageFor(map, item) ? group : null;
            }

            bool Selected(Thing item) => ReservedSlot(item, job.targetB) != null &&
                UsableInboundDestination(requester, item, job.targetB.Cell, request);

            bool Planned(Thing item)
            {
                // PUAH keeps separate pickup and drop lists. A moving pawn's position
                // cannot resolve ties between ordinary storage and a demand shelf.
                if (job.targetQueueB.NullOrEmpty()) return Selected(item);
                bool demand = false;
                StoragePriority priority = StoragePriority.Unstored;
                void Consider(LocalTargetInfo candidate)
                {
                    SlotGroup group = ReservedSlot(item, candidate);
                    if (group == null || group.Settings.Priority < priority) return;
                    bool usable = UsableInboundDestination(requester, item, candidate.Cell, request);
                    demand = group.Settings.Priority > priority ? usable : demand && usable;
                    priority = group.Settings.Priority;
                }
                Consider(job.targetB);
                foreach (LocalTargetInfo target in job.targetQueueB) Consider(target);
                return demand;
            }

            bool Pickup(Thing item) =>
                Candidate(item) && item.Spawned && item.Map == map && !item.IsForbidden(hauler) &&
                map.reservationManager.ReservedBy(item, hauler, job) && Planned(item);

            Thing active = job.targetA.Thing;
            if (loading)
            {
                if (Pickup(active)) return true;
                if (job.targetQueueA != null)
                    foreach (LocalTargetInfo source in job.targetQueueA)
                        if (Pickup(source.Thing)) return true;
            }
            else if (Candidate(active) && active == hauler.carryTracker?.CarriedThing &&
                     Selected(active))
            {
                return true;
            }

            ThingOwner inventory = hauler.inventory?.innerContainer;
            if (inventory == null || inventory.Count == 0) return false;
            HashSet<Thing> hauled = PuahHauledItems(hauler);
            if (hauled == null) return false;
            bool CanStoreAfterActive(IntVec3 cell, Thing item, bool placingActiveHere)
            {
                // IsValidStorageFor already enforces NoStorageBlockersIn (current capacity and stacking).
                if (!cell.InBounds(map) || cell.IsForbidden(hauler) || cell.ContainsStaticFire(map) ||
                    !cell.IsValidStorageFor(map, item)) return false;
                List<Thing> things = cell.GetThingList(map);
                for (int i = 0; i < things.Count; i++)
                    if (things[i] is IConstructible && GenConstruct.BlocksConstruction(things[i], item))
                        return false;
                if (placingActiveHere && active.stackCount > 0)
                {
                    int activeRemaining = active.stackCount;
                    bool canStackExisting = false;
                    for (int i = 0; i < things.Count; i++)
                    {
                        Thing existing = things[i];
                        if (!existing.def.EverStorable(false)) continue;
                        int free = existing.def.stackLimit - existing.stackCount;
                        if (free <= 0) continue;
                        if (existing.CanStackWith(active))
                        {
                            int absorb = Math.Min(activeRemaining, free);
                            activeRemaining -= absorb;
                            free -= absorb;
                        }
                        if (free > 0 && existing.CanStackWith(item))
                            canStackExisting = true;
                    }
                    int activeLimit = Math.Max(1, active.def.stackLimit);
                    int newStacks = activeRemaining > 0
                        ? (activeRemaining + activeLimit - 1) / activeLimit
                        : 0;
                    int maxItems = cell.GetMaxItemsAllowedInCell(map);
                    int projected = cell.GetItemCount(map) + newStacks;
                    bool canStackOnNewActive = activeRemaining > 0 && active.CanStackWith(item) &&
                        projected <= maxItems && (activeRemaining % activeLimit) != 0;
                    if (!canStackExisting && !canStackOnNewActive && projected >= maxItems) return false;
                }
                return hauler.Map.reachability.CanReach(hauler.PositionHeld, cell,
                    PathEndMode.ClosestTouch, TraverseParms.For(hauler));
            }

            bool WillUnloadToDemandShelf(Thing item)
            {
                if (StoreUtility.TryFindBestBetterNonSlotGroupStorageFor(item, hauler, map,
                    StoragePriority.Critical, hauler.Faction, out _, false)) return false;
                List<SlotGroup> groups = map.haulDestinationManager.AllGroupsListInPriorityOrder;
                bool hasDemand = false;
                for (int i = 0; i < groups.Count; i++)
                {
                    SlotGroup group = groups[i];
                    if (group.Settings.Priority < StoragePriority.Critical) break;
                    if ((group.parent is Thing parentThing && parentThing.Faction != hauler.Faction) ||
                        !group.parent.HaulDestinationEnabled || !group.Settings.AllowedToAccept(item)) continue;
                    bool groupIsDemand = group.Settings.Priority == StoragePriority.Critical &&
                        group.parent is Building_Storage shelf && DemandOnly(shelf) && Supplies(shelf) &&
                        !InvalidShelf(shelf) && !shelf.IsForbidden(Faction.OfPlayer) && shelf.Accepts(item);
                    List<IntVec3> cells = group.CellsList;
                    for (int j = 0; j < cells.Count; j++)
                    {
                        IntVec3 cell = cells[j];
                        bool canUse;
                        if (map.reservationManager.ReservedBy(cell, hauler, job))
                        {
                            bool placingActiveHere = !loading && active != null && active != item &&
                                job.targetB.IsValid && !job.targetB.HasThing && job.targetB.Cell == cell;
                            canUse = CanStoreAfterActive(cell, item, placingActiveHere);
                        }
                        else
                        {
                            canUse = StoreUtility.IsGoodStoreCell(cell, map, item, hauler, hauler.Faction);
                        }
                        if (!canUse) continue;
                        if (!groupIsDemand || !UsableInboundDestination(requester, item, cell, request)) return false;
                        hasDemand = true;
                    }
                }
                return hasDemand;
            }

            foreach (Thing item in hauled)
            {
                if (!Candidate(item) || !inventory.Contains(item)) continue;
                if (!loading && item == active)
                {
                    if (Selected(item)) return true;
                    continue;
                }
                // PUAH re-evaluates backpack cargo during UnloadYourHauledInventory regardless of
                // prior HaulToInventory targetB/targetQueueB (including FindMoreToHaul chains and
                // mid-haul filter changes). Check Critical storage directly without reserving or RNG.
                if (WillUnloadToDemandShelf(item)) return true;
            }
            return false;
        }

        private static HashSet<Thing> PuahHauledItems(Pawn hauler)
        {
            if (puahInventoryUnavailable || hauler.AllComps == null) return null;
            try
            {
                foreach (ThingComp comp in hauler.AllComps)
                {
                    Type type = comp?.GetType();
                    if (type?.FullName != "PickUpAndHaul.CompHauledToInventory") continue;
                    if (puahInventoryField == null)
                    {
                        puahInventoryField = type.GetField("takenToInventory", BindingFlags.Instance | BindingFlags.NonPublic);
                        if (puahInventoryField?.FieldType != typeof(HashSet<Thing>))
                        {
                            puahInventoryUnavailable = true;
                            return null;
                        }
                    }
                    return puahInventoryField.GetValue(comp) as HashSet<Thing>;
                }
            }
            catch (Exception)
            {
                puahInventoryUnavailable = true;
            }
            return null;
        }
    }
}
