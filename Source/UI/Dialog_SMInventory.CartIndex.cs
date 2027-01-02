using System;
using System.Collections.Generic;
using System.Globalization;
using Verse;

namespace StorageMechanism
{
    public sealed partial class Dialog_SMInventory
    {
        private sealed class CartStackIndex
        {
            private readonly List<Thing> stacks;
            private readonly Dictionary<int, int> positions;

            public CartStackIndex(List<Thing> live)
            {
                int size = live?.Count ?? 0;
                stacks = new List<Thing>(size);
                positions = new Dictionary<int, int>(size);
                if (live == null) return;
                foreach (Thing stack in live)
                {
                    if (stack == null || stack.Destroyed || stack.stackCount <= 0 || positions.ContainsKey(stack.thingIDNumber)) continue;
                    positions.Add(stack.thingIDNumber, stacks.Count);
                    stacks.Add(stack);
                }
            }

            public Thing Find(int id)
                => positions.TryGetValue(id, out int position) ? stacks[position] : null;

            public List<Thing> Group(CartEntry entry)
            {
                if (entry.AllowedThingIds == null || entry.AllowedThingIds.Count == 0) return stacks;
                // The selection is a set, but withdrawal must follow the pool's stack order.
                if (entry.AllowedThingIds.Count >= stacks.Count / 4)
                    return stacks.FindAll(s => entry.AllowedThingIds.Contains(s.thingIDNumber));

                var selected = new List<int>(entry.AllowedThingIds.Count);
                foreach (int id in entry.AllowedThingIds)
                {
                    if (positions.TryGetValue(id, out int position)) selected.Add(position);
                }
                selected.Sort();
                var result = new List<Thing>(selected.Count);
                foreach (int position in selected) result.Add(stacks[position]);
                return result;
            }

            public int Available(MapComponent_StoragePool pool, CartEntry entry)
            {
                if (entry.SingleThingId > 0)
                {
                    Thing stack = Find(entry.SingleThingId);
                    return stack == null ? 0 : pool.AvailableToWithdraw(stack, null);
                }
                long total = 0;
                if (entry.AllowedThingIds != null && entry.AllowedThingIds.Count > 0)
                {
                    foreach (int id in entry.AllowedThingIds)
                    {
                        Thing stack = Find(id);
                        if (stack != null) total += Math.Max(0, pool.AvailableToWithdraw(stack, null));
                    }
                }
                else
                {
                    foreach (Thing stack in stacks)
                    {
                        if (string.Equals(stack.LabelCapNoCount, entry.Label, StringComparison.Ordinal))
                            total += Math.Max(0, pool.AvailableToWithdraw(stack, null));
                    }
                }
                return SMCapacityMath.ClampToInt(total);
            }
        }

        private Dictionary<ThingDef, CartStackIndex> IndexCartStacks(MapComponent_StoragePool pool)
        {
            var indices = new Dictionary<ThingDef, CartStackIndex>();
            foreach (string key in cartOrder)
            {
                if (!cartByRowKey.TryGetValue(key, out CartEntry entry) || entry?.Def == null ||
                    indices.ContainsKey(entry.Def)) continue;
                indices.Add(entry.Def, new CartStackIndex(pool.GetStacksOfDef(entry.Def)));
            }
            return indices;
        }

        private void CompactCartOrder()
        {
            cartOrder.RemoveAll(key => !cartByRowKey.ContainsKey(key));
        }

        private void ReconcileCartWithLiveRows(MapComponent_StoragePool pool)
        {
            if (cartByRowKey == null || cartByRowKey.Count == 0 || pool == null) return;
            var indices = IndexCartStacks(pool);
            try
            {
                foreach (string key in cartOrder)
                {
                    int cap = cartByRowKey.TryGetValue(key, out CartEntry entry) && entry?.Def != null
                        ? indices[entry.Def].Available(pool, entry) : 0;
                    if (cap <= 0)
                    {
                        cartByRowKey.Remove(key);
                        qtyBuffers.Remove(key);
                    }
                    else if (entry.Count > cap)
                    {
                        entry.Count = cap;
                        qtyBuffers[key] = cap.ToString(CultureInfo.InvariantCulture);
                    }
                }
            }
            finally
            {
                CompactCartOrder();
            }
        }

        private int ExecuteCartEntries(MapComponent_StoragePool pool, bool forbid, out int kindsDone,
            out int kindsPartial, out string lastFailKey)
        {
            kindsDone = 0;
            kindsPartial = 0;
            lastFailKey = null;
            int totalDumped = 0;
            using (pool.BeginGroundDropBatch())
            {
                var indices = IndexCartStacks(pool);
                try
                {
                    foreach (string key in cartOrder)
                    {
                        if (!cartByRowKey.TryGetValue(key, out CartEntry entry) || entry?.Def == null || entry.Count <= 0)
                        {
                            cartByRowKey.Remove(key);
                            qtyBuffers.Remove(key);
                            continue;
                        }

                        int dumped = DumpCartEntry(pool, indices[entry.Def], entry, forbid, out string failKey);
                        totalDumped = SMCapacityMath.ClampToInt((long)totalDumped + dumped);
                        if (dumped >= entry.Count)
                        {
                            kindsDone++;
                            cartByRowKey.Remove(key);
                            qtyBuffers[key] = "0";
                            continue;
                        }
                        kindsPartial++;
                        if (dumped > 0)
                        {
                            entry.Count -= dumped;
                            qtyBuffers[key] = entry.Count.ToString(CultureInfo.InvariantCulture);
                        }
                        if (!string.IsNullOrEmpty(failKey)) lastFailKey = failKey;
                    }
                }
                finally
                {
                    CompactCartOrder();
                    cachedRevision = -1;
                }
            }
            return totalDumped;
        }

        private int DumpCartEntry(MapComponent_StoragePool pool, CartStackIndex index, CartEntry entry,
            bool forbid, out string failKey)
        {
            if (entry.SingleThingId <= 0)
                return pool.TryDumpSnapshotWithOptions(entry.Def, index.Group(entry), entry.Count, dropCell,
                    out failKey, 1800, entry.Label, forbid);

            failKey = null;
            Thing exact = index.Find(entry.SingleThingId);
            if (exact == null || exact.Destroyed || exact.def != entry.Def || !pool.IsStackUsable(exact, null)) return 0;
            return forbid
                ? pool.TryDumpToSafeGroundWithOptions(exact, entry.Count, dropCell, out failKey, 1800, true, true)
                : pool.TryDumpToSafeGround(exact, entry.Count, dropCell, out failKey, 1800, true);
        }
    }
}
