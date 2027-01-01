using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // 5. Quest / Storyteller / Techprint colony item accessibility visibility (read-only, zero double counting).
    [HarmonyPatch(typeof(PlayerItemAccessibilityUtility), nameof(PlayerItemAccessibilityUtility.PlayerOrQuestRewardHas),
        new[] { typeof(ThingFilter) })]
    internal static class SMPlayerAccessibilityFilterPatch
    {
        private static void Postfix(ThingFilter thingFilter, ref bool __result)
        {
            if (__result || thingFilter == null) return;
            try
            {
                List<Map> maps = Find.Maps;
                if (maps == null) return;
                for (int m = 0; m < maps.Count; m++)
                {
                    Map map = maps[m];
                    var pool = MapComponent_StoragePool.Get(map);
                    if (pool == null || pool.ActiveUnitCount <= 0) continue;
                    IReadOnlyList<Building_SMStorageUnit> units = pool.Units;
                    for (int u = 0; u < units.Count; u++)
                    {
                        Building_SMStorageUnit unit = units[u];
                        if (unit == null || !unit.IsActive || unit.Position.Fogged(map)) continue;
                        ThingOwner<Thing> cont = unit.InnerContainer;
                        for (int i = 0; i < cont.Count; i++)
                        {
                            Thing s = cont[i];
                            if (s != null && !s.Destroyed && s.stackCount > 0 && thingFilter.Allows(s))
                            {
                                __result = true;
                                return;
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CoreAccess.Filter", ex); }
        }
    }

    [HarmonyPatch(typeof(PlayerItemAccessibilityUtility), nameof(PlayerItemAccessibilityUtility.PlayerOrQuestRewardHas),
        new[] { typeof(ThingDef), typeof(int) })]
    internal static class SMPlayerAccessibilityDefPatch
    {
        private static void Postfix(ThingDef thingDef, int count, ref bool __result)
        {
            if (__result || thingDef == null || count <= 0) return;
            // For count > 1 with CountAsResource, vanilla already includes ResourceCounter (which counts our pool).
            if (count > 1 && thingDef.CountAsResource) return;
            try
            {
                List<Map> maps = Find.Maps;
                if (maps == null) return;
                long total = 0L;
                for (int m = 0; m < maps.Count; m++)
                {
                    Map map = maps[m];
                    if (count > 1)
                    {
                        List<Thing> ground = map.listerThings?.ThingsOfDef(thingDef);
                        if (ground != null)
                        {
                            for (int g = 0; g < ground.Count; g++)
                            {
                                Thing item = ground[g];
                                if (item != null && !item.Destroyed && !item.Position.Fogged(map)) total += item.stackCount;
                                if (total >= count)
                                {
                                    __result = true;
                                    return;
                                }
                            }
                        }
                    }
                    var pool = MapComponent_StoragePool.Get(map);
                    if (pool == null || pool.ActiveUnitCount <= 0) continue;
                    List<Thing> stacks = pool.GetStacksOfDef(thingDef);
                    if (stacks == null) continue;
                    for (int i = 0; i < stacks.Count; i++)
                    {
                        Thing s = stacks[i];
                        if (s == null || s.Destroyed || s.stackCount <= 0) continue;
                        if (!(s.holdingOwner?.Owner is Building_SMStorageUnit u) || !u.IsActive || u.Position.Fogged(map))
                            continue;
                        total += s.stackCount;
                        if (total >= count)
                        {
                            __result = true;
                            return;
                        }
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CoreAccess.Def", ex); }
        }
    }

    // 6. Universal player-ordered InteractionUtility.OrderInteraction staging:
    // Validates the interaction target, stages only the missing optionalItem count near the nearest
    // reachable Terminal, and atomically rolls back every staged stack on any partial failure.
    internal static class SMUniversalOrderInteractionStaging
    {
        private struct PlannedDrop
        {
            public Thing Stack;
            public Building_SMStorageUnit SourceUnit;
            public int Count;
            public IntVec3 Cell;
        }

        private struct StagedDrop
        {
            public Thing Dropped;
            public Building_SMStorageUnit SourceUnit;
            public IntVec3 Cell;
            public int Count;
        }

        private static bool IsTargetValidForInteraction(Pawn pawn, Thing target, ThingComp comp)
        {
            if (comp != null && !(comp is CompInteractable)) return false;
            Thing actual = comp != null ? comp.parent : target;
            if (actual == null || actual.Destroyed || !actual.SpawnedOrAnyParentSpawned || actual.MapHeld != pawn.Map)
                return false;
            if (actual.Faction != null && actual.Faction.HostileTo(Faction.OfPlayer)) return false;
            if (actual.IsForbidden(pawn)) return false;
            Thing reachable = actual.SpawnedParentOrMe;
            if (reachable == null || !pawn.CanReach(reachable, PathEndMode.ClosestTouch, Danger.Deadly)) return false;
            CompInteractable interactable = comp != null ? comp as CompInteractable : actual.TryGetComp<CompInteractable>();
            if (interactable == null || !interactable.CanInteract(pawn, checkOptionalItems: false).Accepted) return false;
            return true;
        }

        private static void RollbackDropped(MapComponent_StoragePool pool, List<StagedDrop> stagedDrops)
        {
            if (pool == null || stagedDrops == null || stagedDrops.Count == 0) return;
            bool touchedDirectUnit = false;
            for (int i = stagedDrops.Count - 1; i >= 0; i--)
            {
                StagedDrop entry = stagedDrops[i];
                Thing dropped = entry.Dropped;
                if (dropped == null || dropped.Destroyed || dropped.stackCount <= 0) continue;
                IntVec3 fallbackCell = dropped.Spawned && dropped.Position.IsValid ? dropped.Position : entry.Cell;
                try
                {
                    int targetReturn = entry.Count > 0 ? Math.Min(entry.Count, dropped.stackCount) : dropped.stackCount;
                    bool mergedWithOther = entry.Count > 0 && dropped.stackCount > entry.Count;
                    if (dropped.Spawned && dropped.Map == pool.map)
                    {
                        int stored = pool.TryStoreSpawnedCount(dropped, targetReturn);
                        if (stored >= targetReturn || dropped.Destroyed || dropped.stackCount <= 0 || mergedWithOther) continue;
                    }
                    if (dropped.holdingOwner != null || mergedWithOther) continue;

                    // Guaranteed in-place return for our unmerged stack when pool intake accepts it.
                    Building_SMStorageUnit unit = entry.SourceUnit;
                    if (unit != null && !unit.Destroyed && unit.IsActive && !unit.IsForbidden(Faction.OfPlayer) &&
                        unit.InnerContainer != null && pool.AllowsIntake(dropped) &&
                        (entry.Count <= 0 || dropped.stackCount <= entry.Count))
                    {
                        if (dropped.Spawned) dropped.DeSpawn(DestroyMode.Vanish);
                        if (unit.InnerContainer.TryAdd(dropped, canMergeWithExistingStacks: true))
                        {
                            touchedDirectUnit = true;
                            continue;
                        }
                    }
                }
                catch (Exception rbEx) { Bootstrap.ReportError("CoreInteraction.Rollback", rbEx); }
                finally
                {
                    if (dropped != null && !dropped.Destroyed && dropped.stackCount > 0 && dropped.holdingOwner == null)
                    {
                        if (dropped.Spawned)
                        {
                            try { pool.GrantReabsorbLease(dropped, 15000); }
                            catch (Exception leaseEx) { Bootstrap.ReportError("CoreInteraction.RollbackLease", leaseEx); }
                        }
                        else
                        {
                            try { GenPlace.TryPlaceThing(dropped, fallbackCell, pool.map, ThingPlaceMode.Near, pool.LeasePlacement); }
                            catch (Exception placeEx) { Bootstrap.ReportError("CoreInteraction.RollbackPlace", placeEx); }
                            if (!dropped.Destroyed && dropped.stackCount > 0 && !dropped.Spawned && dropped.holdingOwner == null)
                            {
                                try { pool.RescueOrphan(dropped, fallbackCell); }
                                catch (Exception rescueEx) { Bootstrap.ReportError("CoreInteraction.RollbackRescue", rescueEx); }
                            }
                        }
                    }
                }
            }
            if (touchedDirectUnit)
            {
                pool.MarkDirty();
                pool.map?.resourceCounter?.UpdateResourceCounts();
            }
        }

        internal static bool Prepare(Pawn pawn, Thing thing, ThingComp comp, ThingDef optionalItem, int optionItemCount)
        {
            if (optionalItem == null || optionItemCount <= 0 || pawn?.Spawned != true ||
                pawn.Faction != Faction.OfPlayer || pawn.Map == null) return true;
            try
            {
                Map map = pawn.Map;
                var pool = MapComponent_StoragePool.Get(map);
                if (pool == null || !pool.AllowsAutoWithdraw) return true;
                if (optionalItem != ThingDefOf.Shard && !MapComponent_StoragePool.IsSafeInteractionStagingDef(optionalItem))
                    return true;

                int onGround = pool.CountGroundIngredientsSafe(pawn, optionalItem, optionItemCount);
                int missing = optionItemCount - onGround;
                if (missing <= 0) return true;
                if (!IsTargetValidForInteraction(pawn, thing, comp)) return false;

                ISMTerminal terminal = SMStockAccess.Access(pool, map, pawn);
                if (terminal == null) return false;

                var plan = new List<PlannedDrop>();
                var cells = new HashSet<IntVec3>();
                var stagedDrops = new List<StagedDrop>();
                int remaining = missing;
                bool committed = false;
                try
                {
                    while (remaining > 0)
                    {
                        if (!SMStockAccess.Find(map, pawn, null, optionalItem, out Thing stack, out _, out int available))
                            return false;
                        int take = Math.Min(remaining, available);
                        if (take <= 0) return false;
                        if (!SMSafeDropResolver.TryResolveDropCell(map, terminal.DropCell, stack,
                            out IntVec3 cell, out _, true,
                            c => !cells.Contains(c) && c.GetFirstItem(map) == null &&
                                !c.IsForbidden(pawn) && pawn.CanReserveAndReach(c, PathEndMode.OnCell, Danger.None)))
                            return false;
                        cells.Add(cell);
                        if (pool.ReserveOutgoing(plan, stack, take) != take) return false;
                        plan.Add(new PlannedDrop
                        {
                            Stack = stack,
                            SourceUnit = stack.holdingOwner?.Owner as Building_SMStorageUnit,
                            Count = take,
                            Cell = cell
                        });
                        remaining -= take;
                    }

                    int stagedTotal = 0;
                    for (int i = 0; i < plan.Count; i++)
                    {
                        if (!IsTargetValidForInteraction(pawn, thing, comp)) return false;
                        PlannedDrop drop = plan[i];
                        if (!pool.IsStackUsable(drop.Stack, pawn) || drop.Cell.GetFirstItem(map) != null ||
                            !SMStockAccess.PlaceClaim(pool, plan, drop.Stack, drop.Count, drop.Cell, out Thing dropped))
                        {
                            return false;
                        }
                        if (dropped != null)
                        {
                            stagedDrops.Add(new StagedDrop { Dropped = dropped, SourceUnit = drop.SourceUnit, Cell = drop.Cell, Count = drop.Count });
                        }
                        if (dropped == null || dropped.Destroyed || !dropped.Spawned || dropped.stackCount != drop.Count ||
                            dropped.IsForbidden(pawn) || !pawn.CanReserveAndReach(dropped, PathEndMode.Touch, Danger.None))
                        {
                            return false;
                        }
                        stagedTotal += dropped.stackCount;
                    }
                    if (!IsTargetValidForInteraction(pawn, thing, comp) ||
                        stagedTotal != missing ||
                        pool.CountGroundIngredientsSafe(pawn, optionalItem, optionItemCount) < optionItemCount)
                    {
                        return false;
                    }
                    committed = true;
                    return true;
                }
                finally
                {
                    try
                    {
                        if (!committed && stagedDrops.Count > 0) RollbackDropped(pool, stagedDrops);
                    }
                    finally
                    {
                        pool.ReleaseOutgoing(plan);
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CoreInteraction.OrderStage", ex);
                return false;
            }
        }
    }

    [HarmonyPatch(typeof(InteractionUtility), nameof(InteractionUtility.OrderInteraction),
        new[] { typeof(Pawn), typeof(Thing), typeof(ThingDef), typeof(int) })]
    internal static class SMOrderInteractionThingPatch
    {
        private static bool Prefix(Pawn pawn, Thing thing, ThingDef optionalItem, int optionItemCount)
            => SMUniversalOrderInteractionStaging.Prepare(pawn, thing, null, optionalItem, optionItemCount);
    }

    [HarmonyPatch(typeof(InteractionUtility), nameof(InteractionUtility.OrderInteraction),
        new[] { typeof(Pawn), typeof(ThingComp), typeof(ThingDef), typeof(int) })]
    internal static class SMOrderInteractionCompPatch
    {
        private static bool Prefix(Pawn pawn, ThingComp comp, ThingDef optionalItem, int optionItemCount)
            => SMUniversalOrderInteractionStaging.Prepare(pawn, null, comp, optionalItem, optionItemCount);
    }
}
