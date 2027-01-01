using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Utility;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed partial class MapComponent_StoragePool
    {
        private bool terminalDemand;

        internal Command_Toggle TerminalDemandGizmo() => new Command_Toggle
        {
            defaultLabel = "SM_TerminalDemand".Translate(),
            defaultDesc = "SM_TerminalDemandDesc".Translate(),
            icon = TexCommand.ForbidOff,
            isActive = () => terminalDemand,
            toggleAction = ToggleTerminalDemand
        };

        private void ToggleTerminalDemand()
        {
            terminalDemand = !terminalDemand;
            // Never redirect hints collected under a different delivery policy.
            for (int i = requests.Count - 1; i >= 0; i--)
                if (!AssignedToSupplyShelf(requests[i].def)) ForgetRequest(requests[i]);
        }

        private static bool TerminalMaterial(ThingDef def)
            => BasicMaterial(def) && def != ThingDefOf.Shard && def.EverHaulable &&
               (def.CountAsResource || def.IsStuff || def.thingClass == typeof(Thing) ||
                def.thingClass == typeof(ThingWithComps));

        private bool AssignedToSupplyShelf(ThingDef def)
        {
            if (supplyShelves == null || !ShelfMaterial(def)) return false;
            foreach (var shelf in supplyShelves)
                if (IsActiveSupplyShelf(shelf) && shelf.GetStoreSettings().filter.Allows(def)) return true;
            return false;
        }

        internal bool HasReachableGroundCandidate(Pawn pawn, ThingDef def)
            => HasReachableGroundCandidate(pawn, def, null);

        private bool HasReachableGroundCandidate(Pawn pawn, ThingDef def, ShelfRequest request)
        {
            List<Thing> things = map.listerThings.ThingsOfDef(def);
            if (things == null || things.Count == 0) return false;
            bool checkRadius = request != null && request.root.IsValid && request.radius > 0f && request.radius < 9999f;
            float radiusSq = checkRadius ? request.radius * request.radius : float.PositiveInfinity;
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t == null || t.Destroyed || !t.Spawned || t.Map != map) continue;
                if (t.Position.Fogged(map) || t.IsForbidden(pawn)) continue;
                if (checkRadius && t.Position.DistanceToSquared(request.root) > radiusSq) continue;
                if (!pawn.CanReach(t, PathEndMode.ClosestTouch, Danger.Deadly)) continue;
                if (pawn.CanReserve(t) || IsProtectedFromReabsorb(t)) return true;
            }
            return false;
        }

        private int CountReachableGroundInRadius(Pawn pawn, ThingDef def, IntVec3 root, float radius, int cap, List<Thing> found = null)
        {
            List<Thing> things = map.listerThings.ThingsOfDef(def);
            if (things == null || things.Count == 0 || cap <= 0) return 0;
            float radiusSq = radius * radius;
            int total = 0;
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t == null || t.Destroyed || !t.Spawned || t.Map != map) continue;
                if (t.Position.Fogged(map) || t.IsForbidden(pawn)) continue;
                if (t.Position.DistanceToSquared(root) > radiusSq) continue;
                if (!pawn.CanReach(t, PathEndMode.ClosestTouch, Danger.Deadly)) continue;
                if (!pawn.CanReserve(t) && !IsProtectedFromReabsorb(t)) continue;
                found?.Add(t);
                total += t.stackCount;
                if (total >= cap) return cap;
            }
            return total;
        }

        private bool HasReachableSingleStack(Pawn pawn, ThingDef def, int minStack)
        {
            List<Thing> things = map.listerThings.ThingsOfDef(def);
            if (things == null || things.Count == 0) return false;
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t == null || t.Destroyed || !t.Spawned || t.Map != map || t.stackCount < minStack) continue;
                if (t.Position.Fogged(map) || t.IsForbidden(pawn)) continue;
                if (!pawn.CanReach(t, PathEndMode.ClosestTouch, Danger.Deadly)) continue;
                if (pawn.CanReserve(t) || IsProtectedFromReabsorb(t)) return true;
            }
            return false;
        }

        private void TickTerminalDemand()
        {
            try
            {
                if (!terminalDemand || !HasShelfRequests() || !AllowsAutoWithdraw) return;
                // A fixed quantity takes precedence over a simultaneous general hint.
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int i = requests.Count - 1; i >= 0; i--)
                    {
                        var request = requests[i];
                        if ((request.count == 0) != (pass == 1) || request.pawnId < 0 ||
                            AssignedToSupplyShelf(request.def)) continue;
                        if (TrySupplyAtTerminal(request)) return;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("TerminalDemand", ex); }
        }

        private bool TrySupplyAtTerminal(ShelfRequest request)
        {
            ThingDef def = request.def;
            Pawn pawn = null;
            foreach (var candidate in map.mapPawns.AllPawnsSpawned)
                if (candidate.thingIDNumber == request.pawnId) { pawn = candidate; break; }

            if (pawn == null || pawn.Faction != Faction.OfPlayer || pawn.Dead || pawn.Downed ||
                !TerminalMaterial(def) || GetTotalCount(def) <= 0 ||
                !IsTargetBuildingStillValid(pawn, request.targetId))
            {
                ForgetRequest(request);
                return false;
            }

            int missing = request.count;
            if (missing == 0)
            {
                // A validator rejecting a real reachable stack must not keep draining the pool.
                if (HasReachableGroundCandidate(pawn, def, request))
                {
                    ForgetRequest(request);
                    return false;
                }
                foreach (var other in requests)
                    if (other.def == def && other.pawnId == request.pawnId && other.count > 0) return false;
                missing = def.stackLimit;
            }
            else if (request.singleStack)
            {
                if (missing > def.stackLimit || HasReachableSingleStack(pawn, def, missing))
                {
                    ForgetRequest(request);
                    return false;
                }
            }
            else
            {
                if (HasRadiusConstraint(request))
                {
                    missing = request.count - CountReachableGroundInRadius(pawn, def, request.root, request.radius, request.count);
                }
                else
                {
                    List<Thing> found;
                    checkingIngredients = true;
                    try { found = HaulAIUtility.FindFixedIngredientCount(pawn, def, missing); }
                    finally { checkingIngredients = false; }
                    missing = MissingCount(found, missing);
                }
                if (missing <= 0)
                {
                    ForgetRequest(request);
                    return false;
                }
                int onGround = request.count - missing;
                if (request.minCount > 0 && onGround < request.minCount &&
                    onGround + PoolDeliverableCount(pawn, def, request.minCount - onGround) < request.minCount)
                {
                    return false;
                }
            }

            var stacks = GetStacksOfDef(def);
            if (stacks == null) return false;
            foreach (var item in stacks)
            {
                if (!IsStackUsable(item, pawn) || SMThingLedgerItemOps.IsUniqueInstance(item) ||
                    !item.questTags.NullOrEmpty()) continue;
                int take = SMStockAccess.TransferCount(missing, AvailableToWithdraw(item), Surplus(def), def.stackLimit);
                if (take <= 0 || (request.singleStack && take < missing)) continue;
                var cell = TerminalDeliveryCell(pawn, request, item);
                if (!cell.IsValid) return false;
                if (SMStockAccess.Deliver(this, item, take, cell, out _) &&
                    (request.count == 0 || take == missing)) ForgetRequest(request);
                return true;
            }
            return false;
        }

        private IntVec3 TerminalDeliveryCell(Pawn pawn, ShelfRequest request, Thing item)
        {
            IntVec3 best = IntVec3.Invalid;
            int nearest = int.MaxValue;
            foreach (var terminal in Terminals)
            {
                var building = terminal?.AsBuilding;
                if (building == null || !building.Spawned || building.Map != map ||
                    building.Faction != Faction.OfPlayer || !terminal.IsActive || !terminal.IsAccessUsable ||
                    building.IsForbidden(pawn) || building.Position.Fogged(map)) continue;
                var origin = terminal.DropCell;
                if (!origin.IsValid || !origin.InBounds(map)) continue;
                int distance = pawn.Position.DistanceToSquared(origin);
                if (distance >= nearest || !CanReachTerminal(pawn, terminal, Danger.None)) continue;
                foreach (var cell in GenRadial.RadialCellsAround(origin, 1.5f, true))
                {
                    if (HasRadiusConstraint(request) && cell.DistanceToSquared(request.root) > request.radius * request.radius)
                        continue;
                    if (!SMSafeDropResolver.IsCellSafe(map, cell, item) || cell.GetFirstItem(map) != null ||
                        cell.GetSlotGroup(map) != null || cell.IsForbidden(pawn) ||
                        !pawn.CanReach(cell, PathEndMode.OnCell, Danger.None)) continue;
                    best = cell;
                    nearest = distance;
                    break;
                }
            }
            return best;
        }
    }

    [HarmonyPatch(typeof(GenClosest), nameof(GenClosest.ClosestThing_Regionwise_ReachablePrioritized))]
    internal static class SMPrioritizedMaterialMiss
    {
        private static void Postfix(Thing __result, ThingRequest thingReq, Map map,
            TraverseParms traverseParams, IntVec3 root, float maxDistance)
        {
            if (__result != null || thingReq.singleDef == null || map == null || map.Disposed ||
                traverseParams.pawn?.Map != map || traverseParams.pawn.Faction != Faction.OfPlayer) return;
            MapComponent_StoragePool.Get(map)?.NoteClosest(thingReq.singleDef, traverseParams.pawn, root, maxDistance, prioritized: true);
        }
    }

    // Covers vanilla JobGiver_Reload and third-party IReloadableComp callers (e.g. Exosuit Maintenance Bay).
    [HarmonyPatch(typeof(ReloadableUtility), nameof(ReloadableUtility.FindEnoughAmmo))]
    internal static class SMReloadableAmmoDemand
    {
        private static void Postfix(List<Thing> __result, Pawn pawn, IReloadableComp reloadable, bool forceReload)
        {
            if (pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || pawn.Map == null ||
                reloadable?.AmmoDef == null) return;
            var pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.HasDemandDeliveryEnabled) return;
            ThingDef ammoDef = reloadable.AmmoDef;
            if (!__result.NullOrEmpty())
            {
                pool.ResolveDemand(pawn, ammoDef);
                return;
            }
            int minNeeded = reloadable.MinAmmoNeeded(forceReload);
            int maxNeeded = reloadable.MaxAmmoNeeded(forceReload);
            if (maxNeeded <= 0) return;
            pool.NoteFixedDemand(pawn, ammoDef, maxNeeded, Math.Max(0, minNeeded));
        }
    }

    // Covers vanilla WorkGiver_PaintBuilding & WorkGiver_PaintFloor (which read ListerThings.ThingsOfDef(Dye) directly).
    internal static class SMPaintDyeDemand
    {
        private static string cachedNoDyeReason;
        private static LoadedLanguage cachedNoDyeLang;

        internal static void NoteIfMissingDye(Pawn pawn, bool hasJob)
        {
            if (hasJob || pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || pawn.Map == null) return;
            ThingDef dye = ThingDefOf.Dye;
            if (dye == null) return;
            var pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.HasDemandDeliveryEnabled) return;
            string reason = JobFailReason.Reason;
            if (string.IsNullOrEmpty(reason)) return;
            if (cachedNoDyeReason == null || cachedNoDyeLang != LanguageDatabase.activeLanguage)
            {
                cachedNoDyeLang = LanguageDatabase.activeLanguage;
                cachedNoDyeReason = "NoIngredient".Translate(dye).Resolve();
            }
            if (!string.Equals(reason, cachedNoDyeReason, StringComparison.Ordinal)) return;
            // Vanilla paint workgivers batch up to 10 targets per job.
            int batch = Math.Min(10, dye.stackLimit);
            pool.NoteFixedDemand(pawn, dye, batch, minCount: 1);
        }
    }

    [HarmonyPatch(typeof(WorkGiver_PaintBuilding), nameof(WorkGiver_PaintBuilding.HasJobOnThing))]
    internal static class SMPaintBuildingDyeDemand
    {
        private static void Postfix(Pawn pawn, bool __result) => SMPaintDyeDemand.NoteIfMissingDye(pawn, __result);
    }

    [HarmonyPatch(typeof(WorkGiver_PaintFloor), nameof(WorkGiver_PaintFloor.HasJobOnCell))]
    internal static class SMPaintFloorDyeDemand
    {
        private static void Postfix(Pawn pawn, bool __result) => SMPaintDyeDemand.NoteIfMissingDye(pawn, __result);
    }
}
