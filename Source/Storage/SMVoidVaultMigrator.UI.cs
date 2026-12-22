using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public struct SMVoidVaultSnapshot
    {
        public bool VoidVaultPresent;
        public int StackCount;
        public long ItemCount;
        public int IneligibleStacks;
        public int ContainerCount;
    }

    public struct SMMigrationResult
    {
        public bool VoidVaultPresent;
        public bool NoActiveStorageUnit;
        public bool ReentrantRejected;
        public bool Aborted;
        public bool ConservationMismatch;
        public int MigratedFullStacks;
        public int MigratedPartialStacks;
        public long MigratedItems;
        public int RemainingStacks;
        public long RemainingItems;
        public int SkippedIneligibleStacks;
        public bool StoppedByCapacity;

        public int TotalMigratedStacks => MigratedFullStacks + MigratedPartialStacks;
    }

    // UI entry points for the VoidVault soft-reflection migrator: core gizmo,
    // confirmation dialog, and player-facing outcome messages.
    public static partial class SMVoidVaultMigrator
    {
        public static Command_Action CreateMigrateGizmo(Map map)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            Command_Action cmd = new Command_Action
            {
                defaultLabel = "SM_MigrateVVLabel".Translate(),
                defaultDesc = "SM_MigrateVVDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/MigrateVoidVault", false)
                    ?? ContentFinder<Texture2D>.Get("StorageMechanism/UI/VaultInventory", false)
                    ?? BaseContent.BadTex,
                action = delegate { OpenMigrationConfirmDialog(map); }
            };
            if (pool == null || pool.AcceptingUnitCount <= 0)
            {
                cmd.Disable("SM_MigrateVVDisabledNoActive".Translate());
            }
            return cmd;
        }

        private static void OpenMigrationConfirmDialog(Map map)
        {
            if (!SMFeatureGate.VoidVault) return;
            if (map == null || Find.CurrentMap != map)
            {
                Messages.Message("SM_MigrateVVMapChanged".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null || pool.AcceptingUnitCount <= 0)
            {
                Messages.Message("SM_MigrateVVDisabledNoActive".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            SMVoidVaultSnapshot snap = InspectMap(map);
            if (!snap.VoidVaultPresent || snap.StackCount <= 0)
            {
                Messages.Message("SM_MigrateVVEmpty".Translate(), MessageTypeDefOf.NeutralEvent, false);
                return;
            }
            pool.GetTotalSlotStats(out long usedSlots, out long totalSlots);
            bool inf = pool.HasInfiniteCapacity;
            long freeSlots = inf ? long.MaxValue : Math.Max(0L, totalSlots - usedSlots);
            TaggedString confirmText = "SM_MigrateVVConfirm".Translate(
                SMFormat.Exact(snap.StackCount),
                SMFormat.Exact(snap.ItemCount),
                SMFormat.Capacity(freeSlots, inf),
                SMFormat.Exact(usedSlots),
                SMFormat.Capacity(totalSlots, inf));
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(confirmText, delegate { ExecuteMigrationWithFeedback(map); }));
        }

        private static void ExecuteMigrationWithFeedback(Map map)
        {
            if (map == null || Find.Maps == null || !Find.Maps.Contains(map) || Find.CurrentMap != map)
            {
                Messages.Message("SM_MigrateVVMapChanged".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            SMMigrationResult res = MigrateMap(map);
            if (res.ReentrantRejected) return;
            if (res.Aborted || res.ConservationMismatch)
            {
                Messages.Message("SM_MigrateVVAborted".Translate(SMFormat.Exact(res.MigratedItems), SMFormat.Exact(res.RemainingItems)), MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (res.NoActiveStorageUnit)
            {
                Messages.Message("SM_MigrateVVDisabledNoActive".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (!res.VoidVaultPresent || (res.MigratedItems == 0 && res.RemainingStacks == 0 && res.SkippedIneligibleStacks == 0))
            {
                Messages.Message("SM_MigrateVVEmpty".Translate(), MessageTypeDefOf.NeutralEvent, false);
                return;
            }
            if (res.RemainingStacks == 0 && res.SkippedIneligibleStacks > 0)
            {
                Messages.Message(
                    "SM_MigrateVVHasIneligible".Translate(SMFormat.Exact(res.TotalMigratedStacks), SMFormat.Exact(res.MigratedItems), SMFormat.Exact(res.SkippedIneligibleStacks)),
                    MessageTypeDefOf.CautionInput, false);
                return;
            }
            if (res.RemainingStacks == 0)
            {
                string key = HasMigratableItemsOnAnyOtherMap(map) ? "SM_MigrateVVSuccessAllOtherMaps" : "SM_MigrateVVSuccessAll";
                Messages.Message(key.Translate(SMFormat.Exact(res.TotalMigratedStacks), SMFormat.Exact(res.MigratedItems)), MessageTypeDefOf.PositiveEvent, false);
                return;
            }
            if (res.MigratedItems > 0)
            {
                Messages.Message(
                    "SM_MigrateVVPartialFull".Translate(SMFormat.Exact(res.TotalMigratedStacks), SMFormat.Exact(res.MigratedItems), SMFormat.Exact(res.RemainingStacks), SMFormat.Exact(res.RemainingItems)),
                    MessageTypeDefOf.CautionInput, false);
            }
            else
            {
                Messages.Message("SM_MigrateVVNoneMovedFull".Translate(SMFormat.Exact(res.RemainingStacks), SMFormat.Exact(res.RemainingItems)), MessageTypeDefOf.RejectInput, false);
            }
        }
    }
}
