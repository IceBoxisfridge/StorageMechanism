using System;

namespace StorageMechanism
{
    public enum SMMilestoneId
    {
        FirstVault = 0,
        IndustrialLogistics = 1,
        MegaCapacity = 2,
        ChipGuardian = 3,
        MechArtificer = 4,
        FederalGrid = 5,
        ShadowBroker = 6,
        SingularityMaster = 7
    }

    public enum SMVisualThemeId
    {
        DefaultCyan = 0,
        EmeraldMatrix = 1,
        AmberGold = 2,
        CobaltIce = 3,
        ForgeCrimson = 4,
        QuantumViolet = 5,
        ObsidianNeon = 6,
        SolarPlatinum = 7
    }

    public enum SMBatchEjectCategory
    {
        All = 0,
        Resources = 1,
        Food = 2,
        Medicine = 3,
        Weapons = 4,
        Apparel = 5,
        Drugs = 6,
        Other = 7
    }

    public struct SMMilestoneStats
    {
        public long TotalThroughput;
        public long PeakSlotCapacity;
        public int ChipInterventions;
        public int MechSwaps;
        public int CrossMapTransfers;
        public int BlackMarketTrades;
    }

    public struct SMMilestoneDefInfo
    {
        public SMMilestoneId Id;
        public string TitleKey;
        public string DescKey;
        public long Target;
        public SMVisualThemeId RewardTheme;
    }

    public struct SMVisualThemeSpec
    {
        public SMVisualThemeId Id;
        public string LabelKey;
        public bool RequiresMilestone;
        public SMMilestoneId RequiredMilestone;
        public float LedR, LedG, LedB;
        public float TintR, TintG, TintB;
    }

    public struct SMBatchEjectFilter
    {
        public SMBatchEjectCategory Category;
        public string SearchText;
        public int MaxStacks;
        public int MaxTotalItems;
        public int LeaseSeconds;
        // Opt-in flag (default false = Fail-Closed): only non-quest unique gear can be opted in.
        // Quest items, pawns/corpses, and items holding inner entities are ALWAYS protected.
        public bool IncludeUniqueItems;
    }

    // Pure RimWorld-independent logic for S34 Milestones, Visual Themes, and Batch Eject math.
    public static class SMMilestoneLogic
    {
        public const int MilestoneCount = 8;
        public const int ThemeCount = 8;
        public const int MinBatchStacks = 1;
        public const int MaxBatchStacks = 50;
        public const int MinLeaseSeconds = 10;
        public const int MaxLeaseSeconds = 600;
        public const int TicksPerSecond = 60;

        private static readonly SMMilestoneDefInfo[] Milestones =
        {
            new SMMilestoneDefInfo { Id = SMMilestoneId.FirstVault, TitleKey = "SM_MsFirstVaultTitle", DescKey = "SM_MsFirstVaultDesc", Target = 500, RewardTheme = SMVisualThemeId.EmeraldMatrix },
            new SMMilestoneDefInfo { Id = SMMilestoneId.IndustrialLogistics, TitleKey = "SM_MsLogisticsTitle", DescKey = "SM_MsLogisticsDesc", Target = 10000, RewardTheme = SMVisualThemeId.AmberGold },
            new SMMilestoneDefInfo { Id = SMMilestoneId.MegaCapacity, TitleKey = "SM_MsMegaCapTitle", DescKey = "SM_MsMegaCapDesc", Target = 4096, RewardTheme = SMVisualThemeId.CobaltIce },
            new SMMilestoneDefInfo { Id = SMMilestoneId.ChipGuardian, TitleKey = "SM_MsChipTitle", DescKey = "SM_MsChipDesc", Target = 10, RewardTheme = SMVisualThemeId.EmeraldMatrix },
            new SMMilestoneDefInfo { Id = SMMilestoneId.MechArtificer, TitleKey = "SM_MsMechTitle", DescKey = "SM_MsMechDesc", Target = 3, RewardTheme = SMVisualThemeId.ForgeCrimson },
            new SMMilestoneDefInfo { Id = SMMilestoneId.FederalGrid, TitleKey = "SM_MsGridTitle", DescKey = "SM_MsGridDesc", Target = 5, RewardTheme = SMVisualThemeId.QuantumViolet },
            new SMMilestoneDefInfo { Id = SMMilestoneId.ShadowBroker, TitleKey = "SM_MsBlackMarketTitle", DescKey = "SM_MsBlackMarketDesc", Target = 5, RewardTheme = SMVisualThemeId.ObsidianNeon },
            new SMMilestoneDefInfo { Id = SMMilestoneId.SingularityMaster, TitleKey = "SM_MsSingularityTitle", DescKey = "SM_MsSingularityDesc", Target = 65536, RewardTheme = SMVisualThemeId.SolarPlatinum }
        };

