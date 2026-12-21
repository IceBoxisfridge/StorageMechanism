using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public enum SMChipDoseReason
    {
        None = 0,
        GeneticDependency = 1,
        Addiction = 2,
        ScheduledMaintenance = 3
    }

    public struct SMChipEvalContext
    {
        public int NowTick;
        public int LastEvalTick;
        public int DayWindowStartTick;
        public int DailyDosesUsed;
        public int DailyDoseCap;
        public float OverdoseSeverity;
        public bool IsTeetotaler;
        public bool IsDrafted;
        public SMReadinessMode ReadinessMode;
    }

    public struct SMChipDrugCandidate
    {
        public string DefName;
        public SMChipDoseReason Reason;
        public bool IsLifeCritical; // Genetic dependency or Luciferium
        public bool PolicyAllowsAddiction;
        public bool PolicyAllowsScheduled;
        public float ProjectedOverdoseDelta;
        public int LastDoseTick;
        public int MinCooldownTicks;
    }

    // Pure, headless-testable logic for S21 Autonomic Life-Support Chip:
    // - Driven strictly by absolute TicksGame deltas (immune to Slower Pawn Tick Rate mods)
    // - Enforces daily dose cap, per-drug cooldown, overdose safety ceiling, and rehab respect
    // - Separates life-critical genetic dependency / Luciferium from addiction & scheduled maintenance
    public static class SMAutonomicChipLogic
    {
        public const int EvalIntervalTicks = 600;                 // 10s in TicksGame
        public const int TicksPerDay = 60000;                     // GenDate.TicksPerDay
        public const int DefaultDailyDoseCap = 6;
        public const int MinDailyDoseCap = 1;
        public const int MaxDailyDoseCap = 24;

        public const int DefaultDrugCooldownTicks = 7500;         // 3 game hours
        public const int CriticalDrugCooldownTicks = 2500;        // 1 game hour

        public const float AddictionTriggerLevel = 0.35f;         // Need_Chemical <= 35%
        public const float DependencyTriggerSeverity = 0.50f;     // Hediff_ChemicalDependency >= 50%
        public const float OverdoseSoftBlockSeverity = 0.45f;     // blocks non-critical doses
        public const float OverdoseSoftProjectedMax = 0.70f;      // projected ceiling for non-critical
        public const float OverdoseHardBlockSeverity = 0.75f;     // blocks ALL doses (never kill pawn)
        public const float OverdoseHardProjectedMax = 0.90f;      // strictly below lethal 1.00f
        public const float JellyJoyTriggerLevel = 0.45f;          // InsectJelly joy maintenance

        // Well-known maintenance drug defNames (Ambrosia, Luciferium/GoJuice/WakeUp/Yayo/Flake, Beer, InsectJelly, PsychiteTea).
        private static readonly HashSet<string> KnownMaintenanceDefs = new HashSet<string>(StringComparer.Ordinal)
        {
            "Ambrosia",
            "Luciferium",
            "GoJuice",
            "WakeUp",
            "Yayo",
            "Flake",
            "Beer",
            "InsectJelly",
            "PsychiteTea",
            "SmokeleafJoint"
        };

        public static bool IsKnownMaintenanceDef(string defName)
        {
            return !string.IsNullOrEmpty(defName) && KnownMaintenanceDefs.Contains(defName);
        }

        public static int ClampDailyCap(int cap)
        {
            if (cap < MinDailyDoseCap) return MinDailyDoseCap;
            if (cap > MaxDailyDoseCap) return MaxDailyDoseCap;
            return cap;
        }

        // Absolute TicksGame interval check (works identically under tick-throttling mods).
        public static bool ShouldEvaluate(int nowTick, int lastEvalTick, int intervalTicks = EvalIntervalTicks)
        {
            if (intervalTicks <= 0) return true;
            if (lastEvalTick < 0 || nowTick < lastEvalTick) return true;
            return (nowTick - lastEvalTick) >= intervalTicks;
        }

        public static void RefreshDailyWindow(int nowTick, ref int windowStartTick, ref int dailyDosesUsed)
        {
            if (windowStartTick < 0 || nowTick < windowStartTick || (nowTick - windowStartTick) >= TicksPerDay)
            {
                windowStartTick = nowTick;
                dailyDosesUsed = 0;
            }
            if (dailyDosesUsed < 0) dailyDosesUsed = 0;
        }

        public static bool IsReadinessAllowed(SMReadinessMode mode, bool isLifeCritical)
        {
            if (isLifeCritical)
            {
                // Life-critical dependencies & Luciferium stay active in Normal and CombatDefense;
                // only EmergencySilent pauses all automated pool withdrawals.
                return SMReadinessLogic.AllowsAmmoAndCombatMed(mode);
            }
            return mode == SMReadinessMode.Normal;
        }

        public static bool IsOverdoseSafe(float overdoseSeverity, float projectedDelta, bool isLifeCritical)
        {
            if (float.IsNaN(overdoseSeverity) || float.IsInfinity(overdoseSeverity) ||
                float.IsNaN(projectedDelta) || float.IsInfinity(projectedDelta))
            {
                return false;
            }
            float cur = Math.Max(0f, overdoseSeverity);
            float delta = Math.Max(0f, projectedDelta);
            float projected = cur + delta;
            float curLimit = isLifeCritical ? OverdoseHardBlockSeverity : OverdoseSoftBlockSeverity;
            float projLimit = isLifeCritical ? OverdoseHardProjectedMax : OverdoseSoftProjectedMax;
            return cur < curLimit && projected < projLimit;
        }

        public static bool IsCooldownReady(int nowTick, int lastDoseTick, int minCooldownTicks)
        {
            if (lastDoseTick < 0 || nowTick < lastDoseTick) return true;
            int cd = Math.Max(0, minCooldownTicks);
            return (nowTick - lastDoseTick) >= cd;
        }

        public static bool CanAdministerCandidate(SMChipEvalContext ctx, SMChipDrugCandidate cand)
        {
            if (cand.Reason == SMChipDoseReason.None || string.IsNullOrEmpty(cand.DefName)) return false;
            if (!IsReadinessAllowed(ctx.ReadinessMode, cand.IsLifeCritical)) return false;
            if (!IsOverdoseSafe(ctx.OverdoseSeverity, cand.ProjectedOverdoseDelta, cand.IsLifeCritical)) return false;

            int cap = ClampDailyCap(ctx.DailyDoseCap > 0 ? ctx.DailyDoseCap : DefaultDailyDoseCap);
            if (!cand.IsLifeCritical && ctx.DailyDosesUsed >= cap) return false;

            int minCd = cand.MinCooldownTicks > 0
                ? cand.MinCooldownTicks
                : (cand.IsLifeCritical ? CriticalDrugCooldownTicks : DefaultDrugCooldownTicks);
            if (!IsCooldownReady(ctx.NowTick, cand.LastDoseTick, minCd)) return false;

            switch (cand.Reason)
            {
                case SMChipDoseReason.GeneticDependency:
                    return true;
                case SMChipDoseReason.Addiction:
                    // Respect intentional rehab: if player disabled allowedForAddiction in DrugPolicy,
                    // only Luciferium (fatal withdrawal) bypasses it.
                    return cand.IsLifeCritical || cand.PolicyAllowsAddiction;
                case SMChipDoseReason.ScheduledMaintenance:
                    if (ctx.IsTeetotaler || ctx.IsDrafted) return false;
                    return cand.PolicyAllowsScheduled;
                default:
                    return false;
            }
        }

        // Priority: GeneticDependency (1) > Addiction (2) > ScheduledMaintenance (3),
        // tie-breaking by lower ProjectedOverdoseDelta (e.g. PsychiteTea preferred over Flake).
        public static int SelectBestCandidateIndex(SMChipEvalContext ctx, IReadOnlyList<SMChipDrugCandidate> candidates)
        {
            if (candidates == null || candidates.Count == 0) return -1;
            int bestIdx = -1;
            int bestPriority = int.MaxValue;
            float bestOverdoseDelta = float.PositiveInfinity;
            for (int i = 0; i < candidates.Count; i++)
            {
                SMChipDrugCandidate c = candidates[i];
                if (!CanAdministerCandidate(ctx, c)) continue;
                int prio = (int)c.Reason;
                if (c.IsLifeCritical && prio > 1) prio = 1;
                float odDelta = float.IsNaN(c.ProjectedOverdoseDelta) || float.IsInfinity(c.ProjectedOverdoseDelta)
                    ? float.PositiveInfinity
                    : Math.Max(0f, c.ProjectedOverdoseDelta);
                if (prio < bestPriority || (prio == bestPriority && odDelta < bestOverdoseDelta))
                {
                    bestPriority = prio;
                    bestOverdoseDelta = odDelta;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }
    }
}
