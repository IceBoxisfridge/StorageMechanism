using System;
using System.Collections.Generic;
using Verse;

namespace StorageMechanism
{
    public sealed partial class MapComponent_StoragePool
    {
        // Only defer the map readout. Every drop still settles its own ledger, claims and audit.
        private int groundDropBatchDepth;
        private bool groundDropRefreshPending;

        internal IDisposable BeginGroundDropBatch() => new GroundDropBatch(this);

        private sealed class GroundDropBatch : IDisposable
        {
            private MapComponent_StoragePool pool;

            internal GroundDropBatch(MapComponent_StoragePool pool)
            {
                this.pool = pool;
                pool.groundDropBatchDepth++;
            }

            public void Dispose()
            {
                var current = pool;
                if (current == null) return;
                pool = null;
                if (--current.groundDropBatchDepth == 0 && current.groundDropRefreshPending)
                    current.RefreshGroundDropResources();
            }
        }

        private void RefreshGroundDropResources()
        {
            groundDropRefreshPending = groundDropBatchDepth > 0;
            if (groundDropRefreshPending) return;
            try { map?.resourceCounter?.UpdateResourceCounts(); }
            catch (Exception ex)
            {
                Log.Error("[StorageMechanism] Resource refresh after ground withdrawal failed: " + ex);
            }
        }

        // Preserve exact v2.1.0 public 6-argument CLR signature for external mod binary compatibility.
        public int TryDumpToSafeGround(Thing stack, int requestedCount, IntVec3 preferredOrigin,
            out string failReasonKey, int leaseTicks = 1800, bool requireCurrentMap = true)
            => TryDumpToSafeGroundWithOptions(stack, requestedCount, preferredOrigin, out failReasonKey, leaseTicks, requireCurrentMap, false);

        public int TryBatchDumpDef(ThingDef def, int maxTotalCount, IntVec3 preferredOrigin,
            out string failReasonKey, int leaseTicks = 1800)
        {
            failReasonKey = null;
            if (def == null) return 0;
            List<Thing> indexed = GetStacksOfDef(def);
            List<Thing> snapshot = indexed != null ? new List<Thing>(indexed) : new List<Thing>();
            return TryDumpSnapshot(def, snapshot, maxTotalCount, preferredOrigin, out failReasonKey, leaseTicks, null);
        }

        internal int TryDumpSnapshot(ThingDef def, IReadOnlyList<Thing> snapshot, int maxTotalCount, IntVec3 preferredOrigin,
            out string failReasonKey, int leaseTicks, string expectedLabel)
            => TryDumpSnapshotWithOptions(def, snapshot, maxTotalCount, preferredOrigin, out failReasonKey, leaseTicks, expectedLabel, false);

        internal int TryDumpSnapshotWithOptions(ThingDef def, IReadOnlyList<Thing> snapshot, int maxTotalCount, IntVec3 preferredOrigin,
            out string failReasonKey, int leaseTicks, string expectedLabel, bool forbidDropped)
        {
            failReasonKey = null;
            int dumpedTotal = 0;
            using (BeginGroundDropBatch())
            {
                for (int i = 0; i < snapshot.Count; i++)
                {
                    if (maxTotalCount > 0 && dumpedTotal >= maxTotalCount) break;
                    Thing s = snapshot[i];
                    if (s == null || s.Destroyed || s.def != def || s.stackCount <= 0 ||
                        (expectedLabel != null && !string.Equals(s.LabelCapNoCount, expectedLabel, StringComparison.Ordinal)))
                        continue;
                    int avail = AvailableToWithdraw(s, null);
                    if (avail <= 0) continue;
                    int want = maxTotalCount > 0 ? Math.Min(avail, maxTotalCount - dumpedTotal) : avail;
                    if (want <= 0) break;
                    int got = forbidDropped
                        ? TryDumpToSafeGroundWithOptions(s, want, preferredOrigin, out string stepFail, leaseTicks, true, true)
                        : TryDumpToSafeGround(s, want, preferredOrigin, out stepFail, leaseTicks);
                    if (got > 0)
                    {
                        dumpedTotal = SMCapacityMath.ClampToInt((long)dumpedTotal + got);
                        continue;
                    }
                    failReasonKey = stepFail ?? "SM_DumpErrNoSafeCell";
                    break;
                }
            }
            return dumpedTotal;
        }
    }
}
