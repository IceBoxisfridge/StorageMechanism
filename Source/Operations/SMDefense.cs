using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed partial class MapComponent_StoragePool
    {
        private int sweepCursor;
        private int remainingSweep;
        private int restoreCursor, outfitCursor;
        private static IEnumerable<Thing> Gear(Pawn p)
        {
            if (p.equipment?.Primary != null) yield return p.equipment.Primary;
            if (p.apparel != null) foreach (var a in p.apparel.WornApparel) yield return a;
        }

        private static bool SafeOrder(Pawn p) => p != null && !p.Drafted && p.Awake() &&
            p.jobs.jobQueue.Count == 0 && p.CurJob?.playerForced != true &&
            (p.mindState.IsIdle || p.CurJob == null || p.CurJob.def.isIdle);

        internal void DressOne()
        {
            if (ops.officers.Count == 0 || map == null || map.Disposed || !HasAnyActiveTerminal) return;
            for (int i = 0; i < ops.officers.Count; i++)
            {
                if (outfitCursor >= ops.officers.Count) outfitCursor = 0;
                var m = ops.officers[outfitCursor++];
                if (m.changed || m.loadout < 0 || m.loadout >= Logistics.kits.Count) continue;
                Pawn p = map.mapPawns.FreeColonistsSpawned.FirstOrDefault(x => x.thingIDNumber == m.pawnId);
                if (!SMKitIssue.Eligible(p,map) || !SafeOrder(p)) continue;
                m.original = Gear(p).Select(t => t.thingIDNumber).ToList();
                m.issued.Clear();
                SMKitIssue.Issue(this, p, Logistics.kits[m.loadout], m);
                m.changed = m.issued.Count > 0;
                if (!m.changed) m.original.Clear();
                return;
            }
        }
        private void RestoreOne()
        {
            if (!Operational || ops.officers.Count == 0) return;
            for (int n = 0; n < ops.officers.Count; n++)
            {
                if (restoreCursor >= ops.officers.Count) restoreCursor = 0;
                var m = ops.officers[restoreCursor++];
                if (!m.changed) continue;
                Pawn p = map.mapPawns.FreeColonistsSpawned.FirstOrDefault(x => x.thingIDNumber == m.pawnId);
                if (!SMKitIssue.Eligible(p,map) || !SafeOrder(p)) continue;
                var worn = Gear(p).ToList();
                var missing = m.original.Where(id => !worn.Any(x => x.thingIDNumber == id)).ToList();
                if (missing.Count > 0)
                {
                    // Never replace a different, player-selected item with a look-alike.
                    var term = FindNearestTerminal(p);
                    foreach (int id in missing)
                    {
                        Thing original = map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver)
                            .FirstOrDefault(x => x.thingIDNumber == id);
                        if (original == null && term != null)
                            original = GetIndexedStacks().Values.SelectMany(x => x).FirstOrDefault(x => x.thingIDNumber == id);
                        if (original == null || Pinned(original) || !SMKitIssue.CanUse(p, original, new List<ThingDef>(), m.issued)) continue;
                        if (original is Apparel)
                        {
                            bool protectedLayer = worn.OfType<Apparel>().Any(a => !m.issued.Contains(a.thingIDNumber) &&
                                !ApparelUtility.CanWearTogether(a.def, original.def, p.RaceProps.body));
                            if (protectedLayer) continue;
                        }
                        else if (p.equipment.Primary != null && !m.issued.Contains(p.equipment.Primary.thingIDNumber)) continue;
                        if (!original.Spawned)
                        {
                            if (!IsStackUsable(original,p) || term == null || !SafeStage(original,1,term.AccessCell,5,p.LabelShort,out _)) continue;
                        }
                        if (original.Spawned && !original.IsForbidden(p) && !original.IsBurning() &&
                            SMKitIssue.Order(p,original,1,true,true)) return;
                    }
                    continue;
                }
                foreach (var t in worn)
                {
                    if (!m.issued.Contains(t.thingIDNumber)) continue;
                    if (t is Apparel a)
                    {
                        if (p.apparel.IsLocked(a) || (ModsConfig.BiotechActive && p.mechanitor != null)) continue;
                        p.jobs.jobQueue.EnqueueLast(JobMaker.MakeJob(JobDefOf.RemoveApparel, a), JobTag.Misc);
                    }
                    else if (p.equipment.bondedWeapon != t)
                        p.jobs.jobQueue.EnqueueLast(JobMaker.MakeJob(JobDefOf.DropEquipment, t), JobTag.Misc);
                    return;
                }
                m.original.Clear(); m.issued.Clear(); m.changed = false;
            }
        }

        private void DefenseTick(int tick)
        {
            bool threat = GenHostility.AnyHostileActiveThreatToPlayer(map);
            if (threat || ReadinessMode == SMReadinessMode.CombatDefense)
            {
                ops.alarm = true; ops.quietSince = -1; ops.pendingSweep = false;
                return;
            }
            if (ops.alarm)
            {
                if (ops.quietSince < 0) ops.quietSince = tick;
                if (tick - ops.quietSince < 600) return;
                ops.alarm = false;
                ops.pendingSweep = ops.sweep; sweepCursor = 0; remainingSweep = 0;
            }
            if (!Operational) return;
            if (ops.officers.Any(m => m.changed)) RestoreOne();
            if (ops.pendingSweep && ops.sweep) SweepBatch();
            else if (!ops.sweep) { ops.pendingSweep = false; remainingSweep = 0; }
        }

        internal int SweepBatch()
        {
            if (!Operational || ReadinessMode != SMReadinessMode.Normal || GenHostility.AnyHostileActiveThreatToPlayer(map)) return 0;
            var items = map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver);
            if (remainingSweep <= 0) remainingSweep = items.Count;
            int done = 0;
            for (int i = 0; i < 100 && done < 6 && items.Count > 0 && remainingSweep > 0; i++)
            {
                remainingSweep--;
                if (sweepCursor <= 0 || sweepCursor > items.Count) sweepCursor = items.Count;
                Thing t = items[--sweepCursor];
                if (t == null || !t.Spawned || t.Map != map || t.Destroyed || t.def.category != ThingCategory.Item ||
                    t.Position.Fogged(map) || t.IsForbidden(Faction.OfPlayer) || t.IsBurning() || t.IsInAnyStorage() ||
                    Pinned(t) || !AllowsIntake(t) || IsProtectedFromReabsorb(t) || t is Corpse ||
                    map.reservationManager.IsReservedByAnyoneOf(t, Faction.OfPlayer) ||
                    map.physicalInteractionReservationManager.IsReserved(t)) continue;
                bool ammo = t.def.projectileWhenLoaded != null || t.def.defName.StartsWith("Ammo_", StringComparison.Ordinal);
                if (!t.def.IsWeapon && !ammo && !t.def.IsApparel && t.def != ThingDefOf.Gold) continue;
                if (ops.officers.Any(o => o.issued.Contains(t.thingIDNumber) || o.original.Contains(t.thingIDNumber))) continue;
                if (!SMBlackMarketEngine.IsEligibleForBlackMarketSale(t)) continue;
                if (!NearNetwork(t.Position, 30)) continue;
                if (TryStoreSpawned(t) > 0) done++;
            }
            ops.pendingSweep = ops.sweep && remainingSweep > 0 && items.Count > 0;
            return done;
        }

        internal bool NearNetwork(IntVec3 cell, int radius)
        {
            int range = radius * radius;
            foreach (var u in units) if (u != null && u.IsActive && u.Position.DistanceToSquared(cell) <= range) return true;
            foreach (var t in terminals) if (t != null && t.IsActive && t.IsAccessUsable &&
                t.AccessCell.DistanceToSquared(cell) <= range) return true;
            return false;
        }

        internal bool AidDoctor(int tick)
        {
            if (tick < ops.readyAid || !AllowsAmmoAndCombatMed) return false;
            var people = map.mapPawns.FreeColonistsSpawned;
            foreach (var patient in people)
            {
                if (patient.Dead || patient.health.hediffSet.BleedRateTotal < 0.1f ||
                    !patient.health.hediffSet.hediffs.Any(h => h is Hediff_Injury inj && inj.Bleeding && inj.TendableNow())) continue;
                MedicalCareCategory care = patient.playerSettings?.medCare ?? MedicalCareCategory.Best;
                Pawn doctor = people.Where(p => p != patient && SMKitIssue.Eligible(p,map) && !p.Drafted && p.Awake() &&
                    p.workSettings?.WorkIsActive(WorkTypeDefOf.Doctor) == true &&
                    p.Position.DistanceToSquared(patient.Position) <= 625 && NearNetwork(p.Position,30) &&
                    p.CanReach(patient,PathEndMode.Touch,Danger.Some))
                    .OrderBy(p => p.Position.DistanceToSquared(patient.Position)).FirstOrDefault();
                if (doctor == null || doctor.inventory.innerContainer.Any(t => t.def.IsMedicine && care.AllowsMedicine(t.def))) continue;
                var best = GetIndexedStacks().Where(pair => pair.Key.IsMedicine && care.AllowsMedicine(pair.Key))
                    .SelectMany(pair => pair.Value).Where(t => IsStackUsable(t,doctor) && AvailableToWithdraw(t)>0 &&
                        !MassUtility.WillBeOverEncumberedAfterPickingUp(doctor,t,1))
                    .OrderByDescending(t => t.GetStatValue(StatDefOf.MedicalPotency)).FirstOrDefault();
                if (best == null) continue;
                if (TryWithdrawToContainer(doctor,best,1,doctor.inventory.innerContainer,out _) != 1) continue;
                ops.readyAid = tick + 1200;
                Messages.Message("SM_OAidSent".Translate(doctor.LabelShort, patient.LabelShort), doctor, MessageTypeDefOf.NeutralEvent, false);
                return true;
            }
            return false;
        }

        internal sealed class SMMissingGearEntry
        {
            public int ItemId;
            public string Label;
            public string ReasonKey;
            public string HolderName;
            public Thing LocateTarget;
        }

        internal List<SMMissingGearEntry> InspectMissingOriginals(Pawn p, SMOfficer m)
        {
            var result = new List<SMMissingGearEntry>();
            if (p == null || m == null || !m.changed || m.original.Count == 0) return result;
            var worn = Gear(p).ToList();
            foreach (int id in m.original)
            {
                if (worn.Any(x => x.thingIDNumber == id)) continue;
                Thing ground = map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver)
                    .FirstOrDefault(x => x.thingIDNumber == id);
                if (ground != null)
                {
                    string reason = Pinned(ground) ? "SM_OMissLocked"
                        : ground.IsForbidden(p) ? "SM_OMissForbidden"
                        : HasSlotConflict(p, ground, worn, m.issued) ? "SM_OMissOccupied"
                        : !SafeOrder(p) ? "SM_OMissBusy" : "SM_OMissGround";
                    result.Add(new SMMissingGearEntry { ItemId = id, Label = ground.LabelCapNoCount, ReasonKey = reason, LocateTarget = ground });
                    continue;
                }
                Thing inVault = GetIndexedStacks().Values.SelectMany(x => x).FirstOrDefault(x => x.thingIDNumber == id);
                if (inVault != null)
                {
                    string reason = Pinned(inVault) ? "SM_OMissLocked"
                        : HasSlotConflict(p, inVault, worn, m.issued) ? "SM_OMissOccupied"
                        : !SafeOrder(p) ? "SM_OMissBusy" : "SM_OMissVault";
                    result.Add(new SMMissingGearEntry { ItemId = id, Label = inVault.LabelCapNoCount, ReasonKey = reason });
                    continue;
                }
                Pawn holder = FindItemHolderOnMap(id, out Thing heldItem);
                if (holder != null && heldItem != null)
                {
                    result.Add(new SMMissingGearEntry
                    {
                        ItemId = id,
                        Label = heldItem.LabelCapNoCount,
                        ReasonKey = "SM_OMissHeldBy",
                        HolderName = holder.LabelShort,
                        LocateTarget = holder
                    });
                    continue;
                }
                result.Add(new SMMissingGearEntry { ItemId = id, Label = "#" + id, ReasonKey = "SM_OMissLost" });
            }
            return result;
        }

        private static bool HasSlotConflict(Pawn p, Thing original, List<Thing> worn, List<int> issued)
        {
            if (original is Apparel)
                return worn.OfType<Apparel>().Any(a => !issued.Contains(a.thingIDNumber) &&
                    !ApparelUtility.CanWearTogether(a.def, original.def, p.RaceProps.body));
            return p.equipment?.Primary != null && !issued.Contains(p.equipment.Primary.thingIDNumber);
        }

        private Pawn FindItemHolderOnMap(int thingId, out Thing found)
        {
            found = null;
            foreach (Pawn other in map.mapPawns.AllPawnsSpawned)
            {
                if (other == null) continue;
                if (other.equipment?.Primary?.thingIDNumber == thingId) { found = other.equipment.Primary; return other; }
                if (other.apparel != null)
                {
                    var ap = other.apparel.WornApparel.FirstOrDefault(a => a.thingIDNumber == thingId);
                    if (ap != null) { found = ap; return other; }
                }
                if (other.inventory?.innerContainer != null)
                {
                    var inv = other.inventory.innerContainer.FirstOrDefault(t => t.thingIDNumber == thingId);
                    if (inv != null) { found = inv; return other; }
                }
            }
            return null;
        }

        internal static float WeaponScore(Thing t, Pawn p, out float damage, out float range)
        {
            damage = range = 0f;
            if (t == null || !SMKitIssue.Weapon(t.def) || !SMKitIssue.CanUse(p,t,new List<ThingDef>())) return -1;
            bool ranged = t.def.IsRangedWeapon;
            var verb = t.def.Verbs?.FirstOrDefault(x => x.defaultProjectile?.projectile != null);
            float speed = 1f;
            if (ranged && verb != null)
            {
                damage = verb.defaultProjectile.projectile.GetDamageAmount(t);
                range = verb.range;
                speed = Math.Max(1,verb.burstShotCount) * Mathf.Clamp01(t.GetStatValue(StatDefOf.AccuracyMedium)) /
                    Math.Max(.3f,t.GetStatValue(StatDefOf.RangedWeapon_Cooldown)+verb.warmupTime);
            }
            else damage = t.GetStatValue(StatDefOf.MeleeWeapon_AverageDPS);
            float skill = p.skills?.GetSkill(ranged ? SkillDefOf.Shooting : SkillDefOf.Melee)?.Level ?? 0;
            float condition = t.def.useHitPoints ? (float)t.HitPoints / Math.Max(1,t.MaxHitPoints) : 1f;
            float quality = t.TryGetQuality(out var q) ? 1 + ((int)q - 2) * .06f : 1;
            return damage * speed * quality * (.45f + .55f * condition) * (1f + skill * .04f) * (1f + Math.Min(60f,range)/120f);
        }
    }
}
