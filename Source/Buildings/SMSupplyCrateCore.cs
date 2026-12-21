using System;
using System.Collections.Generic;

namespace StorageMechanism
{
    public sealed class SMSupplyQuota
    {
        public string DefName;
        public int TargetCount;

        public SMSupplyQuota()
        {
        }

        public SMSupplyQuota(string defName, int targetCount)
        {
            DefName = defName ?? string.Empty;
            TargetCount = SMSupplyCrateScheduleLogic.ClampQuotaCount(targetCount);
        }
    }

    // World-level ledger entry for a deployed SM_SupplyCrate. Uses absolute tick timestamps
    // (LastDeliveredTick / NextDueTick) so interval changes remain strictly idempotent.
    public sealed class SMSupplyCrateLedgerEntry
    {
        public int CrateId;
        public int MapId;
        public int IntervalDays = SMSupplyCrateScheduleLogic.DefaultIntervalDays;
        public bool AutoResupplyEnabled = true;
        public int LastDeliveredTick = -1;
        public int NextDueTick = -1;
        public int PendingOfflineDueTick = -1;
        public int OfflineCyclesAccounted;
        public readonly List<SMSupplyQuota> Quotas = new List<SMSupplyQuota>(8);

        public void Sanitize()
        {
            IntervalDays = SMSupplyCrateScheduleLogic.ClampIntervalDays(IntervalDays);
            if (LastDeliveredTick < -1) LastDeliveredTick = -1;
            if (NextDueTick < -1) NextDueTick = -1;
            if (PendingOfflineDueTick < -1) PendingOfflineDueTick = -1;
            if (OfflineCyclesAccounted < 0) OfflineCyclesAccounted = 0;

            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            int writeIdx = 0;
            for (int i = 0; i < Quotas.Count; i++)
            {
                SMSupplyQuota q = Quotas[i];
                if (q == null || string.IsNullOrEmpty(q.DefName)) continue;
                q.TargetCount = SMSupplyCrateScheduleLogic.ClampQuotaCount(q.TargetCount);
                if (q.TargetCount <= 0 || !seen.Add(q.DefName)) continue;
                if (writeIdx >= SMSupplyCrateScheduleLogic.MaxQuotaEntries) break;
                Quotas[writeIdx++] = q;
            }
            if (writeIdx < Quotas.Count)
            {
                Quotas.RemoveRange(writeIdx, Quotas.Count - writeIdx);
            }
        }
    }

    // Pure, runtime-free scheduling, offline accounting, and idempotent anti-re-spawn logic
    // for S31 Stage IV cross-map tactical supply crates.
    public static class SMSupplyCrateScheduleLogic
    {
        public const int TicksPerDay = 60000;
        public const int MinIntervalDays = 1;
        public const int MaxIntervalDays = 15;
        public const int DefaultIntervalDays = 1;
        public const int MaxQuotaEntries = 16;
        public const int MaxQuotaCount = 5000;
        public const int MaxCrateStacks = 32;

        public static int ClampIntervalDays(int days)
        {
            if (days < MinIntervalDays) return MinIntervalDays;
            if (days > MaxIntervalDays) return MaxIntervalDays;
            return days;
        }

        public static int ClampQuotaCount(int count)
        {
            if (count <= 0) return 0;
            if (count > MaxQuotaCount) return MaxQuotaCount;
            return count;
        }

        public static int IntervalTicks(int intervalDays)
        {
            return ClampIntervalDays(intervalDays) * TicksPerDay;
        }

        public static int ComputeNextDueTick(int baseTick, int intervalDays)
        {
            long sum = (long)Math.Max(0, baseTick) + (long)IntervalTicks(intervalDays);
            return sum >= int.MaxValue ? int.MaxValue : (int)sum;
        }

        public static int TicksUntilNextDue(int nowTick, int nextDueTick, int intervalDays)
        {
            if (nextDueTick < 0) return 0;
            int safeNow = nowTick < 0 ? 0 : nowTick;
            int rem = nextDueTick - safeNow;
            return rem > 0 ? rem : 0;
        }

