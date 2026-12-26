using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed partial class Dialog_SMLogistics : SMScrollableWindow
    {
        private readonly Map map;
        private readonly MapComponent_StoragePool pool;
        private SMLogisticsPlan Plan => pool.Logistics;
        private int page;
        private Vector2 scroll;
        private readonly string[] tabs = { "SM_LogOverview", "SM_LogCabinets", "SM_LogKits", "SM_LogRoutes" };
        private readonly List<Report> reports = new List<Report>();
        private readonly List<Building_SMSupplyCrate> crates;
        private static readonly Color Teal = new Color(.45f, .91f, .85f);
        private static readonly Color Muted = new Color(.72f, .77f, .81f);
        private static readonly Color Stripe = new Color(1f, 1f, 1f, .045f);

        private sealed class Report
        {
            internal MapComponent_StoragePool Pool;
            internal List<SMDepletionForecastResult> Rows = new List<SMDepletionForecastResult>();
            internal long Revision, Reservations;
            internal int Tick;
        }

        public static Command_Action OpenCommand(Map m) => new Command_Action
        {
            defaultLabel = "SM_LogTitle".Translate(),
            defaultDesc = "SM_LogIntro".Translate(),
            icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_SupplyCrate", false) ?? BaseContent.BadTex,
            action = () => Find.WindowStack.Add(new Dialog_SMLogistics(m))
        };

        public override Vector2 InitialSize => new Vector2(920f, 650f);
        public Dialog_SMLogistics(Map map, int startPage = 0)
        {
            this.map = map;
            page = Mathf.Clamp(startPage,0,3);
            pool = MapComponent_StoragePool.Get(map);
            doCloseButton = doCloseX = forcePause = absorbInputAroundWindow = true;
            crates = pool.LocalCrates();
            foreach (Map m in Find.Maps)
            {
                if (m == null || m.Disposed) continue;
                var p = MapComponent_StoragePool.Get(m);
                if (p == null || (m != map && p.Units.Count == 0)) continue;
                reports.Insert(m == map ? 0 : reports.Count, new Report { Pool = p, Tick = -1 });
            }
            var selected = Find.Selector.SingleSelectedThing as Pawn;
            if (SMKitIssue.Eligible(selected, map)) person = selected;
        }

        private static void Cell(float x, float y, float w, string label, Color? color = null)
        {
            Color previous = GUI.color;
            GUI.color = color ?? Color.white;
            SMDialogControls.Label(new Rect(x, y + 3f, w, 26f), label);
            GUI.color = previous;
        }

        private static bool Btn(float x, float y, float w, string key, bool enabled = true)
        {
            Rect r = new Rect(x, y, w, 28f);
            string label = key.Translate();
            TooltipHandler.TipRegion(r, label);
            return Widgets.ButtonText(r, label.Truncate(w - 8f), active: enabled);
        }

        internal void SelectPage(int p)
        {
            int next = Mathf.Clamp(p, 0, 3);
            if (page == next) return;
            page = next;
            catalog = null;
            scroll = catalogScroll = Vector2.zero;
            search = status = "";
            GUI.FocusControl(null);
        }

        protected override void DrawContents(Rect r)
        {
            if (pool == null || map.Disposed || Find.CurrentMap != map) { if (!EmbeddedMode) Close(); return; }
            Rect content;
            if (!EmbeddedMode)
            {
                Text.Font = GameFont.Medium;
                SMDialogControls.Label(new Rect(0, 0, r.width - 402f, 33f),
                    "SM_LogTitle".Translate() + "   ·   " + WorldComponent_SMGlobalGrid.FormatMapLabel(map));
                Text.Font = GameFont.Small;
                if (Btn(r.width - 388f, 0, 170, "SM_OCenter")) Find.WindowStack.Add(new Dialog_SMCommand(pool));
                Cell(r.width - 207f, 2, 166, SMReadinessLogic.GetLabelKey(pool.ReadinessMode).Translate(), Teal);
                float step = r.width / tabs.Length;
                for (int i = 0; i < tabs.Length; i++)
                    if (SMDialogControls.Choice(new Rect(i * step, 42, step - 4f, 32), tabs[i].Translate(), page == i) && page != i)
                    {
                        SelectPage(i);
                    }
                content = new Rect(0, 86, r.width, r.height - 134);
            }
            else
            {
                content = new Rect(0, 2, r.width, r.height - 4);
            }
            if (page == 0) DrawOverview(content);
            else if (page == 1) DrawCabinets(content);
            else DrawEditor(content, page == 2);
        }

        private void DrawOverview(Rect r)
        {
            if (Btn(r.width - 155, r.y, 155, "SM_TelemetryGizmoLabel"))
                Find.WindowStack.Add(new Dialog_SMTelemetryReport(map));
            Widgets.Label(new Rect(0, r.y, r.width - 168f, 49), "SM_LogForecastHint".Translate());
            string[] keys = { "SM_TelemetryColResource", "SM_TelemetryColNetAvail", "SM_LogYesterday",
                "SM_LogToday", "SM_TelemetryColRate", "SM_TelemetryColDays", "SM_TelemetryColStatus" };
            float col = (r.width - 20f) / keys.Length;
            for (int i = 0; i < keys.Length; i++) Cell(i * col + 5, r.y + 50, col - 8, keys[i].Translate(), Muted);
            Rect box = new Rect(0, r.y + 80, r.width, r.height - 80);
            Rect view = new Rect(0, 0, box.width - 18, reports.Count * 192f);
            Widgets.BeginScrollView(box, ref scroll, view);
            try
            {
                float y = 0;
                int tick = Find.TickManager.TicksGame;
                foreach (Report report in reports)
                {
                    var p = report.Pool;
                    if (p.map.Disposed) continue;
                    if (report.Tick != tick || report.Revision != p.Revision || report.Reservations != p.ReservationRevision)
                    {
                        p.ComputeAllConsumableForecasts(report.Rows);
                        report.Rows.Sort((a, b) => b.Severity != a.Severity ?
                            b.Severity.CompareTo(a.Severity) : a.Metric.CompareTo(b.Metric));
                        report.Tick = tick; report.Revision = p.Revision; report.Reservations = p.ReservationRevision;
                    }
                    Widgets.DrawBoxSolid(new Rect(0, y, view.width, 29f), new Color(.09f, .25f, .26f, .9f));
                    string sub = p.ActiveUnitCount == 0 ? "SM_GlobalGridStatusOffline" : SMReadinessLogic.GetLabelKey(p.ReadinessMode);
                    Cell(6, y, view.width - 12, WorldComponent_SMGlobalGrid.FormatMapLabel(p.map) + "   ·   " + sub.Translate(), Teal);
                    y += 31;
                    int index = 0;
                    foreach (var f in report.Rows)
                    {
                        if (index++ % 2 == 0) Widgets.DrawBoxSolid(new Rect(0, y, view.width, 30), Stripe);
                        var h = p.Logistics.history;
                        Cell(5, y, col - 8, Dialog_SMTelemetryReport.GetMetricLabel(f.Metric));
                        Cell(col + 5, y, col - 8, SMFormat.Exact(f.NetAvailable));
                        Cell(2 * col + 5, y, col - 8, SMFormat.Exact(h.Get(tick, f.Metric, true)));
                        Cell(3 * col + 5, y, col - 8, SMFormat.Exact(h.Get(tick, f.Metric, false)));
                        Cell(4 * col + 5, y, col - 8, f.SampleCountUsed < 2 ? "—" : f.WeightedDailyRate.ToString("+0.0;-0.0;0.0"));
                        Cell(5 * col + 5, y, col - 8, Dialog_SMTelemetryReport.FormatDepletionDays(f));
                        Cell(6 * col + 5, y, col - 8, Dialog_SMTelemetryReport.GetSeverityLabel(f.Severity),
                            Dialog_SMTelemetryReport.GetSeverityColor(f.Severity));
                        y += 30;
                    }
                    y += 11;
                }
            }
            finally { Widgets.EndScrollView(); }
        }

        private void DrawCabinets(Rect r)
        {
            float y = r.y;
            Widgets.CheckboxLabeled(new Rect(0, y, 260, 28), "SM_LogAutoAlert".Translate(), ref Plan.autoDefense);
            if (Btn(r.width - 390, y, 190, "SM_LogPrepare", pool.AllowsAmmoAndCombatMed)) pool.Mobilize(false);
            if (Btn(r.width - 192, y, 192, "SM_ReadinessNormal", pool.ReadinessMode == SMReadinessMode.CombatDefense))
            {
                if (Plan.autoDefense && GenHostility.AnyHostileActiveThreatToPlayer(map))
                {
                    Plan.alarmLatched = true;
                    Plan.lastHostile = Find.TickManager.TicksGame;
                }
                pool.SetReadinessMode(SMReadinessMode.Normal);
            }
            Widgets.Label(new Rect(0, y + 37, r.width, 68), "SM_LogAlarmHint".Translate());
            y += 109;
            if (crates.Count == 0) { Widgets.Label(new Rect(0, y, r.width, 80), "SM_LogNoCrate".Translate()); return; }
            Rect box = new Rect(0, y, r.width, r.yMax - y);
            Rect view = new Rect(0, 0, box.width - 18, crates.Count * 68);
            Widgets.BeginScrollView(box, ref scroll, view);
            try
            {
                for (int i = 0; i < crates.Count; i++)
                {
                    var c = crates[i];
                    if (!c.Spawned || c.Map != map || c.Faction != Faction.OfPlayer) continue;
                    y = i * 68;
                    if (i % 2 == 0) Widgets.DrawBoxSolid(new Rect(0, y, view.width, 66), Stripe);
                    Cell(6, y, 194, Building_SMSupplyCrate.SupplyKey(c.SupplyMode).Translate(), Teal);
                    Cell(202, y, 186, c.Position.x + ", " + c.Position.z + "  ·  " +
                        (c.AutoResupplyEnabled ? "SM_SupplyCrateAutoOn" : "SM_SupplyCrateAutoOff").Translate());
                    float x = view.width - 451;
                    if (Btn(x, y + 3, 140, "SM_SupplyCrateConfigLabel")) Find.WindowStack.Add(new Dialog_SMSupplyCrateConfig(c));
                    if (Btn(x + 145, y + 3, 150, "SM_SupplyCrateResupplyNowLabel", c.Quotas.Count > 0))
                    {
                        int got = c.TryManualResupply(out var reason);
                        Messages.Message(reason == SMGridOfflineReason.None ? "SM_SupplyCrateManualDoneMsg".Translate(got) :
                            "SM_SupplyCrateOfflineMsg".Translate(Dialog_SMGlobalGrid.FormatOfflineReasonPublic(reason)),
                            c, MessageTypeDefOf.NeutralEvent, false);
                    }
                    if (Btn(x + 300, y + 3, 145, "SM_SupplyCrateUnloadLabel", c.TotalStoredItems() > 0))
                        Messages.Message("SM_SupplyCrateUnloadedMsg".Translate(c.TryUnloadAllSupplies()), c, MessageTypeDefOf.NeutralEvent, false);
                    List<string> labels = new List<string>();
                    foreach (var q in c.Quotas)
                    {
                        var d = DefDatabase<ThingDef>.GetNamedSilentFail(q.DefName);
                        if (d != null) labels.Add(d.LabelCap + " " + c.CountStoredOfDef(d) + "/" + q.TargetCount);
                    }
                    Cell(6, y + 33, view.width - 12, labels.Count == 0 ? "SM_SupplyCrateNoQuotasMsg".Translate().ToString() :
                        string.Join("     ", labels), Muted);
                }
            }
            finally { Widgets.EndScrollView(); }
        }
    }
}
