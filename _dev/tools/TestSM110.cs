using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using StorageMechanism;
using Verse;

internal static class TestSM110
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
        try { Run(); Console.WriteLine("TEST_SM110_PASS checks=" + checks); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var p = new SMLogisticsPlan();
        Check(!p.autoDefense && !p.autoBalance && p.rules.Count == 0 && p.kits.Count == 0, "old map defaults");
        var method = typeof(SMLogisticsPlan).GetMethod("AlarmStep",flags);
        int Step(bool enemy,int t, SMReadinessMode mode) => (int)method.Invoke(p,new object[]{enemy,t,mode});
        var normal=SMReadinessMode.Normal;
        var combat=SMReadinessMode.CombatDefense;
        var silent=SMReadinessMode.EmergencySilent;
        Check(Step(true,0,normal)==0,"disabled");
        p.autoDefense=true;
        Check(Step(true,180,silent)==0 && !p.automaticMode,"emergency silence");
        Check(Step(true,360,normal)==1 && p.automaticMode,"auto alert");
        Check(Step(true,540,combat)==0,"no repeat");
        Check(Step(false,720,combat)==0,"brief lull");
        Check(Step(false,1140,combat)==-1 && !p.alarmLatched,"stand down");
        Check(Step(true,1260,combat)==1 && !p.automaticMode,"already defending");
        Check(Step(false,2160,combat)==0,"manual mode retained");
        Check(Step(true,2520,normal)==1,"second attack");
        Check(Step(true,2700,normal)==0 && !p.automaticMode,"manual override");
        Check(Step(false,3600,normal)==0,"manual override retained");
        Check(Step(true,3780,normal)==1,"rearmed");
        p.autoDefense=false;
        Check(Step(true,3960,combat)==-1,"disable auto");
        Check(Step(true,4140,combat)==0,"no duplicate restore");

        var h=p.history;
        var med=SMTelemetryMetric.Medicine;
        h.Add(1,med,3); h.Add(59999,med,4); h.Add(5,med,-100);
        Check(h.Get(59999,med,false)==7 && h.Get(59999,med,true)==0,"same day");
        Check(h.Get(60000,med,false)==0 && h.Get(60000,med,true)==7,"day change without event");
        h.Add(60500,med,2); h.Add(60000,SMTelemetryMetric.Food,12);
        Check(h.Get(61000,med,false)==2 && h.Get(61000,med,true)==7,"two-day window");
        Check(h.Get(61000,SMTelemetryMetric.Food,false)==12,"independent buckets");
        h.Add(240000,med,8);
        Check(h.Get(240000,med,true)==0 && h.Get(240000,med,false)==8,"gap");
        h.Add(50,med,4); Check(h.Get(240000,med,false)==8,"stale event");

        var asm=typeof(SMLogisticsPlan).Assembly;
        var q=asm.GetType("StorageMechanism.SMGridBalance",true).GetMethod("Quota",flags);
        var source=new SMStockRule{item="Steel",target=100,send=true,receive=true};
        var dest=new SMStockRule{item="Steel",target=50,send=true,receive=true};
        int Move(long a,long b,int cap=75) => (int)q.Invoke(null,new object[]{a,source,b,dest,cap});
        Check(Move(100,0)==0 && Move(99,10)==0,"reserve protected");
        Check(Move(120,49)==1 && Move(120,50)==0,"receiver ceiling");
        Check(Move(120,0)==20 && Move(125,0,7)==7,"sender ceiling and cap");
        Check(Move(long.MaxValue,0)==50 && Move(120,-1)==0,"long stock/sanity");
        source.send=false; Check(Move(180,0)==0,"no donor opt-in");source.send=true;
        dest.receive=false; Check(Move(180,0)==0,"no recipient opt-in");dest.receive=true;
        dest.item="WoodLog";Check(Move(180,0)==0,"require same def");dest.item=source.item;
        var rng=new Random(110);
        for(int i=0;i<5000;i++)
        {
            int a=rng.Next(400), b=rng.Next(120), cap=rng.Next(1,76);
            int move=Move(a,b,cap);
            if(move<0 || move>cap || move>Math.Max(0,a-source.target) || move>Math.Max(0,dest.target-b))
                throw new Exception("unbounded transfer");
            if(move>0 && (int)q.Invoke(null,new object[]{(long)b+move,dest,(long)a-move,source,cap})!=0)
                throw new Exception("ping-pong");
        }
        Check(true,"5000 randomized bidirectional transfer scenarios");
        var missing=asm.GetType("StorageMechanism.SMKitIssue",true).GetMethod("Missing",flags);
        int Need(int target,int has,int free,int mass)=>(int)missing.Invoke(null,new object[]{target,has,free,mass});
        Check(Need(3,0,20,20)==3 && Need(3,2,20,20)==1,"kit medicine");
        Check(Need(5,0,2,5)==2 && Need(5,0,5,1)==1,"kit limited");
        Check(Need(1,1,1,1)==0 && Need(1,0,0,1)==0 && Need(1,0,1,0)==0,"no duplicate/overload");
        object[] lines={new List<SMStockRule>{null,source,dest,new SMStockRule(),new SMStockRule{item="Gold"}},40};
        typeof(SMLogisticsPlan).GetMethod("Normalize",flags).Invoke(null,lines);
        Check(((List<SMStockRule>)lines[0]).Count==2,"normalize save data");
        Check(SMSupplyCrateScheduleLogic.ComputeTopUpDeficit(30,8)==22 &&
            SMSupplyCrateScheduleLogic.ComputeTopUpDeficit(30,40)==0,"cabinet target");
        Check(Building_SMSupplyCrate.SupplyKey(0)=="SM_LogTimed" && Building_SMSupplyCrate.SupplyKey(1)=="SM_LogKeep" &&
            Building_SMSupplyCrate.SupplyKey(2)=="SM_LogDefense","crate profiles");
        Console.WriteLine("PASS alert lifecycle, history, 5000 randomized route cases, rules and gear");
        Integration();
        SaveScenario();
    }

    static bool MockVerbose(ref bool __result) { __result=false;return false; }
    static void SaveScenario()
    {
        // No Unity settings in the console test host. Scribe itself is unmodified.
        new Harmony("local.sm110.scribe").Patch(AccessTools.PropertyGetter(typeof(Prefs),"LogVerbose"),
            prefix:new HarmonyMethod(typeof(TestSM110),nameof(MockVerbose)));
        string path=Path.GetFullPath(Path.Combine("_dev","scratch","logistics-test-"+Guid.NewGuid().ToString("N")+".xml"));
        var pool=new MapComponent_StoragePool(null);
        var p=pool.Logistics;
        p.autoBalance=true;
        p.autoDefense=true;
        p.lastHostile=331;
        p.rules.Add(new SMStockRule {item="Steel",target=1200,send=true});
        var preset=new SMGearPreset{name="測試 & Medic"};
        preset.items.Add(new SMStockRule {item="MedicineIndustrial",target=7});
        p.kits.Add(preset);
        p.history.Add(321,SMTelemetryMetric.Food,16);
        var hook=typeof(MapComponent_StoragePool).GetMethod("ExposeLogistics",flags);
        Scribe.saver.InitSaving(path,"fixture");
        hook.Invoke(pool,null);
        Scribe.saver.FinalizeSaving();
        var copy=new MapComponent_StoragePool(null);
        Scribe.loader.InitLoading(path);
        hook.Invoke(copy,null);
        Scribe.loader.FinalizeLoading();
        p=copy.Logistics;
        Check(p.autoBalance && p.autoDefense && p.lastHostile==331,"saved switches");
        Check(p.rules.Count==1 && p.rules[0].target==1200 && p.rules[0].send && !p.rules[0].receive,"saved rules");
        Check(p.kits.Count==1 && p.kits[0].name==preset.name && p.kits[0].items[0].target==7,"saved nested gear");
        Check(p.history.Get(350,SMTelemetryMetric.Food,false)==16,"saved dispatch");
        File.WriteAllText(path,"<fixture><readinessMode>0</readinessMode></fixture>");
        var legacy=new MapComponent_StoragePool(null);
        Scribe.loader.InitLoading(path);
        hook.Invoke(legacy,null);
        Scribe.loader.FinalizeLoading();
        Check(!legacy.Logistics.autoBalance && !legacy.Logistics.autoDefense && legacy.Logistics.rules.Count==0,"old save");
        File.Delete(path);
        Console.WriteLine("PASS Verse.Scribe upgrade and save/load round trip");
    }

    private sealed class Dummy : Thing { }
    static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static void Set(object o,string name,object v)=>o.GetType().GetField(name,flags).SetValue(o,v);
    static bool Usable(Thing stack, ref bool __result){__result=stack.thingIDNumber!=4;return false;}
    static bool Free(Thing stack, ref int __result){__result=stack.thingIDNumber==1?0:stack.stackCount;return false;}
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Integration()
    {
        var h=new Harmony("local.sm110.test");
        Type type=typeof(MapComponent_StoragePool);
        h.Patch(AccessTools.Method(type,"IsStackUsable"),prefix:new HarmonyMethod(typeof(TestSM110),nameof(Usable)));
        h.Patch(AccessTools.Method(type,"AvailableToWithdraw"),prefix:new HarmonyMethod(typeof(TestSM110),nameof(Free)));
        var pool=new MapComponent_StoragePool(null);
        Set(pool,"indexDirty",false);
        ThingDef def=Blank<ThingDef>();def.defName="Steel";def.stackLimit=75;
        var bucket=new List<Thing>();
        for(int n=1;n<=4;n++)
        {
            var t=Blank<Dummy>(); t.def=def;t.stackCount=10*n;t.thingIDNumber=n;
            bucket.Add(t);
        }
        var dict=(Dictionary<ThingDef,List<Thing>>)type.GetField("stacksByDef",flags).GetValue(pool);
        dict[def]=bucket;
        Type balance=type.Assembly.GetType("StorageMechanism.SMGridBalance",true);
        long Count()=>(long)balance.GetMethod("Free",flags).Invoke(null,new object[]{pool,def,long.MaxValue});
        object[] args={pool,def,null,0};
        Thing Pick()=>(Thing)balance.GetMethod("Pick",flags).Invoke(null,args);
        Check(Count()==50,"reserve and forbidden excluded");
        Check(Pick()==bucket[1] && (int)args[3]==20,"first usable supply");
        bucket.RemoveAt(1);
        Check(Count()==30 && Pick()==bucket[1],"second usable supply");
        def.stackLimit=1;
        Check(Pick()==null && Count()==0,"unique not exported");
        Console.WriteLine("PASS live bucket selection with simulated availability");
    }
}
