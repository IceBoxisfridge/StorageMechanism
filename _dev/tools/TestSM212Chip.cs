using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using StorageMechanism;
using Verse;
using Verse.AI;

internal static class TestSM212Chip
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("FAIL " + message);
        Console.WriteLine("PASS " + message);
    }

    static int Main()
    {
        string game = @"C:\Program Files (x86)\Steam\steamapps\common\RimWorld";
        string harmony = Path.GetFullPath(Path.Combine(game, @"..\..\workshop\content\294100\2009463077\1.7\Assemblies"));
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string dll = new AssemblyName(e.Name).Name + ".dll";
            foreach (string dir in new[] { "Assemblies", game, harmony })
            {
                string path = Path.GetFullPath(Path.Combine(dir, dll));
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        try
        {
            Run();
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        var assembly = typeof(SMChipWorkCoordinator).Assembly;
        var hook = assembly.GetType("StorageMechanism.SMDrugIngestedPatch", true);
        var patch = (HarmonyPatch)Attribute.GetCustomAttribute(hook, typeof(HarmonyPatch));
        Check(patch.info.declaringType == typeof(CompDrug) &&
            patch.info.methodName == nameof(CompDrug.PostIngested), "drug ingestion hook");
        var chip = new Hediff_SMAutonomicChip();
        var drug = new ThingDef { defName = "TestDrug" };
        var recent = chip.GetType().GetMethod("WasRecentlyAdministered", hidden);
        bool Recent(int tick) => (bool)recent.Invoke(chip, new object[] { drug, tick, 600 });
        var pawn = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        pawn.health = (Pawn_HealthTracker)RuntimeHelpers.GetUninitializedObject(typeof(Pawn_HealthTracker));
        pawn.health.hediffSet = new HediffSet(pawn);
        pawn.health.hediffSet.hediffs.Add(chip);
        pawn.jobs = (Pawn_JobTracker)RuntimeHelpers.GetUninitializedObject(typeof(Pawn_JobTracker));
        pawn.jobs.jobQueue = new JobQueue();
        var dose = new ThingWithComps { def = drug };
        JobDefOf.Ingest = new JobDef();
        var job = new Job { def = JobDefOf.Ingest, targetA = dose };
        var pending = typeof(SMChipWorkCoordinator).GetMethod("HasPendingDrugIngestion", hidden);
        bool Pending() => (bool)pending.Invoke(null, new object[] { pawn, drug });
        SMJobDefOf.SM_TakeDrugFromPool = new JobDef();
        pawn.jobs.curJob = new Job { def = SMJobDefOf.SM_TakeDrugFromPool, targetC = dose };
        Check(Pending() && !Recent(100), "terminal trip has no cooldown");
        pawn.jobs.curJob = null;
        pawn.jobs.jobQueue.EnqueueFirst(job, JobTag.SatisfyingNeeds);
        Check(Pending() && !Recent(100), "queued job has no cooldown");
        Check(!SMChipWorkCoordinator.ShouldSkipChipRoutineDrug(true, true) &&
            SMChipWorkCoordinator.ShouldSkipChipRoutineDrug(false, true), "critical bypass and routine guard");
        pawn.jobs.jobQueue = new JobQueue();
        pawn.jobs.curJob = job;
        Check(Pending() && !Recent(100), "active job has no cooldown");
        pawn.jobs.curJob = null;
        Check(!Pending() && !Recent(100), "interrupted job has no cooldown");
        Current.Game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
        Current.Game.tickManager = (TickManager)RuntimeHelpers.GetUninitializedObject(typeof(TickManager));
        typeof(TickManager).GetField("ticksGameInt", hidden).SetValue(Current.Game.tickManager, 100);
        hook.GetMethod("Postfix", hidden).Invoke(null, new object[] { new CompDrug { parent = dose }, pawn });
        Check(Recent(100) && Recent(700) && !Recent(701) && !Recent(99), "ingestion cooldown boundaries");
        Check(chip.DailyDosesUsed == 0 && chip.TotalDosesAdministered == 0, "external dose leaves chip counters alone");
        Check(!SMChipWorkCoordinator.ShouldBlockDuplicateDrugWithdrawal(true, false, true) &&
            SMChipWorkCoordinator.ShouldBlockDuplicateDrugWithdrawal(true, true, true) &&
            SMChipWorkCoordinator.ShouldBlockDuplicateDrugWithdrawal(true, false, false), "routine safety gates");
        Console.WriteLine("TEST_SM212_CHIP_PASS");
    }
}