        // Reconciles NextDueTick when the user changes IntervalDays without allowing
        // immediate re-delivery exploits (15d->1d) or centuries-long lockouts (1d->15d).
        public static void ReconcileIntervalChange(
            SMSupplyCrateLedgerEntry entry,
            ref int localLastDeliveredTick,
            ref int localNextDueTick,
            int newIntervalDays)
        {
            int clamped = ClampIntervalDays(newIntervalDays);
            int effectiveLast = entry != null && entry.LastDeliveredTick > localLastDeliveredTick
                ? entry.LastDeliveredTick
                : localLastDeliveredTick;
            localLastDeliveredTick = effectiveLast;

            int recomputedDue = effectiveLast >= 0 ? ComputeNextDueTick(effectiveLast, clamped) : -1;
            localNextDueTick = recomputedDue;
            if (entry != null)
            {
                entry.IntervalDays = clamped;
                entry.LastDeliveredTick = effectiveLast;
                entry.NextDueTick = recomputedDue;
                if (recomputedDue >= 0 && entry.PendingOfflineDueTick >= 0 && entry.PendingOfflineDueTick < recomputedDue)
                {
                    entry.PendingOfflineDueTick = -1;
                }
            }
        }

        // Offline accounting when the crate's map is unloaded: records at most ONE pending
        // offline settlement (never multiplies quotas across missed days, never conjures items).
        public static bool RecordOfflineTick(SMSupplyCrateLedgerEntry entry, int nowTick)
        {
            if (entry == null || !entry.AutoResupplyEnabled || entry.Quotas.Count == 0) return false;
            int safeNow = nowTick < 0 ? 0 : nowTick;
            if (entry.PendingOfflineDueTick >= 0) return false; // Already pending one offline settlement
            bool due = entry.LastDeliveredTick < 0 || entry.NextDueTick < 0 || safeNow >= entry.NextDueTick;
            if (!due) return false;

            entry.PendingOfflineDueTick = safeNow;
            entry.OfflineCyclesAccounted++;
            return true;
        }

        // Idempotent anti-re-spawn check using absolute tick timestamps: taking the max of
        // world-ledger and crate-local timestamps prevents re-delivery across map reload/re-entry.
        public static bool ShouldDeliverNow(
            SMSupplyCrateLedgerEntry entry,
            int localLastDeliveredTick,
            int localNextDueTick,
            bool autoResupplyEnabled,
            int quotaCount,
            int nowTick)
        {
            if (!autoResupplyEnabled || quotaCount <= 0) return false;
            int safeNow = nowTick < 0 ? 0 : nowTick;
            int effectiveLast = entry != null && entry.LastDeliveredTick > localLastDeliveredTick
                ? entry.LastDeliveredTick
                : localLastDeliveredTick;
            int effectiveNextDue = entry != null && entry.NextDueTick > localNextDueTick
                ? entry.NextDueTick
                : localNextDueTick;

            if (effectiveLast < 0 || effectiveNextDue < 0) return true;
            return safeNow >= effectiveNextDue;
        }

        public static void MarkDelivered(
            SMSupplyCrateLedgerEntry entry,
            ref int localLastDeliveredTick,
            ref int localNextDueTick,
            int intervalDays,
            int nowTick)
        {
            int safeNow = nowTick < 0 ? 0 : nowTick;
            int nextDue = ComputeNextDueTick(safeNow, intervalDays);
            if (safeNow > localLastDeliveredTick) localLastDeliveredTick = safeNow;
            localNextDueTick = nextDue;

            if (entry != null)
            {
                if (safeNow > entry.LastDeliveredTick) entry.LastDeliveredTick = safeNow;
                entry.NextDueTick = nextDue;
                entry.PendingOfflineDueTick = -1;
            }
        }

        public static int ComputeTopUpDeficit(int targetCount, int currentInCrate)
        {
            int target = ClampQuotaCount(targetCount);
            int cur = currentInCrate < 0 ? 0 : currentInCrate;
            int need = target - cur;
            return need > 0 ? need : 0;
        }
    }
}
