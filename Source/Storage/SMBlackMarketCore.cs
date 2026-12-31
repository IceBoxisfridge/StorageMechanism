using System;

namespace StorageMechanism
{
    public enum SMBlackMarketHeatTier
    {
        Cold = 0,
        Elevated = 1,
        High = 2,
        Critical = 3
    }

    public enum SMBlackMarketDenyReason
    {
        None = 0,
        NotResearched = 1,
        NoActiveCore = 2,
        EmergencySilent = 3,
        DaytimeClosed = 4,
        OnCooldown = 5,
        NoActiveSession = 6,
        InvalidOffer = 7,
        InsufficientSilver = 8,
        InsufficientPoolSpace = 9,
        InsufficientItemStock = 10
    }

    public struct SMBlackMarketAccessCheck
    {
        public bool Allowed;
        public SMBlackMarketDenyReason Reason;
        public int WaitTicks;
        public int HoursUntilOpen;
    }

    public struct SMBlackMarketTradeResult
    {
        public bool Success;
        public SMBlackMarketDenyReason DenyReason;
        public int ItemCountMoved;
        public long SilverMoved;
        public float HeatAdded;
        public float NewHeat;
        public bool TraceTriggered;
        public bool RaidSpawned;
    }

    // Pure, RimWorld-independent math & state-transition rules for S33 Night Black Market Radio.
    // Directly unit-tested in headless TestD0Ledger without requiring RimWorld runtime.
    public static class SMBlackMarketLogic
    {
        public const int TicksPerHour = 2500;
        public const int TicksPerDay = 60000;

        // Random black market open cycle: 3 to 7 in-game days between sessions.
        public const int MinCooldownDays = 3;
        public const int MaxCooldownDays = 7;
        public const int MinCooldownTicks = MinCooldownDays * TicksPerDay;
        public const int MaxCooldownTicks = MaxCooldownDays * TicksPerDay;

        // Open nightly legacy constants kept for helper compatibility.
        public const int NightStartHour = 21;
        public const int NightEndHour = 5;

        // Default minimum cooldown between black market openings (3 in-game days).
        public const int CallCooldownTicks = MinCooldownTicks;
        // Duration an opened black market window stays open (24 in-game hours = 1 day).
        public const int OpenWindowDurationTicks = TicksPerDay;
        public const int SessionDurationTicks = OpenWindowDurationTicks;
        // Minimum spacing between trace enforcement incidents (1 in-game day).
        public const int TracePenaltyCooldownTicks = 60000;
        // Minimum radio blackout cooldown imposed after a trace enforcement event.
        public const int TraceLockoutTicks = MinCooldownTicks;

        public const float MinHeat = 0f;
        public const float MaxHeat = 100f;
        public const float HeatDecayPerDay = 15f;
        public const float CallBaseHeat = 6f;
        public const float TraceReliefHeat = 35f;

        public const float ElevatedHeatThreshold = 35f;
        public const float HighHeatThreshold = 65f;
        public const float CriticalHeatThreshold = 85f;

        public const float DefaultBuyMarkup = 1.35f;
        public const float DefaultSellRate = 0.65f;

        public static int NormalizeHour(int hour)
        {
            int h = hour % 24;
            return h < 0 ? h + 24 : h;
        }

        public static bool IsNightHour(int hour)
        {
            int h = NormalizeHour(hour);
            return h >= NightStartHour || h < NightEndHour;
        }

        public static int HoursUntilNightOpen(int hour)
        {
            int h = NormalizeHour(hour);
            if (IsNightHour(h)) return 0;
            return NightStartHour - h;
        }

        public static int RollCooldownTicks(double unitRoll01)
        {
            double r = (double.IsNaN(unitRoll01) || double.IsInfinity(unitRoll01)) ? 0.5 : unitRoll01;
            if (r < 0.0) r = 0.0;
            if (r > 1.0) r = 1.0;
            return MinCooldownTicks + (int)Math.Round(r * (MaxCooldownTicks - MinCooldownTicks));
        }

        public static int ClampCooldownTicks(int ticks)
        {
            if (ticks < MinCooldownTicks) return MinCooldownTicks;
            if (ticks > MaxCooldownTicks) return MaxCooldownTicks;
            return ticks;
        }