        private static readonly SMVisualThemeSpec[] Themes =
        {
            new SMVisualThemeSpec { Id = SMVisualThemeId.DefaultCyan, LabelKey = "SM_ThemeDefaultCyan", RequiresMilestone = false, LedR = 0.28f, LedG = 0.92f, LedB = 0.84f, TintR = 1.00f, TintG = 1.00f, TintB = 1.00f },
            new SMVisualThemeSpec { Id = SMVisualThemeId.EmeraldMatrix, LabelKey = "SM_ThemeEmeraldMatrix", RequiresMilestone = true, RequiredMilestone = SMMilestoneId.FirstVault, LedR = 0.24f, LedG = 0.95f, LedB = 0.45f, TintR = 0.88f, TintG = 0.98f, TintB = 0.90f },
            new SMVisualThemeSpec { Id = SMVisualThemeId.AmberGold, LabelKey = "SM_ThemeAmberGold", RequiresMilestone = true, RequiredMilestone = SMMilestoneId.IndustrialLogistics, LedR = 1.00f, LedG = 0.74f, LedB = 0.18f, TintR = 1.00f, TintG = 0.94f, TintB = 0.84f },
            new SMVisualThemeSpec { Id = SMVisualThemeId.CobaltIce, LabelKey = "SM_ThemeCobaltIce", RequiresMilestone = true, RequiredMilestone = SMMilestoneId.MegaCapacity, LedR = 0.26f, LedG = 0.68f, LedB = 1.00f, TintR = 0.86f, TintG = 0.93f, TintB = 1.00f },
            new SMVisualThemeSpec { Id = SMVisualThemeId.ForgeCrimson, LabelKey = "SM_ThemeForgeCrimson", RequiresMilestone = true, RequiredMilestone = SMMilestoneId.MechArtificer, LedR = 0.96f, LedG = 0.26f, LedB = 0.28f, TintR = 0.98f, TintG = 0.86f, TintB = 0.86f },
            new SMVisualThemeSpec { Id = SMVisualThemeId.QuantumViolet, LabelKey = "SM_ThemeQuantumViolet", RequiresMilestone = true, RequiredMilestone = SMMilestoneId.FederalGrid, LedR = 0.74f, LedG = 0.36f, LedB = 1.00f, TintR = 0.93f, TintG = 0.88f, TintB = 1.00f },
            new SMVisualThemeSpec { Id = SMVisualThemeId.ObsidianNeon, LabelKey = "SM_ThemeObsidianNeon", RequiresMilestone = true, RequiredMilestone = SMMilestoneId.ShadowBroker, LedR = 1.00f, LedG = 0.24f, LedB = 0.72f, TintR = 0.76f, TintG = 0.78f, TintB = 0.82f },
            new SMVisualThemeSpec { Id = SMVisualThemeId.SolarPlatinum, LabelKey = "SM_ThemeSolarPlatinum", RequiresMilestone = true, RequiredMilestone = SMMilestoneId.SingularityMaster, LedR = 0.92f, LedG = 0.96f, LedB = 1.00f, TintR = 1.00f, TintG = 0.99f, TintB = 0.95f }
        };

        public static SMMilestoneDefInfo GetMilestoneInfo(SMMilestoneId id)
        {
            int idx = (int)id;
            if (idx < 0 || idx >= Milestones.Length) return Milestones[0];
            return Milestones[idx];
        }

