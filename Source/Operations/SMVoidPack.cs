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
    // Real stacks, deep-saved once. The owner is a number rather than a deep
    // pawn reference so a dead, absent or de-implanted pawn cannot strand goods.
    public sealed class SMVoidPack : IExposable, IThingHolder
    {
        public int id, home = -1, next, cursor;
        public string label;
        public bool refill;
        public List<SMStockRule> plan = new List<SMStockRule>();
        private ThingOwner<Thing> bag;
        public SMVoidPack() { bag = NewBag(); }
        private ThingOwner<Thing> NewBag() => new ThingOwner<Thing>(this,false,LookMode.Deep){ dontTickContents = true };
        public ThingOwner<Thing> Bag => bag;
        public IThingHolder ParentHolder => null;
        public ThingOwner GetDirectlyHeldThings() => bag;
        public void GetChildHolders(List<IThingHolder> children) => ThingOwnerUtility.AppendThingHoldersFromThings(children, bag);
        public void ExposeData()
        {
            Scribe_Values.Look(ref id,"id");
            Scribe_Values.Look(ref home,"home",-1);
            Scribe_Values.Look(ref label,"name");
            Scribe_Values.Look(ref next,"ready");
            Scribe_Values.Look(ref refill,"refill");
            Scribe_Collections.Look(ref plan,"plan",LookMode.Deep);
            Scribe_Deep.Look(ref bag,"items",this);
            bag ??= NewBag();
            bag.dontTickContents = true;
            if (Scribe.mode == LoadSaveMode.PostLoadInit) SMLogisticsPlan.Normalize(ref plan,30);
        }

        public static int Slots(int tier) => tier < 3 ? 0 : tier == 3 ? 5 : tier == 4 ? 15 : 30;
        internal static int Tier()
        {
            for (int i = 6; i >= 3; i--)
                if (DefDatabase<ResearchProjectDef>.GetNamedSilentFail("SM_Research_Tier"+i)?.IsFinished == true) return i;
            return 0;
        }
        internal static bool Chip(Pawn pawn) => pawn != null && !pawn.Dead && pawn.Faction == Faction.OfPlayer &&
            pawn.inventory != null && !pawn.IsQuestLodger() && pawn.health?.hediffSet?.hediffs.Any(x =>
                x is Hediff_SMDirectLinkChip || x is Hediff_SMAutonomicChip || x is Hediff_SMNutritionChip) == true;

        internal static bool Portable(Thing t)
        {
            if (t == null || t.Destroyed || t.def == null || t.def.category != ThingCategory.Item || t is Corpse || t is Pawn ||
                t.def == ThingDefOf.Silver || !t.questTags.NullOrEmpty() || !SMBlackMarketEngine.IsEligibleForBlackMarketSale(t))
                return false;
            return t.def.stackLimit == 1 || !SMThingLedgerItemOps.IsUniqueInstance(t);
        }

        internal int Withdraw(Pawn p, Thing item, int n)
        {
            if (!Chip(p) || p.thingIDNumber != id || !bag.Contains(item) || item.Destroyed || p.Downed || p.InMentalState) return 0;
            var caravan = p.GetCaravan();
            if (!p.Spawned && (Tier() < 5 || caravan == null || !caravan.IsPlayerControlled)) return 0;
            n = Math.Min(n,Math.Min(item.stackCount, MassUtility.CountToPickUpUntilOverEncumbered(p,item)));
            if (n <= 0 || (caravan != null && caravan.MassUsage + n * item.GetStatValue(StatDefOf.Mass) > caravan.MassCapacity)) return 0;
            return bag.TryTransferToContainer(item,p.inventory.innerContainer,n,true);
        }
        internal bool CanReturn(MapComponent_StoragePool p)
        {
            if (home==p.map.uniqueID) return true;
            Map linked = Find.Maps.Find(x=>!x.Disposed && x.uniqueID==home);
            return linked==null || (MapComponent_StoragePool.Get(linked)?.Units.Count ?? 0)==0;
        }
        internal int ReturnAll(MapComponent_StoragePool p)
        {
            if (p == null || !p.Operational || !CanReturn(p)) return 0;
            int moved = 0;
            refill = false;
            for (int i = bag.Count-1; i>=0; i--)
            {
                var t = bag[i];
                if (t == null || t.Destroyed || t.stackCount <= 0) continue;
                moved += p.TryStoreFromOwner(bag,t,t.stackCount);
            }
            return moved;
        }

        internal int Fill(MapComponent_StoragePool pool,Pawn owner,ThingDef d,int need)
        {
            if (pool == null || !pool.Operational || !pool.Ops.packs || !Chip(owner) || owner.thingIDNumber != id ||
                d == null || d == ThingDefOf.Silver || need < 1 || next > pool.Clock || home != pool.map.uniqueID) return 0;
            int tier = Tier();
            bool remote = owner.Map != pool.map;
            if (remote && (tier < 6 || !WorldComponent_SMGlobalGrid.Get().IsMapLinked(pool.map) || owner.GetCaravan()?.IsPlayerControlled != true)) return 0;
            if (bag.Count >= Slots(tier) || (!remote && !pool.NearNetwork(owner.Position,30))) return 0;
            var stacks = pool.GetStacksOfDef(d);
            Thing s = stacks?.FirstOrDefault(t => pool.IsStackUsable(t,null) && pool.AvailableToWithdraw(t)>0 && Portable(t));
            if (s == null) return 0;
            int ask = Math.Min(need,Math.Min(pool.AvailableToWithdraw(s),d.stackLimit));
            if (d.stackLimit > 1) ask = Math.Min(ask,pool.Surplus(d));
            if (ask < 1) return 0;
            int cost = SMEnergy.Cost(remote ? 100 : 8,pool.Ops.power);
            var net = SMEnergy.Source(pool,remote ? 6 : 3,cost);
            if (net == null) return 0;
            int moved = pool.TryWithdrawToContainer("Pack / "+owner.LabelShort,s,ask,bag,out _);
            if (moved > 0)
            {
                SMEnergy.Draw(net,cost);
                next = pool.Clock + (remote ? pool.Ops.cooldown : 300);
            }
            return moved;
        }
    }

    public sealed partial class WorldComponent_SMGlobalGrid
    {
        private List<SMVoidPack> pockets = new List<SMVoidPack>();
        public IReadOnlyList<SMVoidPack> Pockets => pockets;
        internal SMVoidPack Pocket(Pawn p, Map map)
        {
            var bag = pockets.Find(x => x.id == p.thingIDNumber);
            if (bag == null)
            {
                bag = new SMVoidPack { id = p.thingIDNumber, label = p.LabelShort, home = map.uniqueID };
                pockets.Add(bag);
            }
            return bag;
        }
        private void ExposePockets()
        {
            Scribe_Collections.Look(ref pockets,"smVoidPacks150",LookMode.Deep);
            pockets ??= new List<SMVoidPack>();
            if (Scribe.mode == LoadSaveMode.PostLoadInit) pockets.RemoveAll(p => p == null);
        }
        internal static IEnumerable<Pawn> Candidates()
        {
            foreach (var m in Find.Maps)
                if (!m.Disposed)
                    foreach (var p in m.mapPawns.FreeColonistsSpawned)
                        if (SMVoidPack.Chip(p)) yield return p;
            foreach (var car in Find.WorldObjects.Caravans)
                if (car.IsPlayerControlled)
                    foreach (var p in car.PawnsListForReading)
                        if (SMVoidPack.Chip(p)) yield return p;
        }
        private int pocketCursor;
        internal void TickPockets()
        {
            if (pockets.Count == 0 || Find.TickManager.TicksGame % 300 != 0 || SMVoidPack.Tier() < 4) return;
            for (int n = 0; n < Math.Min(8,pockets.Count); n++)
            {
                if (pocketCursor >= pockets.Count) pocketCursor = 0;
                var b = pockets[pocketCursor++];
                if (!b.refill || b.plan.Count==0 || Find.TickManager.TicksGame < b.next) continue;
                var map = Find.Maps.Find(m => m.uniqueID == b.home && !m.Disposed);
                var pool = MapComponent_StoragePool.Get(map);
                if (pool == null || !pool.Ops.packs || pool.ReadinessMode != SMReadinessMode.Normal) continue;
                var owner = Candidates().FirstOrDefault(p => p.thingIDNumber == b.id);
                if (owner == null) continue;
                for (int i = 0; i < b.plan.Count; i++)
                {
                    if (b.cursor >= b.plan.Count) b.cursor = 0;
                    var line = b.plan[b.cursor++];
                    var def = line.Def;
                    if (def == null) continue;
                    int need = line.target - b.Bag.TotalStackCountOfDef(def);
                    if (need > 0 && b.Fill(pool,owner,def,need) > 0) return;
                }
            }
        }
    }

    public sealed partial class MapComponent_StoragePool
    {
        internal static bool HasBeacon(Caravan c) => c != null && c.Spawned && c.IsPlayerControlled &&
            c.PawnsListForReading.Any(p => !p.Dead && p.inventory?.innerContainer.Any(t =>
                t.def.defName == "SM_DirectLinkChip_Item" && !t.Destroyed) == true);
        internal string Beam(Caravan c,ThingDef d,int n)
        {
            if (!ops.beacon || !HasBeacon(c) || !Operational || !WorldComponent_SMGlobalGrid.Get().IsMapLinked(map) ||
                ReadinessMode != SMReadinessMode.Normal || Clock < ops.readyBeacon || d == null ||
                !WorldComponent_SMGlobalGrid.IsValidSupplyCrateDef(d) || d == ThingDefOf.Silver) return "SM_OBlocked";
            var item = SMGridBalance.Pick(this,d,null,out int avail);
            int ask = Math.Min(Math.Min(avail,n),Math.Min(Surplus(d),d.stackLimit));
            if (ask < 1 || !SMVoidPack.Portable(item)) return "SM_OEmpty";
            int cost = SMEnergy.Cost(80,ops.power);
            var net = SMEnergy.Source(this,4,cost);
            if (net == null) return "SM_OPowerFail";
            foreach (var p in c.PawnsListForReading)
            {
                if (p.Dead || p.Downed || p.Faction != Faction.OfPlayer || p.inventory == null || p.IsQuestLodger()) continue;
                int fit = Math.Min(ask,MassUtility.CountToPickUpUntilOverEncumbered(p,item));
                float mass = item.GetStatValue(StatDefOf.Mass);
                if (mass > 0) fit = Math.Min(fit,Mathf.FloorToInt((c.MassCapacity - c.MassUsage)/mass));
                if (fit < 1) continue;
                if (TryWithdrawToContainer(c.Label,item,fit,p.inventory.innerContainer,out _) > 0)
                {
                    SMEnergy.Draw(net,cost);
                    ops.readyBeacon = Clock + ops.cooldown;
                    return "SM_ODone";
                }
            }
            return "SM_OBlocked";
        }
    }
}
