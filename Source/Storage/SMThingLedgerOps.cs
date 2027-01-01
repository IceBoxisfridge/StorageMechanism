using System;
using System.Collections.Generic;
using Verse;

namespace StorageMechanism
{
    // Binds the engine-agnostic ledger to real RimWorld Thing instances. Every item
    // stays the original Thing object (cortical-stack pawns, modified gear, gene packs
    // and custom comps are never rebuilt from a DTO).
    public sealed class SMThingLedgerItemOps : ISMLedgerItemOps<Thing>, ISMLedgerStackLimits<Thing>, ISMLedgerUniqueCheck<Thing>, ISMLedgerDiscard<Thing>
    {
        bool ISMLedgerUniqueCheck<Thing>.IsUniqueInstance(Thing item) => IsUniqueInstance(item);
        public void ReducePhantomCount(Thing target, int amount)
        {
            if (target == null || target.Destroyed || amount <= 0) return;
            int safe = Math.Min(amount, target.stackCount - 1);
            if (safe > 0) target.stackCount -= safe;
        }

        public bool TryTransferCountBack(Thing fromTarget, Thing toSource, int amount)
        {
            if (fromTarget == null || toSource == null || fromTarget.Destroyed || toSource.Destroyed || amount <= 0) return false;
            if (fromTarget.stackCount <= amount || toSource.stackCount <= 0) return false;
            if (GetStackLimit(toSource) - toSource.stackCount < amount) return false;
            fromTarget.stackCount -= amount;
            toSource.stackCount += amount;
            return true;
        }
        public int GetId(Thing item)
        {
            return item != null ? item.thingIDNumber : 0;
        }

        public int GetCount(Thing item)
        {
            return item != null && !item.Destroyed && item.stackCount > 0 ? item.stackCount : 0;
        }

        public int GetStackLimit(Thing item)
        {
            if (item == null || item.def == null)
            {
                return 1;
            }
            int limit = item.def.stackLimit;
            return limit > 0 ? limit : 1;
        }