        public static SMVisualThemeSpec GetThemeSpec(SMVisualThemeId id)
        {
            int idx = (int)id;
            if (idx < 0 || idx >= Themes.Length) return Themes[0];
            return Themes[idx];
        }

        public static SMVisualThemeId ClampTheme(int raw)
        {
            if (raw < 0 || raw >= ThemeCount) return SMVisualThemeId.DefaultCyan;
            return (SMVisualThemeId)raw;
        }

        public static long GetProgressValue(SMMilestoneId id, SMMilestoneStats stats)
        {
            switch (id)
            {
                case SMMilestoneId.FirstVault:
                case SMMilestoneId.IndustrialLogistics:
                    return Math.Max(0L, stats.TotalThroughput);
                case SMMilestoneId.MegaCapacity:
                case SMMilestoneId.SingularityMaster:
                    return Math.Max(0L, stats.PeakSlotCapacity);
                case SMMilestoneId.ChipGuardian:
                    return Math.Max(0, stats.ChipInterventions);
                case SMMilestoneId.MechArtificer:
                    return Math.Max(0, stats.MechSwaps);
                case SMMilestoneId.FederalGrid:
                    return Math.Max(0, stats.CrossMapTransfers);
                case SMMilestoneId.ShadowBroker:
                    return Math.Max(0, stats.BlackMarketTrades);
                default:
                    return 0L;
            }
        }

        public static bool IsBitUnlocked(int bitmask, SMMilestoneId id)
        {
            int idx = (int)id;
            if (idx < 0 || idx >= MilestoneCount) return false;
            return (bitmask & (1 << idx)) != 0;
        }

        public static int EvaluateUnlockedMask(int existingMask, SMMilestoneStats stats, out int newlyUnlockedMask)
        {
            int validExisting = existingMask & ((1 << MilestoneCount) - 1);
            int next = validExisting;
            for (int i = 0; i < MilestoneCount; i++)
            {
                SMMilestoneId id = (SMMilestoneId)i;
                SMMilestoneDefInfo info = Milestones[i];
                if (GetProgressValue(id, stats) >= info.Target)
                {
                    next |= (1 << i);
                }
            }
            newlyUnlockedMask = next & ~validExisting;
            return next;
        }

        public static int CountUnlocked(int bitmask)
        {
            int count = 0;
            for (int i = 0; i < MilestoneCount; i++)
            {
                if ((bitmask & (1 << i)) != 0) count++;
            }
            return count;
        }

        public static bool IsThemeUnlocked(SMVisualThemeId themeId, int unlockedMask)
        {
            int raw = (int)themeId;
            if (raw < 0 || raw >= ThemeCount) return false;
            SMVisualThemeSpec spec = Themes[raw];
            if (!spec.RequiresMilestone) return true;
            if (IsBitUnlocked(unlockedMask, spec.RequiredMilestone)) return true;
            for (int i = 0; i < Milestones.Length; i++)
            {
                if (Milestones[i].RewardTheme == themeId && IsBitUnlocked(unlockedMask, Milestones[i].Id))
                {
                    return true;
                }
            }
            return false;
        }

        public static float ClampChannel(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return 0.5f;
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        public static int ClampBatchStacks(int maxStacks)
        {
            if (maxStacks < MinBatchStacks) return MinBatchStacks;
            if (maxStacks > MaxBatchStacks) return MaxBatchStacks;
            return maxStacks;
        }

        public static int ClampLeaseTicks(int leaseSeconds)
        {
            int sec = leaseSeconds;
            if (sec < MinLeaseSeconds) sec = MinLeaseSeconds;
            if (sec > MaxLeaseSeconds) sec = MaxLeaseSeconds;
            return sec * TicksPerSecond;
        }

        public static int ComputeEjectCount(int available, int remainingItemBudget)
        {
            if (available <= 0) return 0;
            if (remainingItemBudget <= 0) return available;
            return available < remainingItemBudget ? available : remainingItemBudget;
        }

        public static long SaturatingAdd(long current, long delta)
        {
            if (delta <= 0L) return current < 0L ? 0L : current;
            if (current < 0L) current = 0L;
            if (long.MaxValue - current < delta) return long.MaxValue;
            return current + delta;
        }
    }
}
