using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // ==================== 1. Construction Delivery ====================

    [HarmonyPatch(typeof(WorkGiver_ConstructDeliverResources), "ResourceDeliverJobFor")]
    internal static class Patch_ConstructDeliverFromVault
    {
        private static void Postfix(Pawn pawn, IConstructible c, bool forced, ref Job __result)
        {
            if (__result != null || pawn == null || c == null || SMJobDefOf.SM_DeliverConstruction == null)
            {
                return;
            }
            try
            {
                if (pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.carryTracker == null)
                {
                    return;
                }
                if (pawn.WorkTagIsDisabled(WorkTags.Hauling))
                {
                    return;
                }
                Thing target = c as Thing;
                if (target == null || !target.Spawned || target.Destroyed || target.Map != pawn.Map || target.IsForbidden(pawn))
                {
                    return;
                }
                if (!pawn.CanReserveAndReach(target, PathEndMode.Touch, Danger.Some, 1, -1, null, forced))
                {
                    return;
                }
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw)
                {
                    return;
                }
                List<ThingDefCountClass> cost = c.TotalMaterialCost();
                if (cost == null || cost.Count == 0)
                {
                    return;
                }
                for (int i = 0; i < cost.Count; i++)
                {
                    ThingDefCountClass entry = cost[i];
                    if (entry?.thingDef == null)
                    {
                        continue;
                    }
                    int needed = c.ThingCountNeeded(entry.thingDef);
                    if (needed <= 0)
                    {
                        continue;
                    }
                    int maxCarry = pawn.carryTracker.AvailableStackSpace(entry.thingDef);
                    if (maxCarry <= 0)
                    {
                        continue;
                    }
                    if (pool.TryFindStackOfDef(pawn, entry.thingDef, out Building_SMTerminal term, out Thing stack, out int avail))
                    {
                        int take = Math.Min(needed, Math.Min(maxCarry, avail));
                        if (take <= 0)
                        {
                            continue;
                        }
                        Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverConstruction, term, target, stack);
                        job.count = take;
                        job.haulMode = HaulMode.ToContainer;
                        __result = job;
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("ConstructDeliver", ex);
            }
        }
    }

    // ==================== 3. Medical Tending ====================

    [HarmonyPatch(typeof(WorkGiver_Tend), "JobOnThing")]
    internal static class Patch_TendMedicineFromVault
    {
        private static void Postfix(Pawn pawn, Thing t, ref Job __result)
        {
            if (__result == null || __result.def != JobDefOf.TendPatient || __result.targetB.IsValid || SMJobDefOf.SM_TakeMedicineAndTend == null)
            {
                return;
            }
            try
            {
                Pawn patient = t as Pawn;
                if (pawn == null || patient == null || pawn.Faction != Faction.OfPlayer || pawn.inventory == null || pawn.Map == null)
                {
                    return;
                }
                MedicalCareCategory care = patient.playerSettings != null ? patient.playerSettings.medCare : MedicalCareCategory.Best;
                if (care <= MedicalCareCategory.NoMeds)
                {
                    return;
                }
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw)
                {
                    return;
                }
                int needed = Math.Max(1, Medicine.GetMedicineCountToFullyHeal(patient));
                if (pool.TryFindBestStack(
                    pawn,
                    def => def.IsMedicine && care.AllowsMedicine(def),
                    stack => Mathf.Max(0.01f, stack.GetStatValue(StatDefOf.MedicalPotency)),
                    out Building_SMTerminal term,
                    out Thing medStack,
                    out int avail))
                {
                    int take = Math.Min(needed, Math.Min(avail, medStack.def.stackLimit));
                    if (take > 0)
                    {
                        Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeMedicineAndTend, term, patient, medStack);
                        job.count = take;
                        __result = job;
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("TendFromVault", ex);
            }
        }
    }

    // ==================== 4. Eating ====================

    [HarmonyPatch(typeof(JobGiver_GetFood), "TryGiveJob")]
    internal static class Patch_FoodFromVault
    {
        private static void Postfix(Pawn pawn, ref Job __result)
        {
            if (__result != null || pawn == null || SMJobDefOf.SM_TakeFoodAndEat == null)
            {
                return;
            }
            try
            {
                if (pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.Drafted)
                {
                    return;
                }
                if (!pawn.RaceProps.Humanlike || pawn.inventory == null || pawn.needs?.food == null)
                {
                    return;
                }
                if (pawn.needs.food.CurCategory < HungerCategory.Hungry)
                {
                    return;
                }
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw)
                {
                    return;
                }
                FoodPolicy policy = pawn.foodRestriction?.CurrentFoodPolicy;

                if (pool.TryFindBestStack(
                    pawn,
                    def => def.IsNutritionGivingIngestible
                        && def.ingestible != null
                        && def.ingestible.preferability > FoodPreferability.DesperateOnly
                        && (policy == null || policy.Allows(def)),
                    stack =>
                    {
                        if (stack is Corpse || RottableUtility.GetRotStage(stack) != RotStage.Fresh)
                        {
                            return float.NegativeInfinity;
                        }
                        if (policy != null && !policy.Allows(stack))
                        {
                            return float.NegativeInfinity;
                        }
                        if (!FoodUtility.WillEat(pawn, stack, pawn, true, false))
                        {
                            return float.NegativeInfinity;
                        }
                        float nut = FoodUtility.GetNutrition(pawn, stack, stack.def);
                        return nut > 0f ? (int)stack.def.ingestible.preferability * 100f + nut : float.NegativeInfinity;
                    },
                    out Building_SMTerminal term,
                    out Thing foodStack,
                    out int avail))
                {
                    float singleNut = FoodUtility.GetNutrition(pawn, foodStack, foodStack.def);
                    int want = singleNut > 0f ? Math.Max(1, FoodUtility.WillIngestStackCountOf(pawn, foodStack.def, singleNut)) : 1;
                    int take = Math.Min(want, Math.Min(avail, foodStack.def.stackLimit));
                    if (take > 0)
                    {
                        Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeFoodAndEat, term, LocalTargetInfo.Invalid, foodStack);
                        job.count = take;
                        __result = job;
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("FoodFromVault", ex);
            }
        }
    }

    // ==================== 5. Refueling ====================

    internal static class VaultRefuelHelper
    {
        public static bool TryPlanRefuel(
            Pawn pawn,
            Thing target,
            bool forced,
            out Building_SMTerminal terminal,
            out Thing fuelStack,
            out int count)
        {
            terminal = null;
            fuelStack = null;
            count = 0;

            if (pawn == null || target == null || pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.carryTracker == null)
            {
                return false;
            }
            CompRefuelable comp = target.TryGetComp<CompRefuelable>();
            if (comp == null || comp.IsFull || (!comp.allowAutoRefuel && !forced))
            {
                return false;
            }
            if (!(forced ? comp.ShouldAutoRefuelNowIgnoringFuelPct : comp.ShouldAutoRefuelNow))
            {
                return false;
            }
            if (target.IsForbidden(pawn) || !pawn.CanReserveAndReach(target, PathEndMode.Touch, Danger.Some, 1, -1, null, forced))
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
            bool atomic = comp.Props.atomicFueling;

            if (!pool.TryFindBestStack(
                pawn,
                def => filter.Allows(def) && pawn.carryTracker.AvailableStackSpace(def) > 0,
                stack =>
                {
                    if (!filter.Allows(stack))
                    {
                        return float.NegativeInfinity;
                    }
                    int space = pawn.carryTracker.AvailableStackSpace(stack.def);
                    if (space <= 0 || (atomic && Math.Min(space, stack.stackCount) < needed))
                    {
                        return float.NegativeInfinity;
                    }
                    return 1f;
                },
                out Building_SMTerminal term,
                out Thing stackFound,
                out int avail))
            {
                return false;
            }

            int maxCarry = pawn.carryTracker.AvailableStackSpace(stackFound.def);
            int take = Math.Min(needed, Math.Min(maxCarry, avail));
            if (take <= 0 || (atomic && take < needed))
            {
                return false;
            }
            terminal = term;
            fuelStack = stackFound;
            count = take;
            return true;
        }
    }

    [HarmonyPatch(typeof(RefuelWorkGiverUtility), "CanRefuel")]
    internal static class Patch_CanRefuelFromVault
    {
        private static void Postfix(Pawn pawn, Thing t, bool forced, ref bool __result)
        {
            if (__result)
            {
                return;
            }
            try
            {
                if (VaultRefuelHelper.TryPlanRefuel(pawn, t, forced, out _, out _, out _))
                {
                    __result = true;
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CanRefuel", ex);
            }
        }
    }

    [HarmonyPatch(typeof(RefuelWorkGiverUtility), "RefuelJob")]
    internal static class Patch_RefuelJobFromVault
    {
        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result != null || SMJobDefOf.SM_DeliverRefuel == null)
            {
                return;
            }
            try
            {
                if (VaultRefuelHelper.TryPlanRefuel(pawn, t, forced, out Building_SMTerminal term, out Thing stack, out int count))
                {
                    Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverRefuel, term, t, stack);
                    job.count = count;
                    __result = job;
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("RefuelJob", ex);
            }
        }
    }
}
