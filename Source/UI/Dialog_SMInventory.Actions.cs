using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public enum SMInventorySortMode
    {
        Available = 0,
        Name = 1,
        Quality = 2,
        MarketValue = 3,
        HitPoints = 4
    }

    public sealed partial class Dialog_SMInventory
    {
        private static readonly Color LockedTint = new Color(1f, 0.62f, 0.45f);
        private static readonly Color PinnedTint = new Color(0.40f, 0.92f, 0.81f);

        public static string GetSortKey(SMInventorySortMode mode)
        {
            switch (mode)
            {
                case SMInventorySortMode.Name: return "SM_SortName";
                case SMInventorySortMode.Quality: return "SM_SortQuality";
                case SMInventorySortMode.MarketValue: return "SM_SortValue";
                case SMInventorySortMode.HitPoints: return "SM_SortHitPoints";
                default: return "SM_SortAvailable";
            }
        }

        internal static float ComputeQualityScore(Thing t)
            => t != null && t.TryGetQuality(out QualityCategory q) ? (int)q : -1f;

        internal static float SafeMarketValue(Thing t)
        {
            if (t == null || t.Destroyed || StatDefOf.MarketValue == null) return 0f;
            try { return t.MarketValue; }
            catch { return 0f; }
        }

        internal static float ComputeHitPointsFraction(Thing t)
            => t != null && t.def != null && t.def.useHitPoints && t.MaxHitPoints > 0
                ? (float)t.HitPoints / t.MaxHitPoints : 2f;

        private bool IsRowFavorite(DisplayRow row)
            => row?.Def != null && StorageMechanismMod.Settings != null &&
               StorageMechanismMod.Settings.IsFavorite(row.Def.defName);

        private bool IsRowLocked(MapComponent_StoragePool pool, DisplayRow row)
        {
            if (pool?.Ops == null || row?.Def == null) return false;
            if (pool.Ops.Get(row.Def.defName)?.locked == true) return true;
            if (row.Stacks.Count == 1 && row.Representative != null)
                return pool.Ops.pins.Contains(row.Representative.thingIDNumber);
            return false;
        }

        private void ToggleRowLock(MapComponent_StoragePool pool, DisplayRow row)
        {
            if (pool?.Ops == null || row?.Def == null) return;
            SMDirective rule = pool.Ops.Get(row.Def.defName);
            bool defLocked = rule?.locked == true;
            bool singleUnique = (separateStacks || row.Def.stackLimit == 1) && row.Stacks.Count == 1 && row.Representative != null;
            if (singleUnique && !defLocked)
            {
                int id = row.Representative.thingIDNumber;
                if (!pool.Ops.pins.Remove(id)) pool.Ops.pins.Add(id);
            }
            else
            {
                SMDirective r = pool.Ops.Ensure(row.Def.defName);
                r.locked = !r.locked;
                if (!r.locked && row.Representative != null) pool.Ops.pins.Remove(row.Representative.thingIDNumber);
            }
            pool.MarkDirty();
            cachedRevision = -1;
        }

        private void ToggleRowFavorite(DisplayRow row)
        {
            if (row?.Def == null || StorageMechanismMod.Settings == null) return;
            StorageMechanismMod.Settings.ToggleFavorite(row.Def.defName);
            StorageMechanismMod.Instance?.WriteSettings();
            cachedRevision = -1;
        }

        private void OpenSortMenu()
        {
            List<FloatMenuOption> opts = new List<FloatMenuOption>(5);
            for (int i = 0; i < 5; i++)
            {
                SMInventorySortMode m = (SMInventorySortMode)i;
                opts.Add(new FloatMenuOption(GetSortKey(m).Translate(), () =>
                {
                    sortMode = m;
                    cachedRevision = -1;
                    scrollPos = Vector2.zero;
                }));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private void OpenRowContextMenu(MapComponent_StoragePool pool, DisplayRow row)
        {
            if (pool == null || row?.Def == null) return;
            List<FloatMenuOption> opts = new List<FloatMenuOption>(4);
            if (row.AvailableTotal > 0)
            {
                opts.Add(new FloatMenuOption("SM_InvMenuWithdraw".Translate(), () => OpenDumpSlider(pool, row)));
                if (row.Representative is MinifiedThing)
                {
                    opts.Add(new FloatMenuOption("SM_InvMenuInstall".Translate(), () => WithdrawAndInstallMinified(pool, row)));
                }
            }
            bool locked = IsRowLocked(pool, row);
            opts.Add(new FloatMenuOption((locked ? "SM_InvMenuUnlock" : "SM_InvMenuLock").Translate(),
                () => ToggleRowLock(pool, row)));
            bool fav = IsRowFavorite(row);
            opts.Add(new FloatMenuOption((fav ? "SM_InvMenuUnpin" : "SM_InvMenuPin").Translate(),
                () => ToggleRowFavorite(row)));
            opts.Add(new FloatMenuOption("SM_InvMenuConfigHub".Translate(), () =>
            {
                Dialog_SMControlHub.Open(map, dropCell, SMHubSection.Economy, 0, row.Def);
            }));
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private void WithdrawAndInstallMinified(MapComponent_StoragePool pool, DisplayRow row)
        {
            if (pool == null || row == null) return;
            Thing target = null;
            for (int i = 0; i < row.Stacks.Count; i++)
            {
                if (row.Stacks[i] is MinifiedThing mt && !mt.Destroyed && pool.IsStackUsable(mt, null) && pool.AvailableToWithdraw(mt, null) > 0)
                {
                    target = mt;
                    break;
                }
            }
            if (target == null) return;
            if (!SMSafeDropResolver.TryResolveDropCell(map, dropCell, target, out IntVec3 safeCell, out string failKey))
            {
                Messages.Message((failKey ?? "SM_DumpErrNoSafeCell").Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (!pool.TryWithdrawToGround(target, 1, safeCell, out Thing spawned, "install", ThingPlaceMode.Near) || spawned == null)
            {
                Messages.Message("SM_DumpErrReserved".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            pool.GrantReabsorbLease(spawned, 3600);
            Close();
            Find.Selector.ClearSelection();
            Find.Selector.Select(spawned, playSound: true, forceDesignatorDeselect: true);
            Designator_Install install = new Designator_Install();
            if (install.CanDesignateThing(spawned).Accepted)
            {
                Find.DesignatorManager.Select(install);
            }
        }

        private void DrawRowInlineActions(MapComponent_StoragePool pool, DisplayRow row, Rect rowRect, ref bool refreshNeeded)
        {
            bool fav = IsRowFavorite(row);
            Rect favRect = new Rect(rowRect.xMax - 152f, rowRect.y + 3f, 34f, 26f);
            Color prev = GUI.color;
            if (fav) GUI.color = PinnedTint;
            TooltipHandler.TipRegion(favRect, (fav ? "SM_InvMenuUnpin" : "SM_InvMenuPin").Translate());
            if (Widgets.ButtonText(favRect, "SM_InvPinShort".Translate()))
            {
                ToggleRowFavorite(row);
                refreshNeeded = true;
            }
            GUI.color = prev;

            bool locked = IsRowLocked(pool, row);
            Rect lockRect = new Rect(rowRect.xMax - 114f, rowRect.y + 3f, 42f, 26f);
            if (locked) GUI.color = LockedTint;
            TooltipHandler.TipRegion(lockRect, (locked ? "SM_InvMenuUnlock" : "SM_InvMenuLock").Translate());
            if (Widgets.ButtonText(lockRect, (locked ? "SM_InvLockShort" : "SM_InvUnlockShort").Translate()))
            {
                ToggleRowLock(pool, row);
                refreshNeeded = true;
            }
            GUI.color = prev;
        }
    }
}
