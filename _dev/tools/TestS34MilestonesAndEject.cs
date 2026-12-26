using System;
using System.IO;
using System.Reflection;
using StorageMechanism;

internal static class TestS34MilestonesAndEject
{
    private static int passed;

    private static void Check(bool cond, string msg)
    {
        if (!cond) throw new Exception("ASSERT FAILED: " + msg);
        passed++;
    }

    public static int Main()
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
        return RunAll();
    }

    private static int RunAll()
    {
        try
        {
            TestMilestonesAndUnlocks();
            TestThemesAndLedClamping();
            TestBatchEjectMath();
            TestProgressState();
            Console.WriteLine("TEST_S34_PASS (" + passed + " assertions)");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("TEST_S34_FAIL: " + ex.Message);
            return 1;
        }
    }

    private static void TestMilestonesAndUnlocks()
    {
        SMMilestoneStats empty = default(SMMilestoneStats);
        int mask0 = SMMilestoneLogic.EvaluateUnlockedMask(0, empty, out int newly0);
        Check(mask0 == 0 && newly0 == 0, "empty stats unlock nothing");
        Check(SMMilestoneLogic.CountUnlocked(mask0) == 0, "0 unlocked");

        SMMilestoneStats s1 = new SMMilestoneStats { TotalThroughput = 500, PeakSlotCapacity = 4096 };
        int mask1 = SMMilestoneLogic.EvaluateUnlockedMask(mask0, s1, out int newly1);
        Check(SMMilestoneLogic.IsBitUnlocked(mask1, SMMilestoneId.FirstVault), "FirstVault unlocked at 500");
        Check(SMMilestoneLogic.IsBitUnlocked(mask1, SMMilestoneId.MegaCapacity), "MegaCapacity unlocked at 4096");
        Check(!SMMilestoneLogic.IsBitUnlocked(mask1, SMMilestoneId.IndustrialLogistics), "Logistics still locked");
        Check(SMMilestoneLogic.CountUnlocked(newly1) == 2, "2 newly unlocked");

        // Re-evaluating with same stats reports 0 newly unlocked
        int mask1b = SMMilestoneLogic.EvaluateUnlockedMask(mask1, s1, out int newly1b);
        Check(mask1b == mask1 && newly1b == 0, "idempotent unlock evaluation");

        SMMilestoneStats all = new SMMilestoneStats
        {
            TotalThroughput = 20000,
            PeakSlotCapacity = 65536,
            ChipInterventions = 12,
            MechSwaps = 4,
            CrossMapTransfers = 6,
            BlackMarketTrades = 5
        };
        int maskAll = SMMilestoneLogic.EvaluateUnlockedMask(mask1, all, out int newlyAll);
        Check(SMMilestoneLogic.CountUnlocked(maskAll) == SMMilestoneLogic.MilestoneCount, "all 8 milestones unlocked");
        Check(SMMilestoneLogic.CountUnlocked(newlyAll) == 6, "6 newly unlocked");

        Check(SMMilestoneLogic.SaturatingAdd(long.MaxValue - 5, 100) == long.MaxValue, "saturating add prevents overflow");
        Check(SMMilestoneLogic.SaturatingAdd(10, -50) == 10, "saturating add ignores negative delta");
    }

    private static void TestThemesAndLedClamping()
    {
        Check(SMMilestoneLogic.IsThemeUnlocked(SMVisualThemeId.DefaultCyan, 0), "DefaultCyan always unlocked");
        Check(!SMMilestoneLogic.IsThemeUnlocked(SMVisualThemeId.EmeraldMatrix, 0), "EmeraldMatrix locked initially");
        Check(!SMMilestoneLogic.IsThemeUnlocked((SMVisualThemeId)(-1), (1 << 8) - 1), "invalid negative theme rejected");
        Check(!SMMilestoneLogic.IsThemeUnlocked((SMVisualThemeId)99, (1 << 8) - 1), "invalid overflow theme rejected");
        int mask = 1 << (int)SMMilestoneId.FirstVault;
        Check(SMMilestoneLogic.IsThemeUnlocked(SMVisualThemeId.EmeraldMatrix, mask), "EmeraldMatrix unlocked by FirstVault");
        int chipMask = 1 << (int)SMMilestoneId.ChipGuardian;
        Check(SMMilestoneLogic.IsThemeUnlocked(SMVisualThemeId.EmeraldMatrix, chipMask), "EmeraldMatrix also unlocked by ChipGuardian");
        Check(!SMMilestoneLogic.IsThemeUnlocked(SMVisualThemeId.SolarPlatinum, mask), "SolarPlatinum still locked");

        Check(SMMilestoneLogic.ClampTheme(-1) == SMVisualThemeId.DefaultCyan, "negative theme clamped");
        Check(SMMilestoneLogic.ClampTheme(99) == SMVisualThemeId.DefaultCyan, "overflow theme clamped");
        Check(SMMilestoneLogic.ClampChannel(float.NaN) == 0.5f, "NaN channel safe");
        Check(SMMilestoneLogic.ClampChannel(-2f) == 0f, "negative channel clamped to 0");
        Check(SMMilestoneLogic.ClampChannel(3f) == 1f, "over-1 channel clamped to 1");
    }

    private static void TestBatchEjectMath()
    {
        Check(SMMilestoneLogic.ClampBatchStacks(0) == 1, "min batch stacks 1");
        Check(SMMilestoneLogic.ClampBatchStacks(500) == 50, "max batch stacks 50");
        Check(SMMilestoneLogic.ClampLeaseTicks(1) == 600, "min lease 10s = 600 ticks");
        Check(SMMilestoneLogic.ClampLeaseTicks(60) == 3600, "60s = 3600 ticks");
        Check(SMMilestoneLogic.ClampLeaseTicks(9999) == 36000, "max lease 600s = 36000 ticks");

        Check(SMMilestoneLogic.ComputeEjectCount(75, 0) == 75, "0 budget => full available");
        Check(SMMilestoneLogic.ComputeEjectCount(75, 30) == 30, "capped by remaining budget");
        Check(SMMilestoneLogic.ComputeEjectCount(20, 30) == 20, "capped by available");
        Check(SMMilestoneLogic.ComputeEjectCount(0, 30) == 0, "0 available => 0");
    }

    private static void TestProgressState()
    {
        SMMilestoneProgressState st = new SMMilestoneProgressState();
        Check(!st.TrySetTheme(SMVisualThemeId.ForgeCrimson), "cannot equip locked theme");
        Check(!st.TrySetTheme((SMVisualThemeId)99), "cannot equip invalid enum theme");
        Check(st.TrySetTheme(SMVisualThemeId.DefaultCyan), "can equip default theme");

        // Non-swap mech audits, out-> cross-map, and session_open black market must not increment milestones
        st.RecordAuditSignal(SMAuditKind.MechModBay, 1, 128, "dock:Mech1");
        st.RecordAuditSignal(SMAuditKind.MechModBay, 1, 128, "queue:#1");
        st.RecordAuditSignal(SMAuditKind.MechModBay, 0, 128, "cancel:#1");
        Check(st.GetStats().MechSwaps == 0, "dock/queue/cancel do not count as mech swaps");

        st.RecordAuditSignal(SMAuditKind.CrossMapTransfer, 10, 128, "out->Colony2");
        Check(st.GetStats().CrossMapTransfers == 0, "out-> does not double-count transfer");
        st.RecordAuditSignal(SMAuditKind.CrossMapTransfer, 10, 128, "in<-Colony1");
        Check(st.GetStats().CrossMapTransfers == 1, "in<- counts once per transfer");

        st.RecordAuditSignal(SMAuditKind.BlackMarketTrade, 8, 128, "session_open");
        Check(st.GetStats().BlackMarketTrades == 0, "session_open does not count as trade");
        st.RecordAuditSignal(SMAuditKind.BlackMarketTrade, 2, 128, "buy:500Ag");
        Check(st.GetStats().BlackMarketTrades == 1, "buy: counts as trade");

        int n1 = st.RecordAuditSignal(SMAuditKind.MechModBay, 1, 128, "swap:M1<-Gun");
        Check(n1 == 0, "1 mech swap not enough");
        st.RecordAuditSignal(SMAuditKind.MechModBay, 1, 128, "swap:M2<-Gun");
        int n3 = st.RecordAuditSignal(SMAuditKind.MechModBay, 1, 128, "swap:M3<-Gun");
        Check(SMMilestoneLogic.IsBitUnlocked(n3, SMMilestoneId.MechArtificer), "3rd mech swap unlocks MechArtificer");
        Check(st.TrySetTheme(SMVisualThemeId.ForgeCrimson), "can now equip ForgeCrimson");
        Check(st.ActiveTheme == SMVisualThemeId.ForgeCrimson, "active theme updated");

        SMBatchEjectFilter defaultFilter = default(SMBatchEjectFilter);
        Check(!defaultFilter.IncludeUniqueItems, "default SMBatchEjectFilter is fail-closed for unique items");

        st.DebugUnlockAll();
        Check(SMMilestoneLogic.CountUnlocked(st.UnlockedMask) == SMMilestoneLogic.MilestoneCount, "DebugUnlockAll unlocks all 8");
    }
}
