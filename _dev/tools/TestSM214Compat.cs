using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using StorageMechanism;
using UnityEngine;
using Verse;

internal static class TestSM214Compat
{
    static void Main()
    {
        string game = @"C:\Program Files (x86)\Steam\steamapps\common\RimWorld";
        string workshop = Path.GetFullPath(Path.Combine(game, @"..\..\workshop\content\294100"));
        string harmony = Path.Combine(workshop, @"2009463077\1.7\Assemblies");
        string replaceStuff = Path.Combine(workshop, @"3526354009\1.7\Assemblies");
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string dll = new AssemblyName(e.Name).Name + ".dll";
            foreach (string dir in new[] { "Assemblies", game, harmony, replaceStuff })
            {
                string path = Path.GetFullPath(Path.Combine(dir, dll));
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        Run(replaceStuff);
        Console.WriteLine("TEST_SM214_COMPAT_PASS");
    }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("FAIL " + message);
        Console.WriteLine("PASS " + message);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string replaceStuffDir)
    {
        // 1. Atomic & non-atomic refuel planning math (multi-stack + multi-trip).
        Check(SMRefuelPlanLogic.CanSatisfyRefuel(true, 150, 40, 75, 150), "atomic multi-trip multi-stack allowed when total >= needed");
        Check(SMRefuelPlanLogic.CanSatisfyRefuel(true, 75, 30, 75, 75), "atomic single-trip multi-stack allowed");
        Check(!SMRefuelPlanLogic.CanSatisfyRefuel(true, 149, 75, 75, 150), "atomic rejected when total < needed");
        Check(!SMRefuelPlanLogic.CanSatisfyRefuel(true, 150, 0, 75, 150), "atomic rejected when no usable stack");
        Check(!SMRefuelPlanLogic.CanSatisfyRefuel(true, 150, 75, 0, 150), "atomic rejected when carry space is 0");
        Check(SMRefuelPlanLogic.CanSatisfyRefuel(false, 20, 20, 75, 150), "non-atomic partial allowed");
        Check(SMRefuelPlanLogic.ComputeInitialTakeCount(150, 75, 40) == 40, "initial take capped by first stack");
        Check(SMRefuelPlanLogic.ComputeInitialTakeCount(150, 75, 150) == 75, "initial take capped by carry space");
        Check(SMRefuelPlanLogic.ComputeInitialTakeCount(30, 75, 100) == 30, "initial take capped by needed");

        // 2. Replace Stuff IL rewrite (TryRewritePresenceOnly) against real Replace_Stuff.dll or synthetic IL.
        var menu = typeof(SMChipWorkCoordinator).Assembly.GetType("StorageMechanism.SMBuildMaterialMenu", true);
        var rewritePresence = AccessTools.Method(menu, "TryRewritePresenceOnly");
        var presenceMethod = AccessTools.Method(menu, "PresenceCount");
        bool RewritePresence(List<CodeInstruction> code) => (bool)rewritePresence.Invoke(null, new object[] { code });

        var lookup = AccessTools.Method(typeof(ListerThings), "ThingsOfDef", new[] { typeof(ThingDef) });
        var count = AccessTools.PropertyGetter(typeof(List<Thing>), "Count");

        string rsDll = Path.Combine(replaceStuffDir, "Replace_Stuff.dll");
        List<CodeInstruction> original;
        ILGenerator generator = null;
        if (File.Exists(rsDll))
        {
            Assembly rsAsm = Assembly.LoadFrom(rsDll);
            Type rsType = rsAsm.GetType("Replace_Stuff.Designator_ReplaceStuff", true);
            MethodInfo rsMethod = AccessTools.DeclaredMethod(rsType, "ProcessInput", new[] { typeof(Event) });
            Check(rsMethod != null, "Replace_Stuff Designator_ReplaceStuff.ProcessInput found");
            original = PatchProcessor.GetOriginalInstructions(rsMethod, out generator);
        }
        else
        {
            original = new List<CodeInstruction>
            {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Callvirt, lookup),
                new CodeInstruction(OpCodes.Callvirt, count),
                new CodeInstruction(OpCodes.Ldc_I4_0),
                new CodeInstruction(OpCodes.Cgt),
                new CodeInstruction(OpCodes.Ret)
            };
        }

        int idx = Enumerable.Range(0, original.Count - 1)
            .Single(i => original[i].Calls(lookup) && original[i + 1].Calls(count));
        Check(idx >= 0, "Replace Stuff ThingsOfDef.Count anchor");

        List<CodeInstruction> Copy() => original.Select(i => new CodeInstruction(i)).ToList();
        bool Same(CodeInstruction a, CodeInstruction b) =>
            a.opcode == b.opcode && Equals(a.operand, b.operand) &&
            a.labels.SequenceEqual(b.labels) && a.blocks.SequenceEqual(b.blocks);

        var rewritten = Copy();
        Check(RewritePresence(rewritten) &&
            rewritten[idx].opcode == OpCodes.Call && rewritten[idx].Calls(presenceMethod) &&
            rewritten[idx + 1].opcode == OpCodes.Nop && rewritten[idx + 1].operand == null,
            "Replace Stuff presence rewrite mutates only lookup+count");

        void Reject(string name, Action<List<CodeInstruction>> mutate)
        {
            var input = Copy();
            mutate(input);
            var snap = input.Select(i => new CodeInstruction(i)).ToList();
            Check(!RewritePresence(input) && input.Count == snap.Count &&
                input.Zip(snap, Same).All(x => x), name);
        }

        Reject("reject missing count", c => c.RemoveAt(idx + 1));
        Reject("reject duplicate lookup", c => c.AddRange(original.GetRange(idx, 2)));
        if (generator != null)
        {
            Reject("reject label on count", c => c[idx + 1].labels.Add(generator.DefineLabel()));
        }
        Reject("reject exception block on count", c => c[idx + 1].blocks.Add(
            new ExceptionBlock(ExceptionBlockType.EndExceptionBlock)));

        // 3. Soft compat bridge types & methods exist cleanly with zero hard dependencies.
        var asm = typeof(SMChipWorkCoordinator).Assembly;
        Check(asm.GetType("StorageMechanism.Compat_GtgAndCeleTechTrade", false) != null, "Compat_GtgAndCeleTechTrade type present");
        Check(asm.GetType("StorageMechanism.Compat_VehicleRefuel", false) != null, "Compat_VehicleRefuel type present");
        Check(asm.GetType("StorageMechanism.Compat_EquipManager", false) != null, "Compat_EquipManager type present");
        Check(asm.GetType("StorageMechanism.JobDriver_SMDeliverRefuel", false) != null, "JobDriver_SMDeliverRefuel type present");
    }
}
