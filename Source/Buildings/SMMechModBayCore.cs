using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public enum SMMechModSlotKind
    {
        PrimaryWeapon = 0,
        ApparelOrModule = 1,
        UtilityOrImplant = 2
    }

    public enum SMMechModOrderStatus
    {
        Pending = 0,
        InProgress = 1,
        Completed = 2,
        Cancelled = 3
    }

    // One queued modification order targeting an exact original Thing instance in the map void pool.
    // Never copies or reconstructs items (D0 single-instance ownership invariant).
    // The order instance itself acts as the D0 reservation owner token so multiple queued orders
    // on the same bay maintain independent reservations without overwriting each other.
    public sealed class SMMechModOrder : IExposable
    {
        public int orderId;
        public SMMechModSlotKind slotKind;
        public Thing targetItem;
        public string itemDefName;
        public string itemLabelSnapshot;
        public int reservedAtTick;
        public int lastRenewTick;
        public SMMechModOrderStatus status = SMMechModOrderStatus.Pending;
        public float workDone;
        public float workTotal = SMMechModBayRules.DefaultOrderWorkTicks;
        internal int transientFailures;

        public bool IsActiveOrder => status == SMMechModOrderStatus.Pending || status == SMMechModOrderStatus.InProgress;

        public string DisplayLabel
        {
            get
            {
                if (targetItem != null && !targetItem.Destroyed)
                {
                    return targetItem.LabelCapNoCount;
                }
                if (!string.IsNullOrEmpty(itemLabelSnapshot))
                {
                    return itemLabelSnapshot;
                }
                return itemDefName ?? "???";
            }
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref orderId, "orderId", 0);
            Scribe_Values.Look(ref slotKind, "slotKind", SMMechModSlotKind.PrimaryWeapon);
            Scribe_References.Look(ref targetItem, "targetItem");
            Scribe_Values.Look(ref itemDefName, "itemDefName");
            Scribe_Values.Look(ref itemLabelSnapshot, "itemLabelSnapshot");
            Scribe_Values.Look(ref reservedAtTick, "reservedAtTick", 0);
            Scribe_Values.Look(ref lastRenewTick, "lastRenewTick", 0);
            Scribe_Values.Look(ref status, "status", SMMechModOrderStatus.Pending);
            Scribe_Values.Look(ref workDone, "workDone", 0f);
            Scribe_Values.Look(ref workTotal, "workTotal", SMMechModBayRules.DefaultOrderWorkTicks);
        }
    }

    // Pure logic and eligibility rules for SM_MechModBay (S26 foundation for S27 atomic swap & S28 DMS/Exosuit bridge).
    public static class SMMechModBayRules
    {
        public const int MaxQueuedOrders = 8;
        public const float DefaultOrderWorkTicks = 600f;
        public const int ReservationRenewIntervalTicks = 6000;
        public const int DockMaintenanceIntervalTicks = 60;

        // Pure predicate for unit tests and runtime auto-undock safety.
        public static bool ShouldAutoUndock(
            bool bayActive,
            bool mechNotNull,
            bool mechSpawned,
            bool mechDead,
            bool mechDowned,
            bool mechDrafted,
            bool mechIsPlayerFaction,
            bool mechInMentalState,
            bool mechOnBayFootprint)
        {
            if (!bayActive) return true;
            if (!mechNotNull || !mechSpawned || mechDead || mechDowned) return true;
            if (mechDrafted || !mechIsPlayerFaction || mechInMentalState) return true;
            if (!mechOnBayFootprint) return true;
            return false;
        }

        // Pure predicate for queuing a new modification order.
        public static bool CanQueueOrder(
            bool bayActive,
            bool hasDockedMech,
            bool poolAllowsWithdraw,
            int activeOrderCount,
            int availableStackCount,
            bool alreadyQueuedSameInstance,
            out string failReasonKey)
        {
            if (!bayActive)
            {
                failReasonKey = "SM_MechBayFailOffline";
                return false;
            }
            if (!hasDockedMech)
            {
                failReasonKey = "SM_MechBayFailNoMech";
                return false;
            }
            if (!poolAllowsWithdraw)
            {
                failReasonKey = "SM_MechBayFailEmergencySilent";
                return false;
            }
            if (activeOrderCount >= MaxQueuedOrders)
            {
                failReasonKey = "SM_MechBayFailQueueFull";
                return false;
            }
            if (alreadyQueuedSameInstance)
            {
                failReasonKey = "SM_MechBayFailAlreadyQueued";
                return false;
            }
            if (availableStackCount <= 0)
            {
                failReasonKey = "SM_MechBayFailUnavailable";
                return false;
            }
            failReasonKey = null;
            return true;
        }

        public static bool NeedsReservationRenewal(int lastRenewTick, int currentTick)
        {
            if (currentTick < lastRenewTick)
            {
                return true;
            }
            return (currentTick - lastRenewTick) >= ReservationRenewIntervalTicks;
        }

        // Runtime mechanoid eligibility check (S26: player-controlled mechanoids; S28 extends to Exosuit / DMS bridge).
        public static bool IsEligibleMech(Pawn pawn, out string failReasonKey)
        {
            if (pawn == null || pawn.Destroyed || pawn.Dead || !pawn.Spawned)
            {
                failReasonKey = "SM_MechBayFailInvalidMech";
                return false;
            }
            if (pawn.Faction != Faction.OfPlayer)
            {
                failReasonKey = "SM_MechBayFailNotPlayerMech";
                return false;
            }
            if (!SMMechModSoftBridge.IsMechOrExosuitUnit(pawn))
            {
                failReasonKey = "SM_MechBayFailNotMech";
                return false;
            }
            if (pawn.Downed || pawn.InMentalState)
            {
                failReasonKey = "SM_MechBayFailMechIncapacitated";
                return false;
            }
            failReasonKey = null;
            return true;
        }

        // Classifies whether a void-pool Thing can be selected as a mech modification/equipment item.
        public static bool ClassifyPoolItem(Thing item, out SMMechModSlotKind slotKind)
        {
            slotKind = SMMechModSlotKind.PrimaryWeapon;
            if (item == null || item.Destroyed || item.stackCount <= 0 || item.def == null)
            {
                return false;
            }
            if (item is Pawn || item is Corpse)
            {
                return false;
            }
            return ClassifyThingDef(item.def, out slotKind);
        }

        public static bool ClassifyThingDef(ThingDef def, out SMMechModSlotKind slotKind)
        {
            slotKind = SMMechModSlotKind.PrimaryWeapon;
            if (def == null)
            {
                return false;
            }
            // Route verified Exosuit modules first so weapon/apparel-hybrid modules never bypass the module installer.
            if (SMMechModSoftBridge.IsExosuitModuleDef(def))
            {
                slotKind = SMMechModSlotKind.UtilityOrImplant;
                return true;
            }
            if (def.IsWeapon)
            {
                slotKind = SMMechModSlotKind.PrimaryWeapon;
                return true;
            }
            if (def.IsApparel)
            {
                slotKind = SMMechModSlotKind.ApparelOrModule;
                return true;
            }
            if (def.isTechHediff || HasModuleCategory(def))
            {
                slotKind = SMMechModSlotKind.UtilityOrImplant;
                return true;
            }
            return false;
        }

        private static bool HasModuleCategory(ThingDef def)
        {
            List<ThingCategoryDef> cats = def.thingCategories;
            if (cats == null || cats.Count == 0)
            {
                return false;
            }
            for (int i = 0; i < cats.Count; i++)
            {
                ThingCategoryDef cat = cats[i];
                if (cat == null || string.IsNullOrEmpty(cat.defName))
                {
                    continue;
                }
                string name = cat.defName;
                if (name.IndexOf("BodyParts", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Mech", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Exosuit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Module", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        public static string GetSlotKindLabelKey(SMMechModSlotKind kind)
        {
            switch (kind)
            {
                case SMMechModSlotKind.PrimaryWeapon: return "SM_MechBaySlotWeapon";
                case SMMechModSlotKind.ApparelOrModule: return "SM_MechBaySlotApparel";
                default: return "SM_MechBaySlotModule";
            }
        }
    }
}
