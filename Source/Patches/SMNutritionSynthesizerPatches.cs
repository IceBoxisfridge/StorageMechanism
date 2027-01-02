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
        internal static bool ShouldDispense(bool playerForced, float foodLevel)
            => playerForced ? !float.IsNaN(foodLevel) && !float.IsInfinity(foodLevel)
                : SMChipWorkCoordinator.IsFoodStillNeeded(foodLevel);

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
                if (pawn.needs?.food == null ||
                    !ShouldDispense(job.playerForced, pawn.needs.food.CurLevelPercentage))
                {
                    EndJobWith(JobCondition.Succeeded);
                    return;
                }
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

                IntVec3 cell = synth.InteractionCell.InBounds(pawn.Map) ? synth.InteractionCell : pawn.Position;
                ThingOwner<Thing> hold = new ThingOwner<Thing>(pool, false, LookMode.Deep);
                Thing eatMeal = null;
                Thing targetFood = null;
                int eatCount = 1;
                bool handedOff = false;
                try
                {
                    if (!hold.TryAdd(meal, false))
                    {
                        pool.TryRescueOrphan(meal, cell);
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    float singleNut = FoodUtility.GetNutrition(pawn, meal, meal.def);
                    int wantCount = singleNut > 0f
                        ? Math.Min(meal.stackCount, Math.Max(1, FoodUtility.WillIngestStackCountOf(pawn, meal.def, singleNut)))
                        : 1;
                    eatMeal = meal.stackCount > wantCount ? meal.SplitOff(wantCount) : meal;
                    if (eatMeal == meal) hold.Remove(meal);
                    eatCount = Math.Max(1, eatMeal.stackCount);

                    if (hold.Count > 0)
                    {
                        Thing rem = hold[0];
                        if (rem != null && !rem.Destroyed && pool.AllowsHopperContactAbsorb && pool.AllowsIntake(rem) &&
                            pool.ComputeAcceptableCount(rem) >= rem.stackCount)
                        {
                            pool.TryStoreFromOwner(hold, rem, rem.stackCount);
                        }
                        if (hold.Count > 0)
                            hold.TryDropAll(cell, pawn.Map, ThingPlaceMode.Near, (t, _) => pool.GrantReabsorbLease(t, 2400));
                    }

                    // Prefer inventory handoff so Pawn_JobTracker.CleanupCurrentJob never drops a carried meal.
                    if (pawn.inventory?.innerContainer != null && pawn.inventory.innerContainer.TryAdd(eatMeal, false))
                    {
                        targetFood = eatMeal;
                        handedOff = true;
                    }
                    else if (GenPlace.TryPlaceThing(eatMeal, cell, pawn.Map, ThingPlaceMode.Near, out Thing placed,
                        (t, _) => pool.GrantReabsorbLease(t, 2400)) && placed != null && !placed.Destroyed)
                    {
                        targetFood = placed;
                        eatCount = Math.Min(eatCount, placed.stackCount);
                        handedOff = true;
                    }
                    else
                    {
                        pool.TryRescueOrphan(eatMeal, cell);
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Bootstrap.ReportError("JobDriver_SMTakeSynthesizedMeal", ex);
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                finally
                {
                    if (!handedOff && eatMeal != null && !eatMeal.Destroyed && !eatMeal.Spawned && eatMeal.holdingOwner == null)
                        pool.TryRescueOrphan(eatMeal, cell);
                    if (hold.Count > 0) pool.RescueAllFromTempOwner(hold, cell);
                }

                Job eatJob = JobMaker.MakeJob(JobDefOf.Ingest, targetFood);
                eatJob.count = Math.Max(1, eatCount);
                eatJob.playerForced = job.playerForced;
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
    [HarmonyPriority(Priority.Low)]
    internal static class Patch_GetFoodFromSynthesizer
    {
        private static void Postfix(Pawn pawn, ref Job __result)
        {
            try
            {
                if (pawn == null || !pawn.Spawned || pawn.Map == null || pawn.Drafted || pawn.IsPrisoner) return;
                if (pawn.Faction != Faction.OfPlayer || pawn.RaceProps == null || !pawn.RaceProps.Humanlike) return;
                if (SMJobDefOf.SM_TakeSynthesizedMeal == null || pawn.needs?.food == null) return;
                if (pawn.health?.capacities?.CapableOf(PawnCapacityDefOf.Manipulation) != true) return;
                if (SMFeatureGate.Biotech && pawn.DevelopmentalStage.Baby()) return;

                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool != null) SMIceboxFoodPolicyMigration.EnsureIceboxAllowedInExistingPolicies(pool);

                Building_SMNutrientSynthesizer synth = FindBestReachableSynthesizer(pawn, out SMNutritionRecipeEntry recipe, out bool synthInDiningRoom);
                if (synth == null || recipe?.OutputDef?.ingestible == null) return;

                ThingDef existingDef = null;
                bool existingIsVaultTake = false;
                if (__result != null)
                {
                    if (__result.def == JobDefOf.Ingest)
                    {
                        Thing existingTarget = __result.targetA.Thing;
                        existingDef = existingTarget != null ? FoodUtility.GetFinalIngestibleDef(existingTarget) : null;
                    }
                    else if (SMJobDefOf.SM_TakeFoodAndEat != null && __result.def == SMJobDefOf.SM_TakeFoodAndEat)
                    {
                        existingDef = __result.targetC.Thing?.def;
                        existingIsVaultTake = true;
                    }
                    else
                    {
                        return;
                    }
                }

                ThingDef iceboxDef = SMNutrientPasteBridge.ResolveIceboxPasteDef();
                bool prefer = SMNutritionFoodChoiceLogic.ShouldPreferSynthesizer(existingDef, recipe.OutputDef, iceboxDef);
                // If the colonist would otherwise walk to a terminal for the exact same meal while a dining-room
                // Synthesizer is ready, route them straight to the dining-room Synthesizer so they eat at the table.
                if (!prefer && existingIsVaultTake && synthInDiningRoom && existingDef == recipe.OutputDef)
                {
                    prefer = true;
                }
                if (!prefer) return;

                __result = JobMaker.MakeJob(SMJobDefOf.SM_TakeSynthesizedMeal, synth);
            }
            catch (Exception ex) { Bootstrap.ReportError("GetFoodFromSynthesizer", ex); }
        }

        private static Building_SMNutrientSynthesizer FindBestReachableSynthesizer(
            Pawn pawn, out SMNutritionRecipeEntry recipe, out bool inDiningRoom)
        {
            recipe = null;
            inDiningRoom = false;
            ThingDef synthDef = DefDatabase<ThingDef>.GetNamedSilentFail("SM_NutrientSynthesizer");
            if (synthDef == null) return null;
            List<Thing> list = pawn.Map.listerThings?.ThingsOfDef(synthDef);
            if (list == null || list.Count == 0) return null;

            FoodPolicy policy = pawn.foodRestriction?.CurrentFoodPolicy;
            Danger maxDanger = pawn.NormalMaxDanger();
            Building_SMNutrientSynthesizer best = null;
            SMNutritionRecipeEntry bestRec = null;
            bool bestDining = false;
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

                bool dining = SMDiningRoomFoodHelper.IsInDiningRoom(pawn.Map, s.InteractionCell) ||
                              SMDiningRoomFoodHelper.IsInDiningRoom(pawn.Map, s.Position);
                int dist = (s.Position - pawn.Position).LengthHorizontalSquared;
                bool better = best == null || (dining && !bestDining) || (dining == bestDining && dist < bestDistSq);
                if (better) { best = s; bestRec = rec; bestDining = dining; bestDistSq = dist; }
            }

            recipe = bestRec;
            inDiningRoom = bestDining;
            return best;
        }
    }
}
