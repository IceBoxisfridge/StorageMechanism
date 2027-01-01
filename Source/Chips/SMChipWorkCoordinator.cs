using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public static class SMChipWorkCoordinator
    {
        public const float FoodStillNeededMaxPct = 0.85f;
        public const float JoyDrugStillNeededMaxPct = 0.85f;
        public const int RecentChipDrugGuardTicks = 600;

        public static bool IsFoodStillNeeded(float foodPct)
            => !float.IsNaN(foodPct) && !float.IsInfinity(foodPct) && foodPct < FoodStillNeededMaxPct;

        public static bool IsJoyDrugStillNeeded(float joyPct)
            => !float.IsNaN(joyPct) && !float.IsInfinity(joyPct) && joyPct < JoyDrugStillNeededMaxPct;

        public static bool ShouldBlockDuplicateDrugWithdrawal(bool hasChip, bool recentlyAdministeredByChip, bool overdoseSafe)
            => hasChip && (recentlyAdministeredByChip || !overdoseSafe);

        public static bool ShouldSkipChipRoutineDrug(bool isLifeCritical, bool hasPendingDrugJob)
            => !isLifeCritical && hasPendingDrugJob;

        public static bool ShouldSkipChipRoutineFeed(SMNutritionTriggerMode mode, bool hasActiveFoodJob)
            => mode == SMNutritionTriggerMode.RoutineFeed && hasActiveFoodJob;

        internal static bool HasPendingDrugIngestion(Pawn pawn, ThingDef drugDef)
        {
            if (pawn == null || drugDef == null) return false;
            if (IsPendingDrugJob(pawn.CurJob, drugDef)) return true;
            var queue = pawn.jobs?.jobQueue;
            if (queue == null) return false;
            for (int i = 0; i < queue.Count; i++)
            {
                if (IsPendingDrugJob(queue[i].job, drugDef)) return true;
            }
            return false;
        }

        private static bool IsPendingDrugJob(Job job, ThingDef drugDef)
        {
            if (job?.def == JobDefOf.Ingest)
                return job.targetA.Thing?.def == drugDef;
            return job?.def == SMJobDefOf.SM_TakeDrugFromPool &&
                (job.targetC.Thing?.def == drugDef || job.targetA.Thing?.def == drugDef);
        }

        internal static void NotifyDrugWithdrawalOrIngestion(Pawn pawn, ThingDef drugDef)
        {
            List<Hediff> hediffs = pawn?.health?.hediffSet?.hediffs;
            if (drugDef == null || hediffs == null) return;
            int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            for (int i = 0; i < hediffs.Count; i++)
            {
                if (hediffs[i] is Hediff_SMAutonomicChip chip)
                {
                    chip.RecordExternalDrugAdministered(drugDef, tick);
                    return;
                }
            }
        }

        internal static bool IsDrugWithdrawalSafeForChip(Pawn pawn, ThingDef drugDef)
        {
            List<Hediff> hediffs = pawn?.health?.hediffSet?.hediffs;
            if (hediffs == null) return true;
            int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            for (int i = 0; i < hediffs.Count; i++)
            {
                if (hediffs[i] is Hediff_SMAutonomicChip chip)
                {
                    bool recent = chip.WasRecentlyAdministered(drugDef, tick, RecentChipDrugGuardTicks);
                    bool safe = chip.IsDrugOverdoseSafeNow(drugDef);
                    return !ShouldBlockDuplicateDrugWithdrawal(true, recent, safe);
                }
            }
            return true;
        }

        internal static bool HasActiveFoodDeliveryOrEating(Pawn pawn)
        {
            if (pawn == null) return false;
            if (IsActiveFoodJob(pawn.CurJob)) return true;
            var queue = pawn.jobs?.jobQueue;
            if (queue != null)
            {
                for (int i = 0; i < queue.Count; i++)
                {
                    if (IsActiveFoodJob(queue[i].job)) return true;
                }
            }

            List<Pawn> pawns = pawn.Map?.mapPawns?.SpawnedPawnsInFaction(Faction.OfPlayer);
            if (pawns == null) return false;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn worker = pawns[i];
                if (worker == null || worker == pawn) continue;
                if (IsFeedingPawn(worker.CurJob, pawn)) return true;
                var workerQueue = worker.jobs?.jobQueue;
                if (workerQueue == null) continue;
                for (int j = 0; j < workerQueue.Count; j++)
                {
                    if (IsFeedingPawn(workerQueue[j].job, pawn)) return true;
                }
            }
            return false;
        }

        private static bool IsActiveFoodJob(Job job)
        {
            if (job == null) return false;
            if (job.def == JobDefOf.Ingest)
            {
                Thing food = job.targetA.Thing;
                ThingDef def = food?.def;
                return def != null && def.IsNutritionGivingIngestible && !def.IsDrug;
            }
            return job.def == SMJobDefOf.SM_TakeFoodAndEat ||
                job.def == SMJobDefOf.SM_TakeSynthesizedMeal;
        }

        private static bool IsFeedingPawn(Job job, Pawn patient)
            => job != null && job.targetB.Thing == patient &&
               (job.def == JobDefOf.FeedPatient ||
                job.def == SMJobDefOf.SM_FeedPatientFromPool ||
                job.def == SMJobDefOf.SM_DeliverPrisonerFoodFromPool);
    }
}
