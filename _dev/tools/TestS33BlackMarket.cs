using System;
using System.IO;
using System.Reflection;
using StorageMechanism;

internal static class TestS33BlackMarket
{
    private static int passed;

    private static void Check(bool cond, string msg)
    {
        if (!cond) throw new Exception("ASSERT FAILED: " + msg);
        passed++;
    }

    private static void CheckNear(float actual, float expected, float eps, string msg)
    {
        if (Math.Abs(actual - expected) > eps)
            throw new Exception("ASSERT FAILED: " + msg + " (actual=" + actual + ", expected=" + expected + ")");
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
            TestNightWindow();
            TestHeatAndDecay();
            TestTraceRiskAndCooldown();
            TestAccessAndPricing();
            TestStateLifecycle();
            Console.WriteLine("TEST_S33_PASS (" + passed + " assertions)");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("TEST_S33_FAIL: " + ex.Message);
            return 1;
        }
    }

    private static void TestNightWindow()
    {
        Check(SMBlackMarketLogic.IsNightHour(21), "21:00 is night");
        Check(SMBlackMarketLogic.IsNightHour(23), "23:00 is night");
        Check(SMBlackMarketLogic.IsNightHour(0), "00:00 is night");
        Check(SMBlackMarketLogic.IsNightHour(4), "04:00 is night");
        Check(!SMBlackMarketLogic.IsNightHour(5), "05:00 is daytime");
        Check(!SMBlackMarketLogic.IsNightHour(12), "12:00 is daytime");
        Check(!SMBlackMarketLogic.IsNightHour(20), "20:00 is daytime");
        Check(SMBlackMarketLogic.IsNightHour(-2), "-2 normalizes to 22:00 (night)");
        Check(!SMBlackMarketLogic.IsNightHour(30), "30 normalizes to 06:00 (day)");

        Check(SMBlackMarketLogic.HoursUntilNightOpen(22) == 0, "already open at 22");
        Check(SMBlackMarketLogic.HoursUntilNightOpen(2) == 0, "already open at 2");
        Check(SMBlackMarketLogic.HoursUntilNightOpen(20) == 1, "1h from 20 to 21");
        Check(SMBlackMarketLogic.HoursUntilNightOpen(5) == 16, "16h from 5 to 21");
    }

    private static void TestHeatAndDecay()
    {
        CheckNear(SMBlackMarketLogic.ClampHeat(float.NaN), 0f, 0.001f, "NaN heat clamped to 0");
        CheckNear(SMBlackMarketLogic.ClampHeat(float.PositiveInfinity), 0f, 0.001f, "Inf heat clamped to 0");
        CheckNear(SMBlackMarketLogic.ClampHeat(-10f), 0f, 0.001f, "negative heat clamped to 0");
        CheckNear(SMBlackMarketLogic.ClampHeat(150f), 100f, 0.001f, "over-max heat clamped to 100");

        // Natural decay: 15 heat per 60,000 ticks (1 day)
        CheckNear(SMBlackMarketLogic.ComputeDecayedHeat(60f, 60000), 45f, 0.01f, "1 day decay 60 -> 45");
        CheckNear(SMBlackMarketLogic.ComputeDecayedHeat(60f, 120000), 30f, 0.01f, "2 day decay 60 -> 30");
        CheckNear(SMBlackMarketLogic.ComputeDecayedHeat(10f, 60000), 0f, 0.01f, "decay floors at 0");
        CheckNear(SMBlackMarketLogic.ComputeDecayedHeat(50f, 0), 50f, 0.001f, "0 elapsed ticks no decay");
        CheckNear(SMBlackMarketLogic.ComputeDecayedHeat(50f, -5000), 50f, 0.001f, "negative elapsed ticks no decay");

        CheckNear(SMBlackMarketLogic.AddHeat(90f, 25f), 100f, 0.001f, "AddHeat caps at 100");
        CheckNear(SMBlackMarketLogic.AddHeat(40f, -5f), 40f, 0.001f, "AddHeat ignores negative delta");
        CheckNear(SMBlackMarketLogic.AddHeat(40f, float.NaN), 40f, 0.001f, "AddHeat ignores NaN");

        Check(SMBlackMarketLogic.GetHeatTier(0f) == SMBlackMarketHeatTier.Cold, "0 is Cold");
        Check(SMBlackMarketLogic.GetHeatTier(34.9f) == SMBlackMarketHeatTier.Cold, "34.9 is Cold");
        Check(SMBlackMarketLogic.GetHeatTier(35f) == SMBlackMarketHeatTier.Elevated, "35 is Elevated");
        Check(SMBlackMarketLogic.GetHeatTier(65f) == SMBlackMarketHeatTier.High, "65 is High");
        Check(SMBlackMarketLogic.GetHeatTier(85f) == SMBlackMarketHeatTier.Critical, "85 is Critical");

        CheckNear(SMBlackMarketLogic.ComputeTradeHeatGain(0, true), 0f, 0.001f, "0 silver gives 0 heat");
        CheckNear(SMBlackMarketLogic.ComputeTradeHeatGain(-100, false), 0f, 0.001f, "negative silver gives 0 heat");
        Check(SMBlackMarketLogic.ComputeTradeHeatGain(1600, true) > SMBlackMarketLogic.ComputeTradeHeatGain(1600, false), "buy gains more heat than sell");
        CheckNear(SMBlackMarketLogic.ComputeTradeHeatGain(1000000, true), 35f, 0.001f, "huge trade heat capped at 35");
    }

    private static void TestTraceRiskAndCooldown()
    {
        CheckNear(SMBlackMarketLogic.ComputeTraceChance(0f), 0f, 0.001f, "0 heat => 0% trace");
        CheckNear(SMBlackMarketLogic.ComputeTraceChance(34f), 0f, 0.001f, "34 heat => 0% trace");
        CheckNear(SMBlackMarketLogic.ComputeTraceChance(35f), 0.10f, 0.001f, "35 heat => 10% trace");
        CheckNear(SMBlackMarketLogic.ComputeTraceChance(65f), 0.30f, 0.001f, "65 heat => 30% trace");
        CheckNear(SMBlackMarketLogic.ComputeTraceChance(85f), 0.65f, 0.001f, "85 heat => 65% trace");
        CheckNear(SMBlackMarketLogic.ComputeTraceChance(100f), 1.00f, 0.001f, "100 heat => 100% trace");

        Check(!SMBlackMarketLogic.ShouldTriggerTrace(30f, 100000, -1, 0.0), "Cold heat never triggers");
        Check(SMBlackMarketLogic.ShouldTriggerTrace(50f, 100000, -1, 0.05), "Elevated triggers on low roll");
        Check(!SMBlackMarketLogic.ShouldTriggerTrace(50f, 100000, -1, 0.90), "Elevated does not trigger on high roll");
        Check(SMBlackMarketLogic.ShouldTriggerTrace(100f, 100000, -1, 0.9999), "100 heat guarantees trigger");
        Check(!SMBlackMarketLogic.ShouldTriggerTrace(100f, 100000, 50000, 0.0), "trace cooldown blocks spam");
        Check(SMBlackMarketLogic.ShouldTriggerTrace(100f, 110000, 50000, 0.0), "after 60000 ticks cooldown expires");
        Check(!SMBlackMarketLogic.ShouldTriggerTrace(100f, 100000, -1, double.NaN), "NaN roll fails closed");
        Check(!SMBlackMarketLogic.ShouldTriggerTrace(100f, 100000, -1, 1.0), "roll == 1.0 fails closed");

        CheckNear(SMBlackMarketLogic.ComputePostTraceHeat(80f), 45f, 0.001f, "post-trace relief -35");
        CheckNear(SMBlackMarketLogic.ComputePostTraceHeat(20f), 0f, 0.001f, "post-trace floors at 0");
        CheckNear(SMBlackMarketLogic.ComputeTraceRaidScale(90f), 1.20f, 0.001f, "critical raid scale 1.2");
    }

    private static void TestAccessAndPricing()
    {
        var c1 = SMBlackMarketLogic.EvaluateAccess(false, true, false, 22, 1000, 0, 0, false);
        Check(!c1.Allowed && c1.Reason == SMBlackMarketDenyReason.NotResearched, "blocks without Tier 2 research");

        var c2 = SMBlackMarketLogic.EvaluateAccess(true, false, false, 22, 1000, 0, 0, false);
        Check(!c2.Allowed && c2.Reason == SMBlackMarketDenyReason.NoActiveCore, "blocks without active core");

        var c3 = SMBlackMarketLogic.EvaluateAccess(true, true, true, 22, 1000, 0, 0, false);
        Check(!c3.Allowed && c3.Reason == SMBlackMarketDenyReason.EmergencySilent, "blocks in Emergency Silent");

        var c4 = SMBlackMarketLogic.EvaluateAccess(true, true, false, 14, 1000, 0, 0, false);
        Check(!c4.Allowed && c4.Reason == SMBlackMarketDenyReason.DaytimeClosed && c4.HoursUntilOpen == 7, "blocks daytime with 7h wait");

        var c5 = SMBlackMarketLogic.EvaluateAccess(true, true, false, 22, 1000, 26000, 0, false);
        Check(!c5.Allowed && c5.Reason == SMBlackMarketDenyReason.OnCooldown && c5.WaitTicks == 25000, "blocks call on cooldown");

        var c6 = SMBlackMarketLogic.EvaluateAccess(true, true, false, 22, 1000, 0, 0, true);
        Check(!c6.Allowed && c6.Reason == SMBlackMarketDenyReason.NoActiveSession, "blocks trade without session");

        var c7 = SMBlackMarketLogic.EvaluateAccess(true, true, false, 22, 1000, 0, 21000, true);
        Check(c7.Allowed && c7.Reason == SMBlackMarketDenyReason.None, "allows trade during active night session");

        Check(SMBlackMarketLogic.ComputeBuyUnitPrice(100f, 1.35f) == 135, "buy price 100 * 1.35 = 135");
        Check(SMBlackMarketLogic.ComputeBuyUnitPrice(float.NaN) == 10, "NaN buy price safe default");
        Check(SMBlackMarketLogic.ComputeSellUnitPrice(100f, 0.65f) == 65, "sell price 100 * 0.65 = 65");
        Check(SMBlackMarketLogic.ComputeSellUnitPrice(0f) == 0, "0 mv sell price = 0");
        Check(SMBlackMarketLogic.ComputeMaxAffordable(500, 135, 10) == 3, "500 / 135 = 3");
        Check(SMBlackMarketLogic.ComputeMaxAffordable(5000, 135, 10) == 10, "capped by stock");
        Check(SMBlackMarketLogic.ComputeRequiredSlots(0, 75) == 0, "0 qty => 0 slots");
        Check(SMBlackMarketLogic.ComputeRequiredSlots(75, 75) == 1, "75/75 => 1 slot");
        Check(SMBlackMarketLogic.ComputeRequiredSlots(76, 75) == 2, "76/75 => 2 slots");
        Check(SMBlackMarketLogic.ComputeRequiredSlots(3, 1) == 3, "3 unique => 3 slots");
        Check(SMBlackMarketLogic.ComputeRequiredSlots(int.MaxValue, 500) == 4294968, "large qty does not overflow int");

        Check(SMBlackMarketLogic.ComputeSessionDurationTicks(21) == 20000, "21:00 gets full 8h session");
        Check(SMBlackMarketLogic.ComputeSessionDurationTicks(3) == 5000, "03:00 clamps to 2h until 05:00 dawn");
        Check(SMBlackMarketLogic.ComputeSessionDurationTicks(4) == 2500, "04:00 clamps to 1h until 05:00 dawn");
        Check(SMBlackMarketLogic.ComputeSessionDurationTicks(12) == 0, "12:00 daytime gets 0 session duration");
    }

    private static void TestStateLifecycle()
    {
        SMBlackMarketState st = new SMBlackMarketState();
        st.SyncDecay(10000);
        CheckNear(st.Heat, 0f, 0.001f, "initial heat 0");
        Check(!st.IsSessionActiveAt(10000), "no initial session");

        // Test reverse tick / time jump safety
        st.SyncDecay(5000);
        CheckNear(st.Heat, 0f, 0.001f, "reverse tick safe");
        st.SyncDecay(70000);
        CheckNear(st.Heat, 0f, 0.001f, "0 heat stays 0 after decay");
        Check(st.CooldownTicksRemaining(70000) == 0, "initial cooldown 0");
    }
}
