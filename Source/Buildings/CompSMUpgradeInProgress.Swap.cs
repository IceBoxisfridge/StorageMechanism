using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed partial class CompSMUpgradeInProgress
    {
        public int TryPullMaterialsFromPool()
        {
            if (!IsUpgrading || deliveredMaterials == null) return 0;
            Map map = parent != null ? parent.Map : null;
            if (map == null) return 0;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null)
            {
                Messages.Message("SM_UpgradeNoPoolMaterials".Translate(), parent, MessageTypeDefOf.RejectInput, false);
                return 0;
            }

            int totalPulled = 0;
            IReadOnlyList<ThingDefCountClass> costs = GetRequiredCosts();
            for (int c = 0; c < costs.Count; c++)
            {
                ThingDefCountClass entry = costs[c];
                if (entry == null || entry.thingDef == null || entry.count <= 0) continue;
                int missing = GetMissingCount(entry.thingDef);
                if (missing <= 0) continue;
                List<Thing> stacks = pool.GetStacksOfDef(entry.thingDef);
                if (stacks == null || stacks.Count == 0) continue;
                List<Thing> snapshot = new List<Thing>(stacks); // snapshot: withdrawing mutates the pool index
                for (int i = 0; i < snapshot.Count && missing > 0; i++)
                {
                    Thing s = snapshot[i];
                    if (s == null || s.Destroyed || !pool.IsStackUsable(s, null)) continue;
                    int want = Math.Min(missing, pool.AvailableToWithdraw(s, null));
                    if (want <= 0) continue;
                    int moved = pool.TryWithdrawToContainer(this, s, want, deliveredMaterials, out Thing received);
                    if (moved <= 0) continue;
                    totalPulled += moved;
                    missing -= moved;
                }
            }
            if (totalPulled > 0)
                Messages.Message("SM_UpgradePulledMaterials".Translate(SMFormat.Exact(totalPulled)), parent, MessageTypeDefOf.PositiveEvent, false);
            else
                Messages.Message("SM_UpgradeNoPoolMaterials".Translate(), parent, MessageTypeDefOf.RejectInput, false);
            return totalPulled;
        }

        internal bool CompleteUpgrade(bool devBypassMaterials = false)
        {
            if (isCompletingUpgrade) return false;
            if (!(parent is Building_SMStorageUnit oldUnit) || !oldUnit.Spawned || oldUnit.Destroyed || oldUnit.Map == null) return false;
            ThingDef tgt = EffectiveTargetDef;
            if (tgt == null || !typeof(Building_SMStorageUnit).IsAssignableFrom(tgt.thingClass) || tgt.size != oldUnit.def.size) return false;
            if (!devBypassMaterials && HasMissingMaterials()) return false;

            Map map = oldUnit.Map; IntVec3 pos = oldUnit.Position; Rot4 rot = oldUnit.Rotation; Faction faction = oldUnit.Faction;
            string oldLabel = oldUnit.LabelCap.ToString(); bool wasForbidden = oldUnit.IsForbidden(Faction.OfPlayer);
            CompFlickable oldFlick = oldUnit.GetComp<CompFlickable>(); bool switchWasOn = oldFlick == null || oldFlick.SwitchIsOn;
            CompPowerTrader oldPower = oldUnit.GetComp<CompPowerTrader>(); bool wasPowered = oldPower != null && oldPower.PowerOn;
            CompSMBreathingLight oldLight = oldUnit.GetComp<CompSMBreathingLight>();
            Color? customColor = oldLight != null ? oldLight.CustomColorOverride : (Color?)null;
            bool wasSelected = Find.Selector != null && Find.Selector.IsSelected(oldUnit);

            isCompletingUpgrade = true;
            Building_SMStorageUnit newUnit = null;
            try
            {
                newUnit = ThingMaker.MakeThing(tgt) as Building_SMStorageUnit;
                if (newUnit == null) { Log.Error("[StorageMechanism] Upgrade failed: '" + tgt.defName + "' is not a Building_SMStorageUnit."); return false; }
                if (faction != null) newUnit.SetFactionDirect(faction);
                // Inherit resilience state (EM coating / supercapacitor / throttle) before spawning
                // so SpawnSetup callbacks and exception paths never observe default state.
                newUnit.InheritResilienceFrom(oldUnit);

                ThingOwner<Thing> oldContainer = oldUnit.InnerContainer;
                ThingOwner<Thing> newContainer = newUnit.InnerContainer;
                if (oldContainer == null || newContainer == null) { newUnit.Destroy(DestroyMode.Vanish); return false; }

                // 1) Move every stack with its original Thing identity (no merge, no DTO rebuild).
                List<Thing> snapshot = new List<Thing>(oldContainer.Count);
                for (int i = 0; i < oldContainer.Count; i++) if (oldContainer[i] != null) snapshot.Add(oldContainer[i]);
                int movedStacks; long movedCount;
                Action<Exception> onErr = ex => Bootstrap.ReportError("SMUpgradeTransfer.rollback", ex);
                if (!SMUpgradeTransfer.TransferAllPreservingIdentity(snapshot,
                        item => oldContainer.Remove(item), item => oldContainer.TryAdd(item, false),
                        item => newContainer.TryAdd(item, false), item => newContainer.Remove(item),
                        item => item.stackCount, out movedStacks, out movedCount, onErr))
                {
                    DrainContainerToPoolOrGround(newContainer, map, pos);
                    if (!newUnit.Destroyed) newUnit.Destroy(DestroyMode.Vanish);
                    return false;
                }

                // 2) Swap the building on the map with exception-safe rollback.
                oldUnit.SuppressEvacuateOnDespawn = true;
                try
                {
                    oldUnit.DeSpawn(DestroyMode.Vanish);
                    Thing spawned = GenSpawn.Spawn(newUnit, pos, map, rot, WipeMode.Vanish, false);
                    if (spawned == null || !newUnit.Spawned)
                    {
                        RollbackFailedSwap(oldUnit, newUnit, oldContainer, newContainer, map, pos, rot, tgt.defName, onErr);
                        return false;
                    }

                    // 3) Inherit player-visible state.
                    newUnit.SetForbidden(wasForbidden, false);
                    CompFlickable newFlick = newUnit.GetComp<CompFlickable>();
                    if (newFlick != null) newFlick.SwitchIsOn = switchWasOn;
                    CompSMBreathingLight newLight = newUnit.GetComp<CompSMBreathingLight>();
                    if (newLight != null && customColor.HasValue) newLight.CustomColorOverride = customColor;
                    CompPowerTrader newPower = newUnit.GetComp<CompPowerTrader>();
                    if (wasPowered && switchWasOn && newPower != null && newPower.PowerNet != null &&
                        (newPower.PowerNet.HasActivePowerSource || newPower.PowerNet.CurrentStoredEnergy() > 0f)) newPower.PowerOn = true;

                    // 4) Consume delivered materials, clear upgrade state, retire the old building.
                    deliveredMaterials?.ClearAndDestroyContents(DestroyMode.Vanish);
                    upgrading = false; targetDef = null; workDone = 0f;
                    if (!oldUnit.Destroyed) oldUnit.Destroy(DestroyMode.Vanish);
                    MapComponent_StoragePool.Get(map)?.MarkDirty();
                    map.resourceCounter?.UpdateResourceCounts();
                    if (wasSelected) Find.Selector?.Select(newUnit, false, false);
                    Messages.Message("SM_UpgradeComplete".Translate(oldLabel, newUnit.LabelCap), newUnit, MessageTypeDefOf.PositiveEvent, false);
                    return true;
                }
                catch (Exception ex)
                {
                    Bootstrap.ReportError("CompSMUpgradeInProgress.CompleteUpgrade", ex);
                    if (newUnit.Spawned)
                    {
                        // New unit is already live on map with all items: finish retiring old unit cleanly.
                        deliveredMaterials?.ClearAndDestroyContents(DestroyMode.Vanish);
                        upgrading = false; targetDef = null; workDone = 0f;
                        if (!oldUnit.Destroyed) oldUnit.Destroy(DestroyMode.Vanish);
                        MapComponent_StoragePool.Get(map)?.MarkDirty();
                        return true;
                    }
                    RollbackFailedSwap(oldUnit, newUnit, oldContainer, newContainer, map, pos, rot, tgt.defName, onErr);
                    return false;
                }
            }
            finally { oldUnit.SuppressEvacuateOnDespawn = false; isCompletingUpgrade = false; }
        }

        private static void RollbackFailedSwap(
            Building_SMStorageUnit oldUnit, Building_SMStorageUnit newUnit,
            ThingOwner<Thing> oldContainer, ThingOwner<Thing> newContainer,
            Map map, IntVec3 pos, Rot4 rot, string targetDefName, Action<Exception> onErr)
        {
            List<Thing> backSnapshot = new List<Thing>(newContainer.Count);
            for (int i = 0; i < newContainer.Count; i++) if (newContainer[i] != null) backSnapshot.Add(newContainer[i]);
            int backStacks; long backCount;
            SMUpgradeTransfer.TransferAllPreservingIdentity(backSnapshot,
                item => newContainer.Remove(item), item => newContainer.TryAdd(item, false),
                item => oldContainer.TryAdd(item, false), item => oldContainer.Remove(item),
                item => item.stackCount, out backStacks, out backCount, onErr);
            // Rescue any stragglers before destroying newUnit so zero items can ever vanish.
            DrainContainerToPoolOrGround(newContainer, map, pos);
            if (!oldUnit.Spawned && !oldUnit.Destroyed && map != null)
            {
                try { GenSpawn.Spawn(oldUnit, pos, map, rot, WipeMode.Vanish, false); }
                catch (Exception ex) { Bootstrap.ReportError("CompSMUpgradeInProgress.RollbackRespawn", ex); }
            }
            if (!oldUnit.Spawned)
            {
                DrainContainerToPoolOrGround(oldContainer, map, pos);
                Log.Error("[StorageMechanism] Upgrade swap failed for " + targetDefName + " at " + pos + "; respawn failed, rescued stored items.");
            }
            else
            {
                Log.Error("[StorageMechanism] Upgrade swap failed for " + targetDefName + " at " + pos + "; rolled back to original unit.");
            }
            if (!newUnit.Destroyed) newUnit.Destroy(DestroyMode.Vanish);
            MapComponent_StoragePool.Get(map)?.MarkDirty();
        }

        private static void DrainContainerToPoolOrGround(ThingOwner<Thing> container, Map map, IntVec3 pos)
        {
            if (container == null || container.Count == 0) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            for (int i = container.Count - 1; i >= 0; i--)
            {
                if (i >= container.Count) continue;
                Thing item = container[i];
                if (item == null || item.Destroyed) { container.Remove(item); continue; }
                container.Remove(item);
                if (pool != null) { pool.RescueOrphan(item, pos); continue; }
                if (map != null && pos.IsValid && pos.InBounds(map))
                    GenPlace.TryPlaceThing(item, pos, map, ThingPlaceMode.Near);
            }
        }

        private void RefundDeliveredMaterials(Map map, IntVec3 origin)
        {
            if (deliveredMaterials == null || deliveredMaterials.Count == 0) return;
            if (map == null) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            for (int i = deliveredMaterials.Count - 1; i >= 0; i--)
            {
                if (i >= deliveredMaterials.Count) continue;
                Thing item = deliveredMaterials[i];
                if (item == null) continue;
                if (item.Destroyed) { deliveredMaterials.Remove(item); continue; }
                try
                {
                    bool handled = false;
                    if (SMSafeDropResolver.TryResolveDropCell(map, origin, item, out IntVec3 safeCell, out _) &&
                        deliveredMaterials.TryDrop(item, safeCell, map, ThingPlaceMode.Direct, out _,
                            (dropped, amount) => pool?.GrantReabsorbLease(dropped)))
                    {
                        handled = true;
                    }
                    if (!handled && pool != null && pool.TryStoreFromOwner(deliveredMaterials, item, item.stackCount) > 0 &&
                        (item.Destroyed || !deliveredMaterials.Contains(item))) handled = true;
                    if (handled) continue;
                    // Fail-closed against vacuum dumping: rescue into pool recoveryContainer when no safe drop cell exists.
                    if (pool != null)
                    {
                        deliveredMaterials.Remove(item);
                        pool.RescueOrphan(item, origin);
                        continue;
                    }
                    if (origin.IsValid && origin.InBounds(map) &&
                        deliveredMaterials.TryDrop(item, origin, map, ThingPlaceMode.Near, out Thing fallback) && fallback != null)
                        pool?.GrantReabsorbLease(fallback);
                }
                catch (Exception ex) { Log.Error("[StorageMechanism] Failed to refund upgrade material: " + ex); }
            }
        }

        private static List<SMUpgradeCostEntry> ToCostEntries(List<ThingDefCountClass> list)
        {
            List<SMUpgradeCostEntry> result = new List<SMUpgradeCostEntry>();
            if (list == null) return result;
            for (int i = 0; i < list.Count; i++)
            {
                ThingDefCountClass e = list[i];
                if (e != null && e.thingDef != null && e.count > 0) result.Add(new SMUpgradeCostEntry(e.thingDef.defName, e.count));
            }
            return result;
        }

        private static ThingDef ResolveCostDef(List<ThingDefCountClass> list, string defName)
        {
            if (string.IsNullOrEmpty(defName)) return null;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    ThingDefCountClass e = list[i];
                    if (e != null && e.thingDef != null && e.thingDef.defName == defName) return e.thingDef;
                }
            }
            return DefDatabase<ThingDef>.GetNamedSilentFail(defName);
        }

        private void RestoreDetachedPiece(Thing piece, ThingOwner origin)
        {
            if (piece == null || piece.Destroyed || piece.stackCount <= 0) return;
            try
            {
                if (origin != null && !piece.Spawned && piece.holdingOwner == null && origin.TryAdd(piece, true)) return;
                if (piece.Spawned || piece.holdingOwner != null || parent == null || parent.Map == null) return;
                var pool = MapComponent_StoragePool.Get(parent.Map);
                if (!GenPlace.TryPlaceThing(piece, parent.Position, parent.Map, ThingPlaceMode.Near,
                    (dropped, amount) => pool?.GrantReabsorbLease(dropped)))
                    pool?.RescueOrphan(piece, parent.Position);
            }
            catch (Exception ex) { Bootstrap.ReportError("CompSMUpgradeInProgress.RestoreDetachedPiece", ex); }
        }

        private static void EnsureBarMaterials()
        {
            if (buildingFillMat == null) buildingFillMat = SolidColorMaterials.SimpleSolidColorMaterial(BuildingBarColor);
            if (waitingFillMat == null) waitingFillMat = SolidColorMaterials.SimpleSolidColorMaterial(WaitingBarColor);
            if (barUnfilledMat == null) barUnfilledMat = SolidColorMaterials.SimpleSolidColorMaterial(UnfilledBarColor);
        }

        private float MaterialFillFraction()
        {
            IReadOnlyList<ThingDefCountClass> costs = GetRequiredCosts();
            if (costs == null || costs.Count == 0) return 1f;
            long total = 0L; long have = 0L;
            for (int i = 0; i < costs.Count; i++)
            {
                ThingDefCountClass e = costs[i];
                if (e == null || e.thingDef == null || e.count <= 0) continue;
                total += e.count; have += Math.Min(e.count, GetDeliveredCount(e.thingDef));
            }
            if (total <= 0L) return 1f;
            return Mathf.Clamp01((float)have / (float)total);
        }

        private static Texture2D ResolveIcon(ThingDef def)
        {
            string path = def != null ? def.uiIconPath : null;
            Texture2D tex = !string.IsNullOrEmpty(path) ? ContentFinder<Texture2D>.Get(path, false) : null;
            if (tex == null && def != null) tex = def.uiIcon;
            return tex ?? (Texture2D)BaseContent.BadTex;
        }

        private int ComputeTargetSlots()
        {
            ThingDef tgt = EffectiveTargetDef;
            if (tgt == null) return 0;
            SMUnitExtension ext = tgt.GetModExtension<SMUnitExtension>();
            if (ext != null && ext.isInfiniteCapacity) return int.MaxValue;
            float mult = StorageMechanismMod.Settings != null ? StorageMechanismMod.Settings.slotMultiplier : SMCapacityMath.DefaultMultiplier;
            return SMCapacityMath.ComputeUnitSlots(ext != null ? ext.slotCapacity : 64, mult);
        }

        private string FormatTargetSlots()
        {
            ThingDef tgt = EffectiveTargetDef;
            SMUnitExtension ext = tgt?.GetModExtension<SMUnitExtension>();
            return SMFormat.Capacity(ComputeTargetSlots(), ext != null && ext.isInfiniteCapacity);
        }

        private string BuildCostSummary(bool onlyMissing)
        {
            IReadOnlyList<ThingDefCountClass> costs = GetRequiredCosts();
            if (costs == null || costs.Count == 0) return "SM_UpgradeCostNone".Translate();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < costs.Count; i++)
            {
                ThingDefCountClass e = costs[i];
                if (e == null || e.thingDef == null) continue;
                int count = onlyMissing ? GetMissingCount(e.thingDef) : e.count;
                if (count <= 0) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(e.thingDef.LabelCap).Append(" x").Append(SMFormat.Exact(count));
            }
            return sb.Length > 0 ? sb.ToString() : "SM_UpgradeCostNone".Translate();
        }
    }
}
