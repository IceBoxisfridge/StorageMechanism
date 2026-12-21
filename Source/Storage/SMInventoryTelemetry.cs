using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // Scribe wrapper for a single SMTelemetrySample.
    internal sealed class SMTelemetrySampleRecord : IExposable
    {
        public int periodIndex;
        public long totalCapacity;
        public List<long> values;

        public SMTelemetrySampleRecord()
        {
        }

        public SMTelemetrySampleRecord(SMTelemetrySample sample)
        {
            if (sample == null) return;
            periodIndex = sample.PeriodIndex;
            totalCapacity = sample.TotalCapacity;
            values = new List<long>(SMTelemetrySample.MetricCount);
            for (int i = 0; i < SMTelemetrySample.MetricCount; i++)
            {
                values.Add(sample.GetValue((SMTelemetryMetric)i));
            }
        }

        public SMTelemetrySample ToSample()
        {
            long[] arr = new long[SMTelemetrySample.MetricCount];
            if (values != null)
            {
                int n = Math.Min(SMTelemetrySample.MetricCount, values.Count);
                for (int i = 0; i < n; i++)
                {
                    arr[i] = values[i] < 0L ? 0L : values[i];
                }
            }
            return new SMTelemetrySample(periodIndex, totalCapacity, arr);
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref periodIndex, "p", 0);
            Scribe_Values.Look(ref totalCapacity, "cap", 0L);
            Scribe_Collections.Look(ref values, "v", LookMode.Value);
        }
    }

    // Persistent fixed-length telemetry store saved inside MapComponent_StoragePool.
    public sealed class SMInventoryTelemetryStore : IExposable
    {
        private readonly SMTelemetryHistoryState state = new SMTelemetryHistoryState();
        private List<SMTelemetrySampleRecord> dailyScribe;
        private List<SMTelemetrySampleRecord> quadScribe;

        public SMTelemetryHistoryState State => state;

        public void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                dailyScribe = ExportRecords(state.Daily);
                quadScribe = ExportRecords(state.Quadrum);
            }

            Scribe_Collections.Look(ref dailyScribe, "daily", LookMode.Deep);
            Scribe_Collections.Look(ref quadScribe, "quadrum", LookMode.Deep);

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                state.LoadOrderedLists(ImportRecords(dailyScribe), ImportRecords(quadScribe));
                dailyScribe = null;
                quadScribe = null;
            }
            else if (Scribe.mode == LoadSaveMode.Saving)
            {
                dailyScribe = null;
                quadScribe = null;
            }
        }

        private static List<SMTelemetrySampleRecord> ExportRecords(SMRingBuffer<SMTelemetrySample> ring)
        {
            List<SMTelemetrySampleRecord> list = new List<SMTelemetrySampleRecord>(ring.Count);
            for (int i = 0; i < ring.Count; i++)
            {
                SMTelemetrySample s = ring[i];
                if (s != null) list.Add(new SMTelemetrySampleRecord(s));
            }
            return list;
        }

        private static List<SMTelemetrySample> ImportRecords(List<SMTelemetrySampleRecord> records)
        {
            List<SMTelemetrySample> list = new List<SMTelemetrySample>();
            if (records == null) return list;
            for (int i = 0; i < records.Count; i++)
            {
                SMTelemetrySampleRecord r = records[i];
                if (r != null) list.Add(r.ToSample());
            }
            return list;
        }
    }

    // Classifies RimWorld ThingDefs into S29 telemetry resource buckets.
    public static class SMTelemetryClassifier
    {
        public static bool TryClassifyResource(ThingDef def, out SMTelemetryMetric metric)
        {
            metric = SMTelemetryMetric.TotalSlots;
            if (def == null) return false;

            if (def.IsMedicine)
            {
                metric = SMTelemetryMetric.Medicine;
                return true;
            }
            if (def.IsNutritionGivingIngestible && !def.IsDrug && def.ingestible != null &&
                def.ingestible.preferability >= FoodPreferability.RawBad)
            {
                metric = SMTelemetryMetric.Food;
                return true;
            }
            string dn = def.defName;
            if (dn == "Chemfuel")
            {
                metric = SMTelemetryMetric.Fuel;
                return true;
            }
            if (dn == "Steel")
            {
                metric = SMTelemetryMetric.Steel;
                return true;
            }
            if (dn == "ComponentIndustrial" || dn == "ComponentSpacer")
            {
                metric = SMTelemetryMetric.Components;
                return true;
            }
            return false;
        }
    }

    public sealed partial class MapComponent_StoragePool
    {
        private SMInventoryTelemetryStore telemetryStore = new SMInventoryTelemetryStore();
        private readonly long[] scratchPhysical = new long[SMTelemetrySample.MetricCount];
        private readonly long[] scratchReserved = new long[SMTelemetrySample.MetricCount];
        private readonly Dictionary<Thing, int> scratchActiveReservedByStack = new Dictionary<Thing, int>();

        public SMInventoryTelemetryStore TelemetryStore
        {
            get
            {
                if (telemetryStore == null) telemetryStore = new SMInventoryTelemetryStore();
                return telemetryStore;
            }
        }

        internal void ExposeTelemetryData()
        {
            Scribe_Deep.Look(ref telemetryStore, "telemetryStore");
            if (telemetryStore == null) telemetryStore = new SMInventoryTelemetryStore();
        }

        internal void TickTelemetrySampling(int tick)
        {
            SMTelemetryHistoryState st = TelemetryStore.State;
            if (!st.ShouldSampleAtTick(tick)) return;
            if (ActiveUnitCount <= 0) return;

            CollectLiveTelemetrySnapshot(out long totalCap, scratchPhysical, scratchReserved);
            st.RecordSnapshot(tick, totalCap, scratchPhysical, forceUpdateCurrentDay: false);
        }

        public bool RecordTelemetrySampleNow(bool forceUpdateCurrentDay = true)
        {
            int tick = NowTick();
            CollectLiveTelemetrySnapshot(out long totalCap, scratchPhysical, scratchReserved);
            return TelemetryStore.State.RecordSnapshot(tick, totalCap, scratchPhysical, forceUpdateCurrentDay);
        }

        public void CollectLiveTelemetrySnapshot(out long totalCapacity, long[] physicalValues, long[] reservedValues)
        {
            if (physicalValues != null) Array.Clear(physicalValues, 0, physicalValues.Length);
            if (reservedValues != null) Array.Clear(reservedValues, 0, reservedValues.Length);

            GetTotalSlotStats(out long usedSlots, out long maxSlots);
            totalCapacity = maxSlots < 0L ? 0L : maxSlots;

            if (physicalValues != null && physicalValues.Length > (int)SMTelemetryMetric.TotalSlots)
            {
                physicalValues[(int)SMTelemetryMetric.TotalSlots] = usedSlots < 0L ? 0L : usedSlots;
            }
            if (reservedValues != null && reservedValues.Length > (int)SMTelemetryMetric.TotalSlots)
            {
                reservedValues[(int)SMTelemetryMetric.TotalSlots] = claims.Count;
            }

            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = GetIndexedStacks();
            if (indexed != null && physicalValues != null)
            {
                foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
                {
                    if (!SMTelemetryClassifier.TryClassifyResource(kv.Key, out SMTelemetryMetric metric)) continue;
                    int idx = (int)metric;
                    if (idx < 0 || idx >= physicalValues.Length) continue;
                    List<Thing> bucket = kv.Value;
                    if (bucket == null) continue;
                    long sum = 0L;
                    for (int i = 0; i < bucket.Count; i++)
                    {
                        Thing s = bucket[i];
                        if (s != null && !s.Destroyed && s.stackCount > 0 && IsStackUsable(s, null))
                        {
                            sum = SMCapacityMath.SafeAdd(sum, s.stackCount);
                        }
                    }
                    physicalValues[idx] = SMCapacityMath.SafeAdd(physicalValues[idx], sum);
                }
            }

            if (reservedValues != null && claims.Count > 0)
            {
                int now = NowTick();
                int activeClaimCount = 0;
                scratchActiveReservedByStack.Clear();
                for (int i = 0; i < claims.Count; i++)
                {
                    OutgoingClaim c = claims[i];
                    if (c == null || c.Count <= 0 || now >= c.ExpiryTick) continue;
                    Thing stack = c.Stack;
                    if (stack == null || stack.Destroyed || stack.def == null) continue;
                    if (!IsStackUsable(stack, null)) continue;
                    activeClaimCount++;
                    if (!SMTelemetryClassifier.TryClassifyResource(stack.def, out _)) continue;
                    scratchActiveReservedByStack.TryGetValue(stack, out int prev);
                    scratchActiveReservedByStack[stack] = prev + c.Count;
                }
                if (reservedValues.Length > (int)SMTelemetryMetric.TotalSlots)
                {
                    reservedValues[(int)SMTelemetryMetric.TotalSlots] = activeClaimCount;
                }
                foreach (KeyValuePair<Thing, int> kv in scratchActiveReservedByStack)
                {
                    Thing stack = kv.Key;
                    if (!SMTelemetryClassifier.TryClassifyResource(stack.def, out SMTelemetryMetric metric)) continue;
                    int idx = (int)metric;
                    if (idx < 0 || idx >= reservedValues.Length) continue;
                    int clamped = Math.Min(kv.Value, Math.Max(0, stack.stackCount));
                    reservedValues[idx] = SMCapacityMath.SafeAdd(reservedValues[idx], clamped);
                }
                scratchActiveReservedByStack.Clear();
            }
            else if (reservedValues != null && reservedValues.Length > (int)SMTelemetryMetric.TotalSlots)
            {
                reservedValues[(int)SMTelemetryMetric.TotalSlots] = 0L;
            }
        }

        public SMDepletionForecastResult ComputeMetricForecast(SMTelemetryMetric metric)
        {
            CollectLiveTelemetrySnapshot(out _, scratchPhysical, scratchReserved);
            int idx = (int)metric;
            long phys = idx >= 0 && idx < scratchPhysical.Length ? scratchPhysical[idx] : 0L;
            long resv = idx >= 0 && idx < scratchReserved.Length ? scratchReserved[idx] : 0L;
            return SMDepletionForecast.Compute(metric, TelemetryStore.State.Daily, phys, resv, NowTick());
        }

        public void ComputeAllConsumableForecasts(List<SMDepletionForecastResult> dest)
        {
            if (dest == null) return;
            dest.Clear();
            CollectLiveTelemetrySnapshot(out _, scratchPhysical, scratchReserved);
            SMRingBuffer<SMTelemetrySample> daily = TelemetryStore.State.Daily;
            int now = NowTick();
            for (int m = (int)SMTelemetryMetric.Food; m < SMTelemetrySample.MetricCount; m++)
            {
                SMTelemetryMetric metric = (SMTelemetryMetric)m;
                dest.Add(SMDepletionForecast.Compute(metric, daily, scratchPhysical[m], scratchReserved[m], now));
            }
        }
    }
}
