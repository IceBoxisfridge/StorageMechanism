using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using StorageMechanism;
using Verse; using RimWorld;

internal static class TestSM151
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
        try { Run(); Console.WriteLine("TEST_SM151_PASS checks=" + checks); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

[MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var h=new Harmony("local.sm151.check");
        h.Patch(AccessTools.PropertyGetter(typeof(Prefs),"LogVerbose"),prefix:new HarmonyMethod(typeof(TestSM151),nameof(Verbose)));
        var notice=typeof(SMReleaseNotice);
        var method=notice.GetMethod("Needed",flags);
        bool Needed(StorageMechanismSettings s,string v)=>(bool)method.Invoke(null,new object[]{s,v});
        var settings=new StorageMechanismSettings();
        Check(!Needed(null,"1.5.1"),"no settings");
        Check(Needed(settings,"1.5.1"),"old settings default");
        settings.lastReleaseSeen="1.5.0";
        Check(Needed(settings,"1.5.1"),"new release");
        Check(!Needed(settings,"1.5.0") && !Needed(settings,"1.0.4"),"no replay on reload or downgrade");
        settings.showReleaseNotes=false;
        Check(!Needed(settings,"1.5.1"),"opt-out");
        var step=notice.GetMethod("Advance",flags);
        object[] args={0,true};
        for(int i=0;i<11;i++) Check(!(bool)step.Invoke(null,args),"wait for UI");
        args[1]=false;
        Check(!(bool)step.Invoke(null,args) && (int)args[0]==0,"other modal resets delay");
        args[1]=true;
        for(int i=0;i<12;i++)Check((bool)step.Invoke(null,args)==(i==11),"ready while paused");
        var path=Path.GetFullPath(Path.Combine("_dev","scratch","settings-"+Guid.NewGuid().ToString("N")+".xml"));
        try {
            settings.slotMultiplier=2;
            Scribe.saver.InitSaving(path,"mod");
            settings.ExposeData();
            Scribe.saver.FinalizeSaving();
            var restored=new StorageMechanismSettings();
            Scribe.loader.InitLoading(path);
            restored.ExposeData();
            Scribe.loader.FinalizeLoading();
            Check(!restored.showReleaseNotes && restored.lastReleaseSeen=="1.5.0" && restored.slotMultiplier==2,"settings roundtrip");
            File.WriteAllText(path,"<mod><directWorkbenchSupply>True</directWorkbenchSupply></mod>");
            var legacy=new StorageMechanismSettings();
            Scribe.loader.InitLoading(path);
            legacy.ExposeData();
            Scribe.loader.FinalizeLoading();
            Check(legacy.directWorkbenchSupply && Needed(legacy,StorageMechanismMod.Version),"old config retained");
        } finally { File.Delete(path); }
        Check(typeof(Window).IsAssignableFrom(typeof(Dialog_SMWhatsNew)),"window registered");
        var window=new Dialog_SMWhatsNew();
        Check(window.forcePause && window.closeOnCancel && window.doCloseX && window.doCloseButton,"pause, X, Escape, close button");
        Check(window.absorbInputAroundWindow && !window.closeOnClickedOutside,"modal input");
    }
    static bool Verbose(ref bool __result) { __result=false; return false; }
}

