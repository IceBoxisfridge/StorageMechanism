using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace StorageMechanism
{
    // Read-side of the storage pool: lazy def index, counters/slot stats,
    // stack usability & availability, and terminal/stack lookups for job givers.
    public sealed partial class MapComponent_StoragePool
    {
        public void EnsureIndex()
        {
            if (!indexDirty)
            {
                return;
            }
            stacksByDef.Clear();
            countsByDef.Clear();

            for (int u = 0; u < units.Count; u++)
            {
                Building_SMStorageUnit unit = units[u];
                if (unit == null || !unit.IsActive)
                {
                    continue;
                }
                ThingOwner<Thing> container = unit.InnerContainer;
                for (int i = 0; i < container.Count; i++)
                {
                    Thing item = container[i];
                    if (item == null || item.Destroyed || item.stackCount <= 0 || item.def == null)
                    {
                        continue;
                    }
                    if (!stacksByDef.TryGetValue(item.def, out List<Thing> bucket))
                    {
                        bucket = new List<Thing>(4);
                        stacksByDef.Add(item.def, bucket);
                    }
                    bucket.Add(item);
                    countsByDef.TryGetValue(item.def, out long prev);
                    countsByDef[item.def] = prev + item.stackCount;
                }
            }
            indexDirty = false;
        }

        public int ActiveUnitCount { get { int c = 0; for (int i = 0; i < units.Count; i++) if (units[i] != null && units[i].IsActive) c++; return c; } }

        public int AcceptingUnitCount { get { int c = 0; for (int i = 0; i < units.Count; i++) { Building_SMStorageUnit u = units[i]; if (u != null && u.IsActive && u.InnerContainer != null && !u.IsForbidden(Faction.OfPlayer)) c++; } return c; } }

        public int ActiveCoreCount { get { int c = 0; for (int i = 0; i < units.Count; i++) if (units[i] != null && units[i].IsActive && units[i].IsCore) c++; return c; } }

        public bool HasActiveCore => ActiveCoreCount > 0;

        public int ActiveTerminalCount { get { int c = 0; for (int i = 0; i < terminals.Count; i++) if (terminals[i] != null && terminals[i].IsActive) c++; return c; } }

        public bool HasAnyActiveTerminal => ActiveTerminalCount > 0;

        public bool HasInfiniteCapacity { get { for (int i = 0; i < units.Count; i++) if (units[i] != null && units[i].IsActive && units[i].IsInfiniteCapacity) return true; return false; } }

        public void GetTotalSlotStats(out long usedSlots, out long totalSlots)
        {
            usedSlots = 0L;
            totalSlots = 0L;
            bool infinite = false;
            for (int i = 0; i < units.Count; i++)
            {
                Building_SMStorageUnit u = units[i];
                if (u != null && u.IsActive)
                {
                    usedSlots = SMCapacityMath.SafeAdd(usedSlots, u.UsedSlots);
                    if (u.IsInfiniteCapacity) infinite = true;
                    else totalSlots = SMCapacityMath.SafeAdd(totalSlots, u.SlotCapacity);
                }
            }
            if (infinite) totalSlots = long.MaxValue;
        }

        public void GetTotalSlotStats(out int usedSlots, out int totalSlots)
        {
            GetTotalSlotStats(out long usedLong, out long totalLong);
            usedSlots = SMCapacityMath.ClampToInt(usedLong);
            totalSlots = SMCapacityMath.ClampToInt(totalLong);
        }

        public long GetTotalCount(ThingDef def)
        {
            if (def == null)
            {
                return 0L;
            }
            EnsureIndex();
            return countsByDef.TryGetValue(def, out long c) ? c : 0L;
        }

        public IReadOnlyDictionary<ThingDef, List<Thing>> GetIndexedStacks()
        {
            EnsureIndex();
            return stacksByDef;
        }

        public List<Thing> GetStacksOfDef(ThingDef def)
        {
            if (def == null)
            {
                return null;
            }
            EnsureIndex();
            return stacksByDef.TryGetValue(def, out List<Thing> list) ? list : null;
        }

        // Map-wide intake filter & hopper priority; all map hoppers strictly mirror this single source of truth.
        private ThingFilter intakeFilter;
        private ThingFilter intakeFilterBioExempt;
        private bool intakeFilterConfigured;
        private StoragePriority hopperPriority = StoragePriority.Important;
        internal ThingFilter IntakeFilter => intakeFilter;
        internal StoragePriority HopperPriority => hopperPriority == StoragePriority.Unstored ? StoragePriority.Important : hopperPriority;

        private ThingFilter GetBiocodedExemptIntakeFilter()
        {
            if (intakeFilter == null) return null;
            if (intakeFilterBioExempt == null)
            {
                ThingFilter copy = new ThingFilter();
                copy.CopyAllowancesFrom(intakeFilter);
                SpecialThingFilterDef bio = DefDatabase<SpecialThingFilterDef>.GetNamedSilentFail("AllowBiocodedWeapons");
                if (bio != null) copy.SetAllow(bio, true);
                intakeFilterBioExempt = copy;
            }
            return intakeFilterBioExempt;
        }

        internal bool AllowsIntake(Thing item)
        {
            if (intakeFilter == null || item == null) return true;
            if (intakeFilter.Allows(item)) return true;
            if (CompBiocodable.IsBiocoded(item) && SMBiocodedWhitelist.IsWhitelisted(item))
                return GetBiocodedExemptIntakeFilter()?.Allows(item) == true;
            return false;
        }

        internal void SetIntakeFilter(ThingFilter value)
        {
            intakeFilter = value;
            intakeFilterBioExempt = null;
            intakeFilterConfigured = true;
            SyncHoppersToMapFilter();
            Revision++;
        }

        internal void SetHopperPriority(StoragePriority priority)
        {
            hopperPriority = priority == StoragePriority.Unstored ? StoragePriority.Important : priority;
            SyncHoppersToMapFilter();
            Revision++;
        }

        internal int SyncHoppersToMapFilter()
        {
            int synced = 0;
            StoragePriority prio = HopperPriority;
            for (int i = 0; i < hoppers.Count; i++)
            {
                Building_SMHopper h = hoppers[i];
                if (h != null && !h.Destroyed && h.Spawned)
                {
                    h.SyncFromMapFilter(intakeFilter);
                    h.SyncPriorityFromMap(prio);
                    synced++;
                }
            }
            return synced;
        }

        internal void EnsureDefaultIntakeFilter()
        {
            intakeFilterBioExempt = null;
            if (intakeFilter != null || intakeFilterConfigured) { SyncHoppersToMapFilter(); return; }
            ThingFilter preset = SMDefaultIntakePreset.BuildDefaultFilter();
            if (preset != null)
            {
                intakeFilter = preset;
                intakeFilterConfigured = true;
                SyncHoppersToMapFilter();
                Revision++;
            }
        }

        public int ComputeAcceptableCount(Thing item)
        {
            if (item == null || item.Destroyed || item.stackCount <= 0 || item.def == null || item.def.category != ThingCategory.Item || item is Pawn || item is Corpse || !AllowsIntake(item))
            {
                return 0;
            }
            int need = item.stackCount;
            int limit = item.def != null && item.def.stackLimit > 0 ? item.def.stackLimit : 1;
            bool unique = SMThingLedgerItemOps.IsUniqueInstance(item);
            long capacity = 0L;

            // Fast O(units) pass: infinite cores or free slots satisfy almost all checks without scanning stacks.
            for (int i = 0; i < units.Count && capacity < need; i++)
            {
                Building_SMStorageUnit u = units[i];
                if (u == null || !u.IsActive || u.InnerContainer == null || u.IsForbidden(Faction.OfPlayer))
                {
                    continue;
                }
                if (u.IsInfiniteCapacity)
                {
                    return need;
                }
                int freeSlots = u.SlotCapacity - u.UsedSlots;
                if (freeSlots > 0)
                {
                    long slotCap = (long)freeSlots * limit;
                    if (slotCap >= need - capacity)
                    {
                        return need;
                    }
                    capacity += slotCap;
                }
            }

            // Pool is nearly full: only inspect the matching ThingDef bucket instead of every container item.
            if (!unique && limit > 1 && capacity < need)
            {
                EnsureIndex();
                if (stacksByDef.TryGetValue(item.def, out List<Thing> bucket))
                {
                    for (int j = 0; j < bucket.Count && capacity < need; j++)
                    {
                        Thing existing = bucket[j];
                        if (existing == null || existing.Destroyed || SMThingLedgerItemOps.IsUniqueInstance(existing)) continue;
                        if (!(existing.holdingOwner?.Owner is Building_SMStorageUnit u) || !u.IsActive || u.IsForbidden(Faction.OfPlayer)) continue;
                        int existingLimit = existing.def != null && existing.def.stackLimit > 0 ? existing.def.stackLimit : 1;
                        int space = existingLimit - existing.stackCount;
                        if (space > 0 && existing.CanStackWith(item)) capacity += space;
                    }
                }
            }
            if (unique && capacity < need) return 0;
            return capacity >= need ? need : (int)capacity;
        }

        public bool CanAcceptAnyOf(Thing item)
        {
            return ComputeAcceptableCount(item) > 0;
        }

        public bool IsStackUsable(Thing stack, Pawn pawn)
        {
            if (Pinned(stack)) return false;
            if (stack == null || stack.Destroyed || stack.stackCount <= 0)
            {
                return false;
            }
            Building_SMStorageUnit unit = stack.holdingOwner?.Owner as Building_SMStorageUnit;
            if (unit == null || !unit.IsActive || unit.Map != map)
            {
                return false;
            }
            if (unit.Position.Fogged(map))
            {
                return false;
            }
            // Storage units live behind the network; pawn Allowed Areas apply to the accessed Terminal/Shelf, not the backend unit.
            if (unit.IsForbidden(Faction.OfPlayer) || stack.IsForbidden(Faction.OfPlayer))
            {
                return false;
            }
            if (pawn != null && IsStackForbiddenForPawnLord(stack, pawn))
            {
                return false;
            }
            return true;
        }

        private static bool IsStackForbiddenForPawnLord(Thing stack, Pawn pawn)
        {
            if (!ForbidUtility.CaresAboutForbidden(pawn, cellTarget: false)) return false;
            Lord lord = pawn.GetLord();
            if (lord != null && lord.extraForbiddenThings.Contains(stack)) return true;
            var lords = pawn.MapHeld?.lordManager?.lords;
            if (lords == null) return false;
            for (int i = 0; i < lords.Count; i++)
            {
                Lord other = lords[i];
                if (other != lord && other.CurLordToil is LordToil_Ritual ritual &&
                    ritual.ReservedThings.Contains(stack))
                    return true;
            }
            return false;
        }

        public int AvailableToWithdraw(Thing stack, object owner = null)
        {
            if (stack == null || stack.Destroyed || stack.stackCount <= 0)
            {
                return 0;
            }
            Building_SMStorageUnit unit = stack.holdingOwner?.Owner as Building_SMStorageUnit;
            if (unit == null || !unit.IsActive || unit.Map != map)
            {
                return 0;
            }
            reservedTotals.TryGetValue(stack, out int totalRes);
            int ownRes = 0;
            if (owner != null && totalRes > 0)
            {
                for (int i = 0; i < claims.Count; i++)
                {
                    OutgoingClaim c = claims[i];
                    if (ReferenceEquals(c.Owner, owner) && c.Stack == stack)
                    {
                        ownRes += c.Count;
                    }
                }
            }
            int otherRes = Math.Max(0, totalRes - ownRes);
            return Spendable(stack, Math.Max(0, stack.stackCount - otherRes));
        }

        internal static bool CanReachTerminal(Pawn pawn, ISMTerminal terminal, Danger maxDanger)
        {
            // InteractionCell needs a Thing target. Only bulkhead ports use an explicit cell.
            return terminal.TerminalKind == SMTerminalKind.BulkheadPort
                ? terminal.AccessCell.IsValid && pawn.CanReach(terminal.AccessCell, PathEndMode.OnCell, maxDanger)
                : pawn.CanReach(terminal.AsBuilding, terminal.AccessPathMode, maxDanger);
        }

        public ISMTerminal FindNearestTerminal(Pawn pawn, IntVec3? fromCell = null, Danger maxDanger = Danger.Some)
            => FindTerminal(pawn, fromCell, float.PositiveInfinity, maxDanger);

        internal ISMTerminal FindBillTerminal(Pawn pawn, IntVec3 giver, float radius, Danger maxDanger = Danger.Some)
            => FindTerminal(pawn, giver, radius, maxDanger);

        private ISMTerminal FindTerminal(Pawn pawn, IntVec3? fromCell, float radius, Danger maxDanger = Danger.Some)
        {
            if (pawn == null || !pawn.Spawned || pawn.Map != map || terminals.Count == 0)
            {
                return null;
            }
            IntVec3 origin = fromCell ?? pawn.Position;
            ISMTerminal best = null;
            int bestDist = int.MaxValue;

            for (int i = 0; i < terminals.Count; i++)
            {
                ISMTerminal t = terminals[i];
                if (t == null || t.AsBuilding == null || !t.IsActive || !t.IsAccessUsable || t.AsBuilding.IsForbidden(pawn))
                {
                    continue;
                }
                if (!t.AccessCell.IsValid)
                {
                    continue;
                }
                int dist = t.AccessCell.DistanceToSquared(origin);
                if (dist >= bestDist || !(dist <= radius * radius))
                {
                    continue;
                }
                if (!CanReachTerminal(pawn, t, maxDanger))
                {
                    continue;
                }
                bestDist = dist;
                best = t;
            }
            return best;
        }

        public bool TryFindStackOfDef(
            Pawn pawn,
            ThingDef def,
            out ISMTerminal terminal,
            out Thing foundStack,
            out int foundAvail,
            Danger maxDanger = Danger.Some)
        {
            terminal = null;
            foundStack = null;
            foundAvail = 0;

            if (def == null || GetTotalCount(def) <= 0)
            {
                return false;
            }
            List<Thing> list = GetStacksOfDef(def);
            if (list == null || list.Count == 0)
            {
                return false;
            }
            ISMTerminal nearest = FindNearestTerminal(pawn, null, maxDanger);
            if (nearest == null)
            {
                return false;
            }
            for (int i = 0; i < list.Count; i++)
            {
                Thing s = list[i];
                if (!IsStackUsable(s, pawn))
                {
                    continue;
                }
                int avail = AvailableToWithdraw(s, null);
                if (avail > 0)
                {
                    terminal = nearest;
                    foundStack = s;
                    foundAvail = avail;
                    return true;
                }
            }
            return false;
        }

        public bool TryFindBestStack(
            Pawn pawn,
            Predicate<ThingDef> defFilter,
            Func<Thing, float> scoreFunc,
            out ISMTerminal terminal,
            out Thing foundStack,
            out int foundAvail,
            Danger maxDanger = Danger.Some)
        {
            terminal = null;
            foundStack = null;
            foundAvail = 0;

            if (defFilter == null || scoreFunc == null)
            {
                return false;
            }
            EnsureIndex();
            if (stacksByDef.Count == 0)
            {
                return false;
            }
            ISMTerminal nearest = FindNearestTerminal(pawn, null, maxDanger);
            if (nearest == null)
            {
                return false;
            }

            float bestScore = float.NegativeInfinity;
            Thing bestStack = null;
            int bestAvail = 0;

            foreach (KeyValuePair<ThingDef, List<Thing>> kv in stacksByDef)
            {
                if (kv.Key == null || !defFilter(kv.Key))
                {
                    continue;
                }
                List<Thing> bucket = kv.Value;
                for (int i = 0; i < bucket.Count; i++)
                {
                    Thing s = bucket[i];
                    if (!IsStackUsable(s, pawn))
                    {
                        continue;
                    }
                    int avail = AvailableToWithdraw(s, null);
                    if (avail <= 0)
                    {
                        continue;
                    }
                    float score = scoreFunc(s);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestStack = s;
                        bestAvail = avail;
                    }
                }
            }

            if (bestStack != null)
            {
                terminal = nearest;
                foundStack = bestStack;
                foundAvail = bestAvail;
                return true;
            }
            return false;
        }
    }
}
