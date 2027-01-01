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

        private static int CountLockedStacks(MapComponent_StoragePool pool, DisplayRow row)
        {
            if (pool?.Ops == null || row == null || row.Stacks.Count == 0) return 0;
            if (row.Def != null && pool.Ops.Get(row.Def.defName)?.locked == true) return row.Stacks.Count;
            int count = 0;
            for (int i = 0; i < row.Stacks.Count; i++)
            {
                Thing s = row.Stacks[i];
                if (s != null && pool.Ops.pins.Contains(s.thingIDNumber)) count++;
            }
            return count;
        }

        private bool IsRowLocked(MapComponent_StoragePool pool, DisplayRow row)
            => CountLockedStacks(pool, row) > 0;

        private bool IsSingleUniqueRow(DisplayRow row)
            => row?.Def != null && (separateStacks || row.Def.stackLimit == 1) && row.Stacks.Count == 1 && row.Representative != null;

        private string GetLockButtonLabel(MapComponent_StoragePool pool, DisplayRow row)
        {
            if (pool?.Ops == null || row?.Def == null) return "SM_InvLockAll".Translate();
            bool defLocked = pool.Ops.Get(row.Def.defName)?.locked == true;
            if (defLocked) return "SM_InvUnlockAll".Translate();
            int lockedCount = CountLockedStacks(pool, row);
            if (IsSingleUniqueRow(row)) return (lockedCount > 0 ? "SM_InvUnlockItem" : "SM_InvLockItem").Translate();
            if (lockedCount > 0) return "SM_InvLockPartial".Translate(lockedCount, row.Stacks.Count);
            return "SM_InvLockAll".Translate();
        }

        private string GetUnavailableReasonKey(MapComponent_StoragePool pool, DisplayRow row)
        {
            bool silent = pool != null && !pool.AllowsAutoWithdraw;
            bool locked = IsRowLocked(pool, row);
            SMDirective rule = pool?.Ops?.Get(row?.Def?.defName);
            bool hasKeep = rule != null && rule.keep > 0;
            bool hasClaims = !silent && !locked && !hasKeep && row != null && row.AvailableTotal < row.TotalCount;
            return SMInventoryVisuals.ExplainUnavailableReasonKey(silent, locked, hasKeep, hasClaims);
        }

        private DisplayRow ResolveSelectedRow()
        {
            if (string.IsNullOrEmpty(selectedRowKey)) return null;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].RowKey == selectedRowKey) return rows[i];
            }
            return null;
        }

        private static Thing EnsureLiveRepresentative(DisplayRow row)
        {
            Thing rep = row.Representative;
            if (rep != null && !rep.Destroyed && rep.stackCount > 0) return rep;
            for (int k = 0; k < row.Stacks.Count; k++)
            {
                Thing candidate = row.Stacks[k];
                if (candidate != null && !candidate.Destroyed && candidate.stackCount > 0)
                {
                    row.Representative = candidate;
                    return candidate;
                }
            }
            return null;
        }

        private void HandleSearchFocusShortcut()
        {
            Event ev = Event.current;
            if (ev == null || ev.type != EventType.KeyDown) return;
            if ((ev.control || ev.command) && ev.keyCode == KeyCode.F)
            {
                GUI.FocusControl(SearchControlName);
                ev.Use();
            }
            else if ((ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter) &&
                     GUI.GetNameOfFocusedControl() == SearchControlName)
            {
                UI.UnfocusCurrentControl();
                ev.Use();
            }
        }

        private float DrawRowStatusBadges(MapComponent_StoragePool pool, DisplayRow row, Rect rowRect, float rightEdge)
        {
            float cursor = rightEdge;
            float bw = 26f;
            float bh = 18f;
            float by = rowRect.y + (rowRect.height - bh) * 0.5f;

            SMDirective rule = pool?.Ops?.Get(row.Def.defName);
            if (rule != null && rule.sell)
            {
                cursor -= bw;
                SMInventoryVisuals.DrawStatusBadge(new Rect(cursor, by, bw, bh),
                    "SM_BadgeSell".Translate(), SMInventoryVisuals.SellLime, "SM_BadgeSellTip".Translate());
                cursor -= 3f;
            }
            if (rule != null && rule.keep > 0)
            {
                cursor -= bw;
                SMInventoryVisuals.DrawStatusBadge(new Rect(cursor, by, bw, bh),
                    "SM_BadgeKeep".Translate(), SMInventoryVisuals.KeepGold,
                    "SM_BadgeKeepTip".Translate(SMFormat.Exact(rule.keep)));
                cursor -= 3f;
            }
            if (IsRowLocked(pool, row))
            {
                cursor -= bw;
                SMInventoryVisuals.DrawStatusBadge(new Rect(cursor, by, bw, bh),
                    "SM_InvLockShort".Translate(), LockedTint, GetLockButtonLabel(pool, row));
                cursor -= 3f;
            }
            if (IsRowFavorite(row))
            {
                cursor -= bw;
                SMInventoryVisuals.DrawStatusBadge(new Rect(cursor, by, bw, bh),
                    "SM_InvPinShort".Translate(), PinnedTint, "SM_InvMenuUnpin".Translate());
                cursor -= 3f;
            }
            if (row.Representative is MinifiedThing)
            {
                cursor -= bw;
                SMInventoryVisuals.DrawStatusBadge(new Rect(cursor, by, bw, bh),
                    "SM_BadgeInstall".Translate(), SMInventoryVisuals.InstallGreen, "SM_InvMenuInstall".Translate());
                cursor -= 3f;
            }
            return rightEdge - cursor;
        }

        private void UnlockAllOfType(MapComponent_StoragePool pool, DisplayRow row)
        {
            if (pool?.Ops == null || row?.Def == null) return;
            SMDirective r = pool.Ops.Get(row.Def.defName);
            if (r != null) r.locked = false;
            // The row can be filtered by label, search or stack ID. Include offline units too.
            foreach (var unit in pool.Units)
            {
                if (unit?.InnerContainer == null) continue;
                foreach (Thing item in unit.InnerContainer)
                    if (item?.def == row.Def) pool.Ops.pins.Remove(item.thingIDNumber);
            }
            pool.MarkDirty();
            cachedRevision = -1;
        }

        private void LockDefCategory(MapComponent_StoragePool pool, DisplayRow row)
        {
            if (pool?.Ops == null || row?.Def == null) return;
            SMDirective r = pool.Ops.Ensure(row.Def.defName);
            r.locked = true;
            pool.MarkDirty();
            cachedRevision = -1;
        }

        private void ToggleRowLock(MapComponent_StoragePool pool, DisplayRow row)
        {
            if (pool?.Ops == null || row?.Def == null) return;
            bool defLocked = pool.Ops.Get(row.Def.defName)?.locked == true;
            if (defLocked) { UnlockAllOfType(pool, row); return; }
            if (IsSingleUniqueRow(row))
            {
                int id = row.Representative.thingIDNumber;
                if (!pool.Ops.pins.Remove(id)) pool.Ops.pins.Add(id);
                pool.MarkDirty();
                cachedRevision = -1;
                return;
            }
            if (CountLockedStacks(pool, row) > 0)
            {
                foreach (Thing item in row.Stacks)
                    if (item != null) pool.Ops.pins.Remove(item.thingIDNumber);
                pool.MarkDirty();
                cachedRevision = -1;
                return;
            }
            LockDefCategory(pool, row);
        }

        private void ToggleRowFavorite(DisplayRow row)
        {
            if (row?.Def == null || StorageMechanismMod.Settings == null) return;
            StorageMechanismMod.Settings.ToggleFavorite(row.Def.defName);
            StorageMechanismMod.Settings.Write();
            ResetRowOrder();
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
                    ResetRowOrder();
                }));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private void OpenQuickFilterMenu(MapComponent_StoragePool pool)
        {
            List<FloatMenuOption> opts = new List<FloatMenuOption>(6);
            for (int i = 0; i < 4; i++)
            {
                SMInventoryQuickFilter f = (SMInventoryQuickFilter)i;
                string mark = quickFilter == f ? "* " : "";
                opts.Add(new FloatMenuOption(mark + SMInventoryVisuals.GetQuickFilterKey(f).Translate(), () =>
                {
                    quickFilter = f;
                    ResetRowOrder();
                }));
            }
            opts.Add(new FloatMenuOption(SMDialogControls.MapFilterLabel(pool), () =>
            {
                Find.WindowStack.Add(new Dialog_SMStorageFilter(map));
            }));
            if (Prefs.DevMode)
            {
                opts.Add(new FloatMenuOption("SM_DevDiagOpenBtn".Translate(), () =>
                {
                    Find.WindowStack.Add(new Dialog_SMDevDiagnostics(map));
                }));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private void OpenRowContextMenu(MapComponent_StoragePool pool, DisplayRow row)
        {
            if (pool == null || row?.Def == null) return;
            List<FloatMenuOption> opts = new List<FloatMenuOption>(5);
            if (row.AvailableTotal > 0)
            {
                opts.Add(new FloatMenuOption("SM_InvMenuWithdraw".Translate(), () => OpenDumpSlider(pool, row)));
                if (row.Representative is MinifiedThing)
                {
                    opts.Add(new FloatMenuOption("SM_InvMenuInstall".Translate(), () => WithdrawAndInstallMinified(pool, row)));
                }
            }
            bool defLocked = pool.Ops?.Get(row.Def.defName)?.locked == true;
            int lockedCount = CountLockedStacks(pool, row);
            if (defLocked)
            {
                opts.Add(new FloatMenuOption("SM_InvUnlockAll".Translate(), () => UnlockAllOfType(pool, row)));
            }
            else if (IsSingleUniqueRow(row))
            {
                opts.Add(new FloatMenuOption((lockedCount > 0 ? "SM_InvUnlockItem" : "SM_InvLockItem").Translate(),
                    () => ToggleRowLock(pool, row)));
                opts.Add(new FloatMenuOption("SM_InvLockAll".Translate(), () => LockDefCategory(pool, row)));
            }
            else if (lockedCount > 0)
            {
                opts.Add(new FloatMenuOption("SM_InvUnlockAll".Translate(), () => UnlockAllOfType(pool, row)));
                opts.Add(new FloatMenuOption("SM_InvLockAll".Translate(), () => LockDefCategory(pool, row)));
            }
            else
            {
                opts.Add(new FloatMenuOption("SM_InvLockAll".Translate(), () => LockDefCategory(pool, row)));
            }
            bool fav = IsRowFavorite(row);
            opts.Add(new FloatMenuOption((fav ? "SM_InvMenuUnpin" : "SM_InvMenuPin").Translate(),
                () => ToggleRowFavorite(row)));
            bool intakeOk = pool.IntakeFilter == null || pool.IntakeFilter.Allows(row.Def);
            opts.Add(new FloatMenuOption((intakeOk ? "SM_InvIntakeForbidBtn" : "SM_InvIntakeAllowBtn").Translate(),
                () => ToggleRowIntakeAllow(pool, row.Def)));
            opts.Add(new FloatMenuOption("SM_InvMenuConfigHub".Translate(), () =>
            {
                Dialog_SMControlHub.Open(map, dropCell, SMHubSection.Economy, 0, row.Def);
            }));
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private Pawn GetSingleSelectedPlayerPawn()
        {
            if (Find.Selector == null || Find.Selector.NumSelected != 1) return null;
            Pawn p = Find.Selector.SingleSelectedThing as Pawn;
            if (p == null || p.Dead || !p.Spawned || p.Map != map || p.Faction != Faction.OfPlayer || !p.IsColonistPlayerControlled)
                return null;
            return p;
        }

        private void AssignSelectedPawnToEquipOrWear(MapComponent_StoragePool pool, DisplayRow row, Pawn pawn)
        {
            if (pool == null || row == null || pawn == null || pawn.jobs == null) return;
            Thing candidate = null;
            for (int i = 0; i < row.Stacks.Count; i++)
            {
                Thing s = row.Stacks[i];
                if (s != null && !s.Destroyed && pool.AvailableToWithdraw(s, null) >= 1) { candidate = s; break; }
            }
            if (candidate == null) return;
            IntVec3 cell = pawn.Position.InBounds(map) ? pawn.Position : dropCell;
            if (!pool.TryWithdrawToGround(candidate, 1, cell, out Thing dropped, "SM_QuickEquip", ThingPlaceMode.Near) ||
                dropped == null || dropped.Destroyed)
                return;
            pool.GrantReabsorbLease(dropped, 2400);
            JobDef jdef = dropped.def.IsApparel ? JobDefOf.Wear : JobDefOf.Equip;
            if (jdef != null && pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(jdef, dropped), Verse.AI.JobTag.Misc))
            {
                Messages.Message("SM_InvQuickEquipMsg".Translate(pawn.LabelShortCap, dropped.LabelShortCap), pawn, MessageTypeDefOf.NeutralEvent, false);
            }
            cachedRevision = -1;
        }

        private void ToggleRowIntakeAllow(MapComponent_StoragePool pool, ThingDef def)
        {
            if (pool == null || def == null) return;
            ThingFilter next = new ThingFilter();
            if (pool.IntakeFilter == null) next.SetAllowAll(null);
            else next.CopyAllowancesFrom(pool.IntakeFilter);
            bool cur = next.Allows(def);
            next.SetAllow(def, !cur);
            pool.SetIntakeFilter(next);
            Messages.Message((cur ? "SM_InvIntakeForbidMsg" : "SM_InvIntakeAllowMsg").Translate(def.LabelCap), MessageTypeDefOf.NeutralEvent, false);
            cachedRevision = -1;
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
            Find.WindowStack.WindowOfType<Dialog_SMControlHub>()?.Close();
            Find.Selector.ClearSelection();
            Find.Selector.Select(spawned, playSound: true, forceDesignatorDeselect: true);
            if (spawned is MinifiedThing)
            {
                Designator_Install install = new Designator_Install();
                Find.DesignatorManager.Select(install);
            }
        }

        private void OpenDumpSlider(MapComponent_StoragePool pool, DisplayRow row)
        {
            if (pool == null || row?.Def == null) return;
            int max = (int)Math.Min(int.MaxValue, row.AvailableTotal);
            if (max <= 0) return;
            HoldForWithdrawal(row);
            int start = Mathf.Clamp(row.Def.stackLimit > 0 ? row.Def.stackLimit : 1, 1, max);
            string title = "SM_DumpSliderTitle".Translate(row.Label, SMFormat.Exact(max)).ToString();
            Find.WindowStack.Add(new Dialog_SMWithdrawAmount(title, max, start,
                chosen => ExecuteBatchDump(pool, row, chosen)));
        }

        private void TriggerWithdrawAllWithConfirm(MapComponent_StoragePool pool, DisplayRow row)
        {
            int total = (int)Math.Min(int.MaxValue, row.AvailableTotal);
            if (total <= 0) return;
            HoldForWithdrawal(row);
            if (row.AvailableStackCount > 5)
            {
                string text = "SM_DumpConfirmBatch".Translate(row.Label, row.AvailableStackCount, SMFormat.Exact(row.AvailableTotal)).ToString();
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(text, () => ExecuteBatchDump(pool, row, total)));
            }
            else
            {
                ExecuteBatchDump(pool, row, total);
            }
        }

        private void HandleDumpClick(MapComponent_StoragePool pool, DisplayRow row)
        {
            if (pool == null || row?.Def == null) return;
            bool ctrl = Event.current != null && Event.current.control;
            bool shift = Event.current != null && Event.current.shift;
            int total = (int)Math.Min(int.MaxValue, row.AvailableTotal);
            if (total <= 0) return;
            if (ctrl) { ExecuteBatchDump(pool, row, 1); return; }
            if (shift) { TriggerWithdrawAllWithConfirm(pool, row); return; }
            ExecuteBatchDump(pool, row, Mathf.Min(Mathf.Max(1, row.Def.stackLimit), total));
        }

        private int ExecuteBatchDump(MapComponent_StoragePool pool, DisplayRow row, int count)
        {
            if (pool == null || row?.Def == null || count <= 0 || map == null || map.Disposed || map != Find.CurrentMap)
                return 0;
            HoldForWithdrawal(row);
            bool forbid = StorageMechanismMod.Settings?.vaultForbidOnWithdraw == true;
            int dumped = pool.TryDumpSnapshotWithOptions(row.Def, row.Stacks, count, dropCell, out string failKey, 1800, row.Label, forbid);
            cachedRevision = -1;
            if (dumped <= 0)
            {
                string key = !string.IsNullOrEmpty(failKey) ? failKey : "SM_DumpErrReserved";
                Messages.Message(key.Translate(), MessageTypeDefOf.RejectInput, false);
                return 0;
            }
            if (dumped < count)
                Messages.Message("SM_PartialWithdraw".Translate(row.Label, SMFormat.Exact(dumped), SMFormat.Exact(count)),
                    MessageTypeDefOf.CautionInput, false);
            else
                Messages.Message("SM_DumpSuccess".Translate(SMFormat.Exact(dumped), row.Label), MessageTypeDefOf.PositiveEvent, false);
            return dumped;
        }
    }
}
