using System;
using Verse;

namespace StorageMechanism
{
    public enum SMChipPawnGroup
    {
        Unauthorized = 0,
        Colonist = 1,
        Prisoner = 2,
        Guest = 3
    }

    public enum SMChipFeature
    {
        AutonomicDrugs = 0,
        Preventive = 1,
        CombatFirstAid = 2,
        Nutrition = 3,
        DirectLink = 4
    }

    public enum SMStockWatchCategory
    {
        Medicine = 0,
        Meals = 1,
        KeyDrugs = 2
    }

    public sealed class SMChipGroupPolicy : IExposable
    {
        public bool allowAutonomicDrugs;
        public bool allowPreventive;
        public bool allowCombatFirstAid;
        public bool allowNutrition;
        public bool allowDirectLink;

        public SMChipGroupPolicy() { }

        public SMChipGroupPolicy(bool drugs, bool prev, bool combat, bool nut, bool direct)
        {
            allowAutonomicDrugs = drugs;
            allowPreventive = prev;
            allowCombatFirstAid = combat;
            allowNutrition = nut;
            allowDirectLink = direct;
        }

        public bool Allows(SMChipFeature feature)
        {
            switch (feature)
            {
                case SMChipFeature.AutonomicDrugs: return allowAutonomicDrugs;
                case SMChipFeature.Preventive: return allowPreventive;
                case SMChipFeature.CombatFirstAid: return allowCombatFirstAid;
                case SMChipFeature.Nutrition: return allowNutrition;
                case SMChipFeature.DirectLink: return allowDirectLink;
                default: return false;
            }
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref allowAutonomicDrugs, "allowAutonomicDrugs", false);
            Scribe_Values.Look(ref allowPreventive, "allowPreventive", false);
            Scribe_Values.Look(ref allowCombatFirstAid, "allowCombatFirstAid", false);
            Scribe_Values.Look(ref allowNutrition, "allowNutrition", false);
            Scribe_Values.Look(ref allowDirectLink, "allowDirectLink", false);
        }
    }

    public sealed class SMChipPolicyConfig : IExposable
    {
        public SMChipGroupPolicy colonists = new SMChipGroupPolicy(true, true, true, true, true);
        public SMChipGroupPolicy prisoners = new SMChipGroupPolicy(false, true, false, true, false);
        public SMChipGroupPolicy guests = new SMChipGroupPolicy(false, false, false, false, false);

        public bool lowStockAlertEnabled = true;
        public bool autoWakeupBillsEnabled = true;
        public int minMedicineStock = SMChipPolicyLogic.DefaultMinMedicine;
        public int minMealStock = SMChipPolicyLogic.DefaultMinMeals;
        public int minKeyDrugStock = SMChipPolicyLogic.DefaultMinKeyDrugs;
        public float nutritionTriggerPct = SMNutritionChipLogic.DefaultRoutineTriggerFoodPct;

        public SMChipGroupPolicy GetGroup(SMChipPawnGroup group)
        {
            switch (group)
            {
                case SMChipPawnGroup.Colonist: return colonists;
                case SMChipPawnGroup.Prisoner: return prisoners;
                case SMChipPawnGroup.Guest: return guests;
                default: return null;
            }
        }

        public int GetThreshold(SMStockWatchCategory cat)
        {
            switch (cat)
            {
                case SMStockWatchCategory.Medicine: return SMChipPolicyLogic.ClampThreshold(minMedicineStock, SMChipPolicyLogic.MaxMedicineThreshold);
                case SMStockWatchCategory.Meals: return SMChipPolicyLogic.ClampThreshold(minMealStock, SMChipPolicyLogic.MaxMealThreshold);
                case SMStockWatchCategory.KeyDrugs: return SMChipPolicyLogic.ClampThreshold(minKeyDrugStock, SMChipPolicyLogic.MaxKeyDrugThreshold);
                default: return 0;
            }
        }

        public void Clamp()
        {
            if (colonists == null) colonists = new SMChipGroupPolicy(true, true, true, true, true);
            if (prisoners == null) prisoners = new SMChipGroupPolicy(false, true, false, true, false);
            if (guests == null) guests = new SMChipGroupPolicy(false, false, false, false, false);
            minMedicineStock = SMChipPolicyLogic.ClampThreshold(minMedicineStock, SMChipPolicyLogic.MaxMedicineThreshold);
            minMealStock = SMChipPolicyLogic.ClampThreshold(minMealStock, SMChipPolicyLogic.MaxMealThreshold);
            minKeyDrugStock = SMChipPolicyLogic.ClampThreshold(minKeyDrugStock, SMChipPolicyLogic.MaxKeyDrugThreshold);
            nutritionTriggerPct = SMNutritionChipLogic.ClampRoutineTriggerPct(nutritionTriggerPct);
        }

        public void ExposeData()
        {
            Scribe_Deep.Look(ref colonists, "colonists");
            Scribe_Deep.Look(ref prisoners, "prisoners");
            Scribe_Deep.Look(ref guests, "guests");
            Scribe_Values.Look(ref lowStockAlertEnabled, "lowStockAlertEnabled", true);
            Scribe_Values.Look(ref autoWakeupBillsEnabled, "autoWakeupBillsEnabled", true);
            Scribe_Values.Look(ref minMedicineStock, "minMedicineStock", SMChipPolicyLogic.DefaultMinMedicine);
            Scribe_Values.Look(ref minMealStock, "minMealStock", SMChipPolicyLogic.DefaultMinMeals);
            Scribe_Values.Look(ref minKeyDrugStock, "minKeyDrugStock", SMChipPolicyLogic.DefaultMinKeyDrugs);
            Scribe_Values.Look(ref nutritionTriggerPct, "nutritionTriggerPct", SMNutritionChipLogic.DefaultRoutineTriggerFoodPct);
            Clamp();
        }
    }

    // Pure, headless-testable policy & low-stock/wakeup logic for S25.
    public static class SMChipPolicyLogic
    {
        public const int DefaultMinMedicine = 15;
        public const int DefaultMinMeals = 20;
        public const int DefaultMinKeyDrugs = 5;
        public const int MaxMedicineThreshold = 500;
        public const int MaxMealThreshold = 500;
        public const int MaxKeyDrugThreshold = 200;

        public const int MonitorIntervalTicks = 600;             // 10s
        public const int LowStockMessageCooldownTicks = 30000;   // 12 game hours
        public const int AutoWakeupCooldownTicks = 6000;         // 2.4 game hours

        public static int ClampThreshold(int val, int max)
        {
            if (val < 0) return 0;
            return val > max ? max : val;
        }

        public static SMChipPawnGroup ClassifyGroup(
            bool isHumanlike,
            bool isAliveAndSpawned,
            bool isHostileToPlayer,
            bool isPlayerColonist,
            bool isPrisonerOfColony,
            bool isFriendlyGuestOrLodger)
        {
            if (!isHumanlike || !isAliveAndSpawned || isHostileToPlayer) return SMChipPawnGroup.Unauthorized;
            if (isPrisonerOfColony) return SMChipPawnGroup.Prisoner;
            if (isFriendlyGuestOrLodger) return SMChipPawnGroup.Guest;
            if (isPlayerColonist) return SMChipPawnGroup.Colonist;
            return SMChipPawnGroup.Unauthorized;
        }

        public static bool IsFeatureAllowed(SMChipPolicyConfig cfg, SMChipPawnGroup group, SMChipFeature feature)
        {
            if (cfg == null || group == SMChipPawnGroup.Unauthorized) return false;
            SMChipGroupPolicy gp = cfg.GetGroup(group);
            return gp != null && gp.Allows(feature);
        }

        public static bool IsLowStock(long currentStock, int threshold, bool alertEnabled)
        {
            return alertEnabled && threshold > 0 && currentStock < threshold;
        }

        public static bool ShouldEmitLowStockMessage(long currentStock, int threshold, bool alertEnabled, int nowTick, int lastMsgTick)
        {
            return IsLowStock(currentStock, threshold, alertEnabled) &&
                SMAutonomicChipLogic.IsCooldownReady(nowTick, lastMsgTick, LowStockMessageCooldownTicks);
        }

        // Deduplicated auto-bill wakeup: only wakes an existing paused bill that still needs output,
        // and enforces a cooldown so manual player pauses are not fought every tick.
        public static bool ShouldWakeupPausedBill(
            bool autoWakeupEnabled,
            bool billIsSuspended,
            bool billNeedsProduction,
            long currentStock,
            int threshold,
            int nowTick,
            int lastWakeupTick)
        {
            if (!autoWakeupEnabled || !billIsSuspended || !billNeedsProduction) return false;
            if (threshold <= 0 || currentStock >= threshold) return false;
            return SMAutonomicChipLogic.IsCooldownReady(nowTick, lastWakeupTick, AutoWakeupCooldownTicks);
        }
    }
}
