using System;
using Verse;

namespace StorageMechanism
{
    // Pure, RimWorld-runtime-independent helpers & value types for StorageMechanismAPI v1.0.0
    // and CompProperties_SMStorageEndpoint. Safe to unit-test headlessly.
    public static class SMStorageApiLogic
    {
        public const int ApiVersionMajor = 1;
        public const int ApiVersionMinor = 0;
        public const int ApiVersionPatch = 0;
        public const string ApiVersionString = "1.0.0";

        public const int MinEndpointIntervalTicks = 30;
        public const int MaxEndpointIntervalTicks = 6000;
        public const int MaxEndpointIntakeRadius = 3;
        public const float MinRefuelThreshold = 0.05f;
        public const float MaxRefuelThreshold = 0.95f;
        public const int MaxAuditQueryCount = SMAuditLog.MaxEntries;

        public static bool IsCompatible(int requiredMajor, int minMinor = 0)
        {
            return requiredMajor == ApiVersionMajor && minMinor >= 0 && minMinor <= ApiVersionMinor;
        }

        public static int ClampIntervalTicks(int ticks)
        {
            if (ticks < MinEndpointIntervalTicks) return MinEndpointIntervalTicks;
            if (ticks > MaxEndpointIntervalTicks) return MaxEndpointIntervalTicks;
            return ticks;
        }

        public static int ClampIntakeRadius(int radius)
        {
            if (radius < 0) return 0;
            if (radius > MaxEndpointIntakeRadius) return MaxEndpointIntakeRadius;
            return radius;
        }

        public static float ClampRefuelThreshold(float threshold)
        {
            if (float.IsNaN(threshold) || float.IsInfinity(threshold)) return 0.5f;
            if (threshold < MinRefuelThreshold) return MinRefuelThreshold;
            if (threshold > MaxRefuelThreshold) return MaxRefuelThreshold;
            return threshold;
        }

        public static int ClampAuditQueryCount(int maxCount)
        {
            if (maxCount <= 0) return 0;
            return maxCount > MaxAuditQueryCount ? MaxAuditQueryCount : maxCount;
        }

        public static bool ShouldEndpointAutoRefuel(
            bool enableAutoRefuel,
            bool isActive,
            bool respectReadiness,
            SMReadinessMode readinessMode,
            float currentFuel,
            float fuelCapacity,
            float threshold)
        {
            if (!enableAutoRefuel || !isActive) return false;
            if (respectReadiness && !SMReadinessLogic.AllowsAutoWithdraw(readinessMode)) return false;
            if (float.IsNaN(currentFuel) || float.IsInfinity(currentFuel) || float.IsNaN(fuelCapacity) || float.IsInfinity(fuelCapacity))
            {
                return false;
            }
            if (fuelCapacity <= 0.001f) return false;
            float clampedThreshold = ClampRefuelThreshold(threshold);
            return (currentFuel / fuelCapacity) <= clampedThreshold;
        }

        public static bool AllowsEndpointGroundIntake(
            bool enableGroundIntake,
            bool isActive,
            bool respectReadiness,
            SMReadinessMode readinessMode,
            int clampedRadius)
        {
            if (!enableGroundIntake || !isActive) return false;
            if (!respectReadiness) return true;
            return clampedRadius > 0
                ? SMReadinessLogic.AllowsHopperRangeAbsorb(readinessMode)
                : SMReadinessLogic.AllowsHopperContactAbsorb(readinessMode);
        }
    }

    public struct SMPoolCapacitySnapshot
    {
        public bool Valid;
        public bool IsInfiniteCapacity;
        public long UsedSlots;
        public long TotalSlots;
        public int ActiveUnits;
        public int ActiveCores;
        public int ActiveTerminals;
        public SMReadinessMode ReadinessMode;

        public long FreeSlots => IsInfiniteCapacity ? long.MaxValue : (TotalSlots > UsedSlots ? TotalSlots - UsedSlots : 0L);
    }

    public struct SMItemCountSnapshot
    {
        public bool Valid;
        public long TotalCount;
        public long AvailableCount;
        public int MatchingStacks;
    }

    public struct SMReservationHandle
    {
        internal object Token;
        public Map Map { get; internal set; }
        public Thing Stack { get; internal set; }
        public int Count { get; internal set; }

        public bool IsValid => Token != null && Map != null && !Map.Disposed && Stack != null && !Stack.Destroyed && Count > 0;
    }

    public struct SMDepositResult
    {
        public int RequestedCount;
        public int StoredCount;
        public string FailReason;

        public bool Succeeded => StoredCount > 0;
    }

    public struct SMWithdrawalResult
    {
        public int RequestedCount;
        public int WithdrawnCount;
        public Thing DeliveredThing;
        public string FailReason;

        public bool Succeeded => WithdrawnCount > 0;
    }
}
