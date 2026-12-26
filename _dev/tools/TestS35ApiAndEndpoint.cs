using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using StorageMechanism;
using Verse;

internal static class TestS35ApiAndEndpoint
{
    private static int passed;
    private static int failed;

    private static void Assert(bool cond, string name)
    {
        if (cond) { passed++; }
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
            string p3 = Path.Combine(managed, "RimWorldWin64_Data", "Managed", name);
            if (File.Exists(p3)) return Assembly.LoadFrom(p3);
            return null;
        };
        return RunAll(args);
    }

    private static int RunAll(string[] args)
    {
        // 1. Version & Compatibility
        Assert(StorageMechanismAPI.ApiVersionMajor == 1, "ApiVersionMajor == 1");
        Assert(StorageMechanismAPI.ApiVersionMinor == 0, "ApiVersionMinor == 0");
        Assert(StorageMechanismAPI.ApiVersionPatch == 0, "ApiVersionPatch == 0");
        Assert(StorageMechanismAPI.ApiVersionString == "1.0.0", "ApiVersionString == 1.0.0");
        Assert(StorageMechanismAPI.ApiVersion == new Version(1, 0, 0), "ApiVersion == 1.0.0");
        Assert(StorageMechanismAPI.IsCompatible(1, 0), "IsCompatible(1,0)");
        Assert(!StorageMechanismAPI.IsCompatible(1, 1), "IsCompatible(1,1) false");
        Assert(!StorageMechanismAPI.IsCompatible(1, -1), "IsCompatible(1,-1) false");
        Assert(!StorageMechanismAPI.IsCompatible(2, 0), "IsCompatible(2,0) false");
        Assert(!StorageMechanismAPI.IsCompatible(0, 0), "IsCompatible(0,0) false");

        // 2. Fail-Closed API queries on null map/args
        Assert(!StorageMechanismAPI.HasActivePool(null), "HasActivePool(null) false");
        Assert(StorageMechanismAPI.GetReadinessMode(null) == SMReadinessMode.EmergencySilent, "GetReadinessMode(null) EmergencySilent");
        Assert(!StorageMechanismAPI.AllowsAutoWithdraw(null), "AllowsAutoWithdraw(null) false");

        SMPoolCapacitySnapshot cap = StorageMechanismAPI.GetCapacity(null);
        Assert(!cap.Valid, "GetCapacity(null) Valid false");
        Assert(cap.FreeSlots == 0L, "GetCapacity(null) FreeSlots 0");
        Assert(cap.ReadinessMode == SMReadinessMode.EmergencySilent, "GetCapacity(null) Readiness EmergencySilent");

        Assert(StorageMechanismAPI.GetTotalCount(null, null) == 0L, "GetTotalCount(null,null) 0");
        Assert(StorageMechanismAPI.GetAvailableCount(null, null) == 0L, "GetAvailableCount(null,null) 0");
        SMItemCountSnapshot itemSnap = StorageMechanismAPI.QueryItem(null, null);
        Assert(!itemSnap.Valid && itemSnap.TotalCount == 0L && itemSnap.AvailableCount == 0L, "QueryItem(null,null) invalid/0");
        Assert(StorageMechanismAPI.GetAcceptableCount(null, null) == 0, "GetAcceptableCount(null,null) 0");
        Assert(!StorageMechanismAPI.CanAcceptAny(null, null), "CanAcceptAny(null,null) false");

        List<Thing> stacks = new List<Thing>();
        Assert(StorageMechanismAPI.CollectMatchingStacks(null, null, stacks) == 0, "CollectMatchingStacks(null,null) 0");
        Assert(StorageMechanismAPI.CollectMatchingStacks(null, null, null) == 0, "CollectMatchingStacks null list 0");

        // 3. Fail-Closed D0 deposit / reserve / withdraw on null/invalid args
        SMDepositResult d1 = StorageMechanismAPI.TryDepositSpawned(null, null, 10);
        Assert(!d1.Succeeded && d1.FailReason == "InvalidArgs", "TryDepositSpawned null InvalidArgs");
        SMDepositResult d2 = StorageMechanismAPI.TryDepositFromContainer(null, null, null, 10);
        Assert(!d2.Succeeded && d2.FailReason == "InvalidArgs", "TryDepositFromContainer null InvalidArgs");

        Assert(!StorageMechanismAPI.TryReserve(null, null, 10, out SMReservationHandle h), "TryReserve null false");
        Assert(!h.IsValid, "default SMReservationHandle invalid");
        Assert(!StorageMechanismAPI.IsReservationActive(h), "IsReservationActive(default) false");
        StorageMechanismAPI.ReleaseReservation(h); // should not throw

        SMWithdrawalResult w1 = StorageMechanismAPI.TryWithdrawStackToContainer(h, 5, null);
        Assert(!w1.Succeeded && w1.FailReason == "InvalidArgs", "TryWithdrawStackToContainer invalid InvalidArgs");
        SMWithdrawalResult w2 = StorageMechanismAPI.TryWithdrawToContainer(null, null, 5, null);
        Assert(!w2.Succeeded && w2.FailReason == "InvalidArgs", "TryWithdrawToContainer null InvalidArgs");
        SMWithdrawalResult w3 = StorageMechanismAPI.TryWithdrawToSafeGround(null, null, 5, IntVec3.Invalid);
        Assert(!w3.Succeeded && w3.FailReason == "InvalidArgs", "TryWithdrawToSafeGround null InvalidArgs");
        SMWithdrawalResult w4 = StorageMechanismAPI.TryWithdrawToSafeGround(null, null, 5, new IntVec3(1, 0, 1), leaseTicks: -10);
        Assert(!w4.Succeeded && w4.FailReason == "InvalidArgs", "TryWithdrawToSafeGround negative lease InvalidArgs");

        // 4. Fail-Closed Cross-Map & Audit queries
        Assert(!StorageMechanismAPI.IsCrossMapGridLinked(null, out SMGridOfflineReason offReason), "IsCrossMapGridLinked(null) false");
        Assert(offReason == SMGridOfflineReason.MapUnloaded, "IsCrossMapGridLinked(null) MapUnloaded");

        List<SMAuditEntry> audits = new List<SMAuditEntry>();
        Assert(StorageMechanismAPI.GetRecentAuditEntries(null, audits, 50) == 0, "GetRecentAuditEntries(null) 0");
        Assert(StorageMechanismAPI.GetRecentAuditEntries(null, null, 50) == 0, "GetRecentAuditEntries null list 0");

        // 5. Event isolation (defensive copy & exception safety)
        int goodCalls = 0;
        SMAuditEntry captured = null;
        MethodInfo notify = typeof(StorageMechanismAPI).GetMethod("NotifyAuditRecorded", BindingFlags.NonPublic | BindingFlags.Static);
        Action<Map, SMAuditEntry> badHandler = (m, e) => { e.count = -999; throw new InvalidOperationException("boom"); };
        Action<Map, SMAuditEntry> reentrantHandler = (m, e) =>
        {
            goodCalls++;
            captured = e;
            // Attempt reentrant dispatch — must be suppressed by isDispatchingAudit guard.
            if (goodCalls == 1 && notify != null)
            {
                notify.Invoke(null, new object[] { null, 99999, SMAuditKind.Deposit, "Steel", 1, "reenter" });
            }
        };
        StorageMechanismAPI.OnPoolAuditRecorded += badHandler;
        StorageMechanismAPI.OnPoolAuditRecorded += reentrantHandler;
        try
        {
            Assert(notify != null, "NotifyAuditRecorded exists");
            if (notify != null)
            {
                notify.Invoke(null, new object[] { null, 12345, SMAuditKind.EndpointSupply, "Chemfuel", 25, "Gen" });
            }
            Assert(goodCalls == 1, "Good subscriber invoked once & reentrancy suppressed despite prior throwing subscriber");
            Assert(captured != null && captured.tick == 12345 && captured.kind == SMAuditKind.EndpointSupply && captured.itemDefName == "Chemfuel" && captured.count == 25, "Good subscriber got clean defensive copy");
        }
        finally
        {
            StorageMechanismAPI.OnPoolAuditRecorded -= badHandler;
            StorageMechanismAPI.OnPoolAuditRecorded -= reentrantHandler;
        }

        // 6. SMStorageApiLogic clamping & rules
        Assert(SMStorageApiLogic.ClampIntervalTicks(1) == SMStorageApiLogic.MinEndpointIntervalTicks, "ClampIntervalTicks min");
        Assert(SMStorageApiLogic.ClampIntervalTicks(99999) == SMStorageApiLogic.MaxEndpointIntervalTicks, "ClampIntervalTicks max");
        Assert(SMStorageApiLogic.ClampIntervalTicks(250) == 250, "ClampIntervalTicks mid");
        Assert(SMStorageApiLogic.ClampIntakeRadius(-5) == 0, "ClampIntakeRadius min");
        Assert(SMStorageApiLogic.ClampIntakeRadius(99) == SMStorageApiLogic.MaxEndpointIntakeRadius, "ClampIntakeRadius max");
        Assert(Math.Abs(SMStorageApiLogic.ClampRefuelThreshold(float.NaN) - 0.5f) < 0.0001f, "ClampRefuelThreshold NaN");
        Assert(Math.Abs(SMStorageApiLogic.ClampRefuelThreshold(float.PositiveInfinity) - 0.5f) < 0.0001f, "ClampRefuelThreshold Inf");
        Assert(Math.Abs(SMStorageApiLogic.ClampRefuelThreshold(0.01f) - 0.05f) < 0.0001f, "ClampRefuelThreshold min");
        Assert(Math.Abs(SMStorageApiLogic.ClampRefuelThreshold(2.0f) - 0.95f) < 0.0001f, "ClampRefuelThreshold max");
        Assert(SMStorageApiLogic.ClampAuditQueryCount(-10) == 0, "ClampAuditQueryCount negative");
        Assert(SMStorageApiLogic.ClampAuditQueryCount(9999) == SMAuditLog.MaxEntries, "ClampAuditQueryCount max");

        // Auto-refuel logic
        Assert(SMStorageApiLogic.ShouldEndpointAutoRefuel(true, true, true, SMReadinessMode.Normal, 10f, 50f, 0.5f), "Refuel normal below threshold");
        Assert(!SMStorageApiLogic.ShouldEndpointAutoRefuel(true, true, true, SMReadinessMode.Normal, 40f, 50f, 0.5f), "Refuel normal above threshold");
        Assert(!SMStorageApiLogic.ShouldEndpointAutoRefuel(true, true, true, SMReadinessMode.EmergencySilent, 10f, 50f, 0.5f), "Refuel blocked in EmergencySilent");
        Assert(SMStorageApiLogic.ShouldEndpointAutoRefuel(true, true, false, SMReadinessMode.EmergencySilent, 10f, 50f, 0.5f), "Refuel allowed when respectReadiness=false");
        Assert(!SMStorageApiLogic.ShouldEndpointAutoRefuel(true, true, true, SMReadinessMode.Normal, float.NaN, 50f, 0.5f), "Refuel NaN fail-closed");
        Assert(!SMStorageApiLogic.ShouldEndpointAutoRefuel(true, true, true, SMReadinessMode.Normal, 10f, 0f, 0.5f), "Refuel 0 capacity fail-closed");

        // Ground intake readiness logic
        Assert(SMStorageApiLogic.AllowsEndpointGroundIntake(true, true, true, SMReadinessMode.Normal, 0), "Intake contact Normal");
        Assert(SMStorageApiLogic.AllowsEndpointGroundIntake(true, true, true, SMReadinessMode.Normal, 2), "Intake range Normal");
        Assert(SMStorageApiLogic.AllowsEndpointGroundIntake(true, true, true, SMReadinessMode.CombatDefense, 0), "Intake contact CombatDefense");
        Assert(!SMStorageApiLogic.AllowsEndpointGroundIntake(true, true, true, SMReadinessMode.CombatDefense, 2), "Intake range blocked CombatDefense");
        Assert(!SMStorageApiLogic.AllowsEndpointGroundIntake(true, true, true, SMReadinessMode.EmergencySilent, 0), "Intake contact blocked EmergencySilent");
        Assert(SMStorageApiLogic.AllowsEndpointGroundIntake(true, true, false, SMReadinessMode.EmergencySilent, 2), "Intake bypass readiness when disabled");

        // 7. CompProperties_SMStorageEndpoint & SMTerminalResolver
        CompProperties_SMStorageEndpoint props = new CompProperties_SMStorageEndpoint();
        Assert(props.compClass == typeof(CompSMStorageEndpoint), "CompProperties compClass bound");
        Assert(props.enableTerminal && !props.enableAutoRefuel && !props.enableGroundIntake, "CompProperties defaults");
        Assert(props.requirePower && !props.failClosedIfNoPowerComp && props.showOpenVaultGizmo && props.respectReadinessMode, "CompProperties safety defaults");
        Assert(SMTerminalResolver.Resolve(null) == null, "SMTerminalResolver.Resolve(null) null");

        // 8. ExampleAddon mod package structure
        string root = args.Length > 0 ? args[0] : Environment.CurrentDirectory;
        string addonRoot = Path.Combine(root, "StorageMechanism_ExampleAddon");
        string aboutPath = Path.Combine(addonRoot, "About", "About.xml");
        string patchPath = Path.Combine(addonRoot, "Patches", "Example_OneLineEndpoint.xml");
        string readmePath = Path.Combine(addonRoot, "README.md");
        Assert(File.Exists(aboutPath), "ExampleAddon About.xml exists");
        Assert(File.Exists(patchPath), "ExampleAddon Patch XML exists");
        Assert(File.Exists(readmePath), "ExampleAddon README.md exists");

        string aboutXml = File.ReadAllText(aboutPath);
        Assert(aboutXml.Contains("<packageId>local.storagemechanism.exampleaddon</packageId>"), "Addon packageId");
        Assert(aboutXml.Contains("<packageId>local.storagemechanism</packageId>"), "Addon depends on local.storagemechanism");

        string patchXml = File.ReadAllText(patchPath);
        Assert(patchXml.Contains("StorageMechanism.CompProperties_SMStorageEndpoint"), "Addon patch uses CompProperties_SMStorageEndpoint");

        Console.WriteLine($"S35_TESTS: {passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
