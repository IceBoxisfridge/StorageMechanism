using System;
using RimWorld;

namespace StorageMechanism
{
    public enum SMNutritionTriggerMode
    {
        None = 0,
        ComaOrUnconscious = 1,
        BedRest = 2,
        SpaceOrVacuum = 3,
        UrgentStarvation = 4
    }

    public struct SMNutritionEvalInput
    {
        public int NowTick;
        public int LastFeedTick;
        public int DailyFeedsUsed;
        public int DailyFeedCap;
        public SMReadinessMode ReadinessMode;
        public float FoodPercentage;
        public float NutritionWanted;
        public bool IsComaOrDowned;
        public bool IsInBed;
        public bool IsInSpaceOrVacuum;
        public bool IsDrafted;
    }

    public struct SMFoodCandidateFacts
    {
        public bool IsCorpse;
        public bool IsFresh;
        public bool IsDrug;
        public bool IsIngestibleNow;
        public bool WillEat;
        public bool HasFoodPoisoning;
        public bool IsBabyFood;
        public bool PawnIsBaby;
        public int PreferabilityRank;
        public float SingleNutrition;
    }

    // Pure, headless-testable logic for S23 Nutrition Life-Support Chip:
    // - Drives direct IV/micro-infusion feeding for coma/unconscious, bedrest, space/vacuum work,
    //   and urgent starvation using absolute TicksGame deltas.
    // - Strictly scores digestible, policy-compliant, fresh foods (never corpses, drugs, or rotten food).
    public static class SMNutritionChipLogic
    {
        public const int EvalIntervalTicks = 600;                 // 10s absolute TicksGame
        public const int NormalFeedCooldownTicks = 2500;          // 1 game hour
        public const int UrgentFeedCooldownTicks = 900;           // 15s when starving
        public const int DefaultDailyFeedCap = 12;
        public const int MaxUnitsPerFeed = 10;

        public const float ContextTriggerFoodPct = 0.35f;         // Coma / BedRest / Space
        public const float UrgentStarvationFoodPct = 0.15f;       // Any state emergency
        public const float CriticalStarvationBypassCap = 0.10f;   // Bypasses daily cap when starving
        public const float MinNutritionWanted = 0.05f;

        public static bool CanRunInReadiness(SMReadinessMode mode)
        {
            // Nutrition life-support stays active in Normal and CombatDefense; paused in EmergencySilent.
            return SMReadinessLogic.AllowsAmmoAndCombatMed(mode);
        }

        public static SMNutritionTriggerMode EvaluateTrigger(SMNutritionEvalInput inp)
        {
            if (!CanRunInReadiness(inp.ReadinessMode)) return SMNutritionTriggerMode.None;
            if (float.IsNaN(inp.FoodPercentage) || float.IsInfinity(inp.FoodPercentage) ||
                float.IsNaN(inp.NutritionWanted) || float.IsInfinity(inp.NutritionWanted))
            {
                return SMNutritionTriggerMode.None;
            }
            if (inp.NutritionWanted < MinNutritionWanted) return SMNutritionTriggerMode.None;

            int cap = SMAutonomicChipLogic.ClampDailyCap(inp.DailyFeedCap > 0 ? inp.DailyFeedCap : DefaultDailyFeedCap);
            bool urgent = inp.FoodPercentage <= UrgentStarvationFoodPct;
            bool critical = inp.FoodPercentage <= CriticalStarvationBypassCap;
            if (inp.DailyFeedsUsed >= cap && !critical) return SMNutritionTriggerMode.None;

            int cd = urgent ? UrgentFeedCooldownTicks : NormalFeedCooldownTicks;
            if (!SMAutonomicChipLogic.IsCooldownReady(inp.NowTick, inp.LastFeedTick, cd))
            {
                return SMNutritionTriggerMode.None;
            }

            if (inp.IsComaOrDowned && inp.FoodPercentage <= ContextTriggerFoodPct)
            {
                return SMNutritionTriggerMode.ComaOrUnconscious;
            }
            if (inp.IsInSpaceOrVacuum && inp.FoodPercentage <= ContextTriggerFoodPct)
            {
                return SMNutritionTriggerMode.SpaceOrVacuum;
            }
            if (inp.IsInBed && !inp.IsDrafted && inp.FoodPercentage <= ContextTriggerFoodPct)
            {
                return SMNutritionTriggerMode.BedRest;
            }
            if (urgent)
            {
                return SMNutritionTriggerMode.UrgentStarvation;
            }
            return SMNutritionTriggerMode.None;
        }

        public static float ScoreFoodCandidate(SMFoodCandidateFacts f)
        {
            if (f.IsCorpse || !f.IsFresh || f.IsDrug || !f.IsIngestibleNow || !f.WillEat)
            {
                return float.NegativeInfinity;
            }
            if (float.IsNaN(f.SingleNutrition) || float.IsInfinity(f.SingleNutrition) || f.SingleNutrition <= 0f)
            {
                return float.NegativeInfinity;
            }
            if (f.PreferabilityRank <= (int)FoodPreferability.NeverForNutrition)
            {
                return float.NegativeInfinity;
            }
            float score = f.PreferabilityRank * 100f + Math.Min(2f, f.SingleNutrition) * 10f;
            if (f.PawnIsBaby && f.IsBabyFood) score += 500f;
            if (f.HasFoodPoisoning) score -= 400f;
            return score;
        }

        public static int ComputeTakeCount(float singleNutrition, float nutritionWanted, int available, int stackLimit)
        {
            if (available <= 0 || stackLimit <= 0) return 0;
            if (float.IsNaN(singleNutrition) || float.IsInfinity(singleNutrition) || singleNutrition <= 0f) return 0;
            if (float.IsNaN(nutritionWanted) || float.IsInfinity(nutritionWanted) || nutritionWanted <= 0f) return 0;

            int want = Math.Max(1, (int)Math.Ceiling(nutritionWanted / singleNutrition));
            int cap = Math.Min(available, Math.Min(stackLimit, MaxUnitsPerFeed));
            return Math.Min(want, cap);
        }
    }
}
