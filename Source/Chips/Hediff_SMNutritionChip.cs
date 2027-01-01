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
        private string lastBlockedReasonKey;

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
            SMIceboxFoodPolicyMigration.EnsureIceboxAllowedInExistingPolicies(pool);

            Need_Food foodNeed = pawn.needs.food;
            bool inVacuum = (SMFeatureGate.Odyssey && pawn.Map.Biome != null && pawn.Map.Biome.inVacuum) ||
                SMSafeDropResolver.IsCellInVacuum(pawn.Map, pawn.Position);
            bool unconscious = pawn.health?.capacities != null &&
                !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Consciousness);
            bool comaOrDowned = pawn.Downed || unconscious || FeedPatientUtility.ShouldBeFed(pawn);
            float routinePct = pool.ChipPolicy != null
                ? pool.ChipPolicy.nutritionTriggerPct
                : SMNutritionChipLogic.DefaultRoutineTriggerFoodPct;

            SMNutritionEvalInput inp = new SMNutritionEvalInput
            {
                NowTick = now,
                LastFeedTick = lastFeedTick,
                DailyFeedsUsed = dailyFeedsUsed,
                DailyFeedCap = DailyFeedCap,
                ReadinessMode = pool.ReadinessMode,
                FoodPercentage = foodNeed.CurLevelPercentage,
                NutritionWanted = foodNeed.NutritionWanted,
                RoutineTriggerFoodPct = routinePct,
                IsComaOrDowned = comaOrDowned,
                IsInBed = pawn.InBed(),
                IsInSpaceOrVacuum = inVacuum,
                IsDrafted = pawn.Drafted
            };

            SMNutritionTriggerMode mode = SMNutritionChipLogic.EvaluateTrigger(inp);
            if (mode == SMNutritionTriggerMode.None) return;
            if (SMChipWorkCoordinator.ShouldSkipChipRoutineFeed(mode,
                SMChipWorkCoordinator.HasActiveFoodDeliveryOrEating(pawn))) return;

            // Option B hard binding: Nutrition Chip strictly requires an active powered SM_NutrientSynthesizer on the map.
            Building_SMNutrientSynthesizer synth = Building_SMNutrientSynthesizer.FindActiveSynthesizer(pawn.Map);
            if (synth == null)
            {
                lastBlockedReasonKey = "SM_ChipTipNeedSynthesizer";
                return;
            }
            SMNutritionRecipeEntry recipe = SMNutritionRegistry.ResolveMainOrDefault(pool.Nutrition.activeMainRecipeId);
            if (recipe?.OutputDef == null || !recipe.OutputDef.IsNutritionGivingIngestible) return;

            bool isBaby = SMFeatureGate.Biotech && pawn.DevelopmentalStage.Baby();
            FoodPolicy foodPolicy = !isBaby ? pawn.foodRestriction?.CurrentFoodPolicy : null;
            if (foodPolicy != null && !foodPolicy.Allows(recipe.OutputDef))
            {
                lastBlockedReasonKey = "SM_NutritionTipBlockedPolicy";
                return;
            }
            if (isBaby && recipe.OutputDef != ThingDefOf.BabyFood) return;
            if (!FoodUtility.WillEat(pawn, recipe.OutputDef, pawn, true, false))
            {
                lastBlockedReasonKey = "SM_NutritionTipBlockedPolicy";
                return;
            }

            // Prefer consuming a ready locked/stocked main meal from the void pool; otherwise synthesize fresh.
            Thing meal = TryWithdrawStockedMainMeal(pool, recipe.OutputDef, foodNeed.NutritionWanted);
            if (meal == null)
            {
                if (!synth.CanDispenseMainMealForPawn(pawn, out _))
                {
                    lastBlockedReasonKey = "SM_NutritionTipBlockedFeedstock";
                    return;
                }
                if (!synth.TryDispenseMainMealForPawn(pawn, out meal) || meal == null || meal.Destroyed)
                {
                    lastBlockedReasonKey = "SM_NutritionTipBlockedFeedstock";
                    return;
                }
            }

            if (TryInfuseSynthesizedMeal(pool, meal, foodNeed.NutritionWanted, mode, now))
            {
                lastBlockedReasonKey = null;
            }
        }

        private Thing TryWithdrawStockedMainMeal(MapComponent_StoragePool pool, ThingDef mealDef, float nutritionWanted)
        {
            if (pool == null || mealDef == null || !pool.AllowsAutoWithdraw) return null;
            List<Thing> stacks = pool.GetStacksOfDef(mealDef);
            if (stacks == null || stacks.Count == 0) return null;

            FoodPolicy foodPolicy = !(SMFeatureGate.Biotech && pawn.DevelopmentalStage.Baby())
                ? pawn.foodRestriction?.CurrentFoodPolicy
                : null;
            Thing best = null;
            int bestAvail = 0;
            for (int i = 0; i < stacks.Count; i++)
            {
                Thing s = stacks[i];
                if (s == null || s.Destroyed || !s.IngestibleNow || !pool.IsStackUsable(s, pawn)) continue;
                if (RottableUtility.GetRotStage(s) != RotStage.Fresh) continue;
                if (foodPolicy != null && !foodPolicy.Allows(s)) continue;
                if (!FoodUtility.WillEat(pawn, s, pawn, true, false) || !IsIdeoWillingToEatFood(s, s.def)) continue;
                int avail = pool.AvailableToWithdraw(s, pawn);
                if (avail <= 0) continue;
                best = s;
                bestAvail = avail;
                break;
            }
            if (best == null || bestAvail <= 0) return null;

            float singleNut = FoodUtility.GetNutrition(pawn, best, best.def);
            int take = SMNutritionChipLogic.ComputeTakeCount(singleNut, nutritionWanted, bestAvail, best.def.stackLimit);
            if (take <= 0) return null;

            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            int moved = pool.TryWithdrawToContainer(pawn, best, take, temp, out Thing withdrawn);
            if (moved <= 0 || withdrawn == null || withdrawn.Destroyed)
            {
                if (temp.Count > 0) pool.RescueAllFromTempOwner(temp, pawn.Position);
                return null;
            }
            temp.Remove(withdrawn);
            if (temp.Count > 0) pool.RescueAllFromTempOwner(temp, pawn.Position);
            return withdrawn;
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
            Thing doseFood = null;
            string defName = null;
            string label = null;
            int beforeCount = 0;
            bool ingestionStarted = false;
            bool ingestionCompleted = false;
            int consumedCount = 0;
            float nutritionGained = 0f;
            try
            {
                defName = food.def?.defName;
                label = food.LabelShortCap;
                if (!food.IngestibleNow || !IsIdeoWillingToEatFood(food, food.def)) return false;
                float singleNut = FoodUtility.GetNutrition(pawn, food, food.def);
                int doseCount = SMNutritionChipLogic.ComputeTakeCount(singleNut, nutritionWanted, food.stackCount, food.def.stackLimit);
                if (doseCount <= 0) return false;
                doseFood = food.stackCount > doseCount ? food.SplitOff(doseCount) : food;
                if (doseFood == food) temp.Remove(food);
                beforeCount = doseFood.stackCount;
                ingestionStarted = true;
                nutritionGained = doseFood.Ingested(pawn, nutritionWanted);
                ingestionCompleted = true;

                int afterCount = doseFood.Destroyed ? 0 : doseFood.stackCount;
                consumedCount = Math.Max(0, beforeCount - afterCount);
                if (!doseFood.Destroyed && doseFood.stackCount > 0)
                {
                    if (!temp.TryAdd(doseFood, false)) pool.RescueOrphan(doseFood, pawn.Position);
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
                if (ingestionStarted && !ingestionCompleted)
                {
                    // Once Ingested() started, consume the separated dose & record cooldown so throwing mod outcomes cannot be farmed.
                    if (doseFood != null && !doseFood.Destroyed) doseFood.Destroy(DestroyMode.Vanish);
                    lastFeedTick = now;
                    dailyFeedsUsed++;
                    totalFeedsAdministered++;
                    return false;
                }
                if (doseFood != null && !doseFood.Destroyed && doseFood.stackCount > 0 && !temp.Contains(doseFood))
                {
                    if (!temp.TryAdd(doseFood, false)) pool.RescueOrphan(doseFood, pawn.Position);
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
                    int trigPct = Mathf.RoundToInt((pool?.ChipPolicy != null
                        ? pool.ChipPolicy.nutritionTriggerPct
                        : SMNutritionChipLogic.DefaultRoutineTriggerFoodPct) * 100f);
                    sb.AppendLine();
                    sb.Append("SM_NutritionTipTriggerPct".Translate(trigPct));
                    if (hasSynth && !string.IsNullOrEmpty(lastBlockedReasonKey) && lastBlockedReasonKey != "SM_ChipTipNeedSynthesizer")
                    {
                        sb.AppendLine();
                        sb.Append(lastBlockedReasonKey.Translate());
                    }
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
