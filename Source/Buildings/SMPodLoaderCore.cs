using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public struct SMMassBatchEntry
    {
        public float UnitMassKg;
        public int Count;

        public SMMassBatchEntry(float unitMassKg, int count)
        {
            UnitMassKg = unitMassKg;
            Count = count;
        }
    }

    public struct SMLoadOutcome
    {
        public int ItemsLoaded;
        public int TransfersDone;
        public float MassLoadedKg;
        public int BlockedByMass;
        public int BlockedByOther;
        public bool Dispatched;
        public bool RolledBack;
        public bool RollbackIncomplete;
    }

    // Pure 100% real-mass pre-validation and eligibility logic for S32 (headless-testable).
    // Enforces strict upper bounds (zero overshoot) and Fail-Closed behavior on NaN/Inf/negative
    // mass or capacity so pods and caravans can never be overloaded when items leave the void pool.
    public static class SMPodLoaderLogic
    {
        public const float DefaultScanRadius = 10.9f;
        public const int ScanIntervalTicks = 60;
        public const int MaxTransfersPerScan = 8;
        public const string Tier3ResearchDefName = "SM_Research_Tier3";

        public static bool IsFiniteNonNegative(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f;
        }

        public static bool IsFinitePositive(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f;
        }

        // Fail-Closed: returns false when current or capacity is invalid OR already overweight.
        public static bool TryComputeRemainingCapacity(float currentMassKg, float capacityKg, out float remainingKg)
        {
            remainingKg = 0f;
            if (!IsFiniteNonNegative(currentMassKg) || !IsFiniteNonNegative(capacityKg))
            {
                return false;
            }
            if ((double)currentMassKg > (double)capacityKg)
            {
                return false;
            }
            remainingKg = (float)((double)capacityKg - (double)currentMassKg);
            if (remainingKg < 0f) remainingKg = 0f;
            return true;
        }

        public static float ComputeRemainingCapacity(float currentMassKg, float capacityKg)
        {
            return TryComputeRemainingCapacity(currentMassKg, capacityKg, out float rem) ? rem : 0f;
        }

        public static bool TryComputeEffectiveRemainingCapacity(
            float podCurrentKg,
            float podCapacityKg,
            float groupCurrentKg,
            float groupCapacityKg,
            out float remainingKg)
        {
            remainingKg = 0f;
            if (!TryComputeRemainingCapacity(podCurrentKg, podCapacityKg, out float podRem))
            {
                return false;
            }
            if (!TryComputeRemainingCapacity(groupCurrentKg, groupCapacityKg, out float groupRem))
            {
                return false;
            }
            remainingKg = podRem < groupRem ? podRem : groupRem;
            return true;
        }

        public static float ComputeEffectiveRemainingCapacity(
            float podCurrentKg,
            float podCapacityKg,
            float groupCurrentKg,
            float groupCapacityKg)
        {
            return TryComputeEffectiveRemainingCapacity(podCurrentKg, podCapacityKg, groupCurrentKg, groupCapacityKg, out float rem) ? rem : 0f;
        }

        // Strict upper bound: projected mass must never exceed capacityKg.
        public static bool WouldExceedMassCapacity(float currentMassKg, float capacityKg, float unitMassKg, int count)
        {
            if (!IsFiniteNonNegative(currentMassKg) || !IsFiniteNonNegative(capacityKg))
            {
                return true;
            }
            if ((double)currentMassKg > (double)capacityKg)
            {
                return true;
            }
            if (count <= 0)
            {
                return false;
            }
            if (!IsFiniteNonNegative(unitMassKg))
            {
                return true;
            }
            double projected = (double)currentMassKg + (double)unitMassKg * count;
            if (double.IsNaN(projected) || double.IsInfinity(projected))
            {
                return true;
            }
            return projected > (double)capacityKg;
        }

        public static int ComputeMaxCountByMass(float remainingCapacityKg, float unitMassKg, int requestedCount)
        {
            return ComputeMaxCountByMass(true, remainingCapacityKg, unitMassKg, requestedCount);
        }

        public static int ComputeMaxCountByMass(bool capacityValid, float remainingCapacityKg, float unitMassKg, int requestedCount)
        {
            if (!capacityValid || requestedCount <= 0)
            {
                return 0;
            }
            if (!IsFiniteNonNegative(remainingCapacityKg) || !IsFiniteNonNegative(unitMassKg))
            {
                return 0;
            }
            if (unitMassKg <= 0f)
            {
                return requestedCount;
            }
            double raw = Math.Floor((double)remainingCapacityKg / unitMassKg);
            if (double.IsNaN(raw) || double.IsInfinity(raw) || raw <= 0d)
            {
                return 0;
            }
            int candidate = raw >= requestedCount ? requestedCount : (int)raw;
            while (candidate > 0 && (double)unitMassKg * candidate > (double)remainingCapacityKg)
            {
                candidate--;
            }
            return candidate;
        }

        public static bool TryComputeBatchTotalMass(IReadOnlyList<SMMassBatchEntry> items, out float totalMassKg)
        {
            totalMassKg = 0f;
            if (items == null || items.Count == 0)
            {
                return true;
            }
            double sum = 0d;
            for (int i = 0; i < items.Count; i++)
            {
                SMMassBatchEntry e = items[i];
                if (e.Count <= 0) continue;
                if (!IsFiniteNonNegative(e.UnitMassKg))
                {
                    totalMassKg = float.PositiveInfinity;
                    return false;
                }
                sum += (double)e.UnitMassKg * e.Count;
                if (double.IsNaN(sum) || double.IsInfinity(sum))
                {
                    totalMassKg = float.PositiveInfinity;
                    return false;
                }
            }
            totalMassKg = (float)sum;
            return IsFiniteNonNegative(totalMassKg);
        }

        public static bool CanFitBatch(float currentMassKg, float capacityKg, IReadOnlyList<SMMassBatchEntry> items, out float projectedMassKg)
        {
            projectedMassKg = float.PositiveInfinity;
            if (!IsFiniteNonNegative(currentMassKg) || !IsFiniteNonNegative(capacityKg))
            {
                return false;
            }
            if ((double)currentMassKg > (double)capacityKg)
            {
                return false;
            }
            if (!TryComputeBatchTotalMass(items, out float batchMass))
            {
                return false;
            }
            double total = (double)currentMassKg + batchMass;
            if (double.IsNaN(total) || double.IsInfinity(total))
            {
                return false;
            }
            projectedMassKg = (float)total;
            return total <= (double)capacityKg;
        }

        public static int SelectBestCarrierIndex(IReadOnlyList<float> freeSpacesKg, float itemMassKg)
        {
            if (freeSpacesKg == null || freeSpacesKg.Count == 0 || !IsFiniteNonNegative(itemMassKg))
            {
                return -1;
            }
            int bestIdx = -1;
            float bestFree = -1f;
            for (int i = 0; i < freeSpacesKg.Count; i++)
            {
                float free = freeSpacesKg[i];
                if (!IsFiniteNonNegative(free)) continue;
                if ((double)free >= (double)itemMassKg && free > bestFree)
                {
                    bestFree = free;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        public static bool ShouldAutoLoadTransporter(
            bool isPlayerFaction,
            bool loadingInProgressOrReady,
            bool hasAnythingLeftToLoad,
            bool isOverMassCapacity)
        {
            return isPlayerFaction && loadingInProgressOrReady && hasAnythingLeftToLoad && !isOverMassCapacity;
        }

        public static bool CanInstantDispatchCaravan(
            bool hasActiveCore,
            bool readinessAllowsAutoWithdraw,
            bool isGravshipLocked,
            int validCapableColonistCount,
            float currentMassKg,
            float batchMassKg,
            float totalCapacityKg)
        {
            if (!hasActiveCore || !readinessAllowsAutoWithdraw || isGravshipLocked)
            {
                return false;
            }
            if (validCapableColonistCount <= 0)
            {
                return false;
            }
            if (!IsFiniteNonNegative(currentMassKg) || !IsFiniteNonNegative(batchMassKg) || !IsFinitePositive(totalCapacityKg))
            {
                return false;
            }
            return (double)currentMassKg + batchMassKg <= (double)totalCapacityKg;
        }

        public static bool IsPodConsoleUnlocked(Map map)
        {
            ResearchProjectDef tier3 = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(Tier3ResearchDefName);
            if (tier3 != null && tier3.IsFinished)
            {
                return true;
            }
            if (map != null)
            {
                List<Building> list = map.listerBuildings?.allBuildingsColonist;
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (list[i] is Building_SMPodLoader loader && loader.IsActive)
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        public static float GetRealThingUnitMass(Thing thing)
        {
            if (thing == null || thing.Destroyed)
            {
                return float.PositiveInfinity;
            }
            try
            {
                float m = thing.GetStatValue(StatDefOf.Mass);
                return IsFiniteNonNegative(m) ? m : float.PositiveInfinity;
            }
            catch
            {
                return float.PositiveInfinity;
            }
        }
    }
}
