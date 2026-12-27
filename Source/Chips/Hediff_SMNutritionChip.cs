using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // Stage III Nutrition Life-Support Chip implant (S23).
    // Automatically infuses digestible, policy-compliant nutrition directly from the local void
    // storage pool via D0 atomic transactions during coma/unconsciousness, bed rest, space/vacuum
    // operations, or urgent starvation. Driven strictly by absolute TicksGame deltas.
    public sealed class Hediff_SMNutritionChip : Hediff_Implant
    {
        private int lastEvalTick = -1;
        private int lastFeedTick = -1;
        private int dayWindowStartTick = -1;
        private int dailyFeedsUsed;
        private int dailyFeedCap = SMNutritionChipLogic.DefaultDailyFeedCap;
        private int totalFeedsAdministered;
        private string lastFoodLabel;

        public int DailyFeedsUsed => dailyFeedsUsed;
        public int DailyFeedCap => SMAutonomicChipLogic.ClampDailyCap(dailyFeedCap);
        public int TotalFeedsAdministered => totalFeedsAdministered;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref lastEvalTick, "smNutLastEvalTick", -1);
            Scribe_Values.Look(ref lastFeedTick, "smNutLastFeedTick", -1);
            Scribe_Values.Look(ref dayWindowStartTick, "smNutDayWindowStart", -1);
            Scribe_Values.Look(ref dailyFeedsUsed, "smNutDailyFeeds", 0);
            Scribe_Values.Look(ref dailyFeedCap, "smNutDailyCap", SMNutritionChipLogic.DefaultDailyFeedCap);
            Scribe_Values.Look(ref totalFeedsAdministered, "smNutTotalFeeds", 0);
            Scribe_Values.Look(ref lastFoodLabel, "smNutLastFoodLabel");
            dailyFeedCap = SMAutonomicChipLogic.ClampDailyCap(dailyFeedCap);
        }

        public override void PostTick()
        {
            base.PostTick();
            if (!IsPawnAuthorizedForNutrition(pawn)) return;

            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (!SMAutonomicChipLogic.ShouldEvaluate(now, lastEvalTick, SMNutritionChipLogic.EvalIntervalTicks)) return;
            lastEvalTick = now;

            try
            {
                EvaluateAndFeed(now);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("Hediff_SMNutritionChip.PostTick", ex);
            }
        }

        private static bool IsPawnAuthorizedForNutrition(Pawn p)
        {
            if (p == null || p.Dead || !p.Spawned || p.Map == null) return false;
            if (!p.RaceProps.Humanlike || !p.RaceProps.EatsFood || p.needs?.food == null) return false;
            return SMChipPolicyHelper.IsFeatureAllowed(p, SMChipFeature.Nutrition);
        }

        private void EvaluateAndFeed(int now)
        {
            SMAutonomicChipLogic.RefreshDailyWindow(now, ref dayWindowStartTick, ref dailyFeedsUsed);

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || pool.ActiveUnitCount <= 0) return;

            Need_Food foodNeed = pawn.needs.food;
            bool inVacuum = (SMFeatureGate.Odyssey && pawn.Map.Biome != null && pawn.Map.Biome.inVacuum) ||
                SMSafeDropResolver.IsCellInVacuum(pawn.Map, pawn.Position);
            bool unconscious = pawn.health?.capacities != null &&
                !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Consciousness);
            bool comaOrDowned = pawn.Downed || unconscious || FeedPatientUtility.ShouldBeFed(pawn);

            SMNutritionEvalInput inp = new SMNutritionEvalInput
            {
                NowTick = now,
                LastFeedTick = lastFeedTick,
                DailyFeedsUsed = dailyFeedsUsed,
                DailyFeedCap = DailyFeedCap,
                ReadinessMode = pool.ReadinessMode,
                FoodPercentage = foodNeed.CurLevelPercentage,
                NutritionWanted = foodNeed.NutritionWanted,
                IsComaOrDowned = comaOrDowned,
                IsInBed = pawn.InBed(),
                IsInSpaceOrVacuum = inVacuum,
                IsDrafted = pawn.Drafted
            };

            SMNutritionTriggerMode mode = SMNutritionChipLogic.EvaluateTrigger(inp);
            if (mode == SMNutritionTriggerMode.None) return;

            // Option B hard binding: Nutrition Chip strictly requires an active powered SM_NutrientSynthesizer on the map.
            Building_SMNutrientSynthesizer synth = Building_SMNutrientSynthesizer.FindActiveSynthesizer(pawn.Map);
            if (synth == null) return;
            if (!synth.CanDispenseMainMealForPawn(pawn, out SMNutritionRecipeEntry recipe) || recipe?.OutputDef == null) return;

            bool isBaby = SMFeatureGate.Biotech && pawn.DevelopmentalStage.Baby();
            FoodPolicy foodPolicy = !isBaby ? pawn.foodRestriction?.CurrentFoodPolicy : null;
            if (foodPolicy != null && !foodPolicy.Allows(recipe.OutputDef)) return;
            if (isBaby && recipe.OutputDef != ThingDefOf.BabyFood) return;
            if (!FoodUtility.WillEat(pawn, recipe.OutputDef, pawn, true, false)) return;

            if (!synth.TryDispenseMainMealForPawn(pawn, out Thing meal) || meal == null || meal.Destroyed) return;
            TryInfuseSynthesizedMeal(pool, meal, foodNeed.NutritionWanted, mode, now);
        }

        private bool IsIdeoWillingToEatFood(Thing food, ThingDef def)
        {
            if (!SMFeatureGate.Ideology) return true;
            if (pawn?.Ideo == null || food == null || def == null) return true;
            try
            {
                if (FoodUtility.IsHumanlikeCorpseOrHumanlikeMeatOrIngredient(food) &&
                    !new HistoryEvent(HistoryEventDefOf.AteHumanMeat, pawn.Named(HistoryEventArgsNames.Doer)).DoerWillingToDo())
                {
                    return false;
                }
                FoodKind kind = FoodUtility.GetFoodKind(food);
                if (kind == FoodKind.NonMeat &&
                    !new HistoryEvent(HistoryEventDefOf.AteNonMeat, pawn.Named(HistoryEventArgsNames.Doer)).DoerWillingToDo())
                {
                    return false;
                }
                if (kind == FoodKind.Meat &&
                    !new HistoryEvent(HistoryEventDefOf.AteMeat, pawn.Named(HistoryEventArgsNames.Doer)).DoerWillingToDo())
                {
                    return false;
                }
                HistoryEventDef insectEv = DefDatabase<HistoryEventDef>.GetNamedSilentFail("AteInsectMeatDirect");
                if (insectEv != null && FoodUtility.GetMeatSourceCategory(def) == MeatSourceCategory.Insect &&
                    !new HistoryEvent(insectEv, pawn.Named(HistoryEventArgsNames.Doer)).DoerWillingToDo())
                {
                    return false;
                }
            }
            catch
            {
                return false; // Fail-closed on ideology dietary check error.
            }
            return true;
        }

        private bool TryInfuseSynthesizedMeal(
            MapComponent_StoragePool pool,
            Thing food,
            float nutritionWanted,
            SMNutritionTriggerMode mode,
            int now)
        {
            if (pool == null || food == null || food.Destroyed) return false;
            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            if (!temp.TryAdd(food, false))
            {
                pool.RescueOrphan(food, pawn.Position);
                return false;
            }
            string defName = food.def?.defName;
            string label = food.LabelShortCap;
            int beforeCount = food.stackCount;
            bool ingestionStarted = false;
            bool ingestionCompleted = false;
            int consumedCount = 0;
            float nutritionGained = 0f;
            try
            {
                if (!food.IngestibleNow || !IsIdeoWillingToEatFood(food, food.def)) return false;
                temp.Remove(food);
                ingestionStarted = true;
                nutritionGained = food.Ingested(pawn, nutritionWanted);
                ingestionCompleted = true;

                int afterCount = food.Destroyed ? 0 : food.stackCount;
                consumedCount = Math.Max(0, beforeCount - afterCount);
                if (!food.Destroyed && food.stackCount > 0)
                {
                    if (!temp.TryAdd(food, false)) pool.RescueOrphan(food, pawn.Position);
                }

                if (nutritionGained > 0f && !pawn.Dead && pawn.needs?.food != null)
                {
                    pawn.needs.food.CurLevel += nutritionGained;
                    pawn.records?.AddTo(RecordDefOf.NutritionEaten, nutritionGained);
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("Hediff_SMNutritionChip.TryInfuseSynthesizedMeal", ex);
                if (food != null && !food.Destroyed && food.stackCount > 0 && !temp.Contains(food))
                {
                    if (!temp.TryAdd(food, false)) pool.RescueOrphan(food, pawn.Position);
                }
                if (ingestionStarted && !ingestionCompleted)
                {
                    int remain = food != null && !food.Destroyed ? food.stackCount : 0;
                    if (beforeCount - remain > 0)
                    {
                        lastFeedTick = now;
                        dailyFeedsUsed++;
                        totalFeedsAdministered++;
                    }
                    return false;
                }
                if (!ingestionCompleted) return false;
            }
            finally
            {
                if (temp.Count > 0)
                {
                    try
                    {
                        for (int i = temp.Count - 1; i >= 0; i--)
                        {
                            Thing r = temp[i];
                            if (r != null && !r.Destroyed) pool.TryStoreFromOwner(temp, r, r.stackCount);
                        }
                    }
                    catch (Exception ex) { Bootstrap.ReportError("Hediff_SMNutritionChip.ReturnRemainder", ex); }
                    finally
                    {
                        if (temp.Count > 0) pool.RescueAllFromTempOwner(temp, pawn.Position);
                    }
                }
            }

            if (consumedCount <= 0 && nutritionGained <= 0f) return false;

            lastFeedTick = now;
            lastFoodLabel = label;
            dailyFeedsUsed++;
            totalFeedsAdministered++;
            try
            {
                pool.RecordAudit(SMAuditKind.ChipNutrition, defName, Math.Max(1, consumedCount), pawn.LabelShort + ":" + mode);
                if (pawn.Map == Find.CurrentMap && !pawn.Position.Fogged(pawn.Map))
                {
                    MoteMaker.ThrowText(pawn.DrawPos, pawn.Map, "SM_NutritionFedMote".Translate(label), new Color(0.42f, 0.94f, 0.58f), 2.2f);
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("Hediff_SMNutritionChip.PostBookkeeping", ex);
            }
            return true;
        }

        public override string TipStringExtra
        {
            get
            {
                int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
                int displayWin = dayWindowStartTick;
                int displayUsed = dailyFeedsUsed;
                SMAutonomicChipLogic.RefreshDailyWindow(now, ref displayWin, ref displayUsed);

                StringBuilder sb = new StringBuilder();
                string baseTip = base.TipStringExtra;
                if (!string.IsNullOrEmpty(baseTip)) sb.AppendLine(baseTip);
                sb.Append("SM_NutritionTipDaily".Translate(displayUsed, DailyFeedCap, totalFeedsAdministered));
                if (!string.IsNullOrEmpty(lastFoodLabel))
                {
                    sb.AppendLine();
                    sb.Append("SM_NutritionTipLastFood".Translate(lastFoodLabel));
                }
                MapComponent_StoragePool pool = pawn?.Map != null ? MapComponent_StoragePool.Get(pawn.Map) : null;
                if (pawn?.Map != null)
                {
                    bool hasSynth = Building_SMNutrientSynthesizer.FindActiveSynthesizer(pawn.Map) != null;
                    sb.AppendLine();
                    sb.Append((hasSynth ? "SM_ChipTipSynthLinked" : "SM_ChipTipNeedSynthesizer").Translate());
                }
                if (pool != null && pool.ReadinessMode == SMReadinessMode.EmergencySilent)
                {
                    sb.AppendLine();
                    sb.Append("SM_ChipTipPausedSilent".Translate());
                }
                return sb.ToString().TrimEnd();
            }
        }
    }
}
