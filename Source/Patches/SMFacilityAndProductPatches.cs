using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace StorageMechanism
{
    // 1. Workbench finished product direct-to-vault deposit (when enabled in settings or pawn wears Stage IV Direct-Link Chip).
    [HarmonyPatch(typeof(Toils_Recipe), "FinishRecipeAndStartStoringProduct")]
    internal static class Patch_DirectWorkbenchProductDeposit
    {
        private static void Postfix(TargetIndex productIndex, ref Toil __result)
        {
            if (__result == null || __result.initAction == null) return;
            Toil toil = __result;
            Action origInit = toil.initAction;
            toil.initAction = delegate
            {
                origInit();
                try
                {
                    Pawn actor = toil.actor;
                    Job curJob = actor?.CurJob;
                    if (actor == null || !actor.Spawned || actor.Map == null || curJob == null) return;
                    bool settingOn = StorageMechanismMod.Settings != null && StorageMechanismMod.Settings.directProductDeposit;
                    if (!settingOn && !SMDirectLinkHelper.HasActiveDirectLinkChip(actor)) return;
                    if (curJob.bill != null && curJob.bill.GetStoreMode() == BillStoreModeDefOf.DropOnFloor) return;

                    MapComponent_StoragePool pool = MapComponent_StoragePool.Get(actor.Map);
                    if (pool == null || !pool.AllowsHopperContactAbsorb || pool.ActiveUnitCount <= 0) return;

                    Thing product = productIndex != TargetIndex.None ? curJob.GetTarget(productIndex).Thing : null;
                    if (product == null || product.Destroyed) product = actor.carryTracker?.CarriedThing;
                    if (product == null || product.Destroyed || product.stackCount <= 0 || !pool.AllowsIntake(product)) return;
                    if (pool.ComputeAcceptableCount(product) < product.stackCount) return;

                    int stored = 0;
                    if (actor.carryTracker != null && actor.carryTracker.CarriedThing == product)
                        stored = pool.TryStoreFromOwner(actor.carryTracker.innerContainer, product, product.stackCount);
                    else if (product.Spawned && product.Map == actor.Map)
                        stored = pool.TryStoreSpawned(product);

                    if (stored > 0 && (product.Destroyed || !product.Spawned))
                    {
                        actor.jobs.EndCurrentJob(JobCondition.Succeeded);
                    }
                }
                catch (Exception ex) { Bootstrap.ReportError("DirectWorkbenchProductDeposit", ex); }
            };
        }
    }

    // 2. Vanilla Nutrient Paste Dispenser vault integration when adjacent to any active SM terminal or hopper.
    internal static class SMNutrientPasteBridge
    {
        public static bool HasAdjacentVaultLink(Building_NutrientPasteDispenser disp, out MapComponent_StoragePool pool)
        {
            pool = null;
            if (disp == null || !disp.Spawned || disp.Map == null) return false;
            pool = MapComponent_StoragePool.Get(disp.Map);
            if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return false;
            List<IntVec3> adj = disp.AdjCellsCardinalInBounds;
            for (int i = 0; i < adj.Count; i++)
            {
                List<Thing> things = adj[i].GetThingList(disp.Map);
                for (int j = 0; j < things.Count; j++)
                {
                    Thing t = things[j];
                    ISMTerminal term = SMTerminalResolver.Resolve(t);
                    if (term != null && term.IsActive) return true;
                    if (t is Building_SMHopper h && h.IsActive) return true;
                }
            }
            return false;
        }

        public static bool HasEnoughPoolFeedstock(Building_NutrientPasteDispenser disp, MapComponent_StoragePool pool)
        {
            float needed = disp.def.building.nutritionCostPerDispense - 0.0001f;
            float found = 0f;
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in pool.GetIndexedStacks())
            {
                if (kv.Key == null || !Building_NutrientPasteDispenser.IsAcceptableFeedstock(kv.Key)) continue;
                List<Thing> list = kv.Value;
                for (int i = 0; i < list.Count; i++)
                {
                    Thing s = list[i];
                    if (s == null || s.Destroyed || !pool.IsStackUsable(s, null) || RottableUtility.GetRotStage(s) != RotStage.Fresh) continue;
                    int avail = pool.AvailableToWithdraw(s, null);
                    if (avail <= 0) continue;
                    found += avail * s.GetStatValue(StatDefOf.Nutrition);
                    if (found >= needed) return true;
                }
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(Building_NutrientPasteDispenser), "HasEnoughFeedstockInHoppers")]
    internal static class Patch_NutrientPasteHasFeedstock
    {
        private static void Postfix(Building_NutrientPasteDispenser __instance, ref bool __result)
        {
            if (__result) return;
            try
            {
                if (SMNutrientPasteBridge.HasAdjacentVaultLink(__instance, out MapComponent_StoragePool pool) &&
                    SMNutrientPasteBridge.HasEnoughPoolFeedstock(__instance, pool))
                {
                    __result = true;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("NutrientPasteHasFeedstock", ex); }
        }
    }

    [HarmonyPatch(typeof(Building_NutrientPasteDispenser), "TryDispenseFood")]
    internal static class Patch_NutrientPasteDispense
    {
        private static bool Prefix(Building_NutrientPasteDispenser __instance, ref Thing __result)
        {
            if (__instance == null || !__instance.CanDispenseNow) return true;
            if (__instance.FindFeedInAnyHopper() != null) return true;
            if (!SMNutrientPasteBridge.HasAdjacentVaultLink(__instance, out MapComponent_StoragePool pool)) return true;

            float needed = __instance.def.building.nutritionCostPerDispense - 0.0001f;
            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            List<ThingDef> ingredients = new List<ThingDef>(4);
            bool committed = false;
            try
            {
                foreach (KeyValuePair<ThingDef, List<Thing>> kv in pool.GetIndexedStacks())
                {
                    if (needed <= 0f) break;
                    if (kv.Key == null || !Building_NutrientPasteDispenser.IsAcceptableFeedstock(kv.Key)) continue;
                    List<Thing> snap = new List<Thing>(kv.Value);
                    for (int i = 0; i < snap.Count && needed > 0f; i++)
                    {
                        Thing s = snap[i];
                        if (s == null || s.Destroyed || !pool.IsStackUsable(s, null) || RottableUtility.GetRotStage(s) != RotStage.Fresh) continue;
                        int avail = pool.AvailableToWithdraw(s, null);
                        float nut = s.GetStatValue(StatDefOf.Nutrition);
                        if (avail <= 0 || nut <= 0f) continue;
                        int want = Math.Min(avail, Mathf.CeilToInt(needed / nut));
                        if (want <= 0) continue;
                        int moved = pool.TryWithdrawToContainer(__instance, s, want, temp, out _);
                        if (moved > 0)
                        {
                            needed -= moved * nut;
                            if (!ingredients.Contains(s.def)) ingredients.Add(s.def);
                        }
                    }
                }
                if (needed > 0f) return false;
                Thing meal = ThingMaker.MakeThing(ThingDefOf.MealNutrientPaste);
                if (meal == null) return false;
                CompIngredients compIng = meal.TryGetComp<CompIngredients>();
                if (compIng != null)
                {
                    for (int i = 0; i < ingredients.Count; i++) compIng.RegisterIngredient(ingredients[i]);
                }

                // Consume feedstock only after the meal is completely constructed.
                temp.ClearAndDestroyContents(DestroyMode.Vanish);
                committed = true;
                __instance.def.building.soundDispense?.PlayOneShot(new TargetInfo(__instance.Position, __instance.Map));
                __result = meal;
                return false;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("NutrientPasteDispense", ex);
                return false;
            }
            finally
            {
                if (!committed && temp.Count > 0)
                {
                    for (int i = temp.Count - 1; i >= 0; i--)
                    {
                        Thing r = temp[i];
                        if (r != null && !r.Destroyed) pool.TryStoreFromOwner(temp, r, r.stackCount);
                    }
                    if (temp.Count > 0) pool.RescueAllFromTempOwner(temp, __instance.Position);
                }
            }
        }
    }

    // 3. Biotech Growth Vat, Biotech Hemogen & Ideology Biosculpter Pod vault integration.
    internal static class SMFacilityNutritionHelper
    {
        public static bool TryPlanNutrition(Pawn pawn, Thing facility, float needed, ThingFilter allowedFilter, bool forced,
            out ISMTerminal term, out Thing stack, out int take)
        {
            term = null; stack = null; take = 0;
            if (pawn == null || facility == null || needed <= 0f || pawn.Faction != Faction.OfPlayer ||
                pawn.Map == null || pawn.carryTracker == null) return false;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.AllowsAutoWithdraw) return false;
            Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
            if (!pawn.CanReserveAndReach(facility, PathEndMode.Touch, maxDanger, 1, -1, null, forced)) return false;

            if (!pool.TryFindBestStack(
                pawn,
                def => def.IsNutritionGivingIngestible && !def.IsDrug && (allowedFilter == null || allowedFilter.Allows(def)),
                s =>
                {
                    if (s is Corpse || !s.IngestibleNow || RottableUtility.GetRotStage(s) != RotStage.Fresh) return float.NegativeInfinity;
                    if (allowedFilter != null && !allowedFilter.Allows(s)) return float.NegativeInfinity;
                    float nut = s.GetStatValue(StatDefOf.Nutrition);
                    return nut > 0f ? nut : float.NegativeInfinity;
                },
                out term, out stack, out int avail, maxDanger))
            {
                return false;
            }
            float singleNut = stack.GetStatValue(StatDefOf.Nutrition);
            int want = singleNut > 0f ? Math.Max(1, Mathf.CeilToInt(needed / singleNut)) : 1;
            int maxCarry = pawn.carryTracker.AvailableStackSpace(stack.def);
            take = Math.Min(want, Math.Min(avail, maxCarry));
            return take > 0;
        }
    }

    [HarmonyPatch(typeof(WorkGiver_HaulToGrowthVat), "HasJobOnThing")]
    internal static class Patch_GrowthVatHasJob
    {
        private static bool Prepare() => SMFeatureGate.Biotech;
        private static void Postfix(Pawn pawn, Thing t, bool forced, ref bool __result)
        {
            if (__result || !(t is Building_GrowthVat vat) || vat.NutritionNeeded <= 0f) return;
            if (SMFacilityNutritionHelper.TryPlanNutrition(pawn, vat, vat.NutritionNeeded, null, forced, out _, out _, out _))
            {
                JobFailReason.Clear();
                __result = true;
            }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_HaulToGrowthVat), "JobOnThing")]
    internal static class Patch_GrowthVatJob
    {
        private static bool Prepare() => SMFeatureGate.Biotech;
        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result != null || !(t is Building_GrowthVat vat) || vat.NutritionNeeded <= 0f ||
                SMJobDefOf.SM_DeliverFacilityNutritionFromPool == null) return;
            if (SMFacilityNutritionHelper.TryPlanNutrition(pawn, vat, vat.NutritionNeeded, null, forced,
                out ISMTerminal term, out Thing stack, out int take))
            {
                Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverFacilityNutritionFromPool, term.AsBuilding, vat, stack);
                job.count = take;
                JobFailReason.Clear();
                __result = job;
            }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_HaulToBiosculpterPod), "HasJobOnThing")]
    internal static class Patch_BiosculpterHasJob
    {
        private static bool Prepare() => SMFeatureGate.Ideology;
        private static void Postfix(Pawn pawn, Thing t, bool forced, ref bool __result)
        {
            if (__result) return;
            CompBiosculpterPod pod = t?.TryGetComp<CompBiosculpterPod>();
            if (pod == null || !pod.autoLoadNutrition || pod.RequiredNutritionRemaining <= 0f) return;
            if (SMFacilityNutritionHelper.TryPlanNutrition(pawn, t, pod.RequiredNutritionRemaining,
                pod.GetStoreSettings()?.filter, forced, out _, out _, out _))
            {
                JobFailReason.Clear();
                __result = true;
            }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_HaulToBiosculpterPod), "JobOnThing")]
    internal static class Patch_BiosculpterJob
    {
        private static bool Prepare() => SMFeatureGate.Ideology;
        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result != null || SMJobDefOf.SM_DeliverFacilityNutritionFromPool == null) return;
            CompBiosculpterPod pod = t?.TryGetComp<CompBiosculpterPod>();
            if (pod == null || !pod.autoLoadNutrition || pod.RequiredNutritionRemaining <= 0f) return;
            if (SMFacilityNutritionHelper.TryPlanNutrition(pawn, t, pod.RequiredNutritionRemaining,
                pod.GetStoreSettings()?.filter, forced, out ISMTerminal term, out Thing stack, out int take))
            {
                Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverFacilityNutritionFromPool, term.AsBuilding, t, stack);
                job.count = take;
                JobFailReason.Clear();
                __result = job;
            }
        }
    }

    [HarmonyPatch(typeof(JobGiver_GetHemogen), "TryGiveJob")]
    internal static class Patch_GetHemogenFromPool
    {
        private static bool Prepare() => SMFeatureGate.Biotech;
        private static void Postfix(Pawn pawn, ref Job __result)
        {
            if (__result != null || pawn == null || SMJobDefOf.SM_TakeDrugFromPool == null) return;
            try
            {
                if (pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.Drafted || pawn.inventory == null) return;
                Gene_Hemogen gene = pawn.genes?.GetFirstGeneOfType<Gene_Hemogen>();
                if (gene == null || !gene.ShouldConsumeHemogenNow() || !gene.hemogenPacksAllowed) return;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw) return;
                if (pool.TryFindStackOfDef(pawn, ThingDefOf.HemogenPack, out ISMTerminal term, out Thing stack, out int avail) && avail >= 1)
                {
                    Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeDrugFromPool, term.AsBuilding, LocalTargetInfo.Invalid, stack);
                    job.count = 1;
                    __result = job;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("GetHemogenFromPool", ex); }
        }
    }
}
