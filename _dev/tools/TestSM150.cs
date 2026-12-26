using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using StorageMechanism;
using Verse; using RimWorld;

internal static class TestSM150
{
    static int checks;
    static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception("FAIL " + what);
        checks++;
    }
    const BindingFlags flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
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
        try { Run(); Console.WriteLine("TEST_SM150_PASS checks=" + checks); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

[MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var h=new Harmony("local.sm150.check");
        h.Patch(AccessTools.PropertyGetter(typeof(Prefs),"LogVerbose"),prefix:new HarmonyMethod(typeof(TestSM150),nameof(Verbose)));
        Check(SMVoidPack.Slots(2)==0 && SMVoidPack.Slots(3)==5 && SMVoidPack.Slots(4)==15 &&
            SMVoidPack.Slots(5)==30 && SMVoidPack.Slots(6)==30,"pocket progression");
        Check(SMReclaimBill.Matches(1,35,100,-1) && !SMReclaimBill.Matches(1,36,100,0) &&
            !SMReclaimBill.Matches(1,0,0,0),"condition threshold");
        Check(SMReclaimBill.Matches(2,10,100,1) && !SMReclaimBill.Matches(2,1,100,-1) &&
            !SMReclaimBill.Matches(2,1,100,2),"quality threshold");
        Check(SMEnergy.Cost(30,20)==15 && SMEnergy.Cost(150,400)==450,"energy limits");
        Check(SMEnergy.Value("Silver")==0 && SMEnergy.Yield("Gold",20)==0 && SMEnergy.Yield("Steel",-1)==0,"no currency");
        foreach(string key in new[]{"Steel","Plasteel","WoodLog","ComponentIndustrial","Uranium"})
            for(int i=1; i<=500; i++)
                Check(SMEnergy.Yield(key,i) == (long)i*SMEnergy.Value(key)*3/5 &&
                    SMEnergy.Yield(key,i)< (long)i*SMEnergy.Value(key),"loss bound");
        Power();
        Save();
        Wallet(h);
    }
    static bool Verbose(ref bool __result) { __result=false; return false; }
    static void Save()
    {
        var pool=new MapComponent_StoragePool(null);
        var op=pool.Ops;
        var rule=op.Ensure("Silver"); rule.keep=1234;
        Check(rule==op.Ensure("Silver") && op.rules.Count==1 && !rule.sell,"single wallet");
        op.Ensure("Steel").essential=true;
        op.pins.Add(42); op.order=new List<int>{3,2,1,0};
        op.projects=true; op.credits=88888; op.planTarget=55; op.evacuated=7;
        op.escape.Add("Steel"); op.remaining.Add(49); op.evacuation=false;
        op.Member(88,true).loadout=2; op.Member(99,true).loadout=1;
        op.RemoveKit(1);
        Check(op.Member(88).loadout==1 && op.Member(99).loadout==-1,"deleted preset");
        var pack=new SMVoidPack{id=88,home=2,label="Medic & 藥",refill=true};
        pack.plan.Add(new SMStockRule{item="MedicineIndustrial",target=4});
        var hook=typeof(MapComponent_StoragePool).GetMethod("ExposeOps",flags);
        string path=Path.GetFullPath(Path.Combine("_dev","scratch","ops-"+Guid.NewGuid().ToString("N")+".xml"));
        void Write()
        {
            Scribe.saver.InitSaving(path,"fixture"); hook.Invoke(pool,null);
            Scribe_Deep.Look(ref pack,"pack"); Scribe.saver.FinalizeSaving();
        }
        MapComponent_StoragePool Read(out SMVoidPack restored)
        {
            var copy=new MapComponent_StoragePool(null); restored=null;
            Scribe.loader.InitLoading(path); hook.Invoke(copy,null);
            Scribe_Deep.Look(ref restored,"pack"); Scribe.loader.FinalizeLoading(); return copy;
        }
        try
        {
            Write();
            var copy=Read(out var bag);
            var b=copy.Ops;
            Check(b.order[0]==3 && b.pins.Contains(42) && b.projects && b.credits==88888 && b.Member(88).loadout==1,"save order, pins, credit, kit");
            Check(b.Get("Silver").keep==1234 && b.Get("Steel").essential && !b.evacuation && b.planTarget==55 && b.remaining[0]==49,"paused plan");
            Check(bag.home==2 && bag.id==88 && bag.label==pack.label && bag.refill && bag.plan[0].target==4 &&
                bag.Bag.Owner==bag && bag.Bag.Count==0,"saved pocket owner");
            typeof(MapComponent_StoragePool).GetMethod("StopEvac",flags).Invoke(copy,null);
            Check(b.planTarget<0 && b.remaining.Count==0 && b.escape.Count==0 && b.evacuated==7,"stop does not reverse");
            op.order[1]=3; op.remaining.Clear(); op.power=750; op.cooldown=0; op.credits=-1;
            Write(); b=Read(out _).Ops;
            Check(b.order[0]==0 && b.order[1]==1 && b.planTarget<0 && b.escape.Count==0 && b.power==300 && b.cooldown==600 && b.credits==0,"repair invalid state");
            File.WriteAllText(path,"<fixture><readinessMode>0</readinessMode></fixture>");
            b=Read(out _).Ops;
            Check(b.rules.Count==0 && b.planTarget==-1 && !b.evacuation && !b.sweep && !b.forge && !b.dress && !b.packs &&
                  !b.medic && !b.adviser && !b.beacon && !b.field && !b.projects,"legacy defaults");
        }
        finally { File.Delete(path); }
        Console.WriteLine("PASS Verse.Scribe rules, kit, pocket plan, evacuation and old map");
    }
    static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static void Set(object o,string name,object v)=>o.GetType().GetField(name,flags).SetValue(o,v);
    static void Power()
    {
        var net=Blank<PowerNet>();
        var first=Blank<CompPowerBattery>();var second=Blank<CompPowerBattery>();
        Set(first,"storedEnergy",20f); Set(second,"storedEnergy",50f);
        Set(net,"batteryComps",new List<CompPowerBattery>{first,second});
        bool Draw(int n)=>(bool)typeof(SMEnergy).GetMethod("Draw",flags).Invoke(null,new object[]{net,n});
        Check(!Draw(71) && first.StoredEnergy==20 && second.StoredEnergy==50,"insufficient untouched");
        Check(Draw(55) && first.StoredEnergy==0 && second.StoredEnergy==15 && !Draw(16),"split battery draw");
        Console.WriteLine("PASS energy budget, reclaim cutoffs, 2500 conversion cases");
    }
    private sealed class Dummy : Thing { }
    static bool Usable(Thing stack,ref bool __result){ __result=stack.thingIDNumber!=5;return false; }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Wallet(Harmony h)
    {
        var type=typeof(MapComponent_StoragePool);
        h.Patch(AccessTools.Method(type,"IsStackUsable"),prefix:new HarmonyMethod(typeof(TestSM150),nameof(Usable)));
        var pool=new MapComponent_StoragePool(null);Set(pool,"indexDirty",false);
        var def=Blank<ThingDef>();def.defName="Silver";def.stackLimit=500;
        var list=new List<Thing>();
        var claims=(Dictionary<Thing,int>)type.GetField("reservedTotals",flags).GetValue(pool);
        var stacks=(Dictionary<ThingDef,List<Thing>>)type.GetField("stacksByDef",flags).GetValue(pool);
        stacks[def]=list;
        var f=type.GetMethod("Spendable",flags);
        var preview=type.GetMethod("BeforeCashReserve",flags);
        int Free(Thing t,int n)=>(int)f.Invoke(pool,new object[]{t,n});
        var rng=new Random(150);var defRule=pool.Ops.Ensure("Silver");
        for(int i=1;i<=5;i++)
        {
            var t=Blank<Dummy>(); t.def=def;t.thingIDNumber=i;list.Add(t);
        }
        for(int i=0;i<2000;i++)
        {
            int sum=0,spend=0;
            foreach(var t in list)
            {
                t.stackCount=rng.Next(1,501);
                claims[t]=rng.Next(t.stackCount+1);
                if(t.thingIDNumber!=5)sum+=t.stackCount-claims[t];
            }
            Check((long)preview.Invoke(pool,new object[]{def})==sum,"cash preview excludes unavailable and claimed");
            defRule.keep=i+1;
            foreach(var t in list) if(t.thingIDNumber!=5) spend+=Free(t,t.stackCount-claims[t]);
            Check(spend==Math.Max(0,sum-defRule.keep),"cash reserve");
        }
        defRule.keep=0;pool.Ops.pins.Add(1);
        Check(Free(list[0],10)==0 && Free(list[1],10)==10,"specific lock");
        defRule.locked=true;Check(Free(list[1],10)==0,"whole item lock");
        Console.WriteLine("PASS wallet 2000 scenarios with unavailable stacks and claims");
    }
}

