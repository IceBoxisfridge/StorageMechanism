using System;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public struct SMOverloadItemFacts
    {
        public bool IsUniqueInstance;
        public int StackLimit;
        public bool HasQuestTags;
        public bool IsQuestReserved;
        public bool IsQuestLodger;
        public bool IsPawnOrCorpse;
        public bool IsWeaponOrApparelOrArt;
        public bool HasQualityOrArtOrBiocode;
        public bool HasHeldContents;
        public bool IsNonTradeable;
        public bool HasSpecialTradeTag;
        public float MarketValue;
        public int AvailableToWithdraw;
        public bool HasActiveReservation;
    }

    // Pure, headless-testable logic for S20 defense & resilience mechanics:
    // 1) EMP temporary offline + Tier III / EM-shield coating immunity
    // 2) Solar Flare 8-hour (20,000 ticks) emergency supercapacitor on Tier III+ cores
    // 3) Void Overload protection (strictly zero destruction; skips unique/quest items)
    public static class SMResilienceLogic
    {
        internal static bool IsPoweredByEmergencyBus(Thing parent, CompPowerTrader powerComp) =>
            parent != null && parent.Spawned && !parent.Destroyed && parent.Map != null &&
            powerComp != null && powerComp.PowerNet != null &&
            SMResilienceLogic.IsSolarFlareActive(parent.Map) &&
            (MapComponent_StoragePool.Get(parent.Map)?.HasActiveSupercapBackupOnNet(powerComp.PowerNet) ?? false);

        public const int EmShieldInherentTier = 3;
        public const int EmpMinOfflineTicks = 900;
        public const int EmpDefaultOfflineTicks = 1800;
        public const int EmpMaxOfflineTicks = 3000;
        public const int EmpTicksPerDamage = 45;

        public const int EmShieldPlasteelCost = 20;
        public const int EmShieldComponentCost = 1;

        public const int SupercapTicksPerHour = 2500;
        public const int SupercapMaxTicks = 8 * SupercapTicksPerHour; // 20,000 ticks = 8 game hours
        public const int SupercapRechargeMultiplier = 2;              // full recharge in 4 game hours

        public const int OverloadThrottleTicksUnshielded = 1500;      // 25s
        public const int OverloadThrottleTicksShielded = 600;         // 10s
        public const int OverloadMaxEjectStacks = 2;
        public const int OverloadMaxEjectPerStack = 15;
        public const float OverloadSafeMarketValueThreshold = 500f;
        public const float OverloadMinFillRatioForIncident = 0.75f;

        public static bool IsEmpImmune(int tier, bool emShieldCoated)
        {
            return tier >= EmShieldInherentTier || emShieldCoated;
        }

        public static int ComputeEmpOfflineTicks(float damageAmount)
        {
            if (float.IsNaN(damageAmount) || float.IsInfinity(damageAmount) || damageAmount <= 0f)
            {
                return EmpDefaultOfflineTicks;
            }
            double scaled = Math.Round((double)damageAmount * EmpTicksPerDamage);
            if (scaled < EmpMinOfflineTicks) return EmpMinOfflineTicks;
            if (scaled > EmpMaxOfflineTicks) return EmpMaxOfflineTicks;
            return (int)scaled;
        }

        public static int MergeEmpOfflineUntil(int currentUntilTick, int nowTick, int addedDuration)
        {
            if (addedDuration <= 0) return currentUntilTick;
            long target = (long)nowTick + addedDuration;
            int clamped = target > int.MaxValue ? int.MaxValue : (int)target;
            return Math.Max(currentUntilTick, clamped);
        }

        public static bool IsEmpOfflineAt(int empOfflineUntilTick, int nowTick, int tier, bool emShieldCoated)
        {
            return !IsEmpImmune(tier, emShieldCoated) && empOfflineUntilTick > nowTick;
        }

        public static bool HasSupercapacitor(bool isCore, int tier)
        {
            return HasSupercapacitor(isCore, tier, false);
        }

        public static bool HasSupercapacitor(bool isCore, int tier, bool isShipboard)
        {
            return isCore && !isShipboard && tier >= EmShieldInherentTier;
        }

        public static int ClampSupercapTicks(int ticks)
        {
            if (ticks <= 0) return 0;
            return ticks > SupercapMaxTicks ? SupercapMaxTicks : ticks;
        }

        public static int StepSupercapacitor(
            int currentTicks,
            int deltaTicks,
            bool hasSupercap,
            bool solarFlareActive,
            bool gridPowered,
            bool switchOn,
            bool hasPowerNet,
            bool empOffline,
            bool burning,
            out bool discharging)
        {
            discharging = false;
            if (!hasSupercap) return 0;
            int cur = ClampSupercapTicks(currentTicks);
            if (deltaTicks <= 0) return cur;

            bool operational = switchOn && !empOffline && !burning;
            if (solarFlareActive)
            {
                if (operational && hasPowerNet && cur > 0)
                {
                    discharging = true;
                    return Math.Max(0, cur - deltaTicks);
                }
                return cur;
            }

            if (operational && gridPowered && hasPowerNet && cur < SupercapMaxTicks)
            {
                long recharged = (long)cur + (long)deltaTicks * SupercapRechargeMultiplier;
                return recharged >= SupercapMaxTicks ? SupercapMaxTicks : (int)recharged;
            }
            return cur;
        }

        public static float SupercapHoursRemaining(int ticks)
        {
            return ClampSupercapTicks(ticks) / (float)SupercapTicksPerHour;
        }

        public static int SupercapPercent(int ticks)
        {
            int cur = ClampSupercapTicks(ticks);
            int pct = (int)Math.Round(cur * 100.0 / SupercapMaxTicks);
            if (cur > 0 && pct == 0) return 1;
            return Math.Max(0, Math.Min(100, pct));
        }

        public static int ComputeOverloadThrottleTicks(int tier, bool emShieldCoated)
        {
            return IsEmpImmune(tier, emShieldCoated)
                ? OverloadThrottleTicksShielded
                : OverloadThrottleTicksUnshielded;
        }

        // Strict protection check: returns true if the item MUST be skipped during void overload
        // (unique instances, cortical stacks, modified weapons, apparel, art, quest items, QuestLodger,
        // non-tradeable/high-value items, or currently reserved stacks).
        public static bool IsOverloadProtected(SMOverloadItemFacts facts)
        {
            if (facts.IsUniqueInstance || facts.StackLimit <= 1) return true;
            if (facts.HasQuestTags || facts.IsQuestReserved || facts.IsQuestLodger) return true;
            if (facts.IsPawnOrCorpse) return true;
            if (facts.IsWeaponOrApparelOrArt || facts.HasQualityOrArtOrBiocode) return true;
            if (facts.HasHeldContents || facts.IsNonTradeable || facts.HasSpecialTradeTag) return true;
            if (float.IsNaN(facts.MarketValue) || float.IsInfinity(facts.MarketValue) ||
                facts.MarketValue >= OverloadSafeMarketValueThreshold)
            {
                return true;
            }
            if (facts.AvailableToWithdraw <= 0 || facts.HasActiveReservation) return true;
            return false;
        }

        public static int ComputeSafeEjectCount(int availableCount, int maxPerStack = OverloadMaxEjectPerStack)
        {
            if (availableCount <= 0 || maxPerStack <= 0) return 0;
            return Math.Min(availableCount, maxPerStack);
        }

        private static GameConditionDef cachedSolarFlareDef;

        public static bool IsSolarFlareActive(Map map)
        {
            if (map == null || map.gameConditionManager == null) return false;
            if (cachedSolarFlareDef == null)
            {
                cachedSolarFlareDef = DefDatabase<GameConditionDef>.GetNamedSilentFail("SolarFlare");
            }
            return cachedSolarFlareDef != null && map.gameConditionManager.ConditionIsActive(cachedSolarFlareDef);
        }

        public static bool IsEmShieldResearched()
        {
            ResearchProjectDef proj = DefDatabase<ResearchProjectDef>.GetNamedSilentFail("SM_Research_Tier2");
            return proj != null && proj.IsFinished;
        }
    }
}
