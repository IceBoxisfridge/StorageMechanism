using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    [HarmonyPatch]
    internal static class SMShardInteraction
    {
        private static bool Prepare() => SMFeatureGate.Anomaly;

        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(CompGoldenCube), nameof(CompGoldenCube.CanInteract));
            yield return AccessTools.Method(typeof(CompObeliskDeactivationInteractor), nameof(CompObeliskDeactivationInteractor.CanInteract));
        }

        internal static int Required(CompInteractable comp)
            => comp.props is CompProperties_ObeliskDeactivationInteractor obelisk ? obelisk.shardsRequired : 1;

        private static int Missing(Map map, Pawn pawn, int required)
        {
            foreach (Thing item in map.listerThings.ThingsOfDef(ThingDefOf.Shard))
            {
                if (item.IsForbidden(Faction.OfPlayer) || map.reservationManager.IsReservedByAnyoneOf(item, Faction.OfPlayer))
                    continue;
                if (pawn != null && (item.IsForbidden(pawn) || !pawn.CanReserveAndReach(item, PathEndMode.Touch, Danger.None)))
                    continue;
                required -= item.stackCount;
                if (required <= 0) return 0;
            }
            return required;
        }

        private static void Postfix(CompInteractable __instance, Pawn activateBy, bool checkOptionalItems, ref AcceptanceReport __result)
        {
            if (__result.Accepted || !checkOptionalItems) return;
            Map map = __instance.parent.MapHeld;
            if (map == null || (activateBy != null && (activateBy.Faction != Faction.OfPlayer || activateBy.Map != map))) return;
            if (!__instance.CanInteract(activateBy, false).Accepted) return;

            int required = Required(__instance);
            // The vanilla driver repeats this check while already carrying the selected shard.
            Job job = activateBy?.CurJob;
            Thing carried = activateBy?.carryTracker?.CarriedThing;
            if (job?.def == JobDefOf.InteractThing && job.targetA.Thing == __instance.parent &&
                job.targetB.Thing == carried && carried?.def == ThingDefOf.Shard && carried.stackCount >= required)
            {
                __result = true;
                return;
            }
            int missing = Missing(map, activateBy, required);
            if (missing > 0 && SMStockAccess.Count(map, activateBy, null, ThingDefOf.Shard, missing) >= missing)
                __result = true;
        }

        internal static bool PrepareDelivery(CompInteractable comp, Pawn pawn)
        {
            Map map = comp?.parent?.MapHeld;
            if (pawn == null || pawn.Faction != Faction.OfPlayer) return true;
            if (map == null || pawn.Map != map || !pawn.Spawned) return Reject(pawn);
            int missing = Required(comp);
            if (comp is CompGoldenCube)
            {
                if (pawn.TryFindReserveAndReachableOfDef(ThingDefOf.Shard, out _)) return true;
            }
            else
            {
                foreach (Thing item in HaulAIUtility.FindFixedIngredientCount(pawn, ThingDefOf.Shard, missing))
                {
                    missing -= item.stackCount;
                    if (missing <= 0) return true;
                }
            }

            // Existing ground-only orders never pass through our terminal restrictions.
            if (!comp.CanInteract(pawn, false).Accepted ||
                !pawn.CanReserve(comp.parent.SpawnedParentOrMe)) return Reject(pawn);
            var pool = MapComponent_StoragePool.Get(map);
            var terminal = SMStockAccess.Access(pool, map, pawn);
            if (terminal == null) return Reject(pawn);

            // Plan all distinct drops before releasing anything. Claims are synchronous and
            // automatically released if a later stack has no valid cell.
            var plan = new List<ShardDrop>();
            var cells = new HashSet<IntVec3>();
            try
            {
                while (missing > 0)
                {
                    if (!SMStockAccess.Find(map, pawn, null, ThingDefOf.Shard, out var stack,
                        out _, out int available)) return Reject(pawn);
                    int count = Math.Min(missing, available);
                    if (!SMSafeDropResolver.TryResolveDropCell(map, terminal.DropCell, stack,
                        out IntVec3 cell, out _, true, c => !cells.Contains(c) && c.GetFirstItem(map) == null &&
                            !c.IsForbidden(pawn) && pawn.CanReserveAndReach(c, PathEndMode.OnCell, Danger.None)))
                        return Reject(pawn);
                    cells.Add(cell);
                    if (pool.ReserveOutgoing(plan, stack, count) != count) return Reject(pawn);
                    plan.Add(new ShardDrop { Stack = stack, Count = count, Cell = cell });
                    missing -= count;
                }
                foreach (var drop in plan)
                {
                    if (!pool.IsStackUsable(drop.Stack, pawn) || drop.Cell.GetFirstItem(map) != null ||
                        !SMStockAccess.PlaceClaim(pool, plan, drop.Stack, drop.Count, drop.Cell, out var dropped) ||
                        dropped.IsForbidden(pawn) || !pawn.CanReserveAndReach(dropped, PathEndMode.Touch, Danger.None))
                        return Reject(pawn);
                }
                return true;
            }
            finally { pool.ReleaseOutgoing(plan); }
        }

        private struct ShardDrop
        {
            public Thing Stack;
            public int Count;
            public IntVec3 Cell;
        }

        private static bool Reject(Pawn pawn)
        {
            Messages.Message("SM_ShardUnavailable".Translate(), pawn, MessageTypeDefOf.RejectInput, false);
            return false;
        }
    }

    [HarmonyPatch(typeof(CompObeliskDeactivationInteractor), "OrderDeactivation")]
    internal static class SMObeliskDelivery
    {
        private static bool Prepare() => SMFeatureGate.Anomaly;
        private static bool Prefix(CompObeliskDeactivationInteractor __instance, Pawn pawn)
            => SMShardInteraction.PrepareDelivery(__instance, pawn);
    }

    [HarmonyPatch]
    internal static class SMCubeDelivery
    {
        private static FieldInfo pawnField;
        private static FieldInfo cubeField;
        private static bool Prepare() => SMFeatureGate.Anomaly;

        // The order method opens a confirmation dialog. Only its accepted callback may release stock.
        private static IEnumerable<MethodBase> TargetMethods()
        {
            if (!SMFeatureGate.Anomaly) yield break;
            foreach (Type nested in typeof(CompGoldenCube).GetNestedTypes(BindingFlags.NonPublic))
            {
                var pawn = AccessTools.Field(nested, "pawn");
                var cube = AccessTools.Field(nested, "<>4__this");
                if (pawn?.FieldType != typeof(Pawn) || cube?.FieldType != typeof(CompGoldenCube)) continue;
                foreach (var method in AccessTools.GetDeclaredMethods(nested))
                {
                    if (!method.Name.StartsWith("<OrderDeactivation>b__", StringComparison.Ordinal) ||
                        method.ReturnType != typeof(void) || method.GetParameters().Length != 0) continue;
                    pawnField = pawn;
                    cubeField = cube;
                    yield return method;
                    yield break;
                }
            }
        }

        private static bool Prefix(object __instance)
            => SMShardInteraction.PrepareDelivery((CompGoldenCube)cubeField.GetValue(__instance), (Pawn)pawnField.GetValue(__instance));
    }
}