        // Clamps broadcast session duration (now fixed 24h open window on 3-7 day random schedule).
        public static int ComputeSessionDurationTicks(int localHour)
        {
            return OpenWindowDurationTicks;
        }

        public static float ClampHeat(float heat)
        {
            if (float.IsNaN(heat) || float.IsInfinity(heat)) return 0f;
            if (heat < MinHeat) return MinHeat;
            if (heat > MaxHeat) return MaxHeat;
            return heat;
        }

        public static float ComputeDecayedHeat(float currentHeat, int elapsedTicks)
        {
            float clamped = ClampHeat(currentHeat);
            if (clamped <= 0f || elapsedTicks <= 0) return clamped;
            double decay = ((double)elapsedTicks / TicksPerDay) * HeatDecayPerDay;
            double next = clamped - decay;
            if (next <= 0.0) return 0f;
            return ClampHeat((float)next);
        }

        public static float AddHeat(float currentHeat, float delta)
        {
            float clamped = ClampHeat(currentHeat);
            if (float.IsNaN(delta) || float.IsInfinity(delta) || delta <= 0f) return clamped;
            return ClampHeat(clamped + delta);
        }

        public static SMBlackMarketHeatTier GetHeatTier(float heat)
        {
            float h = ClampHeat(heat);
            if (h >= CriticalHeatThreshold) return SMBlackMarketHeatTier.Critical;
            if (h >= HighHeatThreshold) return SMBlackMarketHeatTier.High;
            if (h >= ElevatedHeatThreshold) return SMBlackMarketHeatTier.Elevated;
            return SMBlackMarketHeatTier.Cold;
        }

        public static float ComputeTradeHeatGain(long silverVolume, bool isBuy)
        {
            if (silverVolume <= 0L) return 0f;
            double baseGain = isBuy ? 4.0 : 3.0;
            double scaled = baseGain + (silverVolume / 160.0);
            if (scaled < 3.0) scaled = 3.0;
            if (scaled > 35.0) scaled = 35.0;
            return (float)scaled;
        }

        public static float ComputeTraceChance(float heat)
        {
            float h = ClampHeat(heat);
            if (h < ElevatedHeatThreshold) return 0f;
            if (h < HighHeatThreshold)
            {
                float t = (h - ElevatedHeatThreshold) / (HighHeatThreshold - ElevatedHeatThreshold);
                return 0.10f + t * 0.20f; // 10% -> 30%
            }
            if (h < CriticalHeatThreshold)
            {
                float t = (h - HighHeatThreshold) / (CriticalHeatThreshold - HighHeatThreshold);
                return 0.30f + t * 0.35f; // 30% -> 65%
            }
            if (h >= MaxHeat) return 1f;
            float tc = (h - CriticalHeatThreshold) / (MaxHeat - CriticalHeatThreshold);
            return 0.65f + tc * 0.35f; // 65% -> 100%
        }

        public static bool ShouldTriggerTrace(float heat, int nowTick, int lastTraceTick, double roll01)
        {
            if (double.IsNaN(roll01) || double.IsInfinity(roll01) || roll01 < 0.0 || roll01 >= 1.0)
            {
                return false;
            }
            if (lastTraceTick >= 0 && nowTick >= lastTraceTick && (nowTick - lastTraceTick) < TracePenaltyCooldownTicks)
            {
                return false;
            }
            float chance = ComputeTraceChance(heat);
            if (chance <= 0f) return false;
            if (chance >= 1f) return true;
            return roll01 < chance;
        }

        public static float ComputePostTraceHeat(float heat)
        {
            return ClampHeat(ClampHeat(heat) - TraceReliefHeat);
        }

        public static float ComputeTraceRaidScale(float heat)
        {
            float h = ClampHeat(heat);
            if (h >= CriticalHeatThreshold) return 1.20f;
            if (h >= HighHeatThreshold) return 1.00f;
            return 0.75f;
        }

        public static int ComputeBuyUnitPrice(float marketValue, float markup = DefaultBuyMarkup)
        {
            if (float.IsNaN(marketValue) || float.IsInfinity(marketValue) || marketValue <= 0f) return 10;
            if (float.IsNaN(markup) || float.IsInfinity(markup) || markup < 1f) markup = DefaultBuyMarkup;
            double raw = Math.Ceiling(marketValue * markup);
            if (raw < 1.0) return 1;
            if (raw > 1000000.0) return 1000000;
            return (int)raw;
        }

