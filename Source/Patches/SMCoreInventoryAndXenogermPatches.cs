using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Pure RimWorld 1.7 core hooks for pawn inventory stocking, drug carry quotas,
    // packable travel food, and Biotech Xenogerm implantation selection.
    // Reuses existing JobDef SM_TakeAnimalFoodFromPool (zero save-schema changes).
    internal static class SMInventoryWithdrawValidator
    {
        internal static bool HasNegativeIngestThought(Pawn pawn, Thing food)
        {
            if (pawn == null || food == null) return true;
            ThingDef finalDef = FoodUtility.GetFinalIngestibleDef(food);
            List<FoodUtility.ThoughtFromIngesting> thoughts = FoodUtility.ThoughtsFromIngesting(pawn, food, finalDef);
            if (thoughts == null) return false;
            for (int i = 0; i < thoughts.Count; i++)
            {
                ThoughtDef td = thoughts[i].thought;
                if (td?.stages != null && td.stages.Count > 0 && td.stages[0].baseMoodEffect < 0f)
                    return true;
            }
            return false;
        }

        internal static bool IsGoodPackablePoolFood(Pawn pawn, Thing stack, FoodPolicy policy)
        {
            if (pawn == null || stack == null || stack.Destroyed || stack is Corpse || !stack.IngestibleNow)
                return false;
            if (RottableUtility.GetRotStage(stack) != RotStage.Fresh) return false;
            if (policy != null && !policy.Allows(stack)) return false;
            if (!JobGiver_PackFood.IsGoodPackableFoodFor(stack, pawn, checkMass: true)) return false;
            return !HasNegativeIngestThought(pawn, stack);
        }

        internal static int ComputeAllowedWithdrawCount(Pawn pawn, Thing stack, int requestedCount)
        {
            if (requestedCount <= 0 || !SMDrugAndJoyEligibility.IsEligibleSelfCarePawn(pawn) ||
                pawn.inventory.UnloadEverything || MassUtility.IsOverEncumbered(pawn) ||
                stack == null || stack.Destroyed || stack.stackCount <= 0 || stack.def == null)
            {
                return 0;
            }

            int fit = MassUtility.CountToPickUpUntilOverEncumbered(pawn, stack);
            if (fit <= 0) return 0;

            ThingDef def = stack.def;
            int maxAllowed = 0;

            // 1. Drug policy carry-to-inventory quota.
            if (def.IsDrug && stack.IngestibleNow && pawn.drugs?.CurrentPolicy != null &&
                pawn.drugs.AllowedToTakeToInventory(def))
            {
                int drugNeed = pawn.drugs.CurrentPolicy[def].takeToInventory -
                    pawn.inventory.innerContainer.TotalStackCountOfDef(def);
                if (drugNeed > maxAllowed) maxAllowed = drugNeed;
            }

            // 2. Pawn inventoryStock quota (medicine, hemogen packs, modded stock entries).
            if (!SMThingLedgerItemOps.IsUniqueInstance(stack) && stack.questTags.NullOrEmpty() &&
                pawn.inventoryStock?.stockEntries != null)
            {
                foreach (InventoryStockEntry entry in pawn.inventoryStock.stockEntries.Values)
                {
                    if (entry?.thingDef != def) continue;
                    int stockNeed = entry.count - pawn.inventory.Count(def);
                    if (stockNeed > maxAllowed) maxAllowed = stockNeed;
                }
            }

            // 3. JobGiver_PackFood travel ration quota.
            if (maxAllowed <= 0 && !def.IsDrug && def.IsNutritionGivingIngestible &&
                pawn.needs?.food != null && pawn.Map?.resourceCounter != null)
            {
                float invNut = JobGiver_PackFood.GetInventoryPackableFoodNutrition(pawn);
                FoodPolicy policy = pawn.foodRestriction?.CurrentFoodPolicy;
                if (invNut <= 0.4f &&
                    pawn.Map.resourceCounter.TotalHumanEdibleNutrition >= pawn.Map.mapPawns.ColonistsSpawnedCount * 1.5f &&
                    IsGoodPackablePoolFood(pawn, stack, policy))
                {
                    float singleNut = stack.GetStatValue(StatDefOf.Nutrition);
                    if (singleNut > 0f)
                    {
                        int cap = Math.Min(requestedCount, Math.Min(fit, stack.stackCount));
                        if (invNut + singleNut * cap >= 0.8f)
                        {
                            int want = Mathf.FloorToInt((pawn.needs.food.MaxLevel - invNut) / singleNut);
                            int minFor08 = Mathf.CeilToInt((0.8f - invNut) / singleNut);
                            maxAllowed = Math.Max(1, Math.Max(want, minFor08));
                        }
                    }
                }
            }

            if (maxAllowed <= 0) return 0;
            return Math.Min(requestedCount, Math.Min(fit, Math.Min(stack.stackCount, maxAllowed)));
        }
    }

    // ==================== 1. Move Drugs To Inventory (Drug Policy Carry Quota) ====================

    [HarmonyPatch(typeof(JobGiver_MoveDrugsToInventory), "TryGiveJob")]
    internal static class Patch_MoveDrugsToInventoryFromPool
    {
        private static void Postfix(Pawn pawn, ref Job __result)
        {
            if (__result != null || !SMDrugAndJoyEligibility.IsEligibleSelfCarePawn(pawn) ||
                SMJobDefOf.SM_TakeAnimalFoodFromPool == null || pawn.inventory.UnloadEverything ||
                MassUtility.IsOverEncumbered(pawn) || pawn.drugs?.CurrentPolicy == null)
            {
                return;
            }
            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw) return;

                DrugPolicy policy = pawn.drugs.CurrentPolicy;
                for (int i = 0; i < policy.Count; i++)
                {
                    DrugPolicyEntry entry = policy[i];
                    ThingDef drugDef = entry?.drug;
                    if (drugDef == null || !drugDef.IsDrug || !pawn.drugs.AllowedToTakeToInventory(drugDef)) continue;
                    int desired = entry.takeToInventory - pawn.inventory.innerContainer.TotalStackCountOfDef(drugDef);
                    if (desired <= 0) continue;

                    if (pool.TryFindBestStack(
                        pawn,
                        def => def == drugDef,
                        stack => stack != null && !stack.Destroyed && stack.IngestibleNow &&
                                 MassUtility.CountToPickUpUntilOverEncumbered(pawn, stack) > 0
                            ? 1f : float.NegativeInfinity,
                        out ISMTerminal term, out Thing drugStack, out int avail) && avail >= 1)
                    {
                        int fit = MassUtility.CountToPickUpUntilOverEncumbered(pawn, drugStack);
                        int take = Math.Min(desired, Math.Min(avail, Math.Min(drugStack.def.stackLimit, fit)));
                        if (take <= 0) continue;
                        Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeAnimalFoodFromPool, term.AsBuilding, LocalTargetInfo.Invalid, drugStack);
                        job.count = take;
                        __result = job;
                        return;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("MoveDrugsToInventoryFromPool", ex); }
        }
    }

    // ==================== 2. Take For Inventory Stock (Medicine / Hemogen / Modded Stock) ====================

    [HarmonyPatch(typeof(JobGiver_TakeForInventoryStock), "TryGiveJob")]
    internal static class Patch_TakeForInventoryStockFromPool
    {
        private static void Prefix(Pawn pawn, out bool __state)
        {
            __state = pawn?.mindState != null && Find.TickManager != null &&
                Find.TickManager.TicksGame >= pawn.mindState.nextInventoryStockTick &&
                pawn.inventoryStock != null && pawn.inventoryStock.AnyThingsRequiredNow() &&
                pawn.inventory != null && !pawn.inventory.UnloadEverything;
        }

        private static void Postfix(Pawn pawn, bool __state, ref Job __result)
        {
            if (!__state || __result != null || !SMDrugAndJoyEligibility.IsEligibleSelfCarePawn(pawn) ||
                SMJobDefOf.SM_TakeAnimalFoodFromPool == null || MassUtility.IsOverEncumbered(pawn))
            {
                return;
            }
            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw) return;

                foreach (InventoryStockEntry entry in pawn.inventoryStock.stockEntries.Values)
                {
                    if (entry?.thingDef == null) continue;
                    int missing = entry.count - pawn.inventory.Count(entry.thingDef);
                    if (missing <= 0) continue;

                    if (pool.TryFindBestStack(
                        pawn,
                        def => def == entry.thingDef,
                        stack => stack != null && !stack.Destroyed && !SMThingLedgerItemOps.IsUniqueInstance(stack) &&
                                 stack.questTags.NullOrEmpty() && MassUtility.CountToPickUpUntilOverEncumbered(pawn, stack) > 0
                            ? 1f : float.NegativeInfinity,
                        out ISMTerminal term, out Thing stockStack, out int avail) && avail >= 1)
                    {
                        int fit = MassUtility.CountToPickUpUntilOverEncumbered(pawn, stockStack);
                        int take = Math.Min(missing, Math.Min(avail, Math.Min(stockStack.def.stackLimit, fit)));
                        if (take <= 0) continue;
                        Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeAnimalFoodFromPool, term.AsBuilding, LocalTargetInfo.Invalid, stockStack);
                        job.count = take;
                        __result = job;
                        return;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("TakeForInventoryStockFromPool", ex); }
        }
    }

    // ==================== 3. Pack Travel Food Into Inventory ====================

    [HarmonyPatch(typeof(JobGiver_PackFood), "TryGiveJob")]
    internal static class Patch_PackFoodFromPool
    {
        private static void Postfix(Pawn pawn, ref Job __result)
        {
            if (__result != null || !SMDrugAndJoyEligibility.IsEligibleSelfCarePawn(pawn) ||
                SMJobDefOf.SM_TakeAnimalFoodFromPool == null || pawn.inventory.UnloadEverything ||
                pawn.needs?.food == null || MassUtility.IsOverEncumbered(pawn))
            {
                return;
            }
            try
            {
                float invNut = JobGiver_PackFood.GetInventoryPackableFoodNutrition(pawn);
                if (invNut > 0.4f) return;
                if (pawn.Map.resourceCounter.TotalHumanEdibleNutrition < pawn.Map.mapPawns.ColonistsSpawnedCount * 1.5f)
                    return;

                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw) return;

                FoodPolicy policy = pawn.foodRestriction?.CurrentFoodPolicy;
                if (!pool.TryFindBestStack(
                    pawn,
                    def => def.IsNutritionGivingIngestible && !def.IsDrug && def.EverHaulable &&
                           def.ingestible != null && def.ingestible.preferability >= FoodPreferability.MealAwful &&
                           (policy == null || policy.Allows(def)),
                    stack =>
                    {
                        if (!SMInventoryWithdrawValidator.IsGoodPackablePoolFood(pawn, stack, policy))
                            return float.NegativeInfinity;
                        float singleNut = stack.GetStatValue(StatDefOf.Nutrition);
                        if (singleNut <= 0f) return float.NegativeInfinity;
                        int availHere = pool.AvailableToWithdraw(stack, null);
                        int fit = MassUtility.CountToPickUpUntilOverEncumbered(pawn, stack);
                        int cap = Math.Min(availHere, Math.Min(stack.def.stackLimit, fit));
                        if (cap <= 0 || invNut + singleNut * cap < 0.8f) return float.NegativeInfinity;
                        return FoodUtility.FoodOptimality(pawn, stack, FoodUtility.GetFinalIngestibleDef(stack), 0f);
                    },
                    out ISMTerminal term, out Thing foodStack, out int avail))
                {
                    return;
                }

                float nut = foodStack.GetStatValue(StatDefOf.Nutrition);
                if (nut <= 0f) return;
                int maxFit = MassUtility.CountToPickUpUntilOverEncumbered(pawn, foodStack);
                int maxTake = Math.Min(avail, Math.Min(foodStack.def.stackLimit, maxFit));
                if (maxTake <= 0 || invNut + nut * maxTake < 0.8f) return;

                int want = Mathf.FloorToInt((pawn.needs.food.MaxLevel - invNut) / nut);
                int minFor08 = Mathf.CeilToInt((0.8f - invNut) / nut);
                int take = Math.Min(maxTake, Math.Max(1, Math.Max(want, minFor08)));
                if (take <= 0) return;

                Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeAnimalFoodFromPool, term.AsBuilding, LocalTargetInfo.Invalid, foodStack);
                job.count = take;
                __result = job;
            }
            catch (Exception ex) { Bootstrap.ReportError("PackFoodFromPool", ex); }
        }
    }

    // ==================== 4. Biotech Xenogerm Implantation & Selection ====================

    [HarmonyPatch(typeof(Recipe_ImplantXenogerm), nameof(Recipe_ImplantXenogerm.AvailableOnNow))]
    internal static class Patch_ImplantXenogermAvailableFromPool
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Recipe_ImplantXenogerm __instance, Thing thing, BodyPartRecord part, ref bool __result)
        {
            if (__result || !SMSurgeryMenuPatches.BaseSurgeryReversePatched ||
                ThingDefOf.Xenogerm == null || !(thing is Pawn pawn) || !pawn.Spawned || pawn.Map == null)
            {
                return;
            }
            try
            {
                if (!SMSurgeryMenuHelper.CanPoolSupplyOperations(pawn.Map, out MapComponent_StoragePool pool)) return;
                List<Thing> stacks = pool.GetStacksOfDef(ThingDefOf.Xenogerm);
                if (stacks == null || stacks.Count == 0) return;

                bool hasUsable = false;
                for (int i = 0; i < stacks.Count; i++)
                {
                    if (!(stacks[i] is Xenogerm xg) || xg.Destroyed || !pool.IsStackUsable(xg, null)) continue;
                    if (!(xg.holdingOwner?.Owner is Building_SMStorageUnit u) || !u.IsActive || u.Position.Fogged(pawn.Map))
                        continue;
                    if (pool.AvailableToWithdraw(xg, null) >= 1)
                    {
                        hasUsable = true;
                        break;
                    }
                }
                if (hasUsable && SMSurgeryMenuPatches.BaseSurgeryAvailableOnNow(__instance, thing, part))
                {
                    __result = true;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("ImplantXenogerm.AvailableOnNow", ex); }
        }
    }

    [HarmonyPatch(typeof(Dialog_SelectXenogerm), MethodType.Constructor,
        new[] { typeof(Pawn), typeof(Map), typeof(Xenogerm), typeof(Action<Xenogerm>) })]
    internal static class Patch_SelectXenogermDialogFromPool
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Map map, Xenogerm initialSelected, List<Xenogerm> ___xenogerms, ref Xenogerm ___selected)
        {
            if (map == null || ___xenogerms == null || ThingDefOf.Xenogerm == null) return;
            try
            {
                if (!SMSurgeryMenuHelper.CanPoolSupplyOperations(map, out MapComponent_StoragePool pool)) return;
                List<Thing> stacks = pool.GetStacksOfDef(ThingDefOf.Xenogerm);
                if (stacks == null || stacks.Count == 0) return;

                HashSet<Xenogerm> seen = new HashSet<Xenogerm>(___xenogerms);
                for (int i = 0; i < stacks.Count; i++)
                {
                    if (!(stacks[i] is Xenogerm xg) || xg.Destroyed || !pool.IsStackUsable(xg, null)) continue;
                    if (!(xg.holdingOwner?.Owner is Building_SMStorageUnit u) || !u.IsActive || u.Position.Fogged(map))
                        continue;
                    if (pool.AvailableToWithdraw(xg, null) >= 1 && seen.Add(xg))
                    {
                        ___xenogerms.Add(xg);
                    }
                }
                if (___selected == null && initialSelected != null && ___xenogerms.Contains(initialSelected))
                {
                    ___selected = initialSelected;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("SelectXenogermDialogFromPool", ex); }
        }
    }

    [HarmonyPatch(typeof(Dialog_SelectXenogerm), "Accept")]
    internal static class Patch_SelectXenogermDialogAcceptGuard
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static bool Prefix(Pawn ___pawn, List<Xenogerm> ___xenogerms, ref Xenogerm ___selected)
        {
            Xenogerm selected = ___selected;
            if (selected == null || selected.Spawned) return true;
            try
            {
                Map map = ___pawn?.MapHeld;
                var pool = map != null ? MapComponent_StoragePool.Get(map) : null;
                bool valid = !selected.Destroyed &&
                    pool != null && pool.AllowsAutoWithdraw &&
                    selected.holdingOwner?.Owner is Building_SMStorageUnit unit &&
                    unit.IsActive && unit.Map == map && !unit.Position.Fogged(map) &&
                    pool.IsStackUsable(selected, null) &&
                    pool.AvailableToWithdraw(selected, null) >= 1;
                if (valid) return true;

                ___xenogerms?.Remove(selected);
                ___selected = null;
                Messages.Message("CannotGenericWorkCustom".Translate("ImplantXenogerm".Translate()),
                    ___pawn, MessageTypeDefOf.RejectInput, historical: false);
                return false;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("SelectXenogermAcceptGuard", ex);
                return false;
            }
        }
    }
}
