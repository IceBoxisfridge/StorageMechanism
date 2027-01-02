using System;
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
            internal int targetId = -1;
            internal int count; // Zero indicates a general search.
            internal int minCount; // Minimum total count required to make a job viable.
            internal bool singleStack; // Caller requires a single stack >= count.
            internal int tick;
            internal IntVec3 root;
            internal float radius;
            internal int? inboundSince;
            internal int lastMovementTick;
            internal Dictionary<int, IntVec3> haulerPositions;
        }

        private readonly List<ShelfRequest> requests = new List<ShelfRequest>();
        private readonly HashSet<ShelfRequest> deferredRequests = new HashSet<ShelfRequest>();
        private bool checkingIngredients;

        internal bool HasDemandDeliveryEnabled
            => terminalDemand || (demandShelves != null && demandShelves.Count > 0);

        internal bool DemandOnly(Building_Storage shelf) => demandShelves?.Contains(shelf) == true;

        internal void ToggleDemand(Building_Storage shelf)
        {
            if (!Supplies(shelf)) return;
            if (demandShelves == null) demandShelves = new List<Building_Storage>();
            if (!demandShelves.Remove(shelf)) demandShelves.Add(shelf);
            ClearDemandRequestsIfIdle();
        }

        private void ClearDemandRequestsIfIdle()
        {
            if ((demandShelves == null || demandShelves.Count == 0) && !terminalDemand)
            {
                shelfRequests.Clear();
                requests.Clear();
                deferredRequests.Clear();
            }
        }

        private void ExposeDemandShelves()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                demandShelves?.RemoveAll(s => !Supplies(s));
                ClearDemandRequestsIfIdle();
            }
            Scribe_Collections.Look(ref demandShelves, "smDemandShelves", LookMode.Reference);
        }

        internal void NoteMissing(ThingDef def) => RecordRequest(def, -1, 0);

        internal void NoteClosest(ThingDef def, Pawn pawn, IntVec3 root, float radius, bool prioritized = false, int targetId = -1)
        {
            if (checkingIngredients || (prioritized && !terminalDemand) || !root.InBounds(map) || !(radius > 0f)) return;
            RecordRequest(def, pawn.thingIDNumber, 0, root, radius, 0, false, targetId);
        }

        private static bool HasRadiusConstraint(ShelfRequest request)
            => request != null && request.root.IsValid && request.radius > 0f && request.radius < 9999f;

        internal static bool IsSafeInteractionStagingDef(ThingDef def)
            => def != null && def.category == ThingCategory.Item && def.EverHaulable &&
               def != ThingDefOf.Silver && !def.IsApparel && !def.IsWeapon && !def.MadeFromStuff;

        internal void NoteFixedDemand(Pawn pawn, ThingDef def, int count, int minCount = 0, bool singleStack = false,
            int targetId = -1, IntVec3 root = default, float radius = 0f)
        {
            if (checkingIngredients || pawn?.Spawned != true || pawn.Map != map ||
                pawn.Faction != Faction.OfPlayer || def == null || count <= 0) return;
            if (singleStack && count > def.stackLimit) return;
            if (radius > 0f && (!root.IsValid || !root.InBounds(map))) return;
            RecordRequest(def, pawn.thingIDNumber, count, root, radius, minCount, singleStack, targetId);
        }

        internal int CountGroundIngredientsSafe(Pawn pawn, ThingDef def, int cap)
        {
            if (cap <= 0 || pawn?.Spawned != true || pawn.Map != map || def == null) return 0;
            List<Thing> found;
            checkingIngredients = true;
            try { found = HaulAIUtility.FindFixedIngredientCount(pawn, def, cap); }
            finally { checkingIngredients = false; }
            return cap - MissingCount(found, cap);
        }

        internal void ResolveDemand(Pawn pawn, ThingDef def, int count = int.MaxValue, int targetId = -1)
        {
            if (checkingIngredients || pawn == null || def == null) return;
            ResolveRequest(def, pawn.thingIDNumber, count, targetId);
            if (targetId < 0 && terminalDemand && !AssignedToSupplyShelf(def))
                ResolveRequest(def, pawn.thingIDNumber, 0, -1);
        }

        internal void NoteIngredients(Pawn pawn, ThingDef def, int count, List<Thing> found)
        {
            if (checkingIngredients || def == null) return;
            if (MissingCount(found, count) > 0) RecordRequest(def, pawn.thingIDNumber, count);
            else
            {
                ResolveRequest(def, pawn.thingIDNumber, count, -1);
                if (terminalDemand && !AssignedToSupplyShelf(def))
                    ResolveRequest(def, pawn.thingIDNumber, 0, -1);
            }
        }

        internal bool CanAcceptDemandMaterial(ThingDef def)
        {
            if (!HasDemandDeliveryEnabled || def == null || def == ThingDefOf.Shard || !AllowsAutoWithdraw)
                return false;
            bool useTerminal = terminalDemand && !AssignedToSupplyShelf(def);
            return useTerminal ? (TerminalMaterial(def) && GetTotalCount(def) > 0) : ShelfMaterial(def);
        }

        internal int PoolDeliverableCount(Pawn pawn, ThingDef def, int cap)
        {
            if (cap <= 0 || def == null || !AllowsAutoWithdraw) return 0;
            int surplus = Surplus(def);
            if (surplus <= 0) return 0;
            int limit = Math.Min(cap, surplus);
            var stacks = GetStacksOfDef(def);
            if (stacks == null) return 0;
            int total = 0;
            for (int i = 0; i < stacks.Count; i++)
            {
                Thing item = stacks[i];
                if (!IsStackUsable(item, pawn) || SMThingLedgerItemOps.IsUniqueInstance(item) ||
                    !item.questTags.NullOrEmpty()) continue;
                int avail = AvailableToWithdraw(item);
                if (avail <= 0) continue;
                total += Math.Min(limit - total, avail);
                if (total >= limit) return limit;
            }
            return total;
        }

        internal ThingDef PickAvailableDemandDef(Pawn pawn, IEnumerable<ThingDef> candidates,
            Func<ThingDef, bool> extraFilter = null, int minRequired = 1)
        {
            if (candidates == null || !HasDemandDeliveryEnabled || !AllowsAutoWithdraw) return null;
            int need = Math.Max(1, minRequired);
            foreach (ThingDef def in candidates)
            {
                if (def == null || !CanAcceptDemandMaterial(def) || GetTotalCount(def) < need) continue;
                if (extraFilter != null && !extraFilter(def)) continue;
                if (PoolDeliverableCount(pawn, def, need) >= need) return def;
            }
            return null;
        }

        private void RecordRequest(ThingDef def, int pawnId, int count, IntVec3 root = default, float radius = 0,
            int minCount = 0, bool singleStack = false, int targetId = -1)
        {
            bool shelf = demandShelves != null && demandShelves.Count > 0;
            if ((!shelf && !terminalDemand) || def == null || def == ThingDefOf.Shard || !AllowsAutoWithdraw) return;
            if (terminalDemand && (!BasicMaterial(def) || GetTotalCount(def) <= 0)) return;
            bool useTerminal = terminalDemand && !AssignedToSupplyShelf(def);
            if (useTerminal)
            {
                if (!TerminalMaterial(def)) return;
                // Fixed quantities supersede broad hints for the same requester.
                if (count > 0 && targetId < 0) ResolveRequest(def, pawnId, 0, -1);
            }
            else if (!shelf || !ShelfMaterial(def)) return;
            int now = NowTick();
            foreach (var request in requests)
            {
                if (request.def != def || request.pawnId != pawnId) continue;
                if ((request.count == 0) != (count == 0))
                {
                    if (useTerminal && count == 0 && request.targetId < 0) return;
                    continue;
                }
                if (request.targetId != targetId) continue;
                request.count = count;
                request.minCount = minCount;
                request.singleStack = singleStack;
                request.targetId = targetId;
                request.root = root;
                request.radius = radius;
                request.tick = shelfRequests[def] = now;
                return;
            }
            if (requests.Count >= 32)
            {
                if (GetTotalCount(def) <= 0 || !EvictUnavailableRequest()) return;
            }
            requests.Add(new ShelfRequest
            {
                def = def,
                pawnId = pawnId,
                targetId = targetId,
                count = count,
                minCount = minCount,
                singleStack = singleStack,
                tick = now,
                root = root,
                radius = radius
            });
            shelfRequests[def] = now;
        }

        private bool EvictUnavailableRequest()
        {
            ShelfRequest oldest = null;
            for (int i = 0; i < requests.Count; i++)
            {
                ShelfRequest r = requests[i];
                if (GetTotalCount(r.def) > 0) continue;
                if (oldest == null || r.tick < oldest.tick) oldest = r;
            }
            if (oldest == null) return false;
            ForgetRequest(oldest);
            return true;
        }

        private bool IsTargetBuildingStillValid(Pawn pawn, int targetId)
        {
            if (targetId < 0) return true;
            var buildings = map.listerBuildings?.allBuildingsColonist;
            if (buildings == null) return false;
            for (int i = 0; i < buildings.Count; i++)
            {
                Building b = buildings[i];
                if (b == null || b.thingIDNumber != targetId) continue;
                return b.Spawned && !b.Destroyed && !b.IsForbidden(pawn) &&
                    pawn.CanReach(b, PathEndMode.Touch, Danger.Deadly);
            }
            return false;
        }

        private void ResolveRequest(ThingDef def, int pawnId, int count, int targetId = -1)
        {
            if (!shelfRequests.ContainsKey(def)) return;
            for (int i = requests.Count - 1; i >= 0; i--)
            {
                var request = requests[i];
                if (request.def != def || request.pawnId != pawnId || (request.count == 0) != (count == 0) ||
                    request.count > count) continue;
                if (targetId >= 0 ? request.targetId != targetId : request.targetId >= 0) continue;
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

        private bool UsableInboundDestination(Pawn requester, Thing item, IntVec3 target, ShelfRequest request)
        {
            if (!target.InBounds(map) || target.Fogged(map) || target.IsForbidden(requester) ||
                (HasRadiusConstraint(request) && target.DistanceToSquared(request.root) > request.radius * request.radius) ||
                !(target.GetSlotGroup(map)?.parent is Building_Storage shelf) ||
                !DemandOnly(shelf) || !Supplies(shelf) || InvalidShelf(shelf) ||
                shelf.GetStoreSettings().Priority != StoragePriority.Critical ||
                shelf.IsForbidden(Faction.OfPlayer) || !shelf.Accepts(item)) return false;
            return requester.CanReach(target, PathEndMode.ClosestTouch, Danger.Deadly);
        }

        private bool HasVanillaInbound(Pawn requester, Pawn hauler, Job job, ThingDef def, List<Thing> found, ShelfRequest request)
        {
            if (!job.targetB.IsValid) return false;
            Thing item = hauler.carryTracker?.CarriedThing;
            if (item == null)
            {
                item = job.targetA.Thing;
                if (item?.def != def || !item.Spawned || item.Map != map ||
                    !map.reservationManager.ReservedBy(item, hauler, job)) return false;
            }
            return item.def == def && item.stackCount > 0 && !found.Contains(item) &&
                   UsableInboundDestination(requester, item, job.targetB.Cell, request);
        }

        private bool WaitForInbound(Pawn requester, ThingDef def, List<Thing> found, ShelfRequest request)
        {
            Dictionary<int, IntVec3> current = null;
            bool advanced = false;
            bool puah = SMVehicleAndFactoryBridge.Status.PickUpAndHaulDetected;
            foreach (var hauler in map.mapPawns.AllPawnsSpawned)
            {
                if (hauler == requester) continue;
                Job job = hauler.CurJob;
                bool inbound = job?.def == JobDefOf.HaulToCell
                    ? HasVanillaInbound(requester, hauler, job, def, found, request)
                    : puah && HasPuahInbound(requester, hauler, def, found, request);
                if (!inbound) continue;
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

        private ShelfRequest SelectRequest(ThingDef def, IntVec3 cell, out int missing, out Pawn requester)
        {
            missing = 0;
            requester = null;
            List<ShelfRequest> generals = null;
            Dictionary<int, Pawn> generalPawns = null;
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
                if (pawn == null || pawn.Faction != Faction.OfPlayer || pawn.Dead || pawn.Downed ||
                    !IsTargetBuildingStillValid(pawn, request.targetId))
                {
                    ForgetRequest(request);
                    continue;
                }
                if (cell.IsForbidden(pawn) || !pawn.CanReach(cell, PathEndMode.ClosestTouch, Danger.Deadly))
                    continue;
                if (HasRadiusConstraint(request) &&
                    cell.DistanceToSquared(request.root) > request.radius * request.radius)
                    continue;
                if (request.count == 0)
                {
                    // A different search can succeed with another validator. Only delivery or expiry clears this hint.
                    if (generals == null) generals = new List<ShelfRequest>();
                    generals.Add(request);
                    if (generalPawns == null) generalPawns = new Dictionary<int, Pawn>();
                    generalPawns[request.pawnId] = pawn;
                    continue;
                }
                if (request.singleStack)
                {
                    if (request.count > def.stackLimit || HasReachableSingleStack(pawn, def, request.count))
                    {
                        ForgetRequest(request);
                        continue;
                    }
                    missing = request.count;
                    requester = pawn;
                    return request;
                }
                List<Thing> found;
                if (HasRadiusConstraint(request))
                {
                    found = new List<Thing>(4);
                    missing = request.count - CountReachableGroundInRadius(pawn, def, request.root, request.radius, request.count, found);
                }
                else
                {
                    checkingIngredients = true;
                    try
                    {
                        found = HaulAIUtility.FindFixedIngredientCount(pawn, def, request.count);
                        missing = MissingCount(found, request.count);
                    }
                    finally { checkingIngredients = false; }
                }
                if (missing > 0)
                {
                    int onGround = request.count - missing;
                    if (request.minCount > 0 && onGround < request.minCount &&
                        onGround + PoolDeliverableCount(pawn, def, request.minCount - onGround) < request.minCount)
                        continue;
                    if (!WaitForInbound(pawn, def, found, request))
                    {
                        requester = pawn;
                        return request;
                    }
                    deferredRequests.Add(request);
                    if (waitingPawns == null) waitingPawns = new HashSet<int>();
                    waitingPawns.Add(request.pawnId);
                    continue;
                }
                ForgetRequest(request);
            }
            missing = def.stackLimit;
            ShelfRequest picked = PickGeneralRequest(generals, waitingPawns);
            if (picked != null && picked.pawnId >= 0 && generalPawns != null)
                generalPawns.TryGetValue(picked.pawnId, out requester);
            return picked;
        }
    }

    // Do not run a validator on an unspawned stack or cause a transfer inside a search.
    [HarmonyPatch(typeof(GenClosest), nameof(GenClosest.ClosestThingReachable))]
    internal static class SMShelfClosestMiss
    {
        private static void Postfix(Thing __result, ThingRequest thingReq, Map map, TraverseParms traverseParams,
            IEnumerable<Thing> customGlobalSearchSet, IntVec3 root, float maxDistance)
        {
            if (__result != null || thingReq.singleDef == null || customGlobalSearchSet != null ||
                map == null || map.Disposed || traverseParams.pawn?.Map != map ||
                traverseParams.pawn.Faction != Faction.OfPlayer) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool != null && pool.HasDemandDeliveryEnabled)
            {
                pool.NoteClosest(thingReq.singleDef, traverseParams.pawn, root, maxDistance);
            }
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
