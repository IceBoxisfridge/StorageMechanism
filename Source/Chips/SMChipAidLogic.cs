using System;

namespace StorageMechanism
{
    public enum SMChipAidKind
    {
        None = 0,
        CombatHemostasis = 1,
        CombatStim = 2,
        PreventiveDiseaseTend = 3,
        PreventiveHypothermia = 4,
        PreventiveProphylaxis = 5
    }

    public struct SMChipAidEvalInput
    {
        public int NowTick;
        public SMReadinessMode ReadinessMode;
        public bool PreventiveEnabled;
        public bool CombatFirstAidEnabled;
        public bool IsDraftedOrInCombat;
        public bool CanTakeNonCritical;
        public bool IsTeetotaler;
        public int DailyDosesUsed;
        public int DailyDoseCap;
        public float OverdoseSeverity;
        public float BleedRateTotal;
        public float BleedThreshold;
        public bool HasTendableBleedingWound;
        public float PainTotal;
        public float PainThreshold;
        public bool HasUntendedDisease;
        public float HypothermiaSeverity;
        public float HypothermiaThreshold;
        public bool NeedsPenoxycyline;
        public int LastHemostasisTick;
        public int LastCombatStimTick;
        public int LastDiseaseTendTick;
        public int LastHypothermiaTick;
        public int LastProphylaxisTick;
    }

    // Pure, headless-testable decision logic for S22 Preventive Mode (infection/plague/hypothermia)
    // and Combat First-Aid Mode (hemostasis, pain relief, combat stimulants).
    public static class SMChipPreventiveAndCombatLogic
    {
        public const float DefaultBleedThreshold = 0.25f;
        public const float CriticalBleedBypassCap = 0.60f;
        public const float DefaultPainThreshold = 0.40f;
        public const float DefaultHypothermiaThreshold = 0.30f;

        public const int HemostasisCooldownTicks = 1200;       // 20s
        public const int CombatStimCooldownTicks = 7500;       // 3 game hours
        public const int DiseaseTendCooldownTicks = 2500;      // 1 game hour
        public const int HypothermiaCooldownTicks = 3600;      // 1.44 game hours
        public const int ProphylaxisCooldownTicks = 7500;      // 3 game hours

        public const int MaxWoundsTendedPerHemostasis = 3;
        public const float HypothermiaReductionPerDose = 0.15f;
        public const float HypothermiaMinRemaining = 0.05f;

        public static float ClampThreshold(float val, float min, float max, float fallback)
        {
            if (float.IsNaN(val) || float.IsInfinity(val)) return fallback;
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }

        public static float ComputeMicroTendQuality(float medPotency, bool isCombatField)
        {
            if (float.IsNaN(medPotency) || float.IsInfinity(medPotency) || medPotency <= 0f)
            {
                return isCombatField ? 0.30f : 0.25f;
            }
            float raw = medPotency * (isCombatField ? 0.45f : 0.40f);
            float minQ = isCombatField ? 0.30f : 0.25f;
            float maxQ = isCombatField ? 0.80f : 0.85f;
            if (raw < minQ) return minQ;
            if (raw > maxQ) return maxQ;
            return raw;
        }

        public static float ComputeHypothermiaAfterStabilize(float currentSeverity)
        {
            if (float.IsNaN(currentSeverity) || float.IsInfinity(currentSeverity) || currentSeverity <= HypothermiaMinRemaining)
            {
                return Math.Max(0f, currentSeverity);
            }
            return Math.Max(HypothermiaMinRemaining, currentSeverity - HypothermiaReductionPerDose);
        }

        public static bool CanRunCombatAid(SMReadinessMode mode)
        {
            return SMReadinessLogic.AllowsAmmoAndCombatMed(mode);
        }

        public static bool CanRunPreventive(SMReadinessMode mode)
        {
            return mode == SMReadinessMode.Normal;
        }

