using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;

internal static class VerifySM
{
    public static int Main(string[] args)
    {
        if (args.Length < 1) { Console.WriteLine("Usage: VerifySM <StorageMechanism.dll>"); return 2; }
        string dllPath = Path.GetFullPath(args[0]);
        string rwDir = @"C:\Program Files (x86)\Steam\steamapps\common\RimWorld";
        string harmonyDll = @"C:\Program Files (x86)\Steam\steamapps\workshop\content\294100\2009463077\1.7\Assemblies\0Harmony.dll";

        AssemblyLoadContext.Default.Resolving += (ctx, name) =>
        {
            if (name.Name == "0Harmony" && File.Exists(harmonyDll)) return ctx.LoadFromAssemblyPath(harmonyDll);
            string p = Path.Combine(rwDir, name.Name + ".dll");
            if (File.Exists(p)) return ctx.LoadFromAssemblyPath(p);
            return null;
        };

        return RunVerify(dllPath);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunVerify(string dllPath)
    {
        var asm = AssemblyLoadContext.Default.LoadFromAssemblyPath(dllPath);
        var harmony = new Harmony("local.storagemechanism.verify");
        harmony.PatchAll(asm);

        // Apply manual patches
        foreach (string typeName in new[] {
            "StorageMechanism.PawnScanIsolationPatch",
            "StorageMechanism.SMDoBillPatches"
        })
        {
            var t = asm.GetType(typeName, throwOnError: false);
            if (t == null) { Console.WriteLine("FAIL: missing type " + typeName); return 1; }
            var m = t.GetMethod("Apply", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (m == null) { Console.WriteLine("FAIL: missing Apply on " + typeName); return 1; }
            m.Invoke(null, new object[] { harmony });
        }

        var patched = harmony.GetPatchedMethods().ToList();
        Console.WriteLine("HARMONY_PATCHES=" + patched.Count);
        foreach (var pm in patched)
            Console.WriteLine("  OK: " + pm.DeclaringType?.FullName + "." + pm.Name);

        if (patched.Count < 15) { Console.WriteLine("RESULT: FAIL (expected >= 15)"); return 1; }
        Console.WriteLine("RESULT: OK");
        return 0;
    }
}
