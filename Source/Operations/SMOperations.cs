using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed class SMDirective : IExposable
    {
        public string item, recipe, billID;
        public int keep, make, minimum = 1, recycle;
        public bool sell, locked, essential;
        public ThingDef Def => item.NullOrEmpty() ? null : DefDatabase<ThingDef>.GetNamedSilentFail(item);

        public void ExposeData()
        {
            Scribe_Values.Look(ref item, "def");
            Scribe_Values.Look(ref recipe, "recipe");
            Scribe_Values.Look(ref billID, "billID");
            Scribe_Values.Look(ref keep, "keep");
            Scribe_Values.Look(ref make, "make");
            Scribe_Values.Look(ref minimum, "minimum", 1);
            Scribe_Values.Look(ref recycle, "recycle");
            Scribe_Values.Look(ref sell, "sell");
            Scribe_Values.Look(ref locked, "locked");
            Scribe_Values.Look(ref essential, "essential");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                keep = Math.Max(0, keep);
                make = Math.Max(0, Math.Min(999999, make));
                minimum = Math.Max(1, minimum);
                recycle = Math.Max(0, Math.Min(2, recycle));
            }
        }
    }

    public sealed class SMOfficer : IExposable
    {
        public int pawnId, loadout = -1;
        public List<int> original = new List<int>();
        public List<int> issued = new List<int>();
        public bool changed;
        public void ExposeData()
        {
            Scribe_Values.Look(ref pawnId, "pawnId");
            Scribe_Values.Look(ref loadout, "loadout", -1);
            Scribe_Values.Look(ref changed, "changed");
            Scribe_Collections.Look(ref original, "original", LookMode.Value);
            Scribe_Collections.Look(ref issued, "issued", LookMode.Value);
            original ??= new List<int>();
            issued ??= new List<int>();
        }
    }

    public sealed class SMOperations : IExposable
    {
        public List<SMDirective> rules = new List<SMDirective>();
        public List<SMOfficer> officers = new List<SMOfficer>();
        public List<int> pins = new List<int>();
        public List<int> order = new List<int> { 0, 1, 2, 3 };
        public bool projects, sweep, medic, dress, adviser, field, forge, packs, beacon, evacuation;
        public bool alarm, pendingSweep;
        public int quietSince = -1, lastAdvice = -60000, cooldown = 2500, power = 100;
        public int readyField, readyBeacon, readyForge, readyEvac, readyAid;
        public long credits;
        public int planTarget = -1, evacuated, evacGoal;
        internal bool EvacBlocked;
        internal bool EvacActive => evacuation && planTarget >= 0 && !EvacBlocked;
        public List<int> remaining = new List<int>();
        public List<string> escape = new List<string>();

        public SMDirective Get(string key)
        {
            if (key == null || rules == null) return null;
            for (int i = 0; i < rules.Count; i++)
            {
                SMDirective d = rules[i];
                if (d != null && d.item == key) return d;
            }
            return null;
        }
        public SMDirective Ensure(string key)
        {
            var r = Get(key);
            if (r == null) { r = new SMDirective { item = key }; rules.Add(r); }
            return r;
        }
        public SMOfficer Member(int id, bool add = false)
        {
            if (officers != null)
            {
                for (int i = 0; i < officers.Count; i++)
                {
                    SMOfficer o = officers[i];
                    if (o != null && o.pawnId == id) return o;
                }
            }
            if (add) { var r = new SMOfficer { pawnId = id }; officers.Add(r); return r; }
            return null;
        }
        public void RemoveKit(int index)
        {
            foreach (var o in officers)
                if (o.loadout == index) o.loadout = -1;
                else if (o.loadout > index) o.loadout--;
        }
        public void ExposeData()
        {
            Scribe_Collections.Look(ref rules, "rules", LookMode.Deep);
            Scribe_Collections.Look(ref officers, "officers", LookMode.Deep);
            Scribe_Collections.Look(ref pins, "pins", LookMode.Value);
            Scribe_Collections.Look(ref order, "order", LookMode.Value);
            Scribe_Collections.Look(ref remaining, "remaining", LookMode.Value);
            Scribe_Collections.Look(ref escape, "escape", LookMode.Value);
            Scribe_Values.Look(ref projects, "projects");
            Scribe_Values.Look(ref sweep, "sweep");
            Scribe_Values.Look(ref medic, "medic");
            Scribe_Values.Look(ref dress, "dress");
            Scribe_Values.Look(ref adviser, "adviser");
            Scribe_Values.Look(ref field, "field");
            Scribe_Values.Look(ref forge, "forge");
            Scribe_Values.Look(ref packs, "packs");
            Scribe_Values.Look(ref beacon, "beacon");
            Scribe_Values.Look(ref evacuation, "evacuation");
            Scribe_Values.Look(ref alarm, "alarm");
            Scribe_Values.Look(ref pendingSweep, "pendingSweep");
            Scribe_Values.Look(ref readyField, "readyField");
            Scribe_Values.Look(ref readyBeacon, "readyBeacon");
            Scribe_Values.Look(ref readyForge, "readyForge");
            Scribe_Values.Look(ref readyEvac, "readyEvac");
            Scribe_Values.Look(ref readyAid, "readyAid");
            Scribe_Values.Look(ref credits, "credits");
            Scribe_Values.Look(ref evacuated, "evacuated");
            Scribe_Values.Look(ref evacGoal, "evacGoal");
            Scribe_Values.Look(ref quietSince, "quietSince", -1);
            Scribe_Values.Look(ref lastAdvice, "lastAdvice", -60000);
            Scribe_Values.Look(ref cooldown, "cooldown", 2500);
            Scribe_Values.Look(ref power, "power", 100);
            Scribe_Values.Look(ref planTarget, "planTarget", -1);
            if (Scribe.mode != LoadSaveMode.PostLoadInit) return;
            rules ??= new List<SMDirective>();
            var used = new HashSet<string>();
            rules.RemoveAll(x => x == null || x.item.NullOrEmpty() || !used.Add(x.item));
            officers ??= new List<SMOfficer>();
            officers.RemoveAll(x => x == null);
            pins ??= new List<int>();
            escape ??= new List<string>();
            escape.RemoveAll(x => x.NullOrEmpty());
            remaining ??= new List<int>();
            if (remaining.Count != escape.Count || escape.Count == 0)
            { planTarget = -1; escape.Clear(); remaining.Clear(); }
            if (order == null || order.Count != 4 || order.Distinct().Count() != 4 || order.Any(x => x < 0 || x > 3))
                order = new List<int> { 0, 1, 2, 3 };
            power = Math.Max(50, Math.Min(300, power));
            cooldown = Math.Max(600, Math.Min(15000, cooldown));
            credits = Math.Max(0, credits);
        }
    }

    public sealed partial class MapComponent_StoragePool
    {
        private SMOperations ops = new SMOperations();
        public SMOperations Ops => ops;
        internal int Clock => Find.TickManager?.TicksGame ?? 0;
        internal int Tech => MaxActiveCoreTier;
        internal bool Operational => map != null && !map.Disposed && AllowsAutoWithdraw && ActiveUnitCount > 0;
        internal void ExposeOps()
        {
            Scribe_Deep.Look(ref ops, "smOperations150");
            ops ??= new SMOperations();
        }

        internal bool Pinned(Thing t) => IsPinnedFast(t);

        // Allocate the reserve exactly once across usable stacks. Ignore any
        // already claimed quantities and invalidate on both kinds of revision.
        private long cashRevision = -1, claimRevision = -1;
        private int cashFloor;
        private readonly Dictionary<Thing, int> protectedSilver = new Dictionary<Thing, int>();
        internal static int Protect(int free, int floor) => Math.Min(Math.Max(0, free), Math.Max(0, floor));
        internal long BeforeCashReserve(ThingDef silver)
        {
            long usable = 0;
            var stacks = GetStacksOfDef(silver);
            if (stacks != null)
                foreach (var stack in stacks)
                {
                    if (!IsStackUsable(stack, null)) continue;
                    reservedTotals.TryGetValue(stack, out int claimed);
                    usable += Math.Max(0, stack.stackCount - claimed);
                }
            return usable;
        }
        internal int Spendable(Thing item, int available)
        {
            if (ops == null || item == null) return available;
            if (Pinned(item)) return 0;
            if (item.def?.defName != "Silver" || ops.rules.Count == 0) return available;
            int keep = GetSilverKeepFast();
            if (keep < 1) return available;
            if (Revision != cashRevision || ReservationRevision != claimRevision || keep != cashFloor)
            {
                protectedSilver.Clear();
                int left = keep;
                var items = GetStacksOfDef(item.def);
                if (items != null)
                    foreach (Thing t in items)
                    {
                        if (left <= 0) break;
                        if (!IsStackUsable(t, null)) continue;
                        reservedTotals.TryGetValue(t, out int claimed);
                        int held = Protect(t.stackCount - claimed, left);
                        if (held > 0) { protectedSilver[t] = held; left -= held; }
                    }
                cashRevision = Revision; claimRevision = ReservationRevision; cashFloor = keep;
            }
            protectedSilver.TryGetValue(item, out int reserved);
            return Math.Max(0, available - reserved);
        }

        internal string Actor(object owner, string destination)
        {
            Pawn p = owner as Pawn ?? (owner as JobDriver)?.pawn ?? (owner as Hediff)?.pawn;
            if (p != null)
            {
                Thing station = p.CurJob?.targetA.Thing;
                return p.LabelShort + " / " + (station?.LabelShort ?? p.CurJob?.def?.defName ?? destination);
            }
            if (owner is Thing t) return t.LabelShort + " #" + t.thingIDNumber;
            if (owner is SMDirective d) return d.item + " / " + destination;
            if (owner is string label) return label;
            return owner is WorldComponent_SMGlobalGrid ? "Grid" : destination;
        }

        internal void OperationsTick(int tick)
        {
            if (ops == null || map == null || map.Disposed || (tick + map.uniqueID) % 300 != 0) return;
            try
            {
                if (ops.dress || ops.sweep || ops.alarm || ops.pendingSweep || ops.officers.Any(x => x.changed))
                    DefenseTick(tick);
                if (!Operational) return;
                if (ops.evacuation && ops.planTarget >= 0 && EvacuateStep()) return;
                foreach (int lane in ops.order)
                {
                    if (lane == 0 && ops.medic) AidDoctor(tick);
                    if (lane == 1 && ops.dress && ReadinessMode == SMReadinessMode.CombatDefense) DressOne();
                    if (lane == 2 && ops.projects) StageBuild();
                    if (lane == 3 && ops.rules.Count > 0 && (tick + map.uniqueID) % 1200 == 0) RunBills();
                }
                if (ops.adviser && tick - ops.lastAdvice >= 60000)
                {
                    ops.lastAdvice = tick;
                    string msg = Advice();
                    if (msg.Length > 0) Messages.Message(WorldComponent_SMGlobalGrid.FormatMapLabel(map) + " / " + msg,
                        MessageTypeDefOf.NeutralEvent, false);
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("OperationsTick", ex); }
        }
    }
}
