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
using Verse;

internal static class TestSM213Menu
{
    static void Main()
    {
        string game = @"C:\Program Files (x86)\Steam\steamapps\common\RimWorld";
        string harmony = Path.Combine(game, @"..\..\workshop\content\294100\2009463077\1.7\Assemblies");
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
        Run();
        Console.WriteLine("TEST_SM213_MENU_PASS");
    }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("FAIL " + message);
        Console.WriteLine("PASS " + message);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var menu = typeof(SMChipWorkCoordinator).Assembly.GetType("StorageMechanism.SMBuildMaterialMenu", true);
        var rewrite = AccessTools.Method(menu, "TryRewrite");
        bool Rewrite(List<CodeInstruction> code) => (bool)rewrite.Invoke(null, new object[] { code });

        var target = AccessTools.DeclaredMethod(typeof(Designator_Build), nameof(Designator_Build.ProcessInput));
        var original = PatchProcessor.GetOriginalInstructions(target, out var generator);
        var keys = AccessTools.PropertyGetter(typeof(Dictionary<ThingDef, int>), "Keys");
        var lookup = AccessTools.Method(typeof(ListerThings), "ThingsOfDef", new[] { typeof(ThingDef) });
        var count = AccessTools.PropertyGetter(typeof(List<Thing>), "Count");
        int first = original.FindIndex(i => i.Calls(keys));
        int second = Enumerable.Range(0, original.Count - 1)
            .Single(i => original[i].Calls(lookup) && original[i + 1].Calls(count));
        Check(first > 0 && second > first, "vanilla material menu anchors");
        int ordering = original.FindIndex(first + 1, second - first - 1, i =>
            i.operand is MethodInfo order && order.DeclaringType == typeof(Enumerable) &&
            order.Name == nameof(Enumerable.OrderByDescending));
        Check(ordering > first, "vanilla material ordering");

        List<CodeInstruction> Copy() => original.Select(i => new CodeInstruction(i)).ToList();
        bool Same(CodeInstruction a, CodeInstruction b) =>
            a.opcode == b.opcode && Equals(a.operand, b.operand) &&
            a.labels.SequenceEqual(b.labels) && a.blocks.SequenceEqual(b.blocks);

        var code = Copy();
        Check(Rewrite(code) && code.Count == original.Count &&
            code[first].opcode == OpCodes.Call && code[first].Calls(AccessTools.Method(menu, "Candidates")) &&
            code[second].opcode == OpCodes.Call && code[second].Calls(AccessTools.Method(menu, "PresenceCount")) &&
            code[second + 1].opcode == OpCodes.Nop && code[second + 1].operand == null &&
            Enumerable.Range(0, code.Count).All(i =>
                code[i].labels.SequenceEqual(original[i].labels) && code[i].blocks.SequenceEqual(original[i].blocks) &&
                (i == first || i == second || i == second + 1 || Same(code[i], original[i]))),
            "rewrite only the three material menu instructions");

        void Reject(string name, Action<List<CodeInstruction>> change)
        {
            var input = Copy();
            change(input);
            var before = input.Select(i => new CodeInstruction(i)).ToList();
            Check(!Rewrite(input) && input.Count == before.Count &&
                input.Zip(before, Same).All(equal => equal), name);
        }

        Reject("missing resource counter", c => c.RemoveAt(first - 1));
        Reject("missing ordering call", c => c.RemoveAt(ordering));
        Reject("missing count", c => c.RemoveAt(second + 1));
        Reject("duplicate keys", c => c.AddRange(original.GetRange(first - 1, 3)));
        Reject("duplicate lookup", c => c.AddRange(original.GetRange(second, 2)));
        Reject("label on count", c => c[second + 1].labels.Add(generator.DefineLabel()));
        Reject("exception boundary on count", c => c[second + 1].blocks.Add(
            new ExceptionBlock(ExceptionBlockType.EndExceptionBlock)));
    }
}