        public static int ComputeSellUnitPrice(float marketValue, float sellRate = DefaultSellRate)
        {
            if (float.IsNaN(marketValue) || float.IsInfinity(marketValue) || marketValue <= 0f) return 0;
            if (float.IsNaN(sellRate) || float.IsInfinity(sellRate) || sellRate <= 0f || sellRate > 1f) sellRate = DefaultSellRate;
            double raw = Math.Floor(marketValue * sellRate);
            if (raw < 1.0) return 1;
            if (raw > 1000000.0) return 1000000;
            return (int)raw;
        }

        public static int ComputeMaxAffordable(long availableSilver, int unitPrice, int maxStock)
        {
            if (availableSilver <= 0L || unitPrice <= 0 || maxStock <= 0) return 0;
            long afford = availableSilver / unitPrice;
            if (afford <= 0L) return 0;
            return afford > maxStock ? maxStock : (int)afford;
        }

        public static int ComputeRequiredSlots(int quantity, int stackLimit)
        {
            if (quantity <= 0) return 0;
            long limit = stackLimit <= 0 ? 1L : stackLimit;
            long slots = ((long)quantity + limit - 1L) / limit;
            return slots > int.MaxValue ? int.MaxValue : (int)slots;
        }

        public static SMBlackMarketAccessCheck EvaluateAccess(
            bool researched,
            bool hasActiveCore,
            bool emergencySilent,
            int localHour,
            int nowTick,
            int nextCallAllowedTick,
            int sessionExpiresTick,
            bool requireActiveSession)
        {
            if (!researched)
            {
                return new SMBlackMarketAccessCheck { Allowed = false, Reason = SMBlackMarketDenyReason.NotResearched };
            }
            if (!hasActiveCore)
            {
                return new SMBlackMarketAccessCheck { Allowed = false, Reason = SMBlackMarketDenyReason.NoActiveCore };
            }
            if (emergencySilent)
            {
                return new SMBlackMarketAccessCheck { Allowed = false, Reason = SMBlackMarketDenyReason.EmergencySilent };
            }
            if (requireActiveSession)
            {
                if (sessionExpiresTick > nowTick)
                {
                    return new SMBlackMarketAccessCheck { Allowed = true, Reason = SMBlackMarketDenyReason.None };
                }
                if (nextCallAllowedTick > nowTick)
                {
                    return new SMBlackMarketAccessCheck
                    {
                        Allowed = false,
                        Reason = SMBlackMarketDenyReason.OnCooldown,
                        WaitTicks = nextCallAllowedTick - nowTick
                    };
                }
                return new SMBlackMarketAccessCheck { Allowed = false, Reason = SMBlackMarketDenyReason.NoActiveSession };
            }
            if (sessionExpiresTick > nowTick || nextCallAllowedTick > nowTick)
            {
                int wait = nextCallAllowedTick > nowTick ? nextCallAllowedTick - nowTick : Math.Max(0, sessionExpiresTick - nowTick);
                return new SMBlackMarketAccessCheck
                {
                    Allowed = false,
                    Reason = SMBlackMarketDenyReason.OnCooldown,
                    WaitTicks = wait
                };
            }
            return new SMBlackMarketAccessCheck { Allowed = true, Reason = SMBlackMarketDenyReason.None };
        }

        public static long ComputePostPurchaseSilver(long spendableSilver, int unitPrice, int qty)
        {
            if (spendableSilver <= 0L) return 0L;
            if (unitPrice <= 0 || qty <= 0) return spendableSilver;
            long totalCost = (long)unitPrice * qty;
            return totalCost >= spendableSilver ? 0L : spendableSilver - totalCost;
        }

        public static string GetHeatTierKey(SMBlackMarketHeatTier tier)
        {
            switch (tier)
            {
                case SMBlackMarketHeatTier.Elevated: return "SM_BlackMarketHeatElevated";
                case SMBlackMarketHeatTier.High: return "SM_BlackMarketHeatHigh";
                case SMBlackMarketHeatTier.Critical: return "SM_BlackMarketHeatCritical";
                default: return "SM_BlackMarketHeatCold";
            }
        }
    }
}
