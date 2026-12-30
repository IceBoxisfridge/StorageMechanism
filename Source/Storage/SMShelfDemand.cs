using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed partial class MapComponent_StoragePool
    {
        private List<Building_Storage> demandShelves;
        // Hints only. No reservation, Thing or pawn reference survives a query or a save.
        private readonly Dictionary<ThingDef, int> shelfRequests = new Dictionary<ThingDef, int>();

        private sealed class ShelfRequest
        {
            internal ThingDef def;
            internal int pawnId;
            internal int count; // Zero indicates a general search.
            internal int tick;
            internal int? inboundSince;
            internal int lastMovementTick;
            internal Dictionary<int, IntVec3> haulerPositions;
        }

        private readonly List<ShelfRequest> requests = new List<ShelfRequest>();
        private readonly HashSet<ShelfRequest> deferredRequests = new HashSet<ShelfRequest>();
        private bool checkingIngredients;

        internal bool DemandOnly(Building_Storage shelf) => demandShelves?.Contains(shelf) == true;

        internal void ToggleDemand(Building_Storage shelf)
        {
            if (!Supplies(shelf)) return;
            if (demandShelves == null) demandShelves = new List<Building_Storage>();
            if (!demandShelves.Remove(shelf)) demandShelves.Add(shelf);
            if (demandShelves.Count == 0)
            {
                shelfRequests.Clear();
                requests.Clear();
                deferredRequests.Clear();
            }
        }

        private void ExposeDemandShelves()
        {
            if (Scribe.mode == LoadSaveMode.Saving) demandShelves?.RemoveAll(s => !Supplies(s));
            Scribe_Collections.Look(ref demandShelves, "smDemandShelves", LookMode.Reference);
        }

        internal void NoteMissing(ThingDef def) => RecordRequest(def, -1, 0);

        internal void NoteClosest(ThingDef def, Pawn pawn)
        {
            if (checkingIngredients) return;
            RecordRequest(def, pawn.thingIDNumber, 0);
        }

        internal void NoteIngredients(Pawn pawn, ThingDef def, int count, List<Thing> found)
        {
            if (checkingIngredients || def == null) return;
            if (MissingCount(found, count) > 0) RecordRequest(def, pawn.thingIDNumber, count);
            else ResolveRequest(def, pawn.thingIDNumber, count);
        }

        private void RecordRequest(ThingDef def, int pawnId, int count)
        {
            if (demandShelves == null || demandShelves.Count == 0 || def == null ||
                def == ThingDefOf.Shard || !AllowsAutoWithdraw || !ShelfMaterial(def)) return;
            int now = NowTick();
            foreach (var request in requests)
            {
                if (request.def != def || request.pawnId != pawnId || (request.count == 0) != (count == 0))
                    continue;
                request.count = count;
                request.tick = shelfRequests[def] = now;
                return;
            }
            if (requests.Count >= 32) return;
            requests.Add(new ShelfRequest { def = def, pawnId = pawnId, count = count, tick = now });
            shelfRequests[def] = now;
        }

        private void ResolveRequest(ThingDef def, int pawnId, int count)
        {
            if (!shelfRequests.ContainsKey(def)) return;
            foreach (var request in requests)
            {
                if (request.def != def || request.pawnId != pawnId || (request.count == 0) != (count == 0) ||
                    request.count > count) continue;
                ForgetRequest(request);
                return;
            }
        }

        private void ForgetRequest(ShelfRequest request)
        {
            requests.Remove(request);
            shelfRequests.Remove(request.def);
            foreach (var other in requests)
                if (other.def == request.def && (!shelfRequests.TryGetValue(other.def, out int tick) || other.tick > tick))
                    shelfRequests[other.def] = other.tick;
        }

        private static int MissingCount(List<Thing> found, int count)
        {
            foreach (var item in found)
            {
                if (item == null) continue;
                count -= item.stackCount;
                if (count <= 0) return 0;
            }
            return count;
        }

        private bool HasShelfRequests()
        {
            if (requests.Count == 0) return false;
            int now = NowTick();
            for (int i = requests.Count - 1; i >= 0; i--)
                if ((long)now - requests[i].tick > 6000) ForgetRequest(requests[i]);
            return requests.Count > 0;
        }

        private bool WaitForInbound(Pawn requester, ThingDef def, List<Thing> found, ShelfRequest request)
        {
            Dictionary<int, IntVec3> current = null;
            bool advanced = false;
            foreach (var hauler in map.mapPawns.AllPawnsSpawned)
            {
                Job job = hauler.CurJob;
                if (hauler == requester || job?.def != JobDefOf.HaulToCell || !job.targetB.IsValid) continue;
                Thing item = hauler.carryTracker?.CarriedThing;
                if (item == null)
                {
                    item = job.targetA.Thing;
                    if (item?.def != def || !item.Spawned || item.Map != map ||
                        !map.reservationManager.ReservedBy(item, hauler, job)) continue;
                }
                if (item.def != def || item.stackCount <= 0 || found.Contains(item)) continue;
                IntVec3 target = job.targetB.Cell;
                if (!target.InBounds(map) || target.Fogged(map) || target.IsForbidden(requester) ||
                    !(target.GetSlotGroup(map)?.parent is Building_Storage shelf) ||
                    !DemandOnly(shelf) || !Supplies(shelf) || InvalidShelf(shelf) ||
                    shelf.GetStoreSettings().Priority != StoragePriority.Critical ||
                    shelf.IsForbidden(Faction.OfPlayer) || !shelf.Accepts(item)) continue;
                if (!requester.CanReach(target, PathEndMode.ClosestTouch, Danger.Deadly)) continue;
                if (current == null) current = new Dictionary<int, IntVec3>();
                int id = hauler.thingIDNumber;
                current[id] = hauler.Position;
                if (request.haulerPositions == null || !request.haulerPositions.TryGetValue(id, out var prior) ||
                    prior != hauler.Position) advanced = true;
            }
            // Only keep the current sample. A stalled carrier must not hide a moving one.
            request.haulerPositions = current;
            if (current == null)
            {
                request.inboundSince = null;
                return false;
            }
            int now = NowTick();
            if (!request.inboundSince.HasValue) request.inboundSince = now;
            if (advanced) request.lastMovementTick = now;
            return (long)now - request.lastMovementTick < 600 && (long)now - request.inboundSince.Value < 6000;
        }

        private static ShelfRequest PickGeneralRequest(List<ShelfRequest> generals, HashSet<int> waitingPawns)
        {
            if (generals == null) return null;
            for (int i = generals.Count - 1; i >= 0; i--)
            {
                var candidate = generals[i];
                if (waitingPawns == null || candidate.pawnId == -1 || !waitingPawns.Contains(candidate.pawnId))
                    return candidate;
            }
            return null;
        }

        private ShelfRequest SelectRequest(ThingDef def, IntVec3 cell, out int missing)
        {
            missing = 0;
            List<ShelfRequest> generals = null;
            HashSet<int> waitingPawns = null;
            for (int i = requests.Count - 1; i >= 0; i--)
            {
                var request = requests[i];
                if (request.def != def) continue;
                if (request.pawnId == -1)
                {
                    if (generals == null) generals = new List<ShelfRequest>();
                    generals.Add(request);
                    continue;
                }
                if (deferredRequests.Contains(request))
                {
                    if (waitingPawns == null) waitingPawns = new HashSet<int>();
                    waitingPawns.Add(request.pawnId);
                    continue;
                }
                Pawn pawn = null;
                foreach (var candidate in map.mapPawns.AllPawnsSpawned)
                    if (candidate.thingIDNumber == request.pawnId) { pawn = candidate; break; }
                if (pawn == null || pawn.Faction != Faction.OfPlayer)
                {
                    ForgetRequest(request);
                    continue;
                }
                if (cell.IsForbidden(pawn) || !pawn.CanReach(cell, PathEndMode.ClosestTouch, Danger.Deadly))
                    continue;
                if (request.count == 0)
                {
                    // A different search can succeed with another validator. Only delivery or expiry clears this hint.
                    if (generals == null) generals = new List<ShelfRequest>();
                    generals.Add(request);
                    continue;
                }
                List<Thing> found;
                checkingIngredients = true;
                try
                {
                    found = HaulAIUtility.FindFixedIngredientCount(pawn, def, request.count);
                    missing = MissingCount(found, request.count);
                }
                finally { checkingIngredients = false; }
                if (missing > 0)
                {
                    if (!WaitForInbound(pawn, def, found, request)) return request;
                    deferredRequests.Add(request);
                    if (waitingPawns == null) waitingPawns = new HashSet<int>();
                    waitingPawns.Add(request.pawnId);
                    continue;
                }
                ForgetRequest(request);
            }
            missing = def.stackLimit;
            return PickGeneralRequest(generals, waitingPawns);
        }
    }

    // Do not run a validator on an unspawned stack or cause a transfer inside a search.
    [HarmonyPatch(typeof(GenClosest), nameof(GenClosest.ClosestThingReachable))]
    internal static class SMShelfClosestMiss
    {
        private static void Postfix(Thing __result, ThingRequest thingReq, Map map, TraverseParms traverseParams,
            IEnumerable<Thing> customGlobalSearchSet)
        {
            if (__result != null || thingReq.singleDef == null || customGlobalSearchSet != null ||
                map == null || map.Disposed || traverseParams.pawn?.Map != map ||
                traverseParams.pawn.Faction != Faction.OfPlayer) return;
            MapComponent_StoragePool.Get(map)?.NoteClosest(thingReq.singleDef, traverseParams.pawn);
        }
    }

    [HarmonyPatch(typeof(HaulAIUtility), nameof(HaulAIUtility.FindFixedIngredientCount))]
    internal static class SMShelfIngredientMiss
    {
        private static void Postfix(List<Thing> __result, Pawn pawn, ThingDef def, int maxCount)
        {
            if (pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || __result == null || maxCount <= 0) return;
            MapComponent_StoragePool.Get(pawn.Map)?.NoteIngredients(pawn, def, maxCount, __result);
        }
    }
}
