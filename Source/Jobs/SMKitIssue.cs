using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Orders use the game's jobs and reservations. Presets store def names only,
    // never world references or duplicate deep-saved items.
    internal static class SMKitIssue
    {
        internal static bool Weapon(ThingDef def) => def != null && def.IsWeapon && !def.IsApparel
            && def.equipmentType == EquipmentType.Primary && def.HasComp(typeof(CompEquippable));
        internal static bool Allowed(ThingDef def) => def != null && def.category == ThingCategory.Item
            && (Weapon(def) || def.IsApparel || def.IsMedicine);

        internal static bool Eligible(Pawn p, Map map) => p != null && p.Spawned && p.Map == map &&
            p.Faction == Faction.OfPlayer && p.IsFreeColonist && !p.Dead && !p.Downed && !p.InMentalState &&
            !p.IsQuestLodger() && p.jobs != null && p.equipment != null && p.apparel != null &&
            p.inventory != null && p.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation);

        internal static int Missing(int target, int owned, int free, int massLimit)
            => target <= owned || owned < 0 ? 0 : Math.Max(0, Math.Min(target - owned, Math.Min(free, massLimit)));

        private static int Owned(Pawn p, ThingDef def)
        {
            if (Weapon(def)) return p.equipment.Primary?.def == def ? 1 : 0;
            if (def.IsApparel) return p.apparel.WornApparel.Any(a => a.def == def) ? 1 : 0;
            return p.inventory.innerContainer.TotalStackCountOfDef(def);
        }

        internal static bool CanUse(Pawn pawn, Thing t, List<ThingDef> layers, List<int> issued = null)
        {
            if (t.def.IsMedicine) return !SMThingLedgerItemOps.IsUniqueInstance(t) || t.stackCount == 1;
            if (!EquipmentUtility.CanEquip(t, pawn)) return false;
            if (Weapon(t.def))
                return !pawn.WorkTagIsDisabled(WorkTags.Violent)
                    && (!t.def.IsRangedWeapon || !pawn.WorkTagIsDisabled(WorkTags.Shooting))
                    && string.IsNullOrEmpty(EquipmentUtility.GetPersonaWeaponConfirmationText(t, pawn))
                    && (pawn.equipment.Primary == null || pawn.equipment.Primary != pawn.equipment.bondedWeapon);
            if (!(t is Apparel a) || a.WornByCorpse || !a.PawnCanWear(pawn, ignoreGender: true)
                || !ApparelUtility.HasPartsToWear(pawn, a.def) || pawn.apparel.WouldReplaceLockedApparel(a)
                || (pawn.IsMutant && pawn.mutant.Def.disableApparel)) return false;
            foreach (ThingDef layer in layers)
                if (!ApparelUtility.CanWearTogether(layer, a.def, pawn.RaceProps.body)) return false;
            foreach (Apparel worn in pawn.apparel.WornApparel)
            {
                if (ApparelUtility.CanWearTogether(a.def, worn.def, pawn.RaceProps.body)) continue;
                if ((pawn.outfits?.forcedHandler?.AllowedToAutomaticallyDrop(worn) == false && issued?.Contains(worn.thingIDNumber) != true) ||
                    (ModsConfig.BiotechActive && pawn.mechanitor != null)) return false;
            }
            return true;
        }

        private static Thing Select(MapComponent_StoragePool pool, Pawn pawn, ThingDef def, List<ThingDef> layers)
        {
            var stacks = pool.GetStacksOfDef(def);
            if (stacks == null) return null;
            Thing best = null;
            float bestScore = -1f;
            foreach (Thing t in stacks)
            {
                if (!pool.IsStackUsable(t, pawn) || pool.AvailableToWithdraw(t) <= 0 || !CanUse(pawn, t, layers)) continue;
                float score = def.IsMedicine ? pool.AvailableToWithdraw(t)
                    : (t.TryGetQuality(out QualityCategory quality) ? (float)quality * 2f : 0f)
                      + (def.useHitPoints ? (float)t.HitPoints / Math.Max(1, t.MaxHitPoints) : 1f);
                if (score > bestScore) { bestScore = score; best = t; }
            }
            return best;
        }

        private static bool IsPickup(Job job) => job != null && (job.def == JobDefOf.Equip ||
            job.def == JobDefOf.Wear || job.def == JobDefOf.TakeInventory);

        internal static bool Order(Pawn pawn, Thing item, int amount, bool first, bool automatic = false)
        {
            if (!pawn.CanReserveAndReach(item, PathEndMode.ClosestTouch, Danger.Some)) return false;
            JobDef action = item.def.IsMedicine ? JobDefOf.TakeInventory : item.def.IsApparel ? JobDefOf.Wear : JobDefOf.Equip;
            Job job = JobMaker.MakeJob(action, item);
            job.count = amount;
            job.checkEncumbrance = true;
            if (first && !automatic) return pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc, requestQueueing: true);
            // Several calls to TryTakeOrderedJob during the same idle frame can
            // clear the previous queued orders. Reserve subsequent jobs explicitly.
            job.playerForced = !automatic;
            if (!job.TryMakePreToilReservations(pawn, false))
            {
                pawn.ClearReservationsForJob(job);
                return false;
            }
            pawn.jobs.jobQueue.EnqueueLast(job, JobTag.Misc);
            return true;
        }

        internal static string Issue(MapComponent_StoragePool pool, Pawn pawn, SMGearPreset kit, SMOfficer tracked = null)
        {
            if (pool == null || !pool.AllowsAutoWithdraw || pool.map == null || pool.map.Disposed ||
                !Eligible(pawn, pool.map) || kit == null || kit.items.Count == 0) return "SM_LogKitUnavailable".Translate();
            if (IsPickup(pawn.CurJob) || pawn.jobs.jobQueue.Count > 0) return "SM_LogQueued".Translate();
            ISMTerminal terminal = pool.FindNearestTerminal(pawn);
            if (terminal == null) return "SM_LogNoTerminal".Translate();
            IntVec3 origin = terminal.DropCell.IsValid ? terminal.DropCell : terminal.AccessCell;
            var layers = new List<ThingDef>();
            var skipped = new List<string>();
            int ordered = 0, satisfied = 0;
            float massFree = Math.Max(0f, MassUtility.FreeSpace(pawn));
            bool weaponPlanned = false;
            // Gear first, so medicine never borrows the weight of pending armor.
            for (int pass = 0; pass < 2; pass++)
            foreach (var line in kit.items)
            {
                ThingDef def = line.Def;
                if ((def?.IsMedicine == true) != (pass == 1)) continue;
                if (!Allowed(def) || (Weapon(def) && weaponPlanned)) { skipped.Add(line.item); continue; }
                if (Weapon(def)) weaponPlanned = true;
                int owned = Owned(pawn, def);
                int target = def.IsMedicine ? Math.Min(100, line.target) : 1;
                if (owned >= target)
                {
                    satisfied++;
                    if (def.IsApparel) layers.Add(def);
                    continue;
                }
                int remaining = target - owned;
                while (remaining > 0 && ordered < 20)
                {
                    Thing selected = Select(pool, pawn, def, layers);
                    if (selected == null) break;
                    float mass = selected.GetStatValue(StatDefOf.Mass);
                    int limit = def.IsMedicine && mass > 0f ? (int)Math.Min(100f, Math.Floor(massFree / mass)) : 100;
                    int ask = Missing(remaining, 0, Math.Min(def.stackLimit, pool.AvailableToWithdraw(selected)), limit);
                    if (ask <= 0 || !SMSafeDropResolver.TryResolveDropCell(pool.map, origin, selected,
                        out IntVec3 cell, out _, true, c => c.DistanceToSquared(origin) <= 36 &&
                            c.GetFirstItem(pool.map) == null && !c.IsForbidden(pawn) && pawn.CanReach(c, PathEndMode.OnCell, Danger.Some))) break;
                    if (!pool.TryWithdrawToGroundCounted(selected, ask, cell, out Thing placed, out int droppedCount, pawn, ThingPlaceMode.Direct) || placed == null) break;
                    pool.GrantReabsorbLease(placed, 15000);
                    if (!Order(pawn, placed, droppedCount, ordered == 0, tracked != null))
                    {
                        if (placed.Spawned && placed.Map == pool.map) pool.TryStoreSpawnedCount(placed, droppedCount);
                        break;
                    }
                    if (def.IsApparel) layers.Add(def);
                    if (tracked != null && !def.IsMedicine) tracked.issued.Add(placed.thingIDNumber);
                    massFree = Math.Max(0f, massFree - mass * droppedCount);
                    remaining -= droppedCount;
                    ordered++;
                }
                if (remaining > 0) skipped.Add(def.LabelCap + " ×" + remaining);
            }
            return "SM_LogKitResult".Translate(ordered, satisfied, skipped.Count).ToString() +
                (skipped.Count > 0 ? "  " + string.Join(", ", skipped) : "");
        }
    }
}
