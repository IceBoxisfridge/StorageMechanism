using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public sealed class SMStockRule : IExposable
    {
        public string item;
        public int target;
        public bool send, receive;

        public ThingDef Def => string.IsNullOrEmpty(item) ? null : DefDatabase<ThingDef>.GetNamedSilentFail(item);
        public void ExposeData()
        {
            Scribe_Values.Look(ref item, "item");
            Scribe_Values.Look(ref target, "target", 1);
            Scribe_Values.Look(ref send, "send", false);
            Scribe_Values.Look(ref receive, "receive", false);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) target = Math.Max(1, Math.Min(999999, target));
        }
    }

    public sealed class SMGearPreset : IExposable
    {
        public string name = "";
        public List<SMStockRule> items = new List<SMStockRule>();

        public void ExposeData()
        {
            Scribe_Values.Look(ref name, "name", "");
            Scribe_Collections.Look(ref items, "items", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                name = name ?? "";
                SMLogisticsPlan.Normalize(ref items, 12);
            }
        }
    }

    public sealed class SMLogisticsPlan : IExposable
    {
        public bool autoDefense, autoBalance, automaticMode, alarmLatched;
        public int lastHostile = -1;
        public SMDispatchHistory history = new SMDispatchHistory();
        public List<SMStockRule> rules = new List<SMStockRule>();
        public List<SMGearPreset> kits = new List<SMGearPreset>();

        public void ExposeData()
        {
            Scribe_Deep.Look(ref history, "withdrawals");
            if (history == null) history = new SMDispatchHistory();
            Scribe_Values.Look(ref autoDefense, "autoDefense", false);
            Scribe_Values.Look(ref autoBalance, "autoBalance", false);
            Scribe_Values.Look(ref automaticMode, "automaticMode", false);
            Scribe_Values.Look(ref alarmLatched, "alarmLatched", false);
            Scribe_Values.Look(ref lastHostile, "lastHostile", -1);
            Scribe_Collections.Look(ref rules, "rules", LookMode.Deep);
            Scribe_Collections.Look(ref kits, "kits", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                Normalize(ref rules, 40);
                kits = kits ?? new List<SMGearPreset>();
                kits.RemoveAll(x => x == null);
                if (kits.Count > 12) kits.RemoveRange(12, kits.Count - 12);
            }
        }

        internal static void Normalize(ref List<SMStockRule> list, int max)
        {
            list = list ?? new List<SMStockRule>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            list.RemoveAll(x => x == null || string.IsNullOrEmpty(x.item) || !seen.Add(x.item));
            if (list.Count > max) list.RemoveRange(max, list.Count - max);
        }

        // Only revert a mode this controller actually selected. A manual override
        // while enemies remain present suppresses re-entry until a new encounter.
        internal int AlarmStep(bool hostile, int now, SMReadinessMode mode)
        {
            if (mode != SMReadinessMode.CombatDefense) automaticMode = false;
            if (!autoDefense || !hostile)
            {
                if (autoDefense && lastHostile >= 0 && now >= lastHostile && now - lastHostile < 600) return 0;
                alarmLatched = false;
                lastHostile = -1;
                bool restore = automaticMode;
                automaticMode = false;
                return restore ? -1 : 0;
            }
            lastHostile = now;
            if (alarmLatched || mode == SMReadinessMode.EmergencySilent) return 0;
            alarmLatched = true;
            automaticMode = mode == SMReadinessMode.Normal;
            return 1;
        }
    }

    public sealed partial class MapComponent_StoragePool
    {
        private SMLogisticsPlan logistics = new SMLogisticsPlan();
        public SMLogisticsPlan Logistics => logistics;
        internal void ExposeLogistics()
        {
            Scribe_Deep.Look(ref logistics, "smLogistics110");
            if (logistics == null) logistics = new SMLogisticsPlan();
        }

        internal List<Building_SMSupplyCrate> LocalCrates()
        {
            var result = new List<Building_SMSupplyCrate>();
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail("SM_SupplyCrate");
            if (def != null && map != null && !map.Disposed)
                foreach (Thing t in map.listerThings.ThingsOfDef(def))
                    if (t is Building_SMSupplyCrate c && c.Spawned && c.Faction == Faction.OfPlayer) result.Add(c);
            return result;
        }

        internal void TickAlert(int tick)
        {
            if ((!logistics.autoDefense && !logistics.automaticMode && !logistics.alarmLatched)
                || map == null || map.Disposed || (tick + map.uniqueID) % 180 != 0) return;
            bool threat = logistics.autoDefense && GenHostility.AnyHostileActiveThreatToPlayer(map);
            int step = logistics.AlarmStep(threat, tick, ReadinessMode);
            if (step > 0) Mobilize(true);
            else if (step < 0) SetReadinessMode(SMReadinessMode.Normal);
        }

        internal void Mobilize(bool automatic)
        {
            if (!AllowsAmmoAndCombatMed || map == null || map.Disposed) return;
            bool owns = automatic && logistics.automaticMode;
            if (ReadinessMode != SMReadinessMode.CombatDefense) SetReadinessMode(SMReadinessMode.CombatDefense);
            logistics.automaticMode = owns;
            int count = 0, moved = 0;
            foreach (Building_SMSupplyCrate crate in LocalCrates())
            {
                if (crate.SupplyMode != 2 || !crate.IsAutoResupplyActive) continue;
                count++;
                moved += crate.FillLocal(32);
            }
            Messages.Message("SM_LogMobilized".Translate(WorldComponent_SMGlobalGrid.FormatMapLabel(map), count, moved),
                MessageTypeDefOf.NeutralEvent, false);
        }
    }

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
