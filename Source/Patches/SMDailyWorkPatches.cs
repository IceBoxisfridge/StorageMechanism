using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Daily colony workflow extensions: Warden prisoner food delivery,
    // Animal tame/train food pickup, and vanilla Drug Policy auto-withdrawal.
    [HarmonyPatch(typeof(WorkGiver_Warden_DeliverFood), "JobOnThing")]
    internal static class Patch_WardenDeliverFoodFromPool
    {
        private static readonly MethodInfo foodInRoomMethod =
            AccessTools.Method(typeof(WorkGiver_Warden_DeliverFood), "FoodAvailableInRoomTo");

        internal static bool CanDeliverTo(Pawn warden, Pawn prisoner, bool forHemogen = false)
        {
            if (warden?.Map == null || warden.Faction != Faction.OfPlayer ||
                prisoner == null || !prisoner.Spawned || prisoner.Dead || prisoner.Map != warden.Map ||
                !prisoner.IsPrisonerOfColony || prisoner.guest == null || !prisoner.guest.PrisonerIsSecure ||
                prisoner.InAggroMentalState || prisoner.IsForbidden(warden) || prisoner.IsFormingCaravan() ||
                !prisoner.guest.CanBeBroughtFood || !prisoner.Position.IsInPrisonCell(prisoner.Map) ||
                WardenFeedUtility.ShouldBeFed(prisoner))
            {
                return false;
            }
            if (forHemogen)
            {
                Gene_Hemogen gene = prisoner.genes?.GetFirstGeneOfType<Gene_Hemogen>();
                return gene != null && gene.hemogenPacksAllowed && gene.ShouldConsumeHemogenNow();
            }
            return prisoner.needs?.food != null;
        }

        private static void Postfix(WorkGiver_Warden_DeliverFood __instance, Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result != null || pawn == null || SMJobDefOf.SM_DeliverPrisonerFoodFromPool == null) return;
            try
            {
                Pawn prisoner = t as Pawn;
                if (!CanDeliverTo(pawn, prisoner) ||
                    prisoner.needs.food.CurLevelPercentage >= prisoner.needs.food.PercentageThreshHungry + 0.02f)
                {
                    return;
                }
                if (foodInRoomMethod != null && foodInRoomMethod.Invoke(null, new object[] { prisoner }) is bool hasRoomFood && hasRoomFood)
                    return;

                Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : Danger.Some;
                if (!pawn.CanReserveAndReach(prisoner, PathEndMode.OnCell, pawn.NormalMaxDanger())) return;

                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw) return;

                FoodPolicy policy = prisoner.foodRestriction?.CurrentFoodPolicy;
                if (!pool.TryFindBestStack(
                    pawn,
                    def => def.IsNutritionGivingIngestible && !def.IsDrug &&
                           def.ingestible != null && def.ingestible.preferability > FoodPreferability.DesperateOnly &&
                           (policy == null || policy.Allows(def)),
                    stack =>
                    {
                        if (stack is Corpse || !stack.IngestibleNow || RottableUtility.GetRotStage(stack) != RotStage.Fresh)
                            return float.NegativeInfinity;
                        if (policy != null && !policy.Allows(stack)) return float.NegativeInfinity;
                        if (!FoodUtility.WillEat(prisoner, stack, pawn, true, false)) return float.NegativeInfinity;
                        float nut = FoodUtility.GetNutrition(prisoner, stack, stack.def);
                        return nut > 0f ? (int)stack.def.ingestible.preferability * 100f + nut : float.NegativeInfinity;
                    },
                    out ISMTerminal term, out Thing foodStack, out int avail, maxDanger))
                {
                    return;
                }

                float singleNut = FoodUtility.GetNutrition(prisoner, foodStack, foodStack.def);
                int want = singleNut > 0f ? Math.Max(1, FoodUtility.WillIngestStackCountOf(prisoner, foodStack.def, singleNut)) : 1;
                int take = Math.Min(want, Math.Min(avail, foodStack.def.stackLimit));
                if (take <= 0) return;

                Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverPrisonerFoodFromPool, term.AsBuilding, prisoner, foodStack);
                job.count = take;
                JobFailReason.Clear();
                __result = job;
            }
            catch (Exception ex) { Bootstrap.ReportError("WardenDeliverFoodFromPool", ex); }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_InteractAnimal), "TakeFoodForAnimalInteractJob")]
    internal static class Patch_AnimalFoodFromPool
    {
        private static void Postfix(Pawn pawn, Pawn tamee, ref Job __result)
        {
            if (__result != null || pawn == null || tamee == null || SMJobDefOf.SM_TakeAnimalFoodFromPool == null) return;
            try
            {
                if (pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.inventory == null) return;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw) return;

                float desiredNutrition = JobDriver_InteractAnimal.RequiredNutritionPerFeed(tamee) * 2f * 4f;
                if (!pool.TryFindBestStack(
                    pawn,
                    def => def.IsNutritionGivingIngestible && !def.IsDrug && def.ingestible != null &&
                           def.ingestible.preferability <= FoodPreferability.RawTasty &&
                           def.ingestible.preferability > FoodPreferability.DesperateOnly,
                    stack =>
                    {
                        if (stack is Corpse || !stack.IngestibleNow || RottableUtility.GetRotStage(stack) != RotStage.Fresh)
                            return float.NegativeInfinity;
                        if (!tamee.WillEat(stack, pawn, careIfNotAcceptableForTitle: false)) return float.NegativeInfinity;
                        float nut = FoodUtility.GetNutrition(tamee, stack, stack.def);
                        if (nut <= 0f) return float.NegativeInfinity;
                        return stack.def == ThingDefOf.Hay || stack.def == ThingDefOf.Kibble ? 500f + nut : 100f + nut;
                    },
                    out ISMTerminal term, out Thing foodStack, out int avail))
                {
                    return;
                }

                float singleNut = FoodUtility.GetNutrition(tamee, foodStack, foodStack.def);
                int want = singleNut > 0f ? Math.Max(1, Mathf.CeilToInt(desiredNutrition / singleNut)) : 1;
                int fit = MassUtility.CountToPickUpUntilOverEncumbered(pawn, foodStack);
                int take = Math.Min(want, Math.Min(avail, Math.Min(foodStack.def.stackLimit, Math.Max(1, fit))));
                if (take <= 0) return;

                Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeAnimalFoodFromPool, term.AsBuilding, tamee, foodStack);
                job.count = take;
                __result = job;
            }
            catch (Exception ex) { Bootstrap.ReportError("AnimalFoodFromPool", ex); }
        }
    }

    [HarmonyPatch(typeof(JobGiver_TakeDrugsForDrugPolicy), "TryGiveJob")]
    internal static class Patch_DrugPolicyFromPool
    {
        private static void Postfix(Pawn pawn, ref Job __result)
        {
            if (__result != null || pawn == null || SMJobDefOf.SM_TakeDrugFromPool == null) return;
            try
            {
                if (pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.Drafted ||
                    pawn.Downed || pawn.InMentalState || pawn.drugs?.CurrentPolicy == null || pawn.inventory == null)
                {
                    return;
                }
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw) return;

                DrugPolicy policy = pawn.drugs.CurrentPolicy;
                for (int i = 0; i < policy.Count; i++)
                {
                    DrugPolicyEntry entry = policy[i];
                    if (entry?.drug == null || !SMDrugAndJoyEligibility.CanTakeScheduledDrugNow(pawn, entry.drug) ||
                        SMChipWorkCoordinator.HasPendingDrugIngestion(pawn, entry.drug)) continue;
                    if (pool.TryFindStackOfDef(pawn, entry.drug, out ISMTerminal term, out Thing stack, out int avail) &&
                        avail >= 1 && stack != null && !stack.Destroyed && stack.IngestibleNow)
                    {
                        Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeDrugFromPool, term.AsBuilding, LocalTargetInfo.Invalid, stack);
                        job.count = 1;
                        __result = job;
                        return;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("DrugPolicyFromPool", ex); }
        }
    }
}