        public static bool IsUniqueInstance(Thing item)
        {
            if (item == null || item.def == null || item.def.stackLimit <= 1)
            {
                return true;
            }
            if (item is IThingHolder holder)
            {
                ThingOwner held = holder.GetDirectlyHeldThings();
                if (held != null && held.Count > 0)
                {
                    return true;
                }
            }
            if (item is ThingWithComps twc && twc.AllComps != null)
            {
                for (int i = 0; i < twc.AllComps.Count; i++)
                {
                    ThingComp comp = twc.AllComps[i];
                    if (comp == null)
                    {
                        continue;
                    }
                    if (comp is IThingHolder compHolder)
                    {
                        ThingOwner compHeld = compHolder.GetDirectlyHeldThings();
                        if (compHeld != null && compHeld.Count > 0)
                        {
                            return true;
                        }
                    }
                    string tn = comp.GetType().Name;
                    if (tn.IndexOf("CorticalStack", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tn.IndexOf("Genepack", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tn.IndexOf("WeaponUpgrade", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public bool CanStackWith(Thing target, Thing incoming)
        {
            if (target == null || incoming == null)
            {
                return false;
            }
            if (ReferenceEquals(target, incoming) || target.Destroyed || incoming.Destroyed)
            {
                return false;
            }
            if (IsUniqueInstance(target) || IsUniqueInstance(incoming))
            {
                return false;
            }
            int limit = GetStackLimit(target);
            if (limit <= 1 || target.stackCount >= limit || incoming.stackCount <= 0)
            {
                return false;
            }
            return target.CanStackWith(incoming);
        }

        // Moves as much of `incoming` into `target` as fits. Any unabsorbed remainder is
        // put back into its original holder so staging never drops an item.
        public bool TryAbsorbStack(Thing target, Thing incoming, out int absorbed)
        {
            absorbed = 0;
            if (!CanStackWith(target, incoming))
            {
                return false;
            }
            int before = incoming.stackCount;
            ThingOwner owner = incoming.holdingOwner;
            if (owner != null)
            {
                owner.Remove(incoming);
            }
            try
            {
                target.TryAbsorbStack(incoming, true);
                int after = incoming.Destroyed ? 0 : incoming.stackCount;
                absorbed = before - after;
                if (absorbed < 0) absorbed = 0;
                return absorbed > 0;
            }
            finally
            {
                if (!incoming.Destroyed && incoming.stackCount > 0 && owner != null &&
                    !owner.Contains(incoming) && incoming.holdingOwner == null)
                {
                    owner.TryAdd(incoming, false);
                }
            }
        }

        public Thing SplitOff(Thing item, int count)
        {
            if (item == null || item.Destroyed || count <= 0 || item.stackCount <= 0)
            {
                return null;
            }
            if (count >= item.stackCount)
            {
                return item; // whole stack: exact same Thing reference
            }
            if (IsUniqueInstance(item))
            {
                return null; // unique instances must never be partially split
            }
            int before = item.stackCount;
            try
            {
                return item.SplitOff(count);
            }
            catch
            {
                // Vanilla Thing.SplitOff decrements stackCount before ThingWithComps.PostSplitOff runs.
                // Restore lost count if a modded comp throws in PostSplitOff so D0 never loses items.
                if (!item.Destroyed && item.stackCount < before)
                    item.stackCount = before;
                throw;
            }
        }
    }

    // Unit side of the adapter: a Building_SMStorageUnit exposes its inner ThingOwner
    // and slot capacity to the ledger.
    public sealed class SMThingLedgerUnitOps : ISMLedgerUnitOps<Thing, Building_SMStorageUnit>
    {
        private static readonly List<Thing> Empty = new List<Thing>(0);

        public string GetUnitTag(Building_SMStorageUnit unit)
        {
            return unit != null ? "unit#" + unit.thingIDNumber : "unit#null";
        }

        public int GetCapacity(Building_SMStorageUnit unit)
        {
            return unit != null ? unit.SlotCapacity : 0;
        }

        public int GetUsedSlots(Building_SMStorageUnit unit)
        {
            return unit != null && unit.InnerContainer != null ? unit.InnerContainer.Count : 0;
        }

        public IReadOnlyList<Thing> GetItems(Building_SMStorageUnit unit)
        {
            if (unit == null || unit.InnerContainer == null)
            {
                return Empty;
            }
            ThingOwner<Thing> container = unit.InnerContainer;
            List<Thing> snapshot = new List<Thing>(container.Count);
            for (int i = 0; i < container.Count; i++)
            {
                snapshot.Add(container[i]);
            }
            return snapshot;
        }

        // RimWorld refuses to add a Thing that still belongs to another owner, so detach
        // from staging first, then add the very same Thing instance into the unit.
        public bool TryAddItem(Building_SMStorageUnit unit, Thing item)
        {
            if (unit == null || unit.InnerContainer == null || item == null || item.Destroyed || item.stackCount <= 0)
            {
                return false;
            }
            ThingOwner holder = item.holdingOwner;
            bool detached = false;
            if (holder != null && !ReferenceEquals(holder, unit.InnerContainer))
            {
                holder.Remove(item);
                detached = true;
            }
            if (unit.InnerContainer.Contains(item))
            {
                return false;
            }
            if (unit.InnerContainer.TryAdd(item, false))
            {
                return true;
            }
            if (detached && holder != null && !item.Destroyed && !holder.Contains(item))
            {
                if (!holder.TryAdd(item, false))
                {
                    Log.Error("[StorageMechanism] TryAddItem failed and could not re-attach " + item.LabelShort + " to previous holder.");
                }
            }
            return false;
        }

        public bool RemoveItem(Building_SMStorageUnit unit, Thing item)
        {
            if (unit == null || unit.InnerContainer == null || item == null)
            {
                return false;
            }
            if (!unit.InnerContainer.Contains(item))
            {
                return false;
            }
            unit.InnerContainer.Remove(item);
            return !unit.InnerContainer.Contains(item);
        }

        public bool ContainsItem(Building_SMStorageUnit unit, Thing item)
        {
            return unit != null && unit.InnerContainer != null && item != null && unit.InnerContainer.Contains(item);
        }
    }
}
