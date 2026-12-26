using System.Collections.Generic;
using Verse;

namespace StorageMechanism
{
    // Includes shipments and crate fills. Never infer what a pawn ate or used
    // from a withdrawal. The forecast uses the separate physical stock history.
    public sealed class SMDispatchHistory : IExposable
    {
        private int day = -1;
        private List<long> today = new List<long>(new long[SMTelemetrySample.MetricCount]);
        private List<long> previous = new List<long>(new long[SMTelemetrySample.MetricCount]);

        public void ExposeData()
        {
            Scribe_Values.Look(ref day, "day", -1);
            Scribe_Collections.Look(ref today, "today", LookMode.Value);
            Scribe_Collections.Look(ref previous, "previous", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (today?.Count != SMTelemetrySample.MetricCount) today = new List<long>(new long[SMTelemetrySample.MetricCount]);
                if (previous?.Count != SMTelemetrySample.MetricCount) previous = new List<long>(new long[SMTelemetrySample.MetricCount]);
            }
        }

        public void Add(int tick, SMTelemetryMetric metric, int quantity)
        {
            int d = SMTelemetryHistoryState.ComputeDayIndex(tick);
            int index = (int)metric;
            if (index < 1 || index >= SMTelemetrySample.MetricCount || quantity <= 0 || day > d) return;
            if (day != d)
            {
                for (int i = 0; i < today.Count; i++)
                {
                    previous[i] = day == d - 1 ? today[i] : 0L;
                    today[i] = 0L;
                }
                day = d;
            }
            today[index] = SMCapacityMath.SafeAdd(today[index], quantity);
        }

        public long Get(int tick, SMTelemetryMetric metric, bool yesterday)
        {
            int d = SMTelemetryHistoryState.ComputeDayIndex(tick) - (yesterday ? 1 : 0);
            int index = (int)metric;
            if (d < 0 || index < 1 || index >= SMTelemetrySample.MetricCount) return 0;
            return d == day ? today[index] : d == day - 1 ? previous[index] : 0L;
        }
    }
}
