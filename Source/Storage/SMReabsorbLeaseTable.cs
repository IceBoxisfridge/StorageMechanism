using System;
using System.Collections.Generic;
using Verse;

namespace StorageMechanism
{
    // Persistent anti-reabsorb lease table: protects freshly dumped items from
    // being immediately re-absorbed by intake hoppers for a short tick window.
    public sealed class SMReabsorbLeaseTable : IExposable
    {
        internal Dictionary<int, int> leasesByThingId = new Dictionary<int, int>();
        private List<int> tmpKeys;
        private List<int> tmpVals;

        public void ExposeData()
        {
            Scribe_Collections.Look(ref leasesByThingId, "leasesByThingId",
                LookMode.Value, LookMode.Value, ref tmpKeys, ref tmpVals);
            if (Scribe.mode == LoadSaveMode.PostLoadInit || leasesByThingId == null)
            {
                if (leasesByThingId == null)
                {
                    leasesByThingId = new Dictionary<int, int>();
                }
                tmpKeys = null;
                tmpVals = null;
            }
        }

        public void GrantLease(Thing item, int currentTick, int durationTicks = 1800)
        {
            if (item == null || item.Destroyed || item.thingIDNumber < 0)
            {
                return;
            }
            if (leasesByThingId == null)
            {
                leasesByThingId = new Dictionary<int, int>();
            }
            if (durationTicks <= 0) return;
            int expireTick = (int)Math.Min(int.MaxValue, (long)currentTick + durationTicks);
            if (leasesByThingId.TryGetValue(item.thingIDNumber, out int existing) && existing > expireTick)
            {
                expireTick = existing;
            }
            leasesByThingId[item.thingIDNumber] = expireTick;
        }

        public bool IsProtected(Thing item, int currentTick)
        {
            if (item == null || leasesByThingId == null)
            {
                return false;
            }
            return leasesByThingId.TryGetValue(item.thingIDNumber, out int expireTick) && expireTick > currentTick;
        }

        public float RemainingSeconds(Thing item, int currentTick)
        {
            if (item == null || leasesByThingId == null)
            {
                return 0f;
            }
            if (!leasesByThingId.TryGetValue(item.thingIDNumber, out int expireTick))
            {
                return 0f;
            }
            return Math.Max(0f, (expireTick - currentTick) / 60f);
        }

        public void PruneExpired(int currentTick)
        {
            if (leasesByThingId == null || leasesByThingId.Count == 0)
            {
                return;
            }
            List<int> expired = null;
            foreach (KeyValuePair<int, int> kv in leasesByThingId)
            {
                if (kv.Value <= currentTick)
                {
                    if (expired == null)
                    {
                        expired = new List<int>();
                    }
                    expired.Add(kv.Key);
                }
            }
            if (expired == null)
            {
                return;
            }
            for (int i = 0; i < expired.Count; i++)
            {
                leasesByThingId.Remove(expired[i]);
            }
        }

        public int ActiveCount => leasesByThingId != null ? leasesByThingId.Count : 0;
    }
}
