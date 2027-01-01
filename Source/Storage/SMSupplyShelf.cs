using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // Real stock in native slots: the shelf holds no copies and owns no inventory.
    public sealed partial class MapComponent_StoragePool
    {
        private List<Building_Storage> supplyShelves;
        private int shelfCursor;
        private readonly HashSet<ThingDef> stockedOnShelf = new HashSet<ThingDef>();

        private bool InvalidShelf(Building_Storage shelf)
            => shelf == null || !shelf.Spawned || shelf.Map != map ||
               shelf.Faction != Faction.OfPlayer || shelf.GetType() != typeof(Building_Storage);

        private bool IsActiveSupplyShelf(Building_Storage shelf)
            => !InvalidShelf(shelf) &&
               shelf.GetStoreSettings().Priority == StoragePriority.Critical &&
               !shelf.IsForbidden(Faction.OfPlayer) &&
               !shelf.Position.Fogged(map);

        private void ExposeSupplyShelves()
        {
            if (Scribe.mode == LoadSaveMode.Saving) supplyShelves?.RemoveAll(InvalidShelf);
            Scribe_Collections.Look(ref supplyShelves, "smSupplyShelves", LookMode.Reference);
            ExposeDemandShelves();
        }

        internal bool Supplies(Building_Storage shelf)
            => supplyShelves != null && supplyShelves.Contains(shelf);

        internal void ToggleSupply(Building_Storage shelf)
        {
            if (InvalidShelf(shelf)) return;
            if (supplyShelves == null) supplyShelves = new List<Building_Storage>();
            if (DemandOnly(shelf)) ToggleDemand(shelf);
            if (!supplyShelves.Remove(shelf) && shelf.GetStoreSettings().Priority == StoragePriority.Critical)
                supplyShelves.Add(shelf);
        }

        private bool OnSupplyShelf(Thing item)
            => supplyShelves != null && supplyShelves.Count > 0 && item?.Spawned == true && item.Map == map &&
               item.GetSlotGroup()?.parent is Building_Storage shelf && Supplies(shelf) &&
               shelf.GetStoreSettings().Priority == StoragePriority.Critical && shelf.Accepts(item);

        private void TickSupplyShelves()
        {
            if (supplyShelves == null || supplyShelves.Count == 0) return;
            try
            {
                // One shelf and at most one physical transfer per map per interval.
                if (shelfCursor >= supplyShelves.Count) shelfCursor = 0;
                Building_Storage shelf = supplyShelves[shelfCursor];
                if (InvalidShelf(shelf))
                {
                    demandShelves?.Remove(shelf);
                    supplyShelves.RemoveAt(shelfCursor);
                    ClearDemandRequestsIfIdle();
                    return;
                }
                shelfCursor++;
                if (!IsActiveSupplyShelf(shelf) || SMStockAccess.Access(this, map, null) == null) return;
                bool demand = DemandOnly(shelf);
                bool hasRequests = HasShelfRequests();
                if (demand && !hasRequests) return;
                var group = shelf.GetSlotGroup();
                stockedOnShelf.Clear();
                deferredRequests.Clear();
                foreach (var t in group.HeldThings) stockedOnShelf.Add(t.def);
                foreach (var cell in group.CellsList)
                {
                    if (cell.GetSlotGroup(map) != group || cell.Fogged(map) ||
                        cell.GetItemCount(map) >= cell.GetMaxItemsAllowedInCell(map)) continue;
                    if (FillShelfSlot(shelf, cell, demand)) return;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("SupplyShelf", ex); }
            finally
            {
                stockedOnShelf.Clear();
                deferredRequests.Clear();
            }
        }

        internal static bool ShelfMaterial(ThingDef d)
            => BasicMaterial(d) && (d.CountAsResource || d.IsStuff);

        private static bool BasicMaterial(ThingDef d)
            => d != null && d.category == ThingCategory.Item && d.stackLimit > 1 && d.ingestible == null &&
               d != ThingDefOf.Silver && !d.IsApparel && !d.IsWeapon && !d.MadeFromStuff;

        private bool FillShelfSlot(Building_Storage shelf, IntVec3 cell, bool demand)
        {
            foreach (var pair in GetIndexedStacks())
            {
                ThingDef def = pair.Key;
                if (demand && !shelfRequests.ContainsKey(def)) continue;
                if ((!demand && stockedOnShelf.Contains(def)) || !ShelfMaterial(def) ||
                    !shelf.GetStoreSettings().filter.Allows(def)) continue;
                // Keep Direct placement separate from existing stacks and their reservations.
                if (demand && cell.GetFirstThing(map, def) != null) continue;
                ShelfRequest request = null;
                int missing = 0;
                Pawn requester = null;
                bool requestResolved = false;
                foreach (var item in pair.Value)
                {
                    if (!IsStackUsable(item, null) || SMThingLedgerItemOps.IsUniqueInstance(item) ||
                        !item.questTags.NullOrEmpty() || !shelf.Accepts(item) ||
                        !StoreUtility.IsGoodStoreCell(cell, map, item, null, Faction.OfPlayer)) continue;
                    int take = SMStockAccess.TransferCount(item.stackCount, AvailableToWithdraw(item),
                        Surplus(def), def.stackLimit);
                    if (take <= 0) continue;
                    if (demand)
                    {
                        if (!requestResolved)
                        {
                            request = SelectRequest(def, cell, out missing, out requester);
                            requestResolved = true;
                        }
                        if (request == null || (request.count == 0 && stockedOnShelf.Contains(def))) break;
                        if (requester != null && !IsStackUsable(item, requester)) continue;
                        take = Math.Min(take, missing);
                        if (request.singleStack && take < missing) continue;
                    }
                    // Withdrawal can invalidate the index even on rollback. Stop enumerating.
                    if (SMStockAccess.Deliver(this, item, take, cell, out _) && request != null &&
                        (request.count == 0 || take == missing)) ForgetRequest(request);
                    return true;
                }
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(Building_Storage), nameof(Building_Storage.GetGizmos))]
    internal static class SMSupplyShelfGizmo
    {
        private static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> __result, Building_Storage __instance)
        {
            foreach (Gizmo gizmo in __result) yield return gizmo;
            if (__instance.GetType() != typeof(Building_Storage) || !__instance.Spawned ||
                __instance.Faction != Faction.OfPlayer) yield break;
            var pool = MapComponent_StoragePool.Get(__instance.Map);
            if (pool == null) yield break;
            bool ready = __instance.GetStoreSettings().Priority == StoragePriority.Critical;
            var toggle = new Command_Toggle
            {
                defaultLabel = "SM_SupplyShelf".Translate(),
                defaultDesc = "SM_SupplyShelfDesc".Translate().ToString() +
                    (ready ? "" : "\n" + "SM_SupplyShelfPriority".Translate().ToString()),
                icon = __instance.def.uiIcon,
                isActive = () => pool.Supplies(__instance),
                toggleAction = () => pool.ToggleSupply(__instance)
            };
            if (!ready && !pool.Supplies(__instance)) toggle.Disable("SM_SupplyShelfPriority".Translate());
            yield return toggle;
            if (!pool.Supplies(__instance)) yield break;
            yield return new Command_Toggle
            {
                defaultLabel = "SM_SupplyOnDemand".Translate(),
                defaultDesc = "SM_SupplyOnDemandDesc".Translate(),
                icon = TexCommand.ForbidOff,
                isActive = () => pool.DemandOnly(__instance),
                toggleAction = () => pool.ToggleDemand(__instance)
            };
        }
    }
}
