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
    public static class SMEnergy
    {
        public static int Cost(int baseWh, int percent) => (int)Math.Ceiling(Math.Max(1,baseWh) * (double)Math.Max(50, Math.Min(300,percent)) / 100d);
        public static int Value(string id) => id == "WoodLog" ? 1 : id == "Steel" ? 3 : id == "Plasteel" ? 18 :
            id == "Uranium" ? 16 : id == "ComponentIndustrial" ? 75 : 0;
        public static long Yield(string id, int n) => Math.Max(0,n) * (long)Value(id) * 3 / 5;

        internal static PowerNet Source(MapComponent_StoragePool p,int tier,int wh)
        {
            if (p == null || !p.Operational || Building_SMStorageUnit.IsGeneratingGravship()) return null;
            foreach (var u in p.Units)
            {
                if (u == null || !u.IsActive || !u.IsCore || u.Tier < tier || u.PowerNet == null) continue;
                if (u.PowerNet.batteryComps.Sum(b => (double)Math.Max(0,b.StoredEnergy)) >= wh) return u.PowerNet;
            }
            return null;
        }
        internal static bool Draw(PowerNet net,int wh)
        {
            if (net == null || wh <= 0 || net.batteryComps.Sum(b => (double)Math.Max(0,b.StoredEnergy)) < wh) return false;
            double amount = wh;
            foreach (var b in net.batteryComps)
            {
                float draw = Math.Min(b.StoredEnergy,(float)amount);
                if (draw <= 0) continue;
                b.DrawPower(draw);
                amount -= draw;
                if (amount <= .0001d) return true;
            }
            return false;
        }
        internal static void Refund(PowerNet net, int wh)
        {
            if (net == null || wh <= 0) return;
            float left = wh;
            foreach (var b in net.batteryComps)
            {
                if (b == null || left <= 0.0001f) break;
                float add = Math.Min(b.AmountCanAccept, left);
                if (add <= 0f) continue;
                b.AddEnergy(add);
                left -= add;
            }
        }
    }

    public sealed partial class MapComponent_StoragePool
    {
        internal string ProjectAt(ThingDef d, int n, IntVec3 target)
        {
            if (!ops.field || Find.CurrentMap != map || !Operational || Clock < ops.readyField ||
                !target.InBounds(map) || target.Fogged(map) || !NearNetwork(target,30) ||
                !WorldComponent_SMGlobalGrid.IsValidSupplyCrateDef(d) || d == ThingDefOf.Silver) return "SM_OBlocked";
            var item = SMGridBalance.Pick(this,d,null,out int free);
            int ask = Math.Min(n,Math.Min(free,Surplus(d)));
            if (item == null || ask < 1 || !SMBlackMarketEngine.IsEligibleForBlackMarketSale(item)) return "SM_OEmpty";
            int cost = SMEnergy.Cost(30,ops.power);
            var net = SMEnergy.Source(this,3,cost);
            if (net == null) return "SM_OPowerFail";
            if (!SafeStage(item,ask,target,3,"SM_OField".Translate(),out _)) return "SM_OBlocked";
            SMEnergy.Draw(net,cost);
            ops.readyField = Clock + ops.cooldown;
            return "SM_ODone";
        }

        internal string Forge(ThingDef d, int count, bool recycle)
        {
            if (!ops.forge || !Operational || Clock < ops.readyForge || d == null ||
                SMEnergy.Value(d.defName) == 0 || count < 1 || count > d.stackLimit || ops.Get(d.defName)?.locked == true)
                return "SM_OBlocked";
            int cost = SMEnergy.Cost(150,ops.power);
            PowerNet net = SMEnergy.Source(this,6,cost);
            if (net == null) return "SM_OPowerFail";
            long points = (long)count * SMEnergy.Value(d.defName);
            var transit = new ThingOwner<Thing>(this,false,LookMode.Deep);
            if (recycle)
            {
                if (Surplus(d) < count || ops.credits > long.MaxValue - points) return "SM_OEmpty";
                var s = GetStacksOfDef(d)?.FirstOrDefault(x => IsStackUsable(x,null) && x.def == d &&
                    !SMThingLedgerItemOps.IsUniqueInstance(x) && AvailableToWithdraw(x) >= count && x.Stuff == null &&
                    SMBlackMarketEngine.IsEligibleForBlackMarketSale(x) && !x.TryGetQuality(out _));
                if (s == null || SMEnergy.Yield(d.defName,count) == 0) return "SM_OEmpty";
                try
                {
                    int taken = TryWithdrawToContainer("SM_OForge".Translate().ToString(),s,count,transit,out var t);
                    if (t == null || taken != count || !SMEnergy.Draw(net,cost)) return "SM_OBlocked";
                    long earned = SMEnergy.Yield(d.defName,taken);
                    t.Destroy(DestroyMode.Vanish);
                    ops.credits += earned;
                }
                finally
                {
                    if (transit.Count > 0) RescueAllFromTempOwner(transit,GetFallbackDropCell());
                }
            }
            else
            {
                if (points > ops.credits) return "SM_OEmpty";
                if (d.defName == "ComponentIndustrial" &&
                    DefDatabase<ResearchProjectDef>.GetNamedSilentFail("Fabrication")?.IsFinished != true) return "SM_OBlocked";
                Thing created = ThingMaker.MakeThing(d);
                created.stackCount = count;
                if (ComputeAcceptableCount(created) < count || !transit.TryAdd(created,false))
                {
                    created.Destroy(); return "SM_OBlocked";
                }
                if (!SMEnergy.Draw(net,cost)) { transit.ClearAndDestroyContents(); return "SM_OPowerFail"; }
                // Debit before D0. Refund only undelivered output still held in transit.
                ops.credits -= points;
                try
                {
                    if (TryStoreFromOwner(transit,created,count) <= 0) return "SM_OBlocked";
                }
                finally
                {
                    int unmade = transit.TotalStackCountOfDef(d);
                    transit.ClearAndDestroyContents();
                    ops.credits += (long)unmade * SMEnergy.Value(d.defName);
                }
            }
            ops.readyForge = Clock + ops.cooldown;
            return "SM_ODone";
        }

        internal List<SMGridNodeSnapshot> Destinations()
        {
            var nodes = new List<SMGridNodeSnapshot>();
            var grid = WorldComponent_SMGlobalGrid.Get();
            if (grid == null || !grid.IsMapLinked(map)) return nodes;
            grid.CollectNodeSnapshots(nodes);
            return nodes.Where(n => n.IsLinked && n.Map != map && n.Facts.HasAcceptingUnits && !n.Pool.Ops.EvacActive)
                .OrderByDescending(n => n.Facts.HasActiveShipCore).ToList();
        }

        internal bool StartEvac(int id)
        {
            if (!Operational || !ops.evacuation || ops.planTarget >= 0 || !Destinations().Any(n => n.Map.uniqueID == id)) return false;
            ops.escape.Clear(); ops.remaining.Clear(); ops.evacuated = ops.evacGoal = 0;
            foreach (var kv in GetIndexedStacks().OrderByDescending(k => ops.Get(k.Key.defName)?.essential == true)
                .ThenByDescending(k => k.Key.IsMedicine))
            {
                ThingDef def = kv.Key;
                if (ops.Get(def.defName)?.essential != true && !def.IsMedicine &&
                    !(def.IsNutritionGivingIngestible && !def.IsDrug && def.ingestible?.preferability >= FoodPreferability.MealAwful))
                    continue;
                int n = 0;
                foreach (var t in kv.Value)
                    if (IsStackUsable(t,null) && t.questTags.NullOrEmpty() && !(t is Pawn) && !(t is Corpse))
                        n = SMCapacityMath.ClampToInt(n + (long)AvailableToWithdraw(t));
                if (n <= 0) continue;
                ops.escape.Add(def.defName); ops.remaining.Add(n);
                ops.evacGoal = SMCapacityMath.ClampToInt(ops.evacGoal + (long)n);
            }
            if (ops.evacGoal <= 0) return false;
            ops.planTarget = id; ops.readyEvac = Clock;
            ops.EvacBlocked = false;
            evacCursor = 0;
            return true;
        }
        internal void StopEvac()
        {
            ops.planTarget = -1; ops.remaining.Clear(); ops.escape.Clear();
            ops.EvacBlocked = false;
        }
        private int evacCursor;
        internal bool EvacuateStep()
        {
            if (Clock < ops.readyEvac) return ops.EvacActive;
            ops.readyEvac = Clock + 300;
            // Keep the plan for automatic retries, but release other work until a transfer succeeds.
            ops.EvacBlocked = true;
            var dest = Destinations().Find(x => x.Map.uniqueID == ops.planTarget);
            if (dest == null) return false;
            var grid = WorldComponent_SMGlobalGrid.Get();
            int budget = 4;
            for (int visited = 0; visited < ops.escape.Count && budget > 0; visited++)
            {
                if (evacCursor >= ops.escape.Count) evacCursor = 0;
                int i = evacCursor++;
                if (ops.remaining[i] <= 0) continue;
                var d = DefDatabase<ThingDef>.GetNamedSilentFail(ops.escape[i]);
                if (d == null) continue;
                var stacks = GetStacksOfDef(d);
                if (stacks == null) continue;
                var s = stacks.Find(x => IsStackUsable(x,null) && x.questTags.NullOrEmpty() && !(x is Pawn) && !(x is Corpse) &&
                    SMGlobalGridLogic.ComputeTransferCount(ops.remaining[i], AvailableToWithdraw(x), x.stackCount,
                        dest.Pool.ComputeAcceptableCount(x), SMThingLedgerItemOps.IsUniqueInstance(x)) > 0);
                if (s == null) continue;
                int ask = Math.Min(ops.remaining[i], AvailableToWithdraw(s));
                budget--;
                int moved = grid.TryTransferStack(map,dest.Map,s,ask).TransferredCount;
                if (moved <= 0) continue;
                ops.EvacBlocked = false;
                ops.remaining[i] -= moved;
                ops.evacuated = SMCapacityMath.ClampToInt(ops.evacuated + (long)moved);
            }
            if (ops.remaining.All(x => x <= 0))
            {
                StopEvac();
                Messages.Message("SM_OEvacDone".Translate(ops.evacuated),MessageTypeDefOf.PositiveEvent,false);
            }
            return ops.EvacActive;
        }

        internal string Advice()
        {
            var rows = new List<SMDepletionForecastResult>();
            ComputeAllConsumableForecasts(rows);
            var msg = new List<string>();
            foreach (var f in rows)
                if (f.Severity == SMForecastSeverity.Critical || f.Severity == SMForecastSeverity.Warning ||
                    (f.Severity == SMForecastSeverity.Depleted && (f.Metric == SMTelemetryMetric.Medicine || f.Metric == SMTelemetryMetric.Food)))
                    msg.Add(Dialog_SMTelemetryReport.GetMetricLabel(f.Metric) + " / " + Dialog_SMTelemetryReport.FormatDepletionDays(f));
            int unarmed = map.mapPawns.FreeColonistsSpawned.Count(p => !p.WorkTagIsDisabled(WorkTags.Violent) && p.equipment?.Primary == null);
            if (unarmed > 0) msg.Add("SM_OUnarmed".Translate(unarmed));
            int uncovered = map.mapPawns.FreeColonistsSpawned.Count(p => !NearNetwork(p.Position,30));
            if (uncovered > 0) msg.Add("SM_OOutside".Translate(uncovered));
            int offline = units.Count(x => x != null && !x.IsActive);
            if (offline > 0) msg.Add("SM_OOffline".Translate(offline));
            return string.Join("   /   ",msg);
        }
    }
}
