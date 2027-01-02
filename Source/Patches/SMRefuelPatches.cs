using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public static class SMRefuelPlanLogic
    {
        public static bool CanSatisfyRefuel(bool atomic, long totalPoolAvail, int firstStackAvail, int carrySpace, int needed)
        {
            if (needed <= 0 || carrySpace <= 0 || firstStackAvail <= 0) return false;
            if (atomic) return totalPoolAvail >= needed;
            return true;
        }

        public static int ComputeInitialTakeCount(int needed, int carrySpace, int firstStackAvail)
        {
            if (needed <= 0 || carrySpace <= 0 || firstStackAvail <= 0) return 0;
            return Math.Min(needed, Math.Min(carrySpace, firstStackAvail));
        }
    }

    internal static class VaultRefuelHelper
    {
        internal static long CountUsableDefInPool(
            MapComponent_StoragePool pool,
            Pawn pawn,
            ThingDef def,
            ThingFilter filter,
            object claimOwner,
            long stopAt)
        {
            if (pool == null || def == null || stopAt <= 0L) return 0L;
            List<Thing> bucket = pool.GetStacksOfDef(def);
            if (bucket == null || bucket.Count == 0) return 0L;
            long total = 0L;
            for (int i = 0; i < bucket.Count; i++)
            {
                Thing s = bucket[i];
                if (s == null || s.Destroyed || !pool.IsStackUsable(s, pawn)) continue;
                if (filter != null && !filter.Allows(s)) continue;
                int avail = pool.AvailableToWithdraw(s, claimOwner);
                if (avail <= 0) continue;
                total += avail;
                if (total >= stopAt) return total;
            }
            return total;
        }

        public static bool TryPlanRefuel(
            Pawn pawn,
            Thing target,
            bool forced,
            out ISMTerminal terminal,
            out Thing fuelStack,
            out int count)
        {
            terminal = null;
            fuelStack = null;
            count = 0;

            if (pawn == null || target == null || pawn.Faction != Faction.OfPlayer || !pawn.Spawned ||
                pawn.Map == null || pawn.carryTracker == null)
            {
                return false;
            }
            CompRefuelable comp = target.TryGetComp<CompRefuelable>();
            if (comp == null || comp.IsFull || (!comp.allowAutoRefuel && !forced) || !target.Spawned ||
                target.Map != pawn.Map || target.Faction != pawn.Faction || target.Fogged() ||
                (comp.FuelPercentOfMax > 0f && !comp.Props.allowRefuelIfNotEmpty) ||
                (target.TryGetComp(out CompInteractable interact) && interact.Props.cooldownPreventsRefuel && interact.OnCooldown))
            {
                return false;
            }
            if (!forced && !comp.ShouldAutoRefuelNow) return false;
            Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
            if ((!forced && target.IsForbidden(pawn)) || !pawn.CanReserveAndReach(target, PathEndMode.Touch, maxDanger, 1, -1, null, forced))
            {
                return false;
            }
            int needed = comp.GetFuelCountToFullyRefuel();
            ThingFilter filter = comp.Props.fuelFilter;
            if (needed <= 0 || filter == null)
            {
                return false;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.AllowsAutoWithdraw)
            {
                return false;
            }
            ISMTerminal nearest = pool.FindNearestTerminal(pawn, null, maxDanger);
            if (nearest == null)
            {
                return false;
            }

            bool atomic = comp.Props.atomicFueling;
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
            if (indexed == null || indexed.Count == 0)
            {
                return false;
            }

            Thing bestStack = null;
            int bestTake = 0;
            long bestTotal = -1L;

            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                ThingDef def = kv.Key;
                if (def == null || !filter.Allows(def)) continue;
                int carrySpace = pawn.carryTracker.AvailableStackSpace(def);
                if (carrySpace <= 0) continue;

                List<Thing> bucket = kv.Value;
                if (bucket == null || bucket.Count == 0) continue;

                long totalAvail = 0L;
                Thing largestStack = null;
                int largestAvail = 0;
                for (int i = 0; i < bucket.Count; i++)
                {
                    Thing s = bucket[i];
                    if (s == null || s.Destroyed || !pool.IsStackUsable(s, pawn) || !filter.Allows(s)) continue;
                    int avail = pool.AvailableToWithdraw(s, null);
                    if (avail <= 0) continue;
                    totalAvail += avail;
                    if (avail > largestAvail)
                    {
                        largestAvail = avail;
                        largestStack = s;
                    }
                    if (!atomic && largestAvail >= Math.Min(needed, carrySpace))
                    {
                        break;
                    }
                }

                if (largestStack == null || !SMRefuelPlanLogic.CanSatisfyRefuel(atomic, totalAvail, largestAvail, carrySpace, needed))
                {
                    continue;
                }
                int take = SMRefuelPlanLogic.ComputeInitialTakeCount(needed, carrySpace, largestAvail);
                if (take <= 0) continue;

                if (bestStack == null || totalAvail > bestTotal)
                {
                    bestStack = largestStack;
                    bestTake = take;
                    bestTotal = totalAvail;
                    if (!atomic && take >= Math.Min(needed, carrySpace))
                    {
                        break;
                    }
                }
            }

            if (bestStack == null || bestTake <= 0)
            {
                return false;
            }
            terminal = nearest;
            fuelStack = bestStack;
            count = bestTake;
            return true;
        }
    }

    [HarmonyPatch(typeof(RefuelWorkGiverUtility), "CanRefuel")]
    internal static class Patch_CanRefuelFromVault
    {
        private static void Postfix(Pawn pawn, Thing t, bool forced, bool __runOriginal, ref bool __result)
        {
            // Respect mod prefixes (e.g. VGE CompBoxRefuel) that intentionally blocked refueling.
            if (!__runOriginal || __result) return;
            try
            {
                if (VaultRefuelHelper.TryPlanRefuel(pawn, t, forced, out _, out _, out _))
                {
                    JobFailReason.Clear();
                    __result = true;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CanRefuel", ex); }
        }
    }

    [HarmonyPatch(typeof(RefuelWorkGiverUtility), "RefuelJob")]
    internal static class Patch_RefuelJobFromVault
    {
        private static readonly FastInvokeHandler findAllFuelFast =
            SMFastReflect.CompileMethod(AccessTools.Method(typeof(RefuelWorkGiverUtility), "FindAllFuel"));

        private static bool Prefix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (SMJobDefOf.SM_DeliverRefuel == null || pawn == null || t == null) return true;
            CompRefuelable comp = t.TryGetComp<CompRefuelable>();
            if (comp == null || !comp.Props.atomicFueling || findAllFuelFast == null) return true;
            try
            {
                if (findAllFuelFast(null, pawn, t) is List<Thing> groundFuel && groundFuel.Count > 0) return true;
                if (VaultRefuelHelper.TryPlanRefuel(pawn, t, forced, out ISMTerminal term, out Thing stack, out int count))
                {
                    Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverRefuel, term.AsBuilding, t, stack);
                    job.count = count;
                    JobFailReason.Clear();
                    __result = job;
                }
                return false; // Prevent vanilla atomicFueling NRE when ground has no fuel.
            }
            catch (Exception ex) { Bootstrap.ReportError("RefuelJob.Prefix", ex); return true; }
        }

        private static void Postfix(Pawn pawn, Thing t, bool forced, bool __runOriginal, ref Job __result)
        {
            if (!__runOriginal) return;
            bool hasValidFuel = __result != null && (__result.targetB.IsValid || (__result.targetQueueB != null && __result.targetQueueB.Count > 0));
            if (hasValidFuel || SMJobDefOf.SM_DeliverRefuel == null) return;
            try
            {
                if (VaultRefuelHelper.TryPlanRefuel(pawn, t, forced, out ISMTerminal term, out Thing stack, out int count))
                {
                    Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverRefuel, term.AsBuilding, t, stack);
                    job.count = count;
                    JobFailReason.Clear();
                    __result = job;
                }
                else if (__result != null)
                {
                    __result = null; // Never return a broken vanilla Refuel job with Invalid targetB (causes 250-tick Wait standing loop).
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("RefuelJob", ex); }
        }
    }
}
