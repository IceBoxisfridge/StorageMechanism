using System;
using System.Globalization;

namespace StorageMechanism
{
    // Pure, runtime-free capacity math so headless tests can invoke it directly.
    public static class SMCapacityMath
    {
        public const float MinMultiplier = 0.5f;
        public const float MaxMultiplier = 10.0f;
        public const float DefaultMultiplier = 1.0f;
        public const int MinHopperTicks = 10;
        public const int MaxHopperTicks = 180;
        public const int DefaultHopperTicks = 30;

        public static float ClampMultiplier(float raw)
        {
            if (float.IsNaN(raw) || float.IsInfinity(raw))
            {
                return DefaultMultiplier;
            }
            float clamped = raw < MinMultiplier ? MinMultiplier : (raw > MaxMultiplier ? MaxMultiplier : raw);
            double rounded = Math.Round((double)clamped, 1, MidpointRounding.AwayFromZero);
            return (float)rounded;
        }

        public static int ClampHopperTicks(int raw)
        {
            if (raw < MinHopperTicks)
            {
                return MinHopperTicks;
            }
            if (raw > MaxHopperTicks)
            {
                return MaxHopperTicks;
            }
            return raw;
        }

        public static int ComputeUnitSlots(int baseSlots, float multiplier)
        {
            if (baseSlots <= 0)
            {
                return 1;
            }
            double mult = ClampMultiplier(multiplier);
            double scaled = Math.Round((double)baseSlots * mult, MidpointRounding.AwayFromZero);
            if (double.IsNaN(scaled) || scaled <= 1.0)
            {
                return 1;
            }
            if (scaled >= (double)int.MaxValue)
            {
                return int.MaxValue;
            }
            return (int)scaled;
        }

        public static long SafeAdd(long a, long b)
        {
            if (b > 0L && a > long.MaxValue - b)
            {
                return long.MaxValue;
            }
            if (b < 0L && a < long.MinValue - b)
            {
                return long.MinValue;
            }
            return a + b;
        }

        public static int ClampToInt(long value)
        {
            if (value <= 0L)
            {
                return 0;
            }
            if (value >= (long)int.MaxValue)
            {
                return int.MaxValue;
            }
            return (int)value;
        }
    }

    // Pure large-number formatting helpers shared by inspect strings, dialogs and settings.
    public static class SMFormat
    {
        public static string Exact(long value)
        {
            return value.ToString("#,0", CultureInfo.InvariantCulture);
        }

        public static string Capacity(long totalSlots, bool isInfinite)
        {
            return isInfinite ? "∞" : Exact(totalSlots);
        }

        public static string Compact(long value)
        {
            ulong mag = value < 0L ? (ulong)(-(value + 1L)) + 1UL : (ulong)value;
            if (mag < 1000000UL)
            {
                return Exact(value);
            }
            bool negative = value < 0L;
            double scaled;
            string suffix;
            if (mag < 1000000000UL)
            {
                scaled = mag / 1000000.0;
                suffix = "M";
            }
            else
            {
                scaled = mag / 1000000000.0;
                suffix = "B";
            }
            string pattern = scaled < 10.0 ? "0.##" : (scaled < 100.0 ? "0.#" : "0");
            string body = scaled.ToString(pattern, CultureInfo.InvariantCulture) + suffix;
            return negative ? "-" + body : body;
        }
    }
}
