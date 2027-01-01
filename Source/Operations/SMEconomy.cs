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
    // A dedicated bill cannot be broadened past its named, low-condition item
    // by a generic workbench filter. It never accepts worn, quest or coded gear.
    public sealed class SMReclaimBill : Bill_Production
    {
        public string item;
        public int mode;
        public SMReclaimBill() { }
        public SMReclaimBill(RecipeDef r, string item, int mode) : base(r)
        {
            this.item = item; this.mode = mode;
            repeatMode = BillRepeatModeDefOf.Forever;
            var def = DefDatabase<ThingDef>.GetNamedSilentFail(item);
            ingredientFilter.SetDisallowAll();
            ingredientFilter.SetAllow(def, true);
            if (mode == 1) ingredientFilter.AllowedHitPointsPercents = new FloatRange(0f, .35f);
            if (mode == 2) ingredientFilter.AllowedQualityLevels = new QualityRange(QualityCategory.Awful, QualityCategory.Poor);
        }
        public override Bill Clone()
        {
            var clone = (SMReclaimBill)base.Clone();
            clone.item = item; clone.mode = mode;
            return clone;
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref item, "smItem");
            Scribe_Values.Look(ref mode, "smMode");
        }
        public static bool Matches(int mode, int hp, int max, int quality) =>
            mode == 1 ? max > 0 && hp > 0 && 100L * hp <= 35L * max :
            mode == 2 && quality >= 0 && quality <= (int)QualityCategory.Poor;
        public override bool IsFixedOrAllowedIngredient(Thing t)
        {
            if (t == null || t.Destroyed || t.def?.defName != item || !t.Smeltable ||
                !base.IsFixedOrAllowedIngredient(t) || !SMBlackMarketEngine.IsEligibleForBlackMarketSale(t)) return false;
            var p = MapComponent_StoragePool.Get(Map);
            return p != null && p.Operational && p.Ops.Get(item)?.recycle == mode && !p.Pinned(t)
                && !p.Ops.officers.Any(x => x.original.Contains(t.thingIDNumber) || x.issued.Contains(t.thingIDNumber))
                && Matches(mode, t.HitPoints, t.def.useHitPoints ? t.MaxHitPoints : 0,
                    t.TryGetQuality(out var q) ? (int)q : -1);
        }
    }

    public sealed partial class MapComponent_StoragePool
    {
        internal readonly Dictionary<ThingDef,int> needs = new Dictionary<ThingDef,int>();
        internal readonly Dictionary<ThingDef,IntVec3> worksites = new Dictionary<ThingDef,IntVec3>();
        private int siteTick = -10000;
        internal void Survey(bool force = false)
        {
            if (!force && siteTick >= 0 && Clock - siteTick < 300) return;
            needs.Clear(); worksites.Clear(); siteTick = Clock;
            foreach (ThingRequestGroup group in new[] { ThingRequestGroup.Blueprint, ThingRequestGroup.BuildingFrame })
            foreach (Thing t in map.listerThings.ThingsInGroup(group))
            {
                if (t.Faction != Faction.OfPlayer || t is Blueprint_Install || !(t is IConstructible c) ||
                    t.IsForbidden(Faction.OfPlayer) || !t.Spawned || t.Position.Fogged(map)) continue;
                var costs = c.TotalMaterialCost();
                if (costs == null) continue;
                foreach (var cost in costs)
                {
                    ThingDef d = cost?.thingDef;
                    if (d == null || d.stackLimit <= 1) continue;
                    int n = c.ThingCountNeeded(d);
                    if (n <= 0) continue;
                    needs.TryGetValue(d, out int total);
                    needs[d] = SMCapacityMath.ClampToInt((long)total + n);
                    if (!worksites.ContainsKey(d)) worksites[d] = t.Position;
                }
            }
            foreach (ThingDef d in worksites.Keys)
            {
                int outstanding = needs[d];
                foreach (Thing t in map.listerThings.ThingsOfDef(d))
                {
                    if (outstanding < 1) break;
                    if (!t.Destroyed && t.Spawned && !t.Position.Fogged(map) && !t.IsForbidden(Faction.OfPlayer))
                        outstanding -= t.stackCount;
                }
                needs[d] = Math.Max(0, outstanding);
            }
        }

        internal int BuildReserve(ThingDef def)
        {
            if (!ops.projects || def == null || map == null) return 0;
            Survey();
            return needs.TryGetValue(def, out int n) ? n : 0;
        }
        internal int Surplus(ThingDef d)
        {
            if (d == null) return 0;
            long free = SMGridBalance.Free(this, d);
            int keep = d.defName == "Silver" ? 0 : ops.Get(d.defName)?.keep ?? 0;
            return SMCapacityMath.ClampToInt(Math.Max(0L, free - keep - BuildReserve(d)));
        }

        internal bool SafeStage(Thing s, int amount, IntVec3 origin, int radius, string label, out int moved)
        {
            moved = 0;
            if (!Operational || s == null || !IsStackUsable(s, null) || amount <= 0 || !origin.InBounds(map)) return false;
            int count = Math.Min(Math.Min(AvailableToWithdraw(s), s.def.stackLimit), amount);
            if (count < 1 || !SMSafeDropResolver.TryResolveDropCell(map, origin, s, out var c, out _, false,
                pos => pos.DistanceToSquared(origin) <= radius * radius && pos.GetFirstItem(map) == null &&
                       !pos.Fogged(map) && pos != origin && pos.GetEdifice(map) == null)) return false;
            if (!TryWithdrawToGroundCounted(s, count, c, out var dropped, out int droppedCount, label, ThingPlaceMode.Direct)) return false;
            if (dropped != null) GrantReabsorbLease(dropped, 15000);
            moved = droppedCount;
            return true;
        }

        private int projectCursor;
        internal int StageBuild()
        {
            if (!Operational || !HasAnyActiveTerminal) return 0;
            Survey();
            if (needs.Count == 0) return 0;
            var materials = needs.Keys.ToList();
            for (int i = 0; i < materials.Count; i++)
            {
                if (projectCursor >= materials.Count) projectCursor = 0;
                var d = materials[projectCursor++];
                if (needs[d] == 0) continue;
                var origin = worksites[d];
                if (!terminals.Any(t => t.IsActive && t.IsAccessUsable && t.AccessCell.DistanceToSquared(origin) <= 900)) continue;
                var s = SMGridBalance.Pick(this, d, null, out int free);
                if (s == null) continue;
                int n = Math.Min(free, needs[d]);
                if (SafeStage(s, n, origin, 5, "SM_OProjects".Translate(), out int moved))
                {
                    siteTick = -10000;
                    return moved;
                }
            }
            return 0;
        }

        internal IEnumerable<Building_WorkTable> Tables() => map.listerBuildings.allBuildingsColonist
            .OfType<Building_WorkTable>().Where(t => t.Spawned && !t.Destroyed && t.Faction == Faction.OfPlayer &&
                t.BillStack != null && !t.IsForbidden(Faction.OfPlayer) && !t.IsBurning());

        internal static bool CanProduce(RecipeDef r, ThingDef d) => r != null && d != null && r.products?.Count == 1 &&
            r.products[0].thingDef == d && r.products[0].count > 0 && !r.mechResurrection && r.gestationCycles <= 0 &&
            r.formingTicks <= 0 && r.specialProducts == null && !r.IsSurgery && r.AvailableNow;

        internal IEnumerable<RecipeDef> Recipes(ThingDef def)
        {
            HashSet<RecipeDef> yielded = new HashSet<RecipeDef>();
            foreach (var table in Tables())
                foreach (var r in table.def.AllRecipes)
                    if (CanProduce(r, def) && r.AvailableOnNow(table) && yielded.Add(r)) yield return r;
        }
        internal Bill_Production ManagedBill(SMDirective rule)
        {
            if (rule.billID.NullOrEmpty()) return null;
            foreach (var table in Tables())
                foreach (var bill in table.BillStack.Bills)
                    if (bill is Bill_Production bp && bp.GetUniqueLoadID() == rule.billID) return bp;
            return null;
        }

        internal void StopBill(SMDirective rule)
        {
            var bill = ManagedBill(rule);
            if (bill != null) bill.suspended = true;
            rule.make = rule.recycle = 0;
        }
        internal string SetBill(SMDirective rule, RecipeDef recipe, int count, int recycle)
        {
            ThingDef d = rule.Def;
            if (!Operational || recipe == null || d == null || rule.locked) return "SM_OBlocked";
            if (recycle == 0 && (!CanProduce(recipe, d) || count <= 0)) return "SM_ONoRecipe";
            if (recycle != 0 && (recipe.defName != (d.IsApparel ? "SmeltApparel" : "SmeltWeapon") ||
                !(d.IsWeapon || d.IsApparel) || !recipe.fixedIngredientFilter.Allows(d))) return "SM_ONoRecipe";
            var prior = ManagedBill(rule);
            if (prior != null && prior.recipe == recipe && recycle == 0 && !(prior is SMReclaimBill))
            {
                prior.repeatMode = BillRepeatModeDefOf.TargetCount;
                prior.targetCount = rule.make = count;
                prior.suspended = prior.paused = false;
                rule.recycle = 0;
                return "SM_OBillOK";
            }
            if (prior is SMReclaimBill prev && prev.mode == recycle && prev.item == rule.item)
            {
                rule.recycle = recycle; rule.make = 0; prior.suspended = false;
                return "SM_OBillOK";
            }
            var table = Tables().Where(t => t.BillStack.Count < 15 && t.def.AllRecipes.Contains(recipe)
                && recipe.AvailableOnNow(t)).OrderBy(t => t.BillStack.Count).FirstOrDefault();
            if (table == null) return "SM_ONoRecipe";
            Bill_Production bill;
            if (recycle != 0) bill = new SMReclaimBill(recipe, rule.item, recycle);
            else
            {
                if (Tables().Any(t => t.BillStack.Bills.Any(b => b != prior && b.recipe == recipe &&
                    b is Bill_Production bp && bp.repeatMode == BillRepeatModeDefOf.TargetCount && !bp.suspended)))
                    return "SM_ODuplicate";
                bill = recipe.MakeNewBill() as Bill_Production;
                if (bill == null || bill is Bill_Autonomous || !recipe.WorkerCounter.CanCountProducts(bill)) return "SM_ONoRecipe";
                bill.repeatMode = BillRepeatModeDefOf.TargetCount;
                bill.targetCount = count;
            }
            table.BillStack.AddBill(bill);
            if (!table.BillStack.Bills.Contains(bill)) return "SM_ONoRecipe";
            if (prior != null) prior.suspended = true;
            rule.make = recycle == 0 ? count : 0;
            rule.recipe = recipe.defName;
            rule.recycle = recycle;
            rule.billID = bill.GetUniqueLoadID();
            return "SM_OBillOK";
        }

        internal void RunBills()
        {
            // Native target bills run themselves. Only stage a single qualifying
            // smeltable piece at a time, and never queue a second smelting bill.
            foreach (var rule in ops.rules)
            {
                if (rule.locked || rule.recycle == 0 || rule.Def == null || !HasAnyActiveTerminal) continue;
                if (!(ManagedBill(rule) is SMReclaimBill bill) || bill.suspended || !bill.ShouldDoNow() ||
                    !(bill.billStack.billGiver is Building_WorkTable table) || !table.CurrentlyUsableForBills()) continue;
                if (map.listerThings.ThingsOfDef(rule.Def).Any(t => t.Spawned && !t.IsForbidden(Faction.OfPlayer)
                    && bill.IsFixedOrAllowedIngredient(t))) continue;
                var stacks = GetStacksOfDef(rule.Def);
                if (stacks == null) continue;
                Thing candidate = stacks.Find(t => IsStackUsable(t,null) && AvailableToWithdraw(t) == 1 && bill.IsFixedOrAllowedIngredient(t));
                if (candidate != null && SafeStage(candidate, 1, table.Position, 4, table.LabelShort, out _)) return;
            }
        }

        internal int Quote(SMDirective rule, out Thing item, out int price)
        {
            item = null; price = 0;
            if (!rule.sell || rule.locked || !Operational || ReadinessMode != SMReadinessMode.Normal) return 0;
            ThingDef d = rule.Def;
            if (!WorldComponent_SMGlobalGrid.IsValidSupplyCrateDef(d) || d == ThingDefOf.Silver) return 0;
            int surplus = Surplus(d);
            if (surplus <= 0) return 0;
            foreach (var t in GetStacksOfDef(d))
            {
                if (!IsStackUsable(t, null) || SMThingLedgerItemOps.IsUniqueInstance(t) ||
                    !SMBlackMarketEngine.IsEligibleForBlackMarketSale(t)) continue;
                int unit = SMBlackMarketLogic.ComputeSellUnitPrice(t.MarketValue);
                if (unit < rule.minimum || AvailableToWithdraw(t) == 0) continue;
                item = t; price = unit;
                return Math.Min(surplus, AvailableToWithdraw(t));
            }
            return 0;
        }
    }
}