        // Priority: CombatHemostasis > CombatStim > PreventiveDiseaseTend > PreventiveHypothermia > PreventiveProphylaxis.
        public static SMChipAidKind EvaluateNextAid(SMChipAidEvalInput inp)
        {
            System.Collections.Generic.List<SMChipAidKind> list = new System.Collections.Generic.List<SMChipAidKind>(5);
            CollectEligibleAids(inp, list);
            return list.Count > 0 ? list[0] : SMChipAidKind.None;
        }

        // Collects all eligible aid actions in strict priority order so reversible stock-outs
        // on a higher-priority action fall through cleanly to lower-priority stocked actions.
        public static void CollectEligibleAids(SMChipAidEvalInput inp, System.Collections.Generic.List<SMChipAidKind> outOrder)
        {
            if (outOrder == null) return;
            outOrder.Clear();
            int cap = SMAutonomicChipLogic.ClampDailyCap(inp.DailyDoseCap > 0 ? inp.DailyDoseCap : SMAutonomicChipLogic.DefaultDailyDoseCap);
            bool underCap = inp.DailyDosesUsed < cap;

            if (inp.CombatFirstAidEnabled && CanRunCombatAid(inp.ReadinessMode) && inp.HasTendableBleedingWound)
            {
                float bleedThresh = ClampThreshold(inp.BleedThreshold, 0.05f, 2.0f, DefaultBleedThreshold);
                bool validBleed = !float.IsNaN(inp.BleedRateTotal) && !float.IsInfinity(inp.BleedRateTotal);
                bool criticalBleed = validBleed && inp.BleedRateTotal >= CriticalBleedBypassCap;
                if (validBleed && inp.BleedRateTotal >= bleedThresh && (underCap || criticalBleed) &&
                    SMAutonomicChipLogic.IsCooldownReady(inp.NowTick, inp.LastHemostasisTick, HemostasisCooldownTicks))
                {
                    outOrder.Add(SMChipAidKind.CombatHemostasis);
                }
            }

            if (inp.CombatFirstAidEnabled && CanRunCombatAid(inp.ReadinessMode) && inp.IsDraftedOrInCombat && underCap)
            {
                float painThresh = ClampThreshold(inp.PainThreshold, 0.10f, 0.90f, DefaultPainThreshold);
                bool validPain = !float.IsNaN(inp.PainTotal) && !float.IsInfinity(inp.PainTotal);
                if (validPain && inp.PainTotal >= painThresh &&
                    SMAutonomicChipLogic.IsOverdoseSafe(inp.OverdoseSeverity, 0f, false) &&
                    SMAutonomicChipLogic.IsCooldownReady(inp.NowTick, inp.LastCombatStimTick, CombatStimCooldownTicks))
                {
                    outOrder.Add(SMChipAidKind.CombatStim);
                }
            }

            if (!inp.PreventiveEnabled || !CanRunPreventive(inp.ReadinessMode) || !underCap)
            {
                return;
            }

            if (inp.HasUntendedDisease &&
                SMAutonomicChipLogic.IsCooldownReady(inp.NowTick, inp.LastDiseaseTendTick, DiseaseTendCooldownTicks))
            {
                outOrder.Add(SMChipAidKind.PreventiveDiseaseTend);
            }

            float hypoThresh = ClampThreshold(inp.HypothermiaThreshold, 0.10f, 0.85f, DefaultHypothermiaThreshold);
            if (!float.IsNaN(inp.HypothermiaSeverity) && !float.IsInfinity(inp.HypothermiaSeverity) &&
                inp.HypothermiaSeverity >= hypoThresh &&
                SMAutonomicChipLogic.IsCooldownReady(inp.NowTick, inp.LastHypothermiaTick, HypothermiaCooldownTicks))
            {
                outOrder.Add(SMChipAidKind.PreventiveHypothermia);
            }

            if (inp.CanTakeNonCritical && inp.NeedsPenoxycyline &&
                SMAutonomicChipLogic.IsCooldownReady(inp.NowTick, inp.LastProphylaxisTick, ProphylaxisCooldownTicks))
            {
                outOrder.Add(SMChipAidKind.PreventiveProphylaxis);
            }
        }
    }
}
