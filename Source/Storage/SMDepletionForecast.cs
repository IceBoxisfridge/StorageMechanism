using System;
using System.Collections.Generic;

namespace StorageMechanism
{
    public struct SMDepletionForecastResult
    {
        public SMTelemetryMetric Metric;
        public long PhysicalStock;
        public long ReservedInTransit;
        public long NetAvailable;
        public double Rate3Day;
        public double Rate7Day;
        public double WeightedDailyRate;
        public float EstimatedDaysRemaining;
        public float SafetyMarginDays;
        public SMForecastSeverity Severity;
        public int SampleCountUsed;
    }

    // Pure, headless-testable depletion forecast incorporating D0 in-transit reservations
    // and 3-day / 7-day weighted net consumption rates.
    public static class SMDepletionForecast
    {
        public const int ShortWindowDays = 3;
        public const int LongWindowDays = 7;
        public const double ShortWindowWeight = 0.65;
        public const double LongWindowWeight = 0.35;
        public const float CriticalDaysThreshold = 3.0f;
        public const float WarningDaysThreshold = 7.0f;
        public const double MinConsumptionRate = 0.001;
        public const float MaxReportedDays = 999.9f;

        private struct DayPoint
        {
            public double Day;
            public long Value;
        }

        public static SMDepletionForecastResult Compute(
            SMTelemetryMetric metric,
            SMRingBuffer<SMTelemetrySample> dailyBuffer,
            long currentPhysicalStock,
            long currentReservedInTransit,
            int currentTicksGame = -1)
        {
            List<SMTelemetrySample> ordered = new List<SMTelemetrySample>(dailyBuffer != null ? dailyBuffer.Count : 0);
            dailyBuffer?.CopyToOrderedList(ordered);
            return Compute(metric, ordered, currentPhysicalStock, currentReservedInTransit, currentTicksGame);
        }

