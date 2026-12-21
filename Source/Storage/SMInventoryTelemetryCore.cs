using System;
using System.Collections.Generic;

namespace StorageMechanism
{
    public enum SMTelemetryMetric
    {
        TotalSlots = 0,
        Food = 1,
        Medicine = 2,
        Fuel = 3,
        Steel = 4,
        Components = 5
    }

    public enum SMForecastSeverity
    {
        InsufficientData = 0,
        Stable = 1,
        Safe = 2,
        Warning = 3,
        Critical = 4,
        Depleted = 5
    }

    // Fixed-capacity circular buffer with O(1) push and zero unbounded growth.
    public sealed class SMRingBuffer<T>
    {
        private readonly T[] buffer;
        private int head;
        private int count;

        public int Capacity => buffer.Length;
        public int Count => count;

        public SMRingBuffer(int capacity)
        {
            if (capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), "RingBuffer capacity must be positive.");
            }
            buffer = new T[capacity];
        }

        public T this[int logicalIndex]
        {
            get
            {
                if (logicalIndex < 0 || logicalIndex >= count)
                {
                    throw new ArgumentOutOfRangeException(nameof(logicalIndex));
                }
                return buffer[(head + logicalIndex) % buffer.Length];
            }
        }

        public void Push(T item)
        {
            if (count < buffer.Length)
            {
                buffer[(head + count) % buffer.Length] = item;
                count++;
            }
            else
            {
                buffer[head] = item;
                head = (head + 1) % buffer.Length;
            }
        }

        public void ReplaceNewest(T item)
        {
            if (count == 0)
            {
                Push(item);
                return;
            }
            buffer[(head + count - 1) % buffer.Length] = item;
        }

        public void Clear()
        {
            Array.Clear(buffer, 0, buffer.Length);
            head = 0;
            count = 0;
        }

        public void CopyToOrderedList(List<T> dest)
        {
            if (dest == null) return;
            dest.Clear();
            for (int i = 0; i < count; i++)
            {
                dest.Add(this[i]);
            }
        }

        public void LoadFromOrderedList(IList<T> source)
        {
            Clear();
            if (source == null || source.Count == 0) return;
            int start = source.Count > buffer.Length ? source.Count - buffer.Length : 0;
            for (int i = start; i < source.Count; i++)
            {
                T item = source[i];
                if (item != null)
                {
                    Push(item);
                }
            }
        }
    }

    // Single telemetry snapshot for a game day or quadrum.
    public sealed class SMTelemetrySample
    {
        public const int MetricCount = 6;

        public int PeriodIndex;
        public long TotalCapacity;
        public long[] Values;

        public SMTelemetrySample()
        {
            Values = new long[MetricCount];
        }

        public SMTelemetrySample(int periodIndex, long totalCapacity, long[] values)
        {
            PeriodIndex = periodIndex < 0 ? 0 : periodIndex;
            TotalCapacity = totalCapacity < 0L ? 0L : totalCapacity;
            Values = new long[MetricCount];
            if (values != null)
            {
                int n = Math.Min(MetricCount, values.Length);
                for (int i = 0; i < n; i++)
                {
                    Values[i] = values[i] < 0L ? 0L : values[i];
                }
            }
        }

        public long GetValue(SMTelemetryMetric metric)
        {
            int idx = (int)metric;
            if (Values == null || idx < 0 || idx >= Values.Length) return 0L;
            return Values[idx] < 0L ? 0L : Values[idx];
        }

        public void SetValue(SMTelemetryMetric metric, long value)
        {
            Sanitize();
            int idx = (int)metric;
            if (idx >= 0 && idx < MetricCount)
            {
                Values[idx] = value < 0L ? 0L : value;
            }
        }

        public void Sanitize()
        {
            if (PeriodIndex < 0) PeriodIndex = 0;
            if (TotalCapacity < 0L) TotalCapacity = 0L;
            if (Values == null || Values.Length != MetricCount)
            {
                long[] fixedArr = new long[MetricCount];
                if (Values != null)
                {
                    int n = Math.Min(MetricCount, Values.Length);
                    for (int i = 0; i < n; i++)
                    {
                        fixedArr[i] = Values[i] < 0L ? 0L : Values[i];
                    }
                }
                Values = fixedArr;
                return;
            }
            for (int i = 0; i < MetricCount; i++)
            {
                if (Values[i] < 0L) Values[i] = 0L;
            }
        }

        public SMTelemetrySample Clone(int overridePeriodIndex)
        {
            return new SMTelemetrySample(overridePeriodIndex, TotalCapacity, Values);
        }
    }

    // Pure, headless-testable fixed-length telemetry history state (15 days + 4 quadrums).
    public sealed class SMTelemetryHistoryState
    {
        public const int TicksPerDay = 60000;
        public const int DaysPerQuadrum = 15;
        public const int MaxDailySamples = 15;
        public const int MaxQuadrumSamples = 4;

        public readonly SMRingBuffer<SMTelemetrySample> Daily = new SMRingBuffer<SMTelemetrySample>(MaxDailySamples);
        public readonly SMRingBuffer<SMTelemetrySample> Quadrum = new SMRingBuffer<SMTelemetrySample>(MaxQuadrumSamples);

        public int LastSampledDay { get; private set; } = -1;
        public int LastSampledQuadrum { get; private set; } = -1;
        public long TelemetryRevision { get; private set; } = 1;

        public static int ComputeDayIndex(int ticksGame)
        {
            return ticksGame <= 0 ? 0 : ticksGame / TicksPerDay;
        }

        public static int ComputeQuadrumIndex(int dayIndex)
        {
            return dayIndex <= 0 ? 0 : dayIndex / DaysPerQuadrum;
        }

        public bool ShouldSampleAtTick(int ticksGame)
        {
            if (Daily.Count == 0) return true;
            return ComputeDayIndex(ticksGame) > LastSampledDay;
        }

        public bool RecordSnapshot(int ticksGame, long totalCapacity, long[] values, bool forceUpdateCurrentDay = false)
        {
            int dayIndex = ComputeDayIndex(ticksGame);
            int quadIndex = ComputeQuadrumIndex(dayIndex);
            SMTelemetrySample daySample = new SMTelemetrySample(dayIndex, totalCapacity, values);

            if (Daily.Count > 0 && dayIndex < LastSampledDay)
            {
                return false;
            }

            if (Daily.Count > 0 && dayIndex == LastSampledDay)
            {
                if (!forceUpdateCurrentDay) return false;
                Daily.ReplaceNewest(daySample);
                if (Quadrum.Count > 0 && quadIndex == LastSampledQuadrum)
                {
                    Quadrum.ReplaceNewest(daySample.Clone(quadIndex));
                }
                TelemetryRevision++;
                return true;
            }

            Daily.Push(daySample);
            LastSampledDay = dayIndex;

            SMTelemetrySample quadSample = daySample.Clone(quadIndex);
            if (Quadrum.Count == 0 || quadIndex > LastSampledQuadrum)
            {
                Quadrum.Push(quadSample);
                LastSampledQuadrum = quadIndex;
            }
            else if (quadIndex == LastSampledQuadrum)
            {
                Quadrum.ReplaceNewest(quadSample);
            }
            TelemetryRevision++;
            return true;
        }

        public void LoadOrderedLists(IList<SMTelemetrySample> dailyList, IList<SMTelemetrySample> quadList)
        {
            LoadMonotonic(Daily, dailyList);
            LoadMonotonic(Quadrum, quadList);
            LastSampledDay = Daily.Count > 0 ? Daily[Daily.Count - 1].PeriodIndex : -1;
            LastSampledQuadrum = Quadrum.Count > 0 ? Quadrum[Quadrum.Count - 1].PeriodIndex : -1;
            TelemetryRevision++;
        }

        private static void LoadMonotonic(SMRingBuffer<SMTelemetrySample> target, IList<SMTelemetrySample> source)
        {
            target.Clear();
            if (source == null || source.Count == 0) return;

            List<SMTelemetrySample> cleaned = new List<SMTelemetrySample>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                SMTelemetrySample s = source[i];
                if (s == null) continue;
                s.Sanitize();
                if (cleaned.Count > 0)
                {
                    int prevPeriod = cleaned[cleaned.Count - 1].PeriodIndex;
                    if (s.PeriodIndex < prevPeriod) continue;
                    if (s.PeriodIndex == prevPeriod)
                    {
                        cleaned[cleaned.Count - 1] = s;
                        continue;
                    }
                }
                cleaned.Add(s);
            }
            target.LoadFromOrderedList(cleaned);
        }
    }
}
