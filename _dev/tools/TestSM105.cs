// Standalone process only. Simulated game services do not run in a live game.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using StorageMechanism;
using Verse;

internal static class TestSM105
{
    static int checks;
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("FAIL: " + message);
        checks++;
    }

    public static int Main()
    {
        string game = @"C:\Program Files (x86)\Steam\steamapps\common\RimWorld";
        string harmony = Path.GetFullPath(Path.Combine(game, @"..\..\workshop\content\294100\2009463077\1.7\Assemblies"));
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string dll = new AssemblyName(e.Name).Name + ".dll";
            foreach (var path in new[] { "Assemblies", game, harmony })
            {
                string full = Path.GetFullPath(Path.Combine(path, dll));
                if (File.Exists(full)) return Assembly.LoadFrom(full);
            }
            return null;
        };
        try { Run(); Console.WriteLine("TEST_SM105_PASS checks=" + checks); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    const BindingFlags flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static object Call(Type t, string name, params object[] args) => t.GetMethod(name,flags).Invoke(null,args);
    static bool Test(Type t,string name,params object[] args) => (bool)Call(t,name,args);
    static bool Enabled(ref bool __result) { __result = true; return false; }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var pool = typeof(MapComponent_StoragePool);
        var asm = pool.Assembly;
        string version = (string)typeof(StorageMechanismMod).GetField("Version").GetRawConstantValue();
        Check(File.ReadAllText("About/About.xml").Contains("<modVersion>" + version + "</modVersion>"), "metadata parity");
        Check(Version.TryParse(version, out _), "tested local version");
        foreach (Type type in new[]{typeof(Dialog_SMPodAndCaravanLoad),typeof(CompSMUpgradeInProgress)})
            Check(type.IsDefined(typeof(StaticConstructorOnStartup),false),type.Name);
        var input = asm.GetType("StorageMechanism.SMInventoryInput", true);
        for (int i=0;i<8;i++)
            Check(Test(input,"UseVaultKey",(i&1)!=0,(i&2)!=0,(i&4)!=0) == (i!=6),"shared power hotkey "+i);
        Check(Test(input,"Matches","鋼鐵","Steel","stEEl"),"case insensitive");
        Check(Test(input,"Matches","短弓 (優秀)","Bow","優秀"),"quality label");
        Check(!Test(input,"Matches","短弓 (一般)","Bow","優秀"),"reject other quality");
        foreach (string bad in new[]{"-1", "", "0", "8.1", "1e2", "101", "2147483648", null})
            Check(!Test(input,"TryAmount",bad,100,0),"quantity "+bad);
        foreach (int n in new[]{1, 20, 999999, 16777217, int.MaxValue})
        {
            object[] args = { " " + n + " ", n, 0 };
            Check(Test(input,"TryAmount",args) && (int)args[2] == n, "exact "+n);
        }
        foreach (float v in new[]{float.NaN,float.PositiveInfinity,-1f,0.051f,1f})
            Check(Test(typeof(SMSafeDropResolver),"UnsafePressure",v),"unsafe pressure");
        foreach (float v in new[]{0f,0.01f,0.05f})
            Check(!Test(typeof(SMSafeDropResolver),"UnsafePressure",v),"sealed cabin");
        Check(typeof(VacuumUtility).GetMethod("GetVacuum",new[]{typeof(IntVec3),typeof(Map)})?.ReturnType==typeof(float),"vacuum API");
        Check(SMTerminalRoutingLogic.SelectBulkheadDropIndex(new[]{true,true},new[]{true,false})==1,"interior");
        Check(SMTerminalRoutingLogic.SelectBulkheadDropIndex(new[]{true},new[]{true})==-1,"no safe side");
        int cursor=-1;
        HashSet<int> seen = new HashSet<int>();
        for(int i=0;i<41;i++){int index=(int)Call(pool,"NextRecoveryIndex",cursor,41);seen.Add(index);cursor=index-1;}
        Check(seen.Count==41 && seen.Min()==0 && seen.Max()==40,"blocked recovery fairness");
        Check((int)Call(pool,"NextRecoveryIndex",32,3)==2,"recovery shrink");
        Check((int)Call(pool,"NextRecoveryIndex",0,0)==-1,"empty recovery");
        Check(!Test(pool,"TargetNeedsWork",20,20,false,false,0),"at target");
        Check(!Test(pool,"TargetNeedsWork",16,20,true,true,10),"pause threshold");
        Check(Test(pool,"TargetNeedsWork",10,20,true,true,10),"resume at threshold");
        Check(Test(pool,"TargetNeedsWork",16,20,true,false,10),"active target bill");
        Check(Test(pool,"TargetNeedsWork",16,20,false,true,10),"pause disabled");
        Console.WriteLine("PASS input, pressure, recovery, stock");
        Gameplay();
        Console.WriteLine("PASS gameplay logic");
        var h = new Harmony("local.sm105.tests");
        var enabled = new HarmonyMethod(typeof(TestSM105), nameof(Enabled));
        h.Patch(AccessTools.PropertyGetter(typeof(SMFeatureGate),"MechBay"),prefix:enabled);
        h.Patch(AccessTools.PropertyGetter(typeof(SMFeatureGate),"Odyssey"),prefix:enabled);
        SMGravshipLifecyclePatch.TryApply(h);
        Check(h.GetPatchedMethods().Any(m=>m.Name=="GenerateGravship"),"launch patch");
        Check(h.GetPatchedMethods().Any(m=>m.Name=="PlaceGravshipInMap"),"land patch");
        var trade=asm.GetType("StorageMechanism.SMOrbitalBuyPatch",true);
        h.CreateClassProcessor(trade).Patch();
        var code=PatchProcessor.GetCurrentInstructions(AccessTools.Method(typeof(TradeShip),"GiveSoldThingToPlayer"));
        int hook=code.FindIndex(op=>op.operand is MethodInfo m && m.Name=="DeliverPurchased");
        int pre=code.FindIndex(op=>op.operand is MethodInfo m && m.Name=="PreTraded");
        Check(pre>=0 && hook>pre && code.Count(op=>op.operand is MethodInfo m && m.Name=="DeliverPurchased")==1,"PreTraded then single delivery");
        Console.WriteLine("PASS orbital purchase IL and Odyssey hooks (DLC flag simulated)");
        string s34="_dev/scratch/TestS34MilestonesAndEject.exe";
        Check(File.Exists(s34),"S34 fixture compiled");
            Check((int)Assembly.LoadFrom(Path.GetFullPath(s34)).EntryPoint.Invoke(null,null)==0, "S34 with mech bay enabled");
        InventoryScenario(h);
        PurchaseScenario(h, trade);
    }

    static void Gameplay()
    {
        var normal=SMReadinessMode.Normal;
        var combat=SMReadinessMode.CombatDefense;
        var silent=SMReadinessMode.EmergencySilent;
        SMHopperFilterConfig config = new SMHopperFilterConfig {keepStockCount=8};
        SMHopperItemFacts facts = new SMHopperItemFacts{StackCount=10,GroundDefTotal=12,AllowedByStorageFilter=true,PoolAcceptableCount=10};
        Check(SMHopperFilterEvaluator.Evaluate(config,normal,facts).AbsorbCount==4,"keep stock");
        Check(SMHopperFilterEvaluator.Evaluate(config,combat,facts).Accepted,"combat contact");
        Check(!SMHopperFilterEvaluator.Evaluate(config,silent,facts).Accepted,"silent");
        facts.IsRangeCell=true;
        Check(!SMHopperFilterEvaluator.Evaluate(config,combat,facts).Accepted,"combat range");
        facts.IsForeignStorageCell=true;
        Check(!SMHopperFilterEvaluator.Evaluate(config,normal,facts).Accepted,"foreign");
        facts.IsForeignStorageCell=false; facts.HasReabsorbLease=true;
        Check(!SMHopperFilterEvaluator.Evaluate(config,normal,facts).Accepted,"lease");
        facts.HasReabsorbLease=false; facts.IsReservedByPawn=true;
        Check(!SMHopperFilterEvaluator.Evaluate(config,normal,facts).Accepted,"reserved");
        facts.IsReservedByPawn=false; facts.PoolAcceptableCount=2;
        Check(SMHopperFilterEvaluator.Evaluate(config,normal,facts).AbsorbCount==2,"capacity");
        Check(SMHopperFilterEvaluator.EffectiveRadius(8,true)==5 && SMHopperFilterEvaluator.EffectiveRadius(5,false)==0,"radius");
        Check(SMDefaultIntakePreset.ParsePresetXml("<allowedDefs></allowedDefs>").HasAnyRule,"explicit empty filter");
        Check(SMDefaultIntakePreset.ParsePresetXml(File.ReadAllText("Presets/DefaultIntakeFilter.xml")).AllowedDefs.Count>0,"bundled filter");
        Check(SMCapacityMath.SafeAdd(long.MaxValue,1)==long.MaxValue,"infinite");
        Check(SMCapacityMath.ClampMultiplier(float.NaN)==1f,"multiplier");
        Check(SMCapacityMath.ClampHopperTicks(-10)==10,"intake interval");
        Check(SMUpgradeMath.ComputeMissingCount(30,42)==0 && SMUpgradeMath.ComputeMissingCount(30,5)==25,"upgrade");
        Check(SMResilienceLogic.IsEmpImmune(5,false) && !SMResilienceLogic.IsEmpImmune(1,false),"EMP tier");
        Check(SMResilienceLogic.IsEmpImmune(1,true),"coating");
        Check(!SMNutritionChipLogic.CanRunInReadiness(silent) && SMNutritionChipLogic.CanRunInReadiness(combat),"nutrition");
        Check(!SMAutonomicChipLogic.IsReadinessAllowed(combat,false) && SMAutonomicChipLogic.IsReadinessAllowed(combat,true),"critical");
        Check(!SMDirectLinkLogic.CanUseDirectBillSupply(true,true,true,true,false),"silent blocks direct");
        Check(!SMDirectLinkLogic.CanUseDirectBillSupply(false,true,true,false,true),"requires terminal");
        Check(SMDirectLinkLogic.CanUseDirectBillSupply(true,false,true,false,true),"direct chip");
        Check(SMDirectLinkLogic.ComputeDirectMedTakeCount(3,2,5)==2,"tend");
        Check(!SMAmmoPylonLogic.ShouldSupplyMortar(false,true,true) && !SMAmmoPylonLogic.ShouldSupplyMortar(true,false,false),"pipeline");
        Check(!SMMechModBayRules.CanQueueOrder(true,true,true,0,1,true,out _),"duplicate mech order");
        Check(!SMMechModBayRules.CanQueueOrder(true,true,false,0,1,false,out _),"silent mech");
        Check(SMSupplyCrateScheduleLogic.ComputeTopUpDeficit(20,8)==12,"supply quota");
        Check(SMSupplyCrateScheduleLogic.ComputeNextDueTick(int.MaxValue-5,1)==int.MaxValue,"due date");
        Check(SMPodLoaderLogic.ComputeMaxCountByMass(9f,2f,8)==4,"cargo by mass");
        Check(SMPodLoaderLogic.ComputeMaxCountByMass(9f,float.NaN,8)==0,"invalid mass");
        Check(SMPodLoaderLogic.WouldExceedMassCapacity(9f,10f,2f,1),"overweight");
        Check(SMPodLoaderLogic.SelectBestCarrierIndex(new[]{1f,4f},3f)==1,"carrier");
        Check(SMGlobalGridLogic.ComputeTransferCount(5,4,5,5,true)==0,"unique grid");
        Check(SMGlobalGridLogic.ComputeTransferCount(5,4,5,3,false)==3,"partial grid");
        Check(SMOrbitalTradeLogic.ComputeSellWithdrawCount(4,4,2)==2,"sell");
        SMOrbitalTradeLogic.ComputeDirectDepositSplit(false,true,true,80,17,out int stored,out int pod);
        Check(stored==17 && pod==63,"orbital overflow");
        SMOrbitalTradeLogic.ComputeDirectDepositSplit(true,true,true,1,2,out stored,out pod);
        Check(stored==0 && pod==1,"pawn delivery");
        var launch = new SMGravshipSnapshot{ItemCount=5};
        launch.UniqueThingIds.Add(3); launch.AddDefCount("Steel",5);
        Check(SMGravshipConservationLogic.Verify(launch,launch).Conserved,"landing");
        Check(!SMGravshipConservationLogic.Verify(launch,new SMGravshipSnapshot{ItemCount=5}).Conserved,"unique loss");
        SMGridNodeFacts n = new SMGridNodeFacts{MapId=1, MapLoaded=true, MapLinkEnabled=true,HasActiveHubCore=true,UsedSlots=15,TotalSlots=long.MaxValue};
        var n2=n; n2.MapId=2;
        SMGlobalGridLogic.AggregateLinkedTotals(new[]{n,n2,n},true,true,false,out var count,out var used,out var slots);
        Check(count==2 && used==30 && slots==long.MaxValue,"infinite grid, no duplicates");
        Check(SMGlobalGridLogic.EvaluateNodeLink(n,true,true,true,1)==SMGridOfflineReason.GravshipInTransit,"flight locks grid");
        var ring=new SMRingBuffer<int>(3);
        for(int i=0;i<500;i++) ring.Push(i);
        Check(ring.Count==3 && ring[0]==497 && ring[2]==499,"telemetry wrap");
        var a=new object(); var b=new object();
        var source=new HashSet<object>{a,b};var target=new HashSet<object>();
        bool ok=SMUpgradeTransfer.TransferAllPreservingIdentity(new[]{a,b},source.Remove,source.Add,
            x=>x!=b && target.Add(x),target.Remove,x=>10,out _,out _);
        Check(!ok && source.Contains(a) && source.Contains(b) && target.Count==0,"upgrade failure preserves originals");
        ok=SMUpgradeTransfer.TransferAllPreservingIdentity(new[]{a,b},source.Remove,source.Add,
            target.Add,target.Remove,x=>10,out int moved,out long qty);
        Check(ok && moved==2 && qty==20 && target.Contains(a) && target.Contains(b) && source.Count==0,"upgrade success");
        var journal=new SMTransactionJournal();
        var tx=journal.Begin(SMTxKind.WithdrawToContainer,7,100,5,"pool","pawn");
        Check(journal.Commit(tx) && !journal.Rollback(tx) && journal.PendingCount==0,"single commit");
    }

    static int capacity, stored, delivered;
    static MapComponent_StoragePool buyer;
    static ThingOwner<Thing> finalStore;
    static bool Space(Thing item,ref int __result){Console.WriteLine("simulated capacity="+capacity);__result=Math.Min(capacity,item.stackCount);return false;}
    static bool Store(ThingOwner source,Thing item,int count,ref int __result)
    {
        if(count==item.stackCount) {source.Remove(item);Check(finalStore.TryAdd(item,false),"full store");}
        else item.stackCount-=count;
        stored+=count;__result=count;
        return false;
    }
    // Vanilla NotifyAdded walks Find.Maps and calls live designation managers.
    // The headless process has no game. Retain the real ThingOwner list/owner operations.
    static bool SkipLiveMapNotifications() => false;
    static bool Pod(Thing t) {delivered+=t.stackCount;return false;}
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PurchaseScenario(Harmony h,Type trade)
    {
        var type=typeof(MapComponent_StoragePool);
        h.Patch(AccessTools.Method(typeof(ThingOwner),"NotifyAdded"),prefix:new HarmonyMethod(typeof(TestSM105),nameof(SkipLiveMapNotifications)));
        h.Patch(AccessTools.Method(type,"ComputeAcceptableCount"),prefix:new HarmonyMethod(typeof(TestSM105),nameof(Space)));
        h.Patch(AccessTools.Method(type,"TryStoreFromOwner"),prefix:new HarmonyMethod(typeof(TestSM105),nameof(Store)));
        h.Patch(AccessTools.Method(typeof(TradeUtility),"SpawnDropPod"),prefix:new HarmonyMethod(typeof(TestSM105),nameof(Pod)));
        buyer=new MapComponent_StoragePool(null);
        finalStore=new ThingOwner<Thing>(buyer,false,LookMode.Deep);
        foreach(int limit in new[]{0,3,10})
        {
            capacity=limit; stored=delivered=0;
            var s=Blank<Sample>();s.def=Blank<ThingDef>();s.def.defName="Gold";s.def.stackLimit=75;s.stackCount=10;s.thingIDNumber=100+limit;
            typeof(Thing).GetField("mapIndexOrState",flags).SetValue(s,Convert.ChangeType(-1,typeof(Thing).GetField("mapIndexOrState",flags).FieldType));
            Call(trade,"DeliverToPool",IntVec3.Invalid,null,s,buyer);
            Check(stored==limit && delivered+stored==10,"purchase capacity "+limit+" stored="+stored+" pod="+delivered);
        }
        Console.WriteLine("PASS orbital delivery (simulated capacity and pods)");
    }

    sealed class Sample : Thing
    {
        public string text;
        public override string LabelCapNoCount => text;
    }
    static Thing taken;
    static int quantity;
    static bool Available(Thing stack,ref int __result)
    {
        __result=stack.thingIDNumber==3?0:stack.stackCount;
        return false;
    }
    static bool Take(Thing stack,int requestedCount,ref int __result)
    {
        taken=stack; quantity+=requestedCount; __result=requestedCount;return false;
    }
    static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static void Set(object target,string name,object value) => target.GetType().GetField(name,flags).SetValue(target,value);
    static object Read(object target,string name) => target.GetType().GetField(name,flags).GetValue(target);
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void InventoryScenario(Harmony h)
    {
        Type type=typeof(MapComponent_StoragePool);
        h.Patch(AccessTools.Method(type,"AvailableToWithdraw"),prefix:new HarmonyMethod(typeof(TestSM105),nameof(Available)));
        h.Patch(AccessTools.Method(type,"TryDumpToSafeGround"),prefix:new HarmonyMethod(typeof(TestSM105),nameof(Take)));
        var pool=new MapComponent_StoragePool(null);
        Set(pool,"indexDirty",false);
        ThingDef def=Blank<ThingDef>(); def.defName="Bow";def.stackLimit=1;
        Sample Bow(int n,string text)
        {
            var s=Blank<Sample>(); s.def=def; s.text=text;s.stackCount=1;s.thingIDNumber=n;
            return s;
        }
        var common=Bow(1,"短弓 (一般)");
        var good=Bow(2,"短弓 (優秀)");
        var reserved=Bow(3,"短弓 (優秀)");
        var last=Bow(4,"短弓 (一般)");
        List<Thing> all=new List<Thing>{common,good,reserved,last};
        ((Dictionary<ThingDef,List<Thing>>)Read(pool,"stacksByDef"))[def]=all;
        var dlg=Blank<Dialog_SMInventory>();
        var rows=(IList)Activator.CreateInstance(dlg.GetType().GetField("rows",flags).FieldType);
        Set(dlg,"rows",rows);
        void Rebuild(string s,bool split)
        {
            Set(dlg,"searchText",s);Set(dlg,"separateStacks",split);Set(dlg,"cachedRevision",-1L);
            dlg.GetType().GetMethod("RebuildRowsIfNeeded",flags).Invoke(dlg,new object[]{pool});
        }
        Rebuild("",false);
        Check(rows.Count==2,"separate quality");
        Rebuild("優秀",false);
        Check(rows.Count==1 && (long)Read(rows[0],"TotalCount")==2 && (long)Read(rows[0],"AvailableTotal")==1,"search and claims");
        var selected=(List<Thing>)Read(rows[0],"Stacks");
        all.Insert(0,Bow(5,"短弓 (優秀)"));
        int Execute() => (int)type.GetMethod("TryDumpSnapshot",flags).Invoke(pool,new object[]{def,selected,2,IntVec3.Invalid,null,1800,"短弓 (優秀)"});
        Check(Execute()==1 && taken==good && quantity==1,"exact selected reference, no substitution");
        good.text="短弓 (一般)";
        Check(Execute()==0 && quantity==1,"label changed during confirm");
        Rebuild("bow",true);
        Check(rows.Count==5 && rows.Cast<object>().All(r=>((List<Thing>)Read(r,"Stacks")).Count==1),"individual stacks");
        var lease=new SMReabsorbLeaseTable();
        lease.GrantLease(good,5,3600);lease.GrantLease(good,10,30);
        Check(lease.IsProtected(good,3604) && !lease.IsProtected(good,3605),"short grant does not truncate lease");
        lease.PruneExpired(3605);
        Check(lease.ActiveCount==0,"expired lease removed");
        Rebuild("no item",false);
        Check(rows.Count==0,"empty search");
        Console.WriteLine("PASS inventory scenario (real row builder and selection, simulated availability and drops)");
    }
}