        public static SMDepletionForecastResult Compute(
            SMTelemetryMetric metric,
            IReadOnlyList<SMTelemetrySample> dailyHistory,
            long currentPhysicalStock,
            long currentReservedInTransit,
            int currentTicksGame = -1)
        {
            long physical = currentPhysicalStock < 0L ? 0L : currentPhysicalStock;
            long reserved = currentReservedInTransit < 0L ? 0L : currentReservedInTransit;
            long netAvail = physical > reserved ? physical - reserved : 0L;

            SMDepletionForecastResult res = new SMDepletionForecastResult
            {
                Metric = metric,
                PhysicalStock = physical,
                ReservedInTransit = reserved,
                NetAvailable = netAvail,
                EstimatedDaysRemaining = -1f,
                SafetyMarginDays = 0f,
                Severity = SMForecastSeverity.InsufficientData
            };

            List<DayPoint> pts = ExtractMonotonicPoints(dailyHistory, metric);
            res.SampleCountUsed = pts.Count;

            // Incorporate live intra-day physical drops or elapsed time beyond the newest
            // historical sample so sudden stock crashes are never masked as Stable.
            if (pts.Count > 0)
            {
                DayPoint newest = pts[pts.Count - 1];
                double liveDay = currentTicksGame >= 0
                    ? (double)currentTicksGame / SMTelemetryHistoryState.TicksPerDay
                    : newest.Day;
                if (liveDay >= newest.Day + 1.0)
                {
                    pts.Add(new DayPoint { Day = liveDay, Value = physical });
                }
                else if (metric != SMTelemetryMetric.TotalSlots && physical < newest.Value)
                {
                    double liveSpan = Math.Max(1.0, liveDay - newest.Day);
                    pts.Add(new DayPoint { Day = newest.Day + liveSpan, Value = physical });
                }
            }

            bool hasRate = false;
            if (pts.Count >= 2)
            {
                bool has3 = TryComputeWindowRate(pts, ShortWindowDays, out double rate3);
                bool has7 = TryComputeWindowRate(pts, LongWindowDays, out double rate7);
                if (has3 || has7)
                {
                    double weighted;
                    if (has3 && has7)
                    {
                        weighted = ShortWindowWeight * rate3 + LongWindowWeight * rate7;
                    }
                    else if (has3)
                    {
                        weighted = rate3;
                        rate7 = rate3;
                    }
                    else
                    {
                        weighted = rate7;
                        rate3 = rate7;
                    }
                    if (double.IsNaN(rate3) || double.IsInfinity(rate3)) rate3 = 0.0;
                    if (double.IsNaN(rate7) || double.IsInfinity(rate7)) rate7 = 0.0;
                    if (double.IsNaN(weighted) || double.IsInfinity(weighted)) weighted = 0.0;

                    res.Rate3Day = rate3;
                    res.Rate7Day = rate7;
                    res.WeightedDailyRate = weighted;
                    hasRate = true;
                }
            }

            if (metric == SMTelemetryMetric.TotalSlots)
            {
                res.Severity = hasRate ? SMForecastSeverity.Stable : SMForecastSeverity.InsufficientData;
                res.EstimatedDaysRemaining = -1f;
                return res;
            }

            if (netAvail <= 0L)
            {
                res.EstimatedDaysRemaining = 0f;
                res.SafetyMarginDays = -WarningDaysThreshold;
                res.Severity = SMForecastSeverity.Depleted;
                return res;
            }

            if (!hasRate)
            {
                res.Severity = SMForecastSeverity.InsufficientData;
                res.EstimatedDaysRemaining = -1f;
                return res;
            }

            if (res.WeightedDailyRate >= -MinConsumptionRate)
            {
                res.Severity = SMForecastSeverity.Stable;
                res.EstimatedDaysRemaining = -1f;
                res.SafetyMarginDays = 0f;
                return res;
            }

            double consumePerDay = -res.WeightedDailyRate;
            double rawDays = (double)netAvail / consumePerDay;
            if (double.IsNaN(rawDays) || double.IsInfinity(rawDays) || rawDays > MaxReportedDays)
            {
                rawDays = MaxReportedDays;
            }
            else if (rawDays < 0.0)
            {
                rawDays = 0.0;
            }

            res.EstimatedDaysRemaining = (float)rawDays;
            res.SafetyMarginDays = res.EstimatedDaysRemaining - WarningDaysThreshold;
            if (res.EstimatedDaysRemaining <= CriticalDaysThreshold)
            {
                res.Severity = SMForecastSeverity.Critical;
            }
            else if (res.EstimatedDaysRemaining <= WarningDaysThreshold)
            {
                res.Severity = SMForecastSeverity.Warning;
            }
            else
            {
                res.Severity = SMForecastSeverity.Safe;
            }
            return res;
        }

        private static List<DayPoint> ExtractMonotonicPoints(IReadOnlyList<SMTelemetrySample> history, SMTelemetryMetric metric)
        {
            List<DayPoint> pts = new List<DayPoint>();
            if (history == null) return pts;
            for (int i = 0; i < history.Count; i++)
            {
                SMTelemetrySample s = history[i];
                if (s == null) continue;
                double d = s.PeriodIndex < 0 ? 0.0 : (double)s.PeriodIndex;
                long v = s.GetValue(metric);
                if (pts.Count > 0)
                {
                    double prevDay = pts[pts.Count - 1].Day;
                    if (d < prevDay) continue;
                    if (Math.Abs(d - prevDay) < 0.0001)
                    {
                        pts[pts.Count - 1] = new DayPoint { Day = d, Value = v };
                        continue;
                    }
                }
                pts.Add(new DayPoint { Day = d, Value = v });
            }
            return pts;
        }

        private static bool TryComputeWindowRate(List<DayPoint> pts, int windowDays, out double rate)
        {
            rate = 0.0;
            if (pts == null || pts.Count < 2 || windowDays <= 0) return false;
            int lastIdx = pts.Count - 1;
            DayPoint newest = pts[lastIdx];
            double minDay = newest.Day - windowDays;
            int startIdx = -1;
            for (int i = lastIdx - 1; i >= 0; i--)
            {
                if (pts[i].Day >= minDay - 0.0001)
                {
                    startIdx = i;
                }
                else
                {
                    break;
                }
            }
            if (startIdx < 0) return false;
            DayPoint start = pts[startIdx];
            double span = newest.Day - start.Day;
            if (span <= 0.0001) return false;
            rate = ((double)newest.Value - (double)start.Value) / span;
            return !double.IsNaN(rate) && !double.IsInfinity(rate);
        }
    }
}
