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

            Thing bestFood = FindBestDigestibleFood(pool, out float singleNutrition, out int avail);
            if (bestFood == null || singleNutrition <= 0f || avail <= 0) return;

            int takeCount = SMNutritionChipLogic.ComputeTakeCount(
                singleNutrition, foodNeed.NutritionWanted, avail, bestFood.def.stackLimit);
            if (takeCount <= 0) return;

            TryInfuseFood(pool, bestFood, takeCount, foodNeed.NutritionWanted, mode, now);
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

        private Thing FindBestDigestibleFood(MapComponent_StoragePool pool, out float bestNutrition, out int bestAvail)
        {
            bestNutrition = 0f;
            bestAvail = 0;
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
            if (indexed == null || indexed.Count == 0) return null;

            bool isBaby = SMFeatureGate.Biotech && pawn.DevelopmentalStage.Baby();
            bool isHemogenic = SMFeatureGate.Biotech && pawn.genes?.GetFirstGeneOfType<Gene_Hemogen>() != null;
            FoodPolicy foodPolicy = !isBaby ? pawn.foodRestriction?.CurrentFoodPolicy : null;
            Thing bestStack = null;
            float bestScore = float.NegativeInfinity;

            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                ThingDef d = kv.Key;
                if (d == null || !d.IsNutritionGivingIngestible || d.IsDrug || d.ingestible == null) continue;
                // Never feed medical HemogenPack reserves to non-hemogenic colonists.
                if (d.defName == "HemogenPack" && !isHemogenic) continue;
                List<Thing> bucket = kv.Value;
                if (bucket == null) continue;

                for (int i = 0; i < bucket.Count; i++)
                {
                    Thing s = bucket[i];
                    if (s == null || s.Destroyed || !pool.IsStackUsable(s, pawn)) continue;
                    // Independently enforce FoodPolicy even during mental states (WillEat bypasses it).
                    if (foodPolicy != null && !foodPolicy.Allows(s)) continue;
                    int avail = pool.AvailableToWithdraw(s, this);
                    if (avail <= 0) continue;

                    bool fresh = RottableUtility.GetRotStage(s) == RotStage.Fresh;
                    bool willEat = fresh && s.IngestibleNow && FoodUtility.WillEat(pawn, s, pawn, true, false)
                        && IsIdeoWillingToEatFood(s, d);
                    float nut = willEat ? FoodUtility.GetNutrition(pawn, s, d) : 0f;
                    CompFoodPoisonable fp = s.TryGetComp<CompFoodPoisonable>();

                    SMFoodCandidateFacts facts = new SMFoodCandidateFacts
                    {
                        IsCorpse = s is Corpse,
                        IsFresh = fresh,
                        IsDrug = d.IsDrug,
                        IsIngestibleNow = s.IngestibleNow,
                        WillEat = willEat,
                        HasFoodPoisoning = fp != null && fp.PoisonPercent > 0.001f,
                        IsBabyFood = SMFeatureGate.Biotech && d == ThingDefOf.BabyFood,
                        PawnIsBaby = isBaby,
                        PreferabilityRank = (int)d.ingestible.preferability,
                        SingleNutrition = nut
                    };

                    float score = SMNutritionChipLogic.ScoreFoodCandidate(facts);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestStack = s;
                        bestNutrition = nut;
                        bestAvail = avail;
                    }
                }
            }
            return bestStack;
        }

        private bool TryInfuseFood(
            MapComponent_StoragePool pool,
            Thing foodStack,
            int takeCount,
            float nutritionWanted,
            SMNutritionTriggerMode mode,
            int now)
        {
            if (pool == null || foodStack == null || foodStack.Destroyed || takeCount <= 0) return false;
            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            Thing food = null;
            string defName = null;
            string label = null;
            bool ingestionStarted = false;
            bool ingestionCompleted = false;
            int consumedCount = 0;
            float nutritionGained = 0f;
            try
            {
                int moved = pool.TryWithdrawToContainer(this, foodStack, takeCount, temp, out food);
                if (moved <= 0 || food == null || food.Destroyed || !food.IngestibleNow) return false;

                defName = food.def?.defName;
                label = food.LabelShortCap;
                int beforeCount = food.stackCount;
                temp.Remove(food);

                // Irreversible consumption boundary: once Ingested() begins, do NOT refund
                // consumed portions on exception; untouched remainder is safely returned once Ingested finishes.
                ingestionStarted = true;
                nutritionGained = food.Ingested(pawn, nutritionWanted);
                ingestionCompleted = true;

                int afterCount = food.Destroyed ? 0 : food.stackCount;
                consumedCount = Math.Max(0, beforeCount - afterCount);

                // Return any untouched remaining units in the withdrawn stack back into temp/pool
                // BEFORE post-ingestion bookkeeping so audit/mote errors can never destroy them.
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
                Bootstrap.ReportError("Hediff_SMNutritionChip.TryInfuseFood", ex);
                if (ingestionStarted && !ingestionCompleted)
                {
                    lastFeedTick = now;
                    dailyFeedsUsed++;
                    totalFeedsAdministered++;
                    if (food != null && !food.Destroyed) food.Destroy(DestroyMode.Vanish);
                    return false;
                }
                if (!ingestionStarted && food != null && !food.Destroyed && food.stackCount > 0 && !temp.Contains(food))
                {
                    if (!temp.TryAdd(food, false)) pool.RescueOrphan(food, pawn.Position);
                }
                if (!ingestionCompleted) return false;
            }
            finally
            {
                if (temp.Count > 0)
                {
                    for (int i = temp.Count - 1; i >= 0; i--)
                    {
                        Thing r = temp[i];
                        if (r != null && !r.Destroyed) pool.TryStoreFromOwner(temp, r, r.stackCount);
                    }
                    if (temp.Count > 0) pool.RescueAllFromTempOwner(temp, pawn.Position);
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
