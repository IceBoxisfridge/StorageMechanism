using System;
using System.Collections.Generic;
using System.Globalization;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // S29 Inventory Telemetry & Depletion Forecast Dialog:
    // Fixed-length daily (15d) & seasonal (4 quadrums) line chart + D0 in-transit depletion table.
    public sealed class Dialog_SMTelemetryReport : SMScrollableWindow
    {
        private readonly Map map;
        private SMTelemetryMetric selectedMetric = SMTelemetryMetric.TotalSlots;
        private bool seasonalMode;

        private readonly List<SMTelemetrySample> sampleCache = new List<SMTelemetrySample>(SMTelemetryHistoryState.MaxDailySamples);
        private readonly List<SMDepletionForecastResult> forecastCache = new List<SMDepletionForecastResult>(5);
        private readonly long[] livePhysical = new long[SMTelemetrySample.MetricCount];
        private readonly long[] liveReserved = new long[SMTelemetrySample.MetricCount];
        private long liveCapacity;

        private long lastPoolRev = -1;
        private long lastResRev = -1;
        private long lastTelemetryRev = -1;
        private int lastRefreshTick = -1000;
        private int lastSampleDay = -2;
        private int lastSampleCount = -1;
        private bool lastSeasonalMode;

        private static readonly Color BgChart = new Color(0.08f, 0.10f, 0.12f, 0.94f);
        private static readonly Color BorderChart = new Color(0.28f, 0.34f, 0.40f, 0.90f);
        private static readonly Color GridLine = new Color(0.25f, 0.30f, 0.35f, 0.45f);
        private static readonly Color CapLine = new Color(0.85f, 0.65f, 0.25f, 0.65f);
        private static readonly Color AccentTab = new Color(0.22f, 0.68f, 0.72f, 0.95f);
        private static readonly Color RowAlt = new Color(1f, 1f, 1f, 0.04f);
        private static readonly Color RowSelected = new Color(0.22f, 0.68f, 0.72f, 0.16f);

        private static readonly Color ColCritical = new Color(0.95f, 0.32f, 0.30f);
        private static readonly Color ColWarning = new Color(0.95f, 0.72f, 0.24f);
        private static readonly Color ColSafe = new Color(0.36f, 0.84f, 0.48f);
        private static readonly Color ColStable = new Color(0.36f, 0.80f, 0.88f);
        private static readonly Color ColMuted = new Color(0.65f, 0.68f, 0.72f);

        public override Vector2 InitialSize => new Vector2(886f, 660f);

        public Dialog_SMTelemetryReport(Map map)
        {
            this.map = map;
            doCloseX = true;
            doCloseButton = true;
            absorbInputAroundWindow = true;
            closeOnClickedOutside = true;
        }

        public static Command_Action CreateOpenTelemetryGizmo(Map map)
        {
            return new Command_Action
            {
                defaultLabel = "SM_TelemetryGizmoLabel".Translate(),
                defaultDesc = "SM_TelemetryGizmoDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_ArrayCore", false) ?? BaseContent.BadTex,
                action = delegate
                {
                    if (map != null) Find.WindowStack.Add(new Dialog_SMTelemetryReport(map));
                }
            };
        }

        protected override void DrawContents(Rect inRect)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null)
            {
                Close();
                return;
            }

            RefreshCacheIfNeeded(pool, force: false);

            float y = inRect.y;
            DrawHeaderBar(new Rect(inRect.x, y, inRect.width, 34f), pool);
            y += 40f;

            DrawMetricTabs(new Rect(inRect.x, y, inRect.width, 28f));
            y += 34f;

            Rect chartArea = new Rect(inRect.x, y, inRect.width, 232f);
            DrawLineChart(chartArea);
            y += 240f;

            Rect tableArea = new Rect(inRect.x, y, inRect.width, 206f);
            DrawForecastTable(tableArea);
            y += 210f;

            Text.Font = GameFont.Tiny;
            GUI.color = ColMuted;
            Widgets.Label(new Rect(inRect.x, y, inRect.width, 32f), "SM_TelemetryFooterHint".Translate());
            GUI.color = Color.white;
            Text.Font = GameFont.Small;
        }

        private void RefreshCacheIfNeeded(MapComponent_StoragePool pool, bool force)
        {
            SMTelemetryHistoryState st = pool.TelemetryStore.State;
            SMRingBuffer<SMTelemetrySample> activeBuf = seasonalMode ? st.Quadrum : st.Daily;
            int nowTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            bool periodicDue = nowTick < lastRefreshTick || (nowTick - lastRefreshTick >= 60);
            if (!force &&
                !periodicDue &&
                pool.Revision == lastPoolRev &&
                pool.ReservationRevision == lastResRev &&
                st.TelemetryRevision == lastTelemetryRev &&
                st.LastSampledDay == lastSampleDay &&
                activeBuf.Count == lastSampleCount &&
                seasonalMode == lastSeasonalMode)
            {
                return;
            }

            lastPoolRev = pool.Revision;
            lastResRev = pool.ReservationRevision;
            lastTelemetryRev = st.TelemetryRevision;
            lastRefreshTick = nowTick;
            lastSampleDay = st.LastSampledDay;
            lastSampleCount = activeBuf.Count;
            lastSeasonalMode = seasonalMode;

            activeBuf.CopyToOrderedList(sampleCache);
            pool.CollectLiveTelemetrySnapshot(out liveCapacity, livePhysical, liveReserved);

            forecastCache.Clear();
            SMRingBuffer<SMTelemetrySample> daily = st.Daily;
            for (int m = (int)SMTelemetryMetric.Food; m < SMTelemetrySample.MetricCount; m++)
            {
                forecastCache.Add(SMDepletionForecast.Compute((SMTelemetryMetric)m, daily, livePhysical[m], liveReserved[m], nowTick));
            }
        }

        private void DrawHeaderBar(Rect rect, MapComponent_StoragePool pool)
        {
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(rect.x, rect.y, rect.width - 365f, rect.height), "SM_TelemetryReportTitle".Translate());
            Text.Font = GameFont.Small;

            float btnW = 104f;
            float x = rect.xMax - btnW * 3f - 44f;

            Rect dailyRect = new Rect(x, rect.y + 2f, btnW, 28f);
            if (SMDialogControls.Choice(dailyRect, "SM_TelemetryDailyBtn".Translate(), !seasonalMode))
            {
                seasonalMode = false;
                RefreshCacheIfNeeded(pool, force: true);
            }

            Rect seasonRect = new Rect(x + btnW + 6f, rect.y + 2f, btnW, 28f);
            if (SMDialogControls.Choice(seasonRect, "SM_TelemetrySeasonalBtn".Translate(), seasonalMode))
            {
                seasonalMode = true;
                RefreshCacheIfNeeded(pool, force: true);
            }

            Rect sampleRect = new Rect(x + (btnW + 6f) * 2f, rect.y + 2f, btnW, 28f);
            if (Widgets.ButtonText(sampleRect, "SM_TelemetrySampleNowBtn".Translate()))
            {
                pool.RecordTelemetrySampleNow(forceUpdateCurrentDay: true);
                RefreshCacheIfNeeded(pool, force: true);
            }
        }

        private void DrawMetricTabs(Rect rect)
        {
            float gap = 4f;
            float tabW = (rect.width - gap * (SMTelemetrySample.MetricCount - 1)) / SMTelemetrySample.MetricCount;
            for (int i = 0; i < SMTelemetrySample.MetricCount; i++)
            {
                SMTelemetryMetric metric = (SMTelemetryMetric)i;
                Rect r = new Rect(rect.x + i * (tabW + gap), rect.y, tabW, rect.height);
                if (metric == selectedMetric)
                {
                    Widgets.DrawBoxSolid(r, RowSelected);
                }
                if (Widgets.ButtonText(r, GetMetricLabel(metric)))
                {
                    selectedMetric = metric;
                }
                if (metric == selectedMetric)
                {
                    Widgets.DrawBoxSolid(new Rect(r.x, r.yMax - 2f, r.width, 2f), AccentTab);
                }
            }
        }

        private void DrawLineChart(Rect rect)
        {
            Widgets.DrawBoxSolid(rect, BgChart);
            GUI.color = BorderChart;
            Widgets.DrawBox(rect, 1);
            GUI.color = Color.white;

            int idx = (int)selectedMetric;
            long curVal = livePhysical[idx];
            long curRes = liveReserved[idx];
            int capSlots = seasonalMode ? SMTelemetryHistoryState.MaxQuadrumSamples : SMTelemetryHistoryState.MaxDailySamples;

            string summary = selectedMetric == SMTelemetryMetric.TotalSlots
                ? "SM_TelemetryChartHeaderSlots".Translate(GetMetricLabel(selectedMetric), SMFormat.Exact(curVal), SMFormat.Capacity(liveCapacity, liveCapacity == long.MaxValue), sampleCache.Count, capSlots)
                : "SM_TelemetryChartHeaderRes".Translate(GetMetricLabel(selectedMetric), SMFormat.Exact(curVal), SMFormat.Exact(curRes), sampleCache.Count, capSlots);

            Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(rect.x + 10f, rect.y + 5f, rect.width - 20f, 20f), summary);

            Rect plot = new Rect(rect.x + 56f, rect.y + 28f, rect.width - 74f, rect.height - 54f);
            if (sampleCache.Count == 0)
            {
                TextAnchor prevA = Text.Anchor;
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = ColMuted;
                Widgets.Label(plot, "SM_TelemetryNoData".Translate());
                GUI.color = Color.white;
                Text.Anchor = prevA;
                Text.Font = GameFont.Small;
                return;
            }

            long maxVal = 1L;
            for (int i = 0; i < sampleCache.Count; i++)
            {
                long v = sampleCache[i].GetValue(selectedMetric);
                if (v > maxVal) maxVal = v;
                if (selectedMetric == SMTelemetryMetric.TotalSlots && sampleCache[i].TotalCapacity > maxVal && sampleCache[i].TotalCapacity < long.MaxValue)
                {
                    maxVal = sampleCache[i].TotalCapacity;
                }
            }
            if (curVal > maxVal) maxVal = curVal;
            if (selectedMetric == SMTelemetryMetric.TotalSlots && liveCapacity > maxVal && liveCapacity < long.MaxValue) maxVal = liveCapacity;
            double yScaleMax = maxVal <= 10L ? 10.0 : maxVal * 1.1;

            // Gridlines & Y-axis labels (0%, 50%, 100%)
            TextAnchor prevAnchor = Text.Anchor;
            Text.Anchor = TextAnchor.MiddleRight;
            for (int g = 0; g <= 2; g++)
            {
                float frac = g * 0.5f;
                float gy = plot.yMax - plot.height * frac;
                Widgets.DrawLine(new Vector2(plot.x, gy), new Vector2(plot.xMax, gy), GridLine, 1f);
                double scaledTick = yScaleMax * frac;
                long tickVal = scaledTick >= (double)long.MaxValue
                    ? long.MaxValue
                    : (scaledTick <= 0.0 ? 0L : (long)Math.Round(scaledTick));
                GUI.color = ColMuted;
                Widgets.Label(new Rect(rect.x + 2f, gy - 9f, 50f, 18f), SMFormat.Compact(tickVal));
            }
            GUI.color = Color.white;
            Text.Anchor = prevAnchor;

            // Capacity reference line for TotalSlots (skip when T6 infinite capacity)
            if (selectedMetric == SMTelemetryMetric.TotalSlots && liveCapacity > 0L && liveCapacity < long.MaxValue)
            {
                float cy = plot.yMax - (float)((liveCapacity / yScaleMax) * plot.height);
                cy = Mathf.Clamp(cy, plot.y, plot.yMax);
                Widgets.DrawLine(new Vector2(plot.x, cy), new Vector2(plot.xMax, cy), CapLine, 1f);
            }

            Color lineCol = GetMetricColor(selectedMetric);
            int n = sampleCache.Count;
            int minPeriod = sampleCache[0].PeriodIndex;
            int maxPeriod = sampleCache[n - 1].PeriodIndex;
            int periodSpan = maxPeriod - minPeriod;
            Vector2 prevPt = Vector2.zero;
            for (int i = 0; i < n; i++)
            {
                SMTelemetrySample s = sampleCache[i];
                long v = s.GetValue(selectedMetric);
                float px = (n == 1 || periodSpan <= 0)
                    ? plot.x + plot.width * 0.5f
                    : plot.x + plot.width * Mathf.Clamp01((float)(s.PeriodIndex - minPeriod) / (float)periodSpan);
                float py = plot.yMax - (float)((v / yScaleMax) * plot.height);
                py = Mathf.Clamp(py, plot.y, plot.yMax);
                Vector2 pt = new Vector2(px, py);

                if (i > 0)
                {
                    Widgets.DrawLine(prevPt, pt, lineCol, 2f);
                }
                prevPt = pt;

                Widgets.DrawBoxSolid(new Rect(px - 3f, py - 3f, 6f, 6f), lineCol);

                Rect tipHit = new Rect(px - 8f, py - 8f, 16f, 16f);
                string periodLbl = FormatPeriodLabel(s.PeriodIndex, seasonalMode);
                string tip = selectedMetric == SMTelemetryMetric.TotalSlots
                    ? "SM_TelemetryPointTipSlots".Translate(periodLbl, SMFormat.Exact(v), SMFormat.Capacity(s.TotalCapacity, s.TotalCapacity == long.MaxValue))
                    : "SM_TelemetryPointTipRes".Translate(periodLbl, GetMetricLabel(selectedMetric), SMFormat.Exact(v));
                TooltipHandler.TipRegion(tipHit, tip);

                if (ShouldDrawXLabel(i, n))
                {
                    Text.Anchor = TextAnchor.UpperCenter;
                    GUI.color = ColMuted;
                    Widgets.Label(new Rect(px - 24f, plot.yMax + 3f, 48f, 18f), periodLbl);
                    GUI.color = Color.white;
                    Text.Anchor = prevAnchor;
                }
            }

            if (n == 1)
            {
                GUI.color = ColMuted;
                Widgets.Label(new Rect(plot.x + 4f, plot.y + 4f, plot.width - 8f, 20f), "SM_TelemetrySingleSampleHint".Translate());
                GUI.color = Color.white;
            }
            Text.Font = GameFont.Small;
        }

        private void DrawForecastTable(Rect rect)
        {
            float y = rect.y;
            Text.Font = GameFont.Small;
            Widgets.Label(new Rect(rect.x, y, rect.width, 24f), "SM_TelemetryForecastHeader".Translate());
            y += 26f;

            float wRes = 118f;
            float wPhys = 104f;
            float wResv = 104f;
            float wNet = 104f;
            float wRate = 128f;
            float wDays = 114f;
            float wStat = rect.width - (wRes + wPhys + wResv + wNet + wRate + wDays);

            Text.Font = GameFont.Tiny;
            GUI.color = ColMuted;
            DrawColHeader(rect.x, y, wRes, "SM_TelemetryColResource".Translate(), TextAnchor.MiddleLeft);
            DrawColHeader(rect.x + wRes, y, wPhys, "SM_TelemetryColPhysical".Translate(), TextAnchor.MiddleRight);
            DrawColHeader(rect.x + wRes + wPhys, y, wResv, "SM_TelemetryColReserved".Translate(), TextAnchor.MiddleRight);
            DrawColHeader(rect.x + wRes + wPhys + wResv, y, wNet, "SM_TelemetryColNetAvail".Translate(), TextAnchor.MiddleRight);
            DrawColHeader(rect.x + wRes + wPhys + wResv + wNet, y, wRate, "SM_TelemetryColRate".Translate(), TextAnchor.MiddleRight);
            DrawColHeader(rect.x + wRes + wPhys + wResv + wNet + wRate, y, wDays, "SM_TelemetryColDays".Translate(), TextAnchor.MiddleRight);
            DrawColHeader(rect.x + wRes + wPhys + wResv + wNet + wRate + wDays, y, wStat, "SM_TelemetryColStatus".Translate(), TextAnchor.MiddleCenter);
            GUI.color = Color.white;
            y += 20f;
            Widgets.DrawLineHorizontal(rect.x, y, rect.width);
            y += 4f;

            Text.Font = GameFont.Small;
            for (int i = 0; i < forecastCache.Count; i++)
            {
                SMDepletionForecastResult f = forecastCache[i];
                Rect row = new Rect(rect.x, y, rect.width, 28f);
                if (f.Metric == selectedMetric)
                {
                    Widgets.DrawBoxSolid(row, RowSelected);
                }
                else if (i % 2 == 1)
                {
                    Widgets.DrawBoxSolid(row, RowAlt);
                }
                Widgets.DrawHighlightIfMouseover(row);
                if (Widgets.ButtonInvisible(row))
                {
                    selectedMetric = f.Metric;
                }

                string rateStr = f.SampleCountUsed < 2
                    ? "--"
                    : FormatSignedRate(f.WeightedDailyRate);
                string daysStr = FormatDepletionDays(f);
                Color sevCol = GetSeverityColor(f.Severity);

                DrawCell(rect.x + 4f, y, wRes - 4f, GetMetricLabel(f.Metric), TextAnchor.MiddleLeft, Color.white);
                DrawCell(rect.x + wRes, y, wPhys - 6f, SMFormat.Exact(f.PhysicalStock), TextAnchor.MiddleRight, Color.white);
                DrawCell(rect.x + wRes + wPhys, y, wResv - 6f, SMFormat.Exact(f.ReservedInTransit), TextAnchor.MiddleRight, f.ReservedInTransit > 0 ? ColWarning : ColMuted);
                DrawCell(rect.x + wRes + wPhys + wResv, y, wNet - 6f, SMFormat.Exact(f.NetAvailable), TextAnchor.MiddleRight, Color.white);
                DrawCell(rect.x + wRes + wPhys + wResv + wNet, y, wRate - 6f, rateStr, TextAnchor.MiddleRight, f.WeightedDailyRate < -SMDepletionForecast.MinConsumptionRate ? ColWarning : ColStable);
                DrawCell(rect.x + wRes + wPhys + wResv + wNet + wRate, y, wDays - 6f, daysStr, TextAnchor.MiddleRight, sevCol);
                DrawCell(rect.x + wRes + wPhys + wResv + wNet + wRate + wDays, y, wStat, GetSeverityLabel(f.Severity), TextAnchor.MiddleCenter, sevCol);

                string rowTip = "SM_TelemetryRowTooltip".Translate(
                    GetMetricLabel(f.Metric),
                    FormatSignedRate(f.Rate3Day),
                    FormatSignedRate(f.Rate7Day),
                    FormatSignedRate(f.WeightedDailyRate),
                    f.SampleCountUsed);
                TooltipHandler.TipRegion(row, rowTip);

                y += 30f;
            }
        }

        private static void DrawColHeader(float x, float y, float w, string label, TextAnchor anchor)
        {
            TextAnchor prev = Text.Anchor;
            Text.Anchor = anchor;
            Widgets.Label(new Rect(x, y, w, 20f), label);
            Text.Anchor = prev;
        }

        private static void DrawCell(float x, float y, float w, string text, TextAnchor anchor, Color color)
        {
            TextAnchor prevA = Text.Anchor;
            Color prevC = GUI.color;
            Text.Anchor = anchor;
            GUI.color = color;
            SMDialogControls.Label(new Rect(x, y, w, 28f), text);
            GUI.color = prevC;
            Text.Anchor = prevA;
        }

        private static bool ShouldDrawXLabel(int i, int n)
        {
            if (n <= 6) return true;
            if (i == 0 || i == n - 1) return true;
            int step = n > 10 ? 3 : 2;
            return i % step == 0;
        }

        private static string FormatPeriodLabel(int periodIndex, bool isSeasonal)
        {
            return isSeasonal
                ? "SM_TelemetryQuadrumAxis".Translate(periodIndex + 1)
                : "SM_TelemetryDayAxis".Translate(periodIndex + 1);
        }

        private static string FormatSignedRate(double rate)
        {
            string sign = rate > 0.0005 ? "+" : string.Empty;
            return "SM_TelemetryRatePerDay".Translate(sign + rate.ToString("0.0", CultureInfo.InvariantCulture));
        }

        internal static string FormatDepletionDays(SMDepletionForecastResult f)
        {
            if (f.Severity == SMForecastSeverity.Depleted) return "SM_TelemetryDaysZero".Translate();
            if (f.Severity == SMForecastSeverity.Stable) return "SM_TelemetryDaysStable".Translate();
            if (f.Severity == SMForecastSeverity.InsufficientData) return "--";
            return "SM_TelemetryDaysValue".Translate(f.EstimatedDaysRemaining.ToString("0.0", CultureInfo.InvariantCulture));
        }

        internal static string GetMetricLabel(SMTelemetryMetric metric)
        {
            switch (metric)
            {
                case SMTelemetryMetric.TotalSlots: return "SM_TelemetryMetricSlots".Translate();
                case SMTelemetryMetric.Food: return "SM_TelemetryMetricFood".Translate();
                case SMTelemetryMetric.Medicine: return "SM_TelemetryMetricMedicine".Translate();
                case SMTelemetryMetric.Fuel: return "SM_TelemetryMetricFuel".Translate();
                case SMTelemetryMetric.Steel: return "SM_TelemetryMetricSteel".Translate();
                case SMTelemetryMetric.Components: return "SM_TelemetryMetricComponents".Translate();
                default: return metric.ToString();
            }
        }

        private static Color GetMetricColor(SMTelemetryMetric metric)
        {
            switch (metric)
            {
                case SMTelemetryMetric.TotalSlots: return new Color(0.28f, 0.82f, 0.86f);
                case SMTelemetryMetric.Food: return new Color(0.45f, 0.86f, 0.42f);
                case SMTelemetryMetric.Medicine: return new Color(0.94f, 0.42f, 0.48f);
                case SMTelemetryMetric.Fuel: return new Color(0.96f, 0.68f, 0.24f);
                case SMTelemetryMetric.Steel: return new Color(0.72f, 0.78f, 0.84f);
                case SMTelemetryMetric.Components: return new Color(0.76f, 0.56f, 0.96f);
                default: return Color.white;
            }
        }

        internal static string GetSeverityLabel(SMForecastSeverity sev)
        {
            switch (sev)
            {
                case SMForecastSeverity.Depleted: return "SM_TelemetryStatusDepleted".Translate();
                case SMForecastSeverity.Critical: return "SM_TelemetryStatusCritical".Translate();
                case SMForecastSeverity.Warning: return "SM_TelemetryStatusWarning".Translate();
                case SMForecastSeverity.Safe: return "SM_TelemetryStatusSafe".Translate();
                case SMForecastSeverity.Stable: return "SM_TelemetryStatusStable".Translate();
                default: return "SM_TelemetryStatusCollecting".Translate();
            }
        }

        internal static Color GetSeverityColor(SMForecastSeverity sev)
        {
            if (sev == SMForecastSeverity.Depleted || sev == SMForecastSeverity.Critical) return ColCritical;
            if (sev == SMForecastSeverity.Warning) return ColWarning;
            if (sev == SMForecastSeverity.Safe) return ColSafe;
            if (sev == SMForecastSeverity.Stable) return ColStable;
            return ColMuted;
        }
    }
}
