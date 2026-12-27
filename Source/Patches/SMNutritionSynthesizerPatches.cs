using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    /// <summary>
    /// Pawn walks to Building_SMNutrientSynthesizer's interaction cell, dispenses 1 fresh meal
    /// according to SMNutritionProfile (returning any multi-unit surplus to pool), and transitions into Ingest.
    /// </summary>
    public sealed class JobDriver_SMTakeSynthesizedMeal : JobDriver
    {
        private Building_SMNutrientSynthesizer Synth => job.GetTarget(TargetIndex.A).Thing as Building_SMNutrientSynthesizer;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
            => Synth != null && pawn.Reserve(Synth, job, 1, -1, null, errorOnFailed);

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOnForbidden(TargetIndex.A);
            this.FailOn(() => Synth == null || !Synth.IsOperational);

            yield return Toils_Goto.GotoCell(TargetIndex.A, PathEndMode.InteractionCell);

            Toil dispense = ToilMaker.MakeToil("DispenseSynthesizedMeal");
            dispense.initAction = delegate
            {
                Building_SMNutrientSynthesizer synth = Synth;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn?.Map);
                if (synth == null || !synth.IsOperational || pawn.carryTracker == null || pool == null)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                // Re-validate current active main recipe & dietary policy right before withdrawing feedstock.
                if (!synth.CanDispenseMainMealForPawn(pawn, out SMNutritionRecipeEntry rec) || rec?.OutputDef == null)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                FoodPolicy policy = pawn.foodRestriction?.CurrentFoodPolicy;
                if ((policy != null && !policy.Allows(rec.OutputDef)) || !pawn.WillEat(rec.OutputDef, pawn, careIfNotAcceptableForTitle: true))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (!synth.TryDispenseMainMealForPawn(pawn, out Thing meal) || meal == null || meal.Destroyed)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }

                // For multi-unit recipes (e.g. Pemmican x16), split exact ingest count and store surplus back into void pool.
                float singleNut = FoodUtility.GetNutrition(pawn, meal, meal.def);
                int wantCount = singleNut > 0f
                    ? Math.Min(meal.stackCount, Math.Max(1, FoodUtility.WillIngestStackCountOf(pawn, meal.def, singleNut)))
                    : 1;
                Thing eatMeal = meal;
                IntVec3 cell = synth.InteractionCell.InBounds(pawn.Map) ? synth.InteractionCell : pawn.Position;
                if (meal.stackCount > wantCount)
                {
                    eatMeal = meal.SplitOff(wantCount);
                    ThingOwner<Thing> surplus = new ThingOwner<Thing>(pool, false, LookMode.Deep);
                    if (surplus.TryAdd(meal, false))
                    {
                        if (pool.AllowsHopperContactAbsorb && pool.AllowsIntake(meal) && pool.ComputeAcceptableCount(meal) >= meal.stackCount)
                            pool.TryStoreFromOwner(surplus, meal, meal.stackCount);
                        if (surplus.Count > 0)
                            surplus.TryDropAll(cell, pawn.Map, ThingPlaceMode.Near, (t, _) => pool.GrantReabsorbLease(t, 2400));
                        if (surplus.Count > 0) pool.RescueAllFromTempOwner(surplus, cell);
                    }
                    else
                    {
                        pool.TryRescueOrphan(meal, cell);
                    }
                }

                Thing targetFood = eatMeal;
                int eatCount = Math.Max(1, eatMeal.stackCount);
                if (!pawn.carryTracker.TryStartCarry(eatMeal))
                {
                    if (!GenPlace.TryPlaceThing(eatMeal, cell, pawn.Map, ThingPlaceMode.Near, out Thing placed) ||
                        placed == null || placed.Destroyed)
                    {
                        pool.TryRescueOrphan(eatMeal, cell);
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    pool.GrantReabsorbLease(placed, 2400);
                    targetFood = placed;
                    eatCount = Math.Min(eatCount, placed.stackCount);
                }

                Job eatJob = JobMaker.MakeJob(JobDefOf.Ingest, targetFood);
                eatJob.count = Math.Max(1, eatCount);
                pawn.jobs.StartJob(eatJob, JobCondition.Succeeded, null, resumeCurJobAfterwards: false, cancelBusyStances: false);
            };
            dispense.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return dispense;
        }
    }

    /// <summary>
    /// Allows hungry free humanlike colonists to autonomously pick a reachable 1x1 Building_SMNutrientSynthesizer
    /// when no equal-or-better ready meal was found (or when JobGiver_GetFood returned null).
    /// </summary>
    [HarmonyPatch(typeof(JobGiver_GetFood), "TryGiveJob")]
    internal static class Patch_GetFoodFromSynthesizer
    {
        private static void Postfix(Pawn pawn, ref Job __result)
        {
            try
            {
                if (pawn == null || !pawn.Spawned || pawn.Map == null || pawn.Drafted || pawn.IsPrisoner) return;
                if (pawn.Faction != Faction.OfPlayer || pawn.RaceProps == null || !pawn.RaceProps.Humanlike) return;
                if (SMJobDefOf.SM_TakeSynthesizedMeal == null || pawn.needs?.food == null) return;
                if (pawn.needs.food.CurLevelPercentage > pawn.needs.food.PercentageThreshHungry) return;
                if (pawn.health?.capacities?.CapableOf(PawnCapacityDefOf.Manipulation) != true) return;
                if (SMFeatureGate.Biotech && pawn.DevelopmentalStage.Baby()) return;

                Building_SMNutrientSynthesizer synth = FindBestReachableSynthesizer(pawn, out SMNutritionRecipeEntry recipe);
                if (synth == null || recipe?.OutputDef?.ingestible == null) return;

                FoodPreferability synthPref = recipe.OutputDef.ingestible.preferability;
                if (__result != null)
                {
                    if (__result.def != JobDefOf.Ingest) return;
                    Thing existingTarget = __result.targetA.Thing;
                    ThingDef existingDef = existingTarget != null ? FoodUtility.GetFinalIngestibleDef(existingTarget) : null;
                    FoodPreferability curPref = existingDef?.ingestible != null ? existingDef.ingestible.preferability : FoodPreferability.Undefined;
                    if (curPref >= synthPref) return;
                }

                __result = JobMaker.MakeJob(SMJobDefOf.SM_TakeSynthesizedMeal, synth);
            }
            catch (Exception ex) { Bootstrap.ReportError("GetFoodFromSynthesizer", ex); }
        }

        private static Building_SMNutrientSynthesizer FindBestReachableSynthesizer(Pawn pawn, out SMNutritionRecipeEntry recipe)
        {
            recipe = null;
            ThingDef synthDef = DefDatabase<ThingDef>.GetNamedSilentFail("SM_NutrientSynthesizer");
            if (synthDef == null) return null;
            List<Thing> list = pawn.Map.listerThings?.ThingsOfDef(synthDef);
            if (list == null || list.Count == 0) return null;

            FoodPolicy policy = pawn.foodRestriction?.CurrentFoodPolicy;
            Danger maxDanger = pawn.NormalMaxDanger();
            Building_SMNutrientSynthesizer best = null;
            SMNutritionRecipeEntry bestRec = null;
            int bestDistSq = int.MaxValue;

            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is Building_SMNutrientSynthesizer s) || s.Faction != Faction.OfPlayer || !s.IsOperational) continue;
                if (s.IsForbidden(pawn) || !s.IsSociallyProper(pawn)) continue;
                if (!s.InteractionCell.InBounds(pawn.Map) || !s.InteractionCell.Standable(pawn.Map)) continue;
                if (!s.CanDispenseMainMealForPawn(pawn, out SMNutritionRecipeEntry rec) || rec?.OutputDef == null) continue;
                if (policy != null && !policy.Allows(rec.OutputDef)) continue;
                if (!pawn.WillEat(rec.OutputDef, pawn, careIfNotAcceptableForTitle: true)) continue;
                if (!pawn.CanReserveAndReach(s, PathEndMode.InteractionCell, maxDanger)) continue;

                int dist = (s.Position - pawn.Position).LengthHorizontalSquared;
                if (dist < bestDistSq) { bestDistSq = dist; best = s; bestRec = rec; }
            }

            recipe = bestRec;
            return best;
        }
    }
}
