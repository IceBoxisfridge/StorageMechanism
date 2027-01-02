using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public enum SMMechModSwapOutcome
    {
        None = 0,
        Success = 1,
        TransientFailure = 2,
        PermanentFailure = 3
    }

    public struct SMMechModSwapResult
    {
        public SMMechModSwapOutcome Outcome;
        public string FailReasonKey;
        public string InstalledLabel;
        public int OldItemsReturnedToPool;
        public int OldItemsDroppedSafely;
        public int OldItemsRescued;

        public bool FinishedOrder => Outcome == SMMechModSwapOutcome.Success || Outcome == SMMechModSwapOutcome.PermanentFailure;
    }

    // Transactional module-installer contract reserved for S28 (DMS Fortified / Exosuit).
    // Any custom installer must support explicit pre-check, reversible install, and verified rollback.
    public interface ISMMechModuleInstaller
    {
        bool CanInstall(Pawn mech, Thing item, out string failReasonKey);
        bool TryInstall(Pawn mech, Thing item, List<Thing> displacedOut, out object rollbackToken);
        void Rollback(Pawn mech, Thing item, List<Thing> displaced, object rollbackToken);
    }

    // S27 single-frame atomic equipment swap engine for SM_MechModBay.
    // Every participating Thing is tracked before first mutation. Rollback is centralized at the
    // transaction level, verifies ownership after restoration, and establishes an explicit commit
    // boundary so post-commit bookkeeping errors can never cause duplicate swaps or lost items.
    public static class SMMechModSwapEngine
    {
        public static ISMMechModuleInstaller ExternalModuleInstaller;

        public static bool CanInstallIntoSlot(
            SMMechModSlotKind slotKind, bool hasEquipmentTracker, bool hasApparelTracker,
            bool itemIsWeaponWithComps, bool itemIsApparel, bool hasExternalModuleInstaller, out string failReasonKey)
        {
            switch (slotKind)
            {
                case SMMechModSlotKind.PrimaryWeapon:
                    if (!hasEquipmentTracker || !itemIsWeaponWithComps) { failReasonKey = "SM_MechBaySwapFailNoEquipSlot"; return false; }
                    failReasonKey = null; return true;
                case SMMechModSlotKind.ApparelOrModule:
                    if (!hasApparelTracker || !itemIsApparel) { failReasonKey = "SM_MechBaySwapFailNoApparelSlot"; return false; }
                    failReasonKey = null; return true;
                default:
                    if ((itemIsApparel && hasApparelTracker) || hasExternalModuleInstaller) { failReasonKey = null; return true; }
                    failReasonKey = "SM_MechBaySwapFailNoModuleSlot"; return false;
            }
        }

        internal static bool CanInstallForPreview(Pawn mech, Thing item, SMMechModSlotKind slotKind, out string failReasonKey)
        {
            if (mech == null || item == null || item.Destroyed)
            {
                failReasonKey = "SM_MechBayFailInvalidItem";
                return false;
            }
            return PassesEquipmentPreChecks(mech, item, slotKind, out failReasonKey);
        }

        private static bool PassesEquipmentPreChecks(Pawn mech, Thing item, SMMechModSlotKind slotKind, out string failReasonKey)
        {
            if (CompBiocodable.IsBiocoded(item) && !CompBiocodable.IsBiocodedFor(item, mech))
            {
                failReasonKey = "SM_MechBaySwapFailBiocoded";
                return false;
            }

            bool isExosuitMod = SMMechModSoftBridge.IsExosuitModuleItem(item);
            if (isExosuitMod)
            {
                if (ExternalModuleInstaller == null)
                {
                    failReasonKey = "SM_MechBaySwapFailNoModuleSlot";
                    return false;
                }
                return ExternalModuleInstaller.CanInstall(mech, item, out failReasonKey);
            }

            bool isWeaponWithComps = item is ThingWithComps && item.def != null && item.def.IsWeapon;
            bool isApparel = item is Apparel;
            if (!CanInstallIntoSlot(slotKind, mech.equipment != null, mech.apparel != null,
                    isWeaponWithComps, isApparel, ExternalModuleInstaller != null, out failReasonKey))
            {
                return false;
            }

            if (slotKind == SMMechModSlotKind.PrimaryWeapon)
            {
                if (!EquipmentUtility.CanEquip(item, mech))
                {
                    failReasonKey = "SM_MechBaySwapFailEquipRejected";
                    return false;
                }
                return true;
            }

            if (isApparel && (slotKind == SMMechModSlotKind.ApparelOrModule || slotKind == SMMechModSlotKind.UtilityOrImplant))
            {
                Apparel app = (Apparel)item;
                if (!ApparelUtility.HasPartsToWear(mech, app.def) ||
                    !EquipmentUtility.CanEquip(app, mech) ||
                    !app.PawnCanWear(mech, ignoreGender: true))
                {
                    failReasonKey = "SM_MechBaySwapFailNoApparelSlot";
                    return false;
                }
                List<Apparel> worn = mech.apparel.WornApparel;
                if (worn != null)
                {
                    for (int i = 0; i < worn.Count; i++)
                    {
                        Apparel existing = worn[i];
                        if (existing != null && !ApparelUtility.CanWearTogether(app.def, existing.def, mech.RaceProps.body))
                        {
                            if (mech.apparel.IsLocked(existing))
                            {
                                failReasonKey = "SM_MechBaySwapFailLockedApparel";
                                return false;
                            }
                        }
                    }
                }
                return true;
            }

            if (ExternalModuleInstaller != null)
            {
                return ExternalModuleInstaller.CanInstall(mech, item, out failReasonKey);
            }

            failReasonKey = "SM_MechBaySwapFailNoModuleSlot";
            return false;
        }

        public static bool TryExecuteAtomicSwap(
            Building_SMMechModBay bay,
            SMMechModOrder order,
            Pawn worker,
            out SMMechModSwapResult result)
        {
            result = default(SMMechModSwapResult);
            if (bay == null || !bay.IsActive || bay.Map == null || order == null || !order.IsActiveOrder)
            { result.Outcome = SMMechModSwapOutcome.TransientFailure; result.FailReasonKey = "SM_MechBayFailOffline"; return false; }

            Pawn mech = bay.DockedMech;
            if (!bay.IsDockedMechValidNow(mech))
            { result.Outcome = SMMechModSwapOutcome.TransientFailure; result.FailReasonKey = "SM_MechBayFailNoMech"; return false; }

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(bay.Map);
            if (pool == null || !pool.AllowsAutoWithdraw)
            { result.Outcome = SMMechModSwapOutcome.TransientFailure; result.FailReasonKey = "SM_MechBayFailEmergencySilent"; return false; }

            Thing targetItem = order.targetItem;
            if (targetItem == null || targetItem.Destroyed || !pool.IsStackUsable(targetItem, null))
            { result.Outcome = SMMechModSwapOutcome.PermanentFailure; result.FailReasonKey = "SM_MechBayFailUnavailable"; return false; }

            if (!SMMechModBayRules.ClassifyPoolItem(targetItem, out SMMechModSlotKind classified) || classified != order.slotKind)
            { result.Outcome = SMMechModSwapOutcome.PermanentFailure; result.FailReasonKey = "SM_MechBayFailInvalidItem"; return false; }

            if (!PassesEquipmentPreChecks(mech, targetItem, order.slotKind, out string preFail))
            { result.Outcome = SMMechModSwapOutcome.PermanentFailure; result.FailReasonKey = preFail; return false; }

            if (!pool.HasActiveReservation(order, targetItem, 1) && pool.ReserveOutgoing(order, targetItem, 1) <= 0)
            { result.Outcome = SMMechModSwapOutcome.PermanentFailure; result.FailReasonKey = "SM_MechBayFailUnavailable"; return false; }

            ThingOwner<Thing> newStaging = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            Thing withdrawn = null;
            ThingWithComps displacedWeapon = null;
            List<Apparel> displacedApparel = new List<Apparel>(2);
            List<Thing> displacedExternal = new List<Thing>(2);
            object externalRollbackToken = null;
            bool usedExternalInstaller = false;
            bool committed = false;
            string installedLabel = targetItem.LabelCapNoCount;
            string installedDefName = targetItem.def?.defName;

            try
            {
                int taken = pool.TryWithdrawToContainer(order, targetItem, 1, newStaging, out withdrawn);
                if (taken <= 0 || withdrawn == null || withdrawn.Destroyed)
                {
                    result.Outcome = SMMechModSwapOutcome.PermanentFailure;
                    result.FailReasonKey = "SM_MechBayFailUnavailable";
                    return false;
                }
                installedLabel = withdrawn.LabelCapNoCount;
                installedDefName = withdrawn.def?.defName;

                bool installed = false;
                if (SMMechModSoftBridge.IsExosuitModuleItem(withdrawn) && ExternalModuleInstaller != null)
                {
                    usedExternalInstaller = true;
                    newStaging.Remove(withdrawn);
                    installed = ExternalModuleInstaller.TryInstall(mech, withdrawn, displacedExternal, out externalRollbackToken);
                }
                else if (order.slotKind == SMMechModSlotKind.PrimaryWeapon)
                {
                    installed = InstallWeapon(mech, (ThingWithComps)withdrawn, newStaging, out displacedWeapon);
                }
                else if (withdrawn is Apparel app && mech.apparel != null)
                {
                    installed = InstallApparel(mech, app, newStaging, displacedApparel);
                }
                else if (ExternalModuleInstaller != null)
                {
                    usedExternalInstaller = true;
                    newStaging.Remove(withdrawn);
                    installed = ExternalModuleInstaller.TryInstall(mech, withdrawn, displacedExternal, out externalRollbackToken);
                }

                if (!installed)
                {
                    RollbackAll(pool, bay, mech, withdrawn, newStaging, displacedWeapon, displacedApparel, displacedExternal, usedExternalInstaller, externalRollbackToken);
                    result.Outcome = SMMechModSwapOutcome.PermanentFailure;
                    result.FailReasonKey = "SM_MechBaySwapFailEquipRejected";
                    return false;
                }

                // === EXPLICIT COMMIT BOUNDARY ===
                // New equipment is verified installed on the mech. Any subsequent error in old-item
                // settlement or audit logging must NEVER turn this swap into a retryable failure.
                committed = true;
            }
            catch (Exception ex)
            {
                Log.Error("[StorageMechanism] Atomic mech mod swap failed before commit, rolling back: " + ex);
                RollbackAll(pool, bay, mech, withdrawn, newStaging, displacedWeapon, displacedApparel, displacedExternal, usedExternalInstaller, externalRollbackToken);
                result.Outcome = SMMechModSwapOutcome.TransientFailure;
                result.FailReasonKey = "SM_MechBaySwapFailEquipRejected";
                return false;
            }

            if (!committed) return false;

            // Post-commit settlement: return displaced items to pool / pressurized safe cell / recovery.
            int retPool = 0, retDrop = 0, retRescue = 0;
            try
            {
                List<Thing> toSettle = new List<Thing>(4);
                if (displacedWeapon != null) toSettle.Add(displacedWeapon);
                for (int i = 0; i < displacedApparel.Count; i++) toSettle.Add(displacedApparel[i]);
                for (int i = 0; i < displacedExternal.Count; i++) toSettle.Add(displacedExternal[i]);
                SettleItemsToPoolOrSafeGround(pool, bay, toSettle, out retPool, out retDrop, out retRescue);
                if (newStaging.Count > 0)
                {
                    List<Thing> leftovers = new List<Thing>(newStaging);
                    SettleItemsToPoolOrSafeGround(pool, bay, leftovers, out _, out _, out _);
                }
            }
            catch (Exception settleEx)
            {
                Log.Error("[StorageMechanism] Post-commit displaced item settlement exception: " + settleEx);
            }

            result.Outcome = SMMechModSwapOutcome.Success;
            result.InstalledLabel = installedLabel;
            result.OldItemsReturnedToPool = retPool;
            result.OldItemsDroppedSafely = retDrop;
            result.OldItemsRescued = retRescue;

            try
            {
                string workerTag = worker != null ? worker.LabelShort : "auto";
                pool.RecordAudit(
                    SMAuditKind.MechModBay,
                    installedDefName,
                    1,
                    "swap:" + mech.LabelShort + "<-" + installedLabel + ";pool=" + retPool + ";drop=" + retDrop + ";rescue=" + retRescue + ";by=" + workerTag);
            }
            catch (Exception auditEx)
            {
                Log.Error("[StorageMechanism] Post-commit audit logging failed: " + auditEx);
            }
            return true;
        }

        private static bool InstallWeapon(Pawn mech, ThingWithComps newWeapon, ThingOwner<Thing> newStaging, out ThingWithComps displacedWeapon)
        {
            displacedWeapon = mech.equipment.Primary;
            if (displacedWeapon != null)
            {
                mech.equipment.Remove(displacedWeapon);
            }
            newStaging.Remove(newWeapon);
            mech.equipment.AddEquipment(newWeapon);
            return mech.equipment.Primary == newWeapon ||
                (mech.equipment.AllEquipmentListForReading != null && mech.equipment.AllEquipmentListForReading.Contains(newWeapon));
        }

        private static bool InstallApparel(Pawn mech, Apparel newApparel, ThingOwner<Thing> newStaging, List<Apparel> displacedOut)
        {
            List<Apparel> worn = mech.apparel.WornApparel;
            if (worn != null)
            {
                for (int i = worn.Count - 1; i >= 0; i--)
                {
                    Apparel existing = worn[i];
                    if (existing != null && !ApparelUtility.CanWearTogether(newApparel.def, existing.def, mech.RaceProps.body))
                    {
                        displacedOut.Add(existing);
                    }
                }
            }
            for (int i = 0; i < displacedOut.Count; i++)
            {
                mech.apparel.Remove(displacedOut[i]);
            }
            newStaging.Remove(newApparel);
            mech.apparel.Wear(newApparel, false, false);
            return mech.apparel.WornApparel != null && mech.apparel.WornApparel.Contains(newApparel);
        }

        private static void RollbackAll(
            MapComponent_StoragePool pool,
            Building_SMMechModBay bay,
            Pawn mech,
            Thing withdrawn,
            ThingOwner<Thing> newStaging,
            ThingWithComps displacedWeapon,
            List<Apparel> displacedApparel,
            List<Thing> displacedExternal,
            bool usedExternalInstaller,
            object externalRollbackToken)
        {
            List<Thing> unresolved = new List<Thing>(4);

            if (usedExternalInstaller && ExternalModuleInstaller != null)
            {
                try { ExternalModuleInstaller.Rollback(mech, withdrawn, displacedExternal, externalRollbackToken); }
                catch (Exception ex) { Log.Error("[StorageMechanism] External module rollback exception: " + ex); }
            }

            // 1. Detach withdrawn item from mech if partially installed.
            if (withdrawn != null && !withdrawn.Destroyed)
            {
                if (withdrawn is ThingWithComps w && mech.equipment?.AllEquipmentListForReading != null &&
                    mech.equipment.AllEquipmentListForReading.Contains(w))
                {
                    try { mech.equipment.Remove(w); } catch { }
                }
                if (withdrawn is Apparel a && mech.apparel?.WornApparel != null &&
                    mech.apparel.WornApparel.Contains(a))
                {
                    try { mech.apparel.Remove(a); } catch { }
                }
                unresolved.Add(withdrawn);
            }

            // 2. Restore original weapon to mech; verify ownership.
            if (displacedWeapon != null && !displacedWeapon.Destroyed)
            {
                bool onMech = mech.equipment?.AllEquipmentListForReading != null &&
                    mech.equipment.AllEquipmentListForReading.Contains(displacedWeapon);
                if (!onMech && mech.equipment != null)
                {
                    DetachFromAnyOwner(displacedWeapon);
                    try { mech.equipment.AddEquipment(displacedWeapon); } catch { }
                    onMech = mech.equipment.AllEquipmentListForReading != null &&
                        mech.equipment.AllEquipmentListForReading.Contains(displacedWeapon);
                }
                if (!onMech) unresolved.Add(displacedWeapon);
            }

            // 3. Restore all displaced apparel to mech; verify ownership.
            for (int i = 0; i < displacedApparel.Count; i++)
            {
                Apparel oldApp = displacedApparel[i];
                if (oldApp == null || oldApp.Destroyed) continue;
                bool worn = mech.apparel?.WornApparel != null && mech.apparel.WornApparel.Contains(oldApp);
                if (!worn && mech.apparel != null)
                {
                    DetachFromAnyOwner(oldApp);
                    try { mech.apparel.Wear(oldApp, false, false); } catch { }
                    worn = mech.apparel.WornApparel != null && mech.apparel.WornApparel.Contains(oldApp);
                }
                if (!worn) unresolved.Add(oldApp);
            }

            for (int i = 0; i < displacedExternal.Count; i++)
            {
                Thing ext = displacedExternal[i];
                if (ext != null && !ext.Destroyed && ext.holdingOwner == null && !ext.Spawned)
                {
                    unresolved.Add(ext);
                }
            }

            // 4. Settle withdrawn item and any un-restorable items safely into pool/safe cell/recovery.
            SettleItemsToPoolOrSafeGround(pool, bay, unresolved, out _, out _, out _);
            if (newStaging != null && newStaging.Count > 0)
            {
                SettleItemsToPoolOrSafeGround(pool, bay, new List<Thing>(newStaging), out _, out _, out _);
            }
        }

        private static void DetachFromAnyOwner(Thing item)
        {
            if (item == null) return;
            if (item.holdingOwner != null) item.holdingOwner.Remove(item);
            if (item.Spawned) item.DeSpawn(DestroyMode.Vanish);
        }

        private static void SettleItemsToPoolOrSafeGround(
            MapComponent_StoragePool pool,
            Building_SMMechModBay bay,
            List<Thing> items,
            out int returnedToPool,
            out int droppedSafely,
            out int rescued)
        {
            returnedToPool = 0;
            droppedSafely = 0;
            rescued = 0;
            if (items == null || items.Count == 0) return;

            IntVec3 preferred = bay != null && bay.WorkCell.IsValid ? bay.WorkCell : (bay != null ? bay.Position : IntVec3.Invalid);
            Map map = bay != null ? bay.Map : null;
            ThingOwner<Thing> tempOwner = new ThingOwner<Thing>(pool, false, LookMode.Deep);

            for (int i = 0; i < items.Count; i++)
            {
                Thing item = items[i];
                if (item == null || item.Destroyed || item.stackCount <= 0) continue;
                if (item.holdingOwner?.Owner is Building_SMStorageUnit) continue;

                DetachFromAnyOwner(item);
                tempOwner.TryAdd(item, false);

                // 1. Prefer direct deposit into map void pool (bypasses hopper biocode filters).
                if (pool != null && pool.TryStoreFromOwner(tempOwner, item, item.stackCount) > 0 &&
                    (item.Destroyed || !tempOwner.Contains(item)))
                {
                    returnedToPool++;
                    continue;
                }

                // 2. Fallback: pressurized safe drop cell (requireCurrentMap=false for background maps).
                if (map != null && preferred.IsValid &&
                    SMSafeDropResolver.TryResolveDropCell(map, preferred, item, out IntVec3 safeCell, out _, requireCurrentMap: false))
                {
                    if (tempOwner.TryDrop(item, safeCell, map, ThingPlaceMode.Direct, out _,
                        (dropped, amount) => pool?.GrantReabsorbLease(dropped)))
                    {
                        droppedSafely++;
                        continue;
                    }
                }

                // 3. Last resort: persistent recovery container with confirmed ownership.
                if (tempOwner.Contains(item)) tempOwner.Remove(item);
                if (pool != null)
                {
                    pool.RescueOrphan(item, preferred);
                    if (item.holdingOwner != null || item.Spawned)
                    {
                        rescued++;
                    }
                    else if (pool.RecoveryContainer != null && pool.RecoveryContainer.TryAdd(item, false))
                    {
                        rescued++;
                    }
                }
            }
        }
    }
}
