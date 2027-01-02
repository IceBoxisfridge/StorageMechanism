using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Universal low-level discovery & demand amplifiers inspired by SuperDimensionalStorage & PRF:
    // 1. ItemAvailability.ThingsAvailableAnywhere: unblocks vanilla & modded WorkGivers that pre-check map stock.
    // 2. PlayerItemAccessibilityUtility.PossiblyAccessible: lets quests, events & recipes see stored colony items.
    // 3. GenClosest.ClosestThing_Global_Reachable: closes the global-search demand-delivery gap for third-party mods
    //    calling ClosestThing_Global_Reachable(..., map.listerThings.ThingsOfDef(def), ...).
    [HarmonyPatch(typeof(ItemAvailability), nameof(ItemAvailability.ThingsAvailableAnywhere))]
    internal static class Patch_ItemAvailabilityFromVault
    {
        private static void Postfix(Map ___map, ThingDef need, int amount, Pawn pawn, ref bool __result)
        {
            if (__result || ___map == null || need == null || amount <= 0 || pawn == null ||
                pawn.Faction != Faction.OfPlayer)
            {
                return;
            }
            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(___map);
                if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0 || !pool.HasAnyActiveTerminal)
                {
                    return;
                }
                long poolAvail = pool.GetUsableDefSummary(need, pawn).TotalAvail;
                if (poolAvail <= 0L)
                {
                    return;
                }
                if (poolAvail >= amount)
                {
                    __result = true;
                    return;
                }
                List<Thing> ground = ___map.listerThings?.ThingsOfDef(need);
                long total = poolAvail;
                if (ground != null)
                {
                    for (int i = 0; i < ground.Count; i++)
                    {
                        Thing t = ground[i];
                        if (t != null && !t.Destroyed && !t.IsForbidden(pawn))
                        {
                            total += t.stackCount;
                            if (total >= amount)
                            {
                                __result = true;
                                return;
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("ItemAvailability", ex); }
        }
    }

    [HarmonyPatch(typeof(PlayerItemAccessibilityUtility), nameof(PlayerItemAccessibilityUtility.PossiblyAccessible))]
    internal static class Patch_PossiblyAccessibleFromVault
    {
        private static void Postfix(ThingDef thing, int count, Map map, ref bool __result)
        {
            if (__result || thing == null || count <= 0 || map == null) return;
            try
            {
                List<Map> maps = Find.Maps;
                WorldGrid grid = Find.WorldGrid;
                long total = 0L;
                if (maps == null || grid == null || !map.Tile.Valid)
                {
                    total = CountActiveFreshInMap(map, thing, count);
                    if (total >= count) __result = true;
                    return;
                }
                for (int i = 0; i < maps.Count; i++)
                {
                    Map m = maps[i];
                    if (m == null || m.Disposed || !m.Tile.Valid) continue;
                    if (m != map && grid.ApproxDistanceInTiles(map.Tile, m.Tile) > 5f) continue;
                    total += CountActiveFreshInMap(m, thing, count - total);
                    if (total >= count)
                    {
                        __result = true;
                        return;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("PossiblyAccessible", ex); }
        }

        private static long CountActiveFreshInMap(Map map, ThingDef def, long stopAt)
        {
            if (map == null || stopAt <= 0L) return 0L;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null || pool.ActiveUnitCount <= 0 || pool.GetTotalCount(def) <= 0L) return 0L;
            List<Thing> stacks = pool.GetStacksOfDef(def);
            if (stacks == null) return 0L;
            long sum = 0L;
            for (int i = 0; i < stacks.Count; i++)
            {
                Thing s = stacks[i];
                if (s == null || s.Destroyed || s.stackCount <= 0) continue;
                if (!(s.holdingOwner?.Owner is Building_SMStorageUnit u) || !u.IsActive || u.Map != map || u.Position.Fogged(map))
                    continue;
                if (RottableUtility.GetRotStage(s) != RotStage.Fresh) continue;
                sum += s.stackCount;
                if (sum >= stopAt) return sum;
            }
            return sum;
        }
    }

    // Closes the global-search gap for third-party mods that call
    // GenClosest.ClosestThing_Global_Reachable(center, map, map.listerThings.ThingsOfDef(def), ...).
    // O(1) immediate exit when demand delivery is disabled.
    [HarmonyPatch(typeof(GenClosest), nameof(GenClosest.ClosestThing_Global_Reachable))]
    internal static class Patch_GlobalReachableDemandMiss
    {
        private static void Postfix(
            Thing __result,
            IntVec3 center,
            Map map,
            IEnumerable<Thing> searchSet,
            TraverseParms traverseParams,
            float maxDistance)
        {
            if (__result != null || map == null || map.Disposed ||
                traverseParams.pawn?.Map != map || traverseParams.pawn.Faction != Faction.OfPlayer)
            {
                return;
            }
            if (!(searchSet is List<Thing> list)) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null || !pool.HasDemandDeliveryEnabled) return;
            if (pool.TryResolveListerListToDef(list, out ThingDef def))
            {
                pool.NoteClosest(def, traverseParams.pawn, center, maxDistance);
            }
        }
    }
}
