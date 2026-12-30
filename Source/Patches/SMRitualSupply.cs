using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace StorageMechanism
{
    [HarmonyPatch(typeof(PsychicRitualDef), nameof(PsychicRitualDef.OfferingReachable))]
    internal static class SMRitualSupply
    {
        // The vanilla count already includes reachable ground stacks. Preview never reserves.
        private static void Postfix(Map map, List<Pawn> pawns, IngredientCount offering,
            ref int reachableCount, ref bool __result)
        {
            if (__result || map == null || pawns == null || offering?.filter == null) return;
            int required = Mathf.CeilToInt(offering.GetBaseCount());
            if (required <= reachableCount) return;
            try
            {
                int missing = required - reachableCount;
                int available = CountReachable(map, pawns, offering.filter, missing);
                reachableCount += Math.Min(missing, available);
                __result = reachableCount >= required;
            }
            catch (Exception ex) { Bootstrap.ReportError("RitualOfferingReachable", ex); }
        }

        private static int CountReachable(Map map, List<Pawn> pawns, ThingFilter filter, int limit)
        {
            var pool = MapComponent_StoragePool.Get(map);
            if (pool == null || !pool.AllowsAutoWithdraw) return 0;
            var collectors = new List<Pawn>();
            foreach (Pawn pawn in pawns)
            {
                if (pawn?.Faction == Faction.OfPlayer && pawn.Spawned && pawn.Map == map &&
                    pawn.inventory != null && SMStockAccess.Access(pool, map, pawn) != null)
                    collectors.Add(pawn);
            }
            if (collectors.Count == 0) return 0;
            if (collectors.Count == 1)
                return SMStockAccess.Count(map, collectors[0], filter, null, limit);

            // Count each stack once even if several collectors can use it.
            int count = 0;
            foreach (var def in filter.AllowedThingDefs)
            {
                var stacks = pool.GetStacksOfDef(def);
                if (stacks == null) continue;
                foreach (Thing stack in stacks)
                {
                    if (stack == null || stack.Destroyed || !filter.Allows(stack) || SMThingLedgerItemOps.IsUniqueInstance(stack)) continue;
                    foreach (Pawn pawn in collectors)
                    {
                        if (!pool.IsStackUsable(stack, pawn)) continue;
                        count += Math.Min(limit - count, pool.AvailableToWithdraw(stack));
                        if (count >= limit) return limit;
                        break;
                    }
                }
            }
            return count;
        }

        internal static int Missing(Pawn pawn, out PsychicRitual ritual, out ThingFilter filter)
        {
            ritual = null;
            filter = null;
            if (pawn?.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.inventory == null ||
                !(pawn.GetLord()?.CurLordToil is LordToil_PsychicRitual toil)) return 0;
            ritual = toil.RitualData.psychicRitual;
            if (ritual == null || ritual.canceled || ritual.succeeded ||
                !(ritual.def is PsychicRitualDef_InvocationCircle circle) ||
                circle.RequiredOffering?.filter == null || circle.InvokerRole == null ||
                ritual.assignments.RoleForPawn(pawn) != circle.InvokerRole) return 0;
            var offering = circle.RequiredOffering;
            filter = offering.filter;
            float held = PsychicRitualToil_GatherOfferings.PawnsOfferingCount(
                ritual.assignments.AssignedPawns(circle.InvokerRole), offering);
            return Math.Max(0, Mathf.CeilToInt(offering.GetBaseCount() - held));
        }
    }

    [HarmonyPatch(typeof(JobGiver_GatherOfferingsForPsychicRitual), "TryGiveJob")]
    [HarmonyPriority(Priority.Low)]
    internal static class SMRitualOfferingJob
    {
        private static void Postfix(Pawn pawn, ref Job __result)
        {
            if (__result != null) return;
            try
            {
                int needed = SMRitualSupply.Missing(pawn, out var ritual, out var filter);
                if (needed <= 0) return;
                JobDef def = DefDatabase<JobDef>.GetNamedSilentFail("SM_GatherOffering");
                if (def == null) return;
                var role = ritual.assignments.RoleForPawn(pawn);
                foreach (Pawn other in ritual.assignments.AssignedPawns(role))
                {
                    if (other != pawn && other.CurJob?.def == def)
                    {
                        // A null result tells vanilla to cancel the ritual.
                        __result = JobMaker.MakeJob(JobDefOf.Wait, 30);
                        return;
                    }
                }
                if (!SMStockAccess.Find(pawn.Map, pawn, filter, null, out var stack,
                    out var terminal, out int available) || available <= 0) return;
                __result = JobMaker.MakeJob(def, terminal.AsBuilding, ritual.assignments.Target.Cell, stack);
                __result.count = Math.Min(needed, available);
            }
            catch (Exception ex) { Bootstrap.ReportError("RitualGatherOffering", ex); }
        }
    }
}
