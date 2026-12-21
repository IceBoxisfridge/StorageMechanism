using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Pure, headless-testable logic for S24 Crafter / Doctor Direct-Link Chip (Stage IV):
    // Locks & transfers bill ingredients / tending medicine atomically at job start (zero terminal walk)
    // while preserving normal work/surgery progress bars, quality, and skill XP, and preventing
    // Common Sense pre-hauling conflicts or mid-craft EMP supply loss.
    public static class SMDirectLinkLogic
    {
        public const int DirectBillReabsorbLeaseTicks = 3600; // 60s lease prevents hopper ping-pong

        public static bool CanUseDirectBillSupply(
            bool hasDirectLinkChip,
            bool directSettingEnabled,
            bool hasActivePoolUnit,
            bool hasActiveTerminal,
            bool allowsAutoWithdraw)
        {
            if (!allowsAutoWithdraw || !hasActivePoolUnit) return false;
            if (hasDirectLinkChip) return true;
            return directSettingEnabled && hasActiveTerminal;
        }

        public static bool ShouldSkipTerminalWalkForBill(bool hasDirectLinkChip, bool directSettingEnabled)
        {
            return hasDirectLinkChip || directSettingEnabled;
        }

        public static bool CanUseDirectTendMedicine(
            bool hasDirectLinkChip,
            bool hasActivePoolUnit,
            bool allowsAutoWithdraw,
            int neededMedCount)
        {
            return hasDirectLinkChip && hasActivePoolUnit && allowsAutoWithdraw && neededMedCount > 0;
        }

        public static int ComputeDirectMedTakeCount(int needed, int available, int stackLimit)
        {
            if (needed <= 0 || available <= 0 || stackLimit <= 0) return 0;
            return Math.Min(needed, Math.Min(available, stackLimit));
        }
    }

    // Stage IV Crafter / Doctor Direct-Link Chip implant (S24).
    public sealed class Hediff_SMDirectLinkChip : Hediff_Implant
    {
        private int totalDirectDeliveries;
        private string lastDeliveryLabel;

        public int TotalDirectDeliveries => totalDirectDeliveries;
        public string LastDeliveryLabel => lastDeliveryLabel;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref totalDirectDeliveries, "smDirectTotalDeliveries", 0);
            Scribe_Values.Look(ref lastDeliveryLabel, "smDirectLastLabel");
        }

        public void RecordDirectDelivery(string label)
        {
            totalDirectDeliveries++;
            if (!string.IsNullOrEmpty(label)) lastDeliveryLabel = label;
        }

        public override string TipStringExtra
        {
            get
            {
                StringBuilder sb = new StringBuilder();
                string baseTip = base.TipStringExtra;
                if (!string.IsNullOrEmpty(baseTip)) sb.AppendLine(baseTip);
                sb.Append("SM_DirectLinkTipCount".Translate(totalDirectDeliveries));
                if (!string.IsNullOrEmpty(lastDeliveryLabel))
                {
                    sb.AppendLine();
                    sb.Append("SM_DirectLinkTipLast".Translate(lastDeliveryLabel));
                }
                MapComponent_StoragePool pool = pawn?.Map != null ? MapComponent_StoragePool.Get(pawn.Map) : null;
                if (pool != null && !pool.AllowsAutoWithdraw)
                {
                    sb.AppendLine();
                    sb.Append("SM_ChipTipPausedSilent".Translate());
                }
                return sb.ToString().TrimEnd();
            }
        }
    }

    public static class SMDirectLinkHelper
    {
        private static HediffDef cachedDirectLinkDef;

        public static Hediff_SMDirectLinkChip GetActiveDirectLinkChip(Pawn pawn)
        {
            if (pawn == null || pawn.Dead || !pawn.Spawned || pawn.Map == null) return null;
            if (!pawn.RaceProps.Humanlike) return null;
            if (pawn.Faction != Faction.OfPlayer || !pawn.IsColonist) return null;
            if (pawn.IsPrisoner || pawn.HostileTo(Faction.OfPlayer) || pawn.IsQuestLodger()) return null;

            if (cachedDirectLinkDef == null)
            {
                cachedDirectLinkDef = DefDatabase<HediffDef>.GetNamedSilentFail("SM_DirectLinkChip");
            }
            if (cachedDirectLinkDef == null) return null;
            return pawn.health?.hediffSet?.GetFirstHediffOfDef(cachedDirectLinkDef) as Hediff_SMDirectLinkChip;
        }

        public static bool HasActiveDirectLinkChip(Pawn pawn)
        {
            return GetActiveDirectLinkChip(pawn) != null;
        }
    }

    internal static partial class SMDoBillPatches
    {
        private sealed class DirectBillState
        {
            public MapComponent_StoragePool Pool;
            public Hediff_SMDirectLinkChip Chip;
            public Pawn Pawn;
            public Thing Giver;
            public int TotalUnits;
            public List<int> VaultIndices;
            public List<Thing> OriginalTargets;
            public List<Thing> DroppedItems;
        }

        // Optional setting or Stage IV Direct-Link Chip: atomic job-start bill supply.
        private static bool WirelessDoBillPreToil(JobDriver_DoBill __instance, bool errorOnFailed, ref bool __result, out DirectBillState __state)
        {
            __state = null;
            Job job = __instance?.job;
            Pawn pawn = __instance?.pawn;
            if (job == null || pawn == null || job.targetQueueB == null || job.countQueue == null)
            {
                return true;
            }
            bool hasVaultItem = false;
            for (int i = 0; i < job.targetQueueB.Count; i++)
            {
                if (IsVaultStoredThing(job.targetQueueB[i].Thing))
                {
                    hasVaultItem = true;
                    break;
                }
            }
            if (!hasVaultItem)
            {
                return true;
            }

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            Thing giver = job.targetA.Thing;
            Hediff_SMDirectLinkChip chip = SMDirectLinkHelper.GetActiveDirectLinkChip(pawn);
            bool directSetting = StorageMechanismMod.Settings != null && StorageMechanismMod.Settings.directWorkbenchSupply;
            if (pool == null || giver == null ||
                !SMDirectLinkLogic.CanUseDirectBillSupply(chip != null, directSetting, pool.ActiveUnitCount > 0, pool.HasAnyActiveTerminal, pool.AllowsAutoWithdraw))
            {
                __result = false;
                return false;
            }

            IntVec3 placeCell = giver.InteractionCell.InBounds(pawn.Map) ? giver.InteractionCell : giver.Position;
            if (ingredientPlaceCellsDel != null)
            {
                foreach (IntVec3 c in ingredientPlaceCellsDel(giver))
                {
                    if (c.InBounds(pawn.Map) && c.Standable(pawn.Map) && !SMSafeDropResolver.IsCellInVacuum(pawn.Map, c))
                    {
                        placeCell = c;
                        break;
                    }
                }
            }

            ThingOwner<Thing> staging = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            List<int> vaultIndices = new List<int>(job.targetQueueB.Count);
            List<Thing> originalTargets = new List<Thing>(job.targetQueueB.Count);
            List<Thing> stagedItems = new List<Thing>(job.targetQueueB.Count);
            List<Thing> droppedList = new List<Thing>(job.targetQueueB.Count);
            bool prefixDroppedOk = false;
            int totalUnits = 0;

            try
            {
                for (int i = 0; i < job.targetQueueB.Count; i++)
                {
                    Thing t = job.targetQueueB[i].Thing;
                    if (!IsVaultStoredThing(t)) continue;
                    int count = i < job.countQueue.Count ? job.countQueue[i] : t.stackCount;
                    if (count <= 0 || !pool.IsStackUsable(t, pawn))
                    {
                        __result = false;
                        return false;
                    }
                    int got = pool.TryWithdrawToContainer(__instance, t, count, staging, out Thing recv);
                    if (got < count || recv == null || recv.Destroyed)
                    {
                        __result = false;
                        return false;
                    }
                    vaultIndices.Add(i);
                    originalTargets.Add(t);
                    stagedItems.Add(recv);
                    totalUnits += got;
                }

                for (int k = 0; k < stagedItems.Count; k++)
                {
                    Thing sItem = stagedItems[k];
                    if (!SMSafeDropResolver.TryResolveDropCell(pawn.Map, placeCell, sItem, out IntVec3 safeCell, out _, requireCurrentMap: false) ||
                        !staging.TryDrop(sItem, safeCell, pawn.Map, ThingPlaceMode.Direct, out Thing dropped) || dropped == null)
                    {
                        __result = false;
                        return false;
                    }
                    pool.GrantReabsorbLease(dropped, SMDirectLinkLogic.DirectBillReabsorbLeaseTicks);
                    droppedList.Add(dropped);
                    job.targetQueueB[vaultIndices[k]] = dropped;
                }

                prefixDroppedOk = true;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("WirelessDoBillPreToil", ex);
                __result = false;
                return false;
            }
            finally
            {
                if (!prefixDroppedOk)
                {
                    for (int r = 0; r < droppedList.Count; r++)
                    {
                        if (droppedList[r] != null && droppedList[r].Spawned) pool.TryStoreSpawned(droppedList[r]);
                    }
                    for (int k = 0; k < vaultIndices.Count && k < originalTargets.Count; k++)
                    {
                        job.targetQueueB[vaultIndices[k]] = originalTargets[k];
                    }
                    for (int s = staging.Count - 1; s >= 0; s--)
                    {
                        Thing rem = staging[s];
                        if (rem != null && !rem.Destroyed) pool.TryStoreFromOwner(staging, rem, rem.stackCount);
                    }
                    if (staging.Count > 0) pool.RescueAllFromTempOwner(staging, placeCell);
                }
            }

            __state = new DirectBillState
            {
                Pool = pool,
                Chip = chip,
                Pawn = pawn,
                Giver = giver,
                TotalUnits = totalUnits,
                VaultIndices = vaultIndices,
                OriginalTargets = originalTargets,
                DroppedItems = droppedList
            };
            return true;
        }

        private static void WirelessDoBillPreToilPost(JobDriver_DoBill __instance, bool __result, DirectBillState __state)
        {
            if (__state == null) return;
            if (__result)
            {
                if (__state.Chip != null && __state.TotalUnits > 0)
                {
                    __state.Chip.RecordDirectDelivery(__state.Giver != null ? __state.Giver.LabelShort : null);
                    __state.Pool?.RecordAudit(SMAuditKind.ChipDirectLink, __state.Giver?.def?.defName, __state.TotalUnits,
                        (__state.Pawn != null ? __state.Pawn.LabelShort : "pawn") + ":bill");
                }
                return;
            }
            Job job = __instance?.job;
            if (__state.DroppedItems != null && __state.Pool != null)
            {
                for (int r = 0; r < __state.DroppedItems.Count; r++)
                {
                    Thing d = __state.DroppedItems[r];
                    if (d != null && d.Spawned && !d.Destroyed) __state.Pool.TryStoreSpawned(d);
                }
            }
            if (job?.targetQueueB != null && __state.VaultIndices != null && __state.OriginalTargets != null)
            {
                for (int k = 0; k < __state.VaultIndices.Count && k < __state.OriginalTargets.Count; k++)
                {
                    int idx = __state.VaultIndices[k];
                    if (idx >= 0 && idx < job.targetQueueB.Count) job.targetQueueB[idx] = __state.OriginalTargets[k];
                }
            }
        }
    }
}
