using System;
using System.IO;
using System.Reflection;
using StorageMechanism;
using Verse;

internal static class TestS36FinalCompat
{
    private static int passed;
    private static int failed;

    private static void Assert(bool cond, string name)
    {
        if (cond) passed++;
        else
        {
            failed++;
            Console.WriteLine("FAIL: " + name);
        }
    }

    public static int Main(string[] args)
    {
        string managed = @"C:\Program Files (x86)\Steam\steamapps\common\RimWorld";
        string asmDir = Path.GetFullPath("Assemblies");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            string name = new AssemblyName(e.Name).Name + ".dll";
            string p1 = Path.Combine(asmDir, name);
            if (File.Exists(p1)) return Assembly.LoadFrom(p1);
            string p2 = Path.Combine(managed, name);
            if (File.Exists(p2)) return Assembly.LoadFrom(p2);
            return null;
        };
        return RunAll(args);
    }

    private static int RunAll(string[] args)
    {
        // 1. GeneAssembler logic
        Assert(SMGeneAssemblerLogic.ShouldExposePoolGenepacks(true, true, true, true), "GeneAssembler expose all true");
        Assert(!SMGeneAssemblerLogic.ShouldExposePoolGenepacks(false, true, true, true), "GeneAssembler biotech off");
        Assert(!SMGeneAssemblerLogic.ShouldExposePoolGenepacks(true, false, true, true), "GeneAssembler unpowered only");
        Assert(!SMGeneAssemblerLogic.ShouldExposePoolGenepacks(true, true, false, true), "GeneAssembler EmergencySilent blocked");
        Assert(!SMGeneAssemblerLogic.ShouldExposePoolGenepacks(true, true, true, false), "GeneAssembler no terminal");
        Assert(SMGeneAssemblerLogic.IsAllPacksValid(3, 3), "GeneAssembler all packs valid");
        Assert(!SMGeneAssemblerLogic.IsAllPacksValid(3, 2), "GeneAssembler missing pack");
        Assert(!SMGeneAssemblerLogic.IsAllPacksValid(0, 0), "GeneAssembler empty invalid");

        // 2. VFE Factory / PipeSystem foreign storage recognition
        Assert(SMExternalCompatLogic.IsVfeFactoryOrPipeTypeName("ItemProcessor.Building_ItemProcessor"), "ItemProcessor detected");
        Assert(SMExternalCompatLogic.IsVfeFactoryOrPipeTypeName("VFE.Mechanoids.Building_AutoPlant"), "AutoPlant detected");
        Assert(SMExternalCompatLogic.IsVfeFactoryOrPipeTypeName("VFE_Factory_Assembler"), "VFE_Factory detected");
        Assert(SMExternalCompatLogic.IsVfeFactoryOrPipeTypeName("PipeSystem.CompResourceStorage"), "CompResourceStorage detected");
        Assert(!SMExternalCompatLogic.IsVfeFactoryOrPipeTypeName("TableMachining"), "Vanilla bench not VFE factory");
        Assert(!SMExternalCompatLogic.IsVfeFactoryOrPipeTypeName(null), "Null not VFE factory");
        Assert(SMForeignStorageDetector.IsForeignStorageName("ItemProcessor.Building_ItemProcessor"), "ForeignStorageDetector recognizes ItemProcessor");
        Assert(SMForeignStorageDetector.IsForeignStorageName("MagicStorage.Building_Storage"), "ForeignStorageDetector recognizes MagicStorage");
        Assert(!SMForeignStorageDetector.IsForeignStorageName("SM_ProtoCore"), "ForeignStorageDetector allows SM_ProtoCore by name");

        // 3. VE Vehicle refuel math
        Assert(SMExternalCompatLogic.ComputeVehicleFuelNeeded(20f, 100f, 0.5f, 1f) == 80, "Vehicle fuel needed 20/100 @ 0.5 => 80");
        Assert(SMExternalCompatLogic.ComputeVehicleFuelNeeded(50f, 100f, 0.5f, 1f) == 50, "Vehicle fuel needed 50/100 @ 0.5 => 50");
        Assert(SMExternalCompatLogic.ComputeVehicleFuelNeeded(51f, 100f, 0.5f, 1f) == 0, "Vehicle fuel needed above threshold => 0");
        Assert(SMExternalCompatLogic.ComputeVehicleFuelNeeded(0f, 100f, 0.5f, 2f) == 50, "Vehicle fuelPerUnit=2 => 50");
        Assert(SMExternalCompatLogic.ComputeVehicleFuelNeeded(float.NaN, 100f, 0.5f, 1f) == 0, "Vehicle NaN fail-closed");
        Assert(SMExternalCompatLogic.ComputeVehicleFuelNeeded(10f, float.PositiveInfinity, 0.5f, 1f) == 0, "Vehicle Inf fail-closed");
        Assert(SMExternalCompatLogic.ComputeVehicleFuelNeeded(10f, 0f, 0.5f, 1f) == 0, "Vehicle 0 cap fail-closed");
        Assert(SMExternalCompatLogic.ComputeVehicleFuelNeeded(10f, 100f, 0.5f, 0f) == 0, "Vehicle 0 fuelPerUnit fail-closed");
        Assert(SMExternalCompatLogic.ComputeVehicleFuelNeeded(0f, 1e12f, 0.5f, 0.01f) == int.MaxValue, "Vehicle extreme fuel clamped to int.MaxValue");

        // 4. Vehicle bridge Fail-Closed null guard
        Assert(SMVehicleAndFactoryBridge.TryRefuelNearbyVehicles(null, IntVec3.Invalid, 6f, new object(), 0.5f) == 0, "Vehicle bridge null pool returns 0");

        // 5. Release version metadata parity
        string version = (string)typeof(StorageMechanismMod).GetField("Version").GetRawConstantValue();
        Assert(Version.TryParse(version, out _) && File.ReadAllText("About/About.xml").Contains("<modVersion>"+version+"</modVersion>"), "Expected current project version");
        string root = args.Length > 0 ? args[0] : Environment.CurrentDirectory;
        string aboutXml = File.ReadAllText(Path.Combine(root, "About", "About.xml"));
        Assert(aboutXml.Contains("<modVersion>" + version + "</modVersion>"), "About.xml and loaded assembly agree");

        Console.WriteLine($"S36_TESTS: {passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
