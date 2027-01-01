using System;
using System.Collections.Generic;
using Verse;

namespace StorageMechanism
{
    public sealed class SMSelfHealReport : IExposable
    {
        public int lastRunTick;
        public int stage1RemovedNullOrDestroyed;
        public int stage2DedupedReferences;
        public int stage3RehomedOrphans;
        public int stage4PrunedStaleClaimsAndLeases;

        public int TotalHealed => stage1RemovedNullOrDestroyed
            + stage2DedupedReferences
            + stage3RehomedOrphans
            + stage4PrunedStaleClaimsAndLeases;

        public void ExposeData()
        {
            Scribe_Values.Look(ref lastRunTick, "lastRunTick", 0);
            Scribe_Values.Look(ref stage1RemovedNullOrDestroyed, "stage1RemovedNullOrDestroyed", 0);
            Scribe_Values.Look(ref stage2DedupedReferences, "stage2DedupedReferences", 0);
            Scribe_Values.Look(ref stage3RehomedOrphans, "stage3RehomedOrphans", 0);
            Scribe_Values.Look(ref stage4PrunedStaleClaimsAndLeases, "stage4PrunedStaleClaimsAndLeases", 0);
        }
    }

    public static class SMGhostSelfHealLogic
    {
        public static int PurgeNullAndInvalid<T>(IList<T> list, Func<T, bool> isInvalid)
        {
            if (list == null || isInvalid == null) return 0;
            int removed = 0;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (isInvalid(list[i]))
                {
                    list.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        public static int DeduplicateById<T>(IList<T> list, Func<T, int> getId, HashSet<int> seenIds)
        {
            if (list == null || getId == null || seenIds == null) return 0;
            int removed = 0;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                int id = getId(list[i]);
                if (id > 0 && !seenIds.Add(id))
                {
                    list.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }
    }

    public static class SMGhostSelfHealer
    {
        public static SMSelfHealReport RunStagedSelfHeal(MapComponent_StoragePool pool)
        {
            SMSelfHealReport report = new SMSelfHealReport
            {
                lastRunTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0
            };
            if (pool == null) return report;

            List<ThingOwner<Thing>> owners = new List<ThingOwner<Thing>>();
            foreach (Building_SMStorageUnit unit in pool.Units)
            {
                if (unit?.InnerContainer != null) owners.Add(unit.InnerContainer);
            }
            if (pool.CryoVault?.InnerContainer != null) owners.Add(pool.CryoVault.InnerContainer);
            if (pool.RecoveryContainer != null) owners.Add(pool.RecoveryContainer);
            if (pool.TxStaging != null) owners.Add(pool.TxStaging);

            // Stage 1: purge null / destroyed / zero-stack entries.
            for (int i = 0; i < owners.Count; i++)
            {
                report.stage1RemovedNullOrDestroyed += PurgeInvalid(owners[i]);
            }

            // Stage 2: deduplicate by exact object reference & authoritative holdingOwner
            // so removing a stale duplicate never clears holdingOwner on the real holder.
            HashSet<Thing> seenRefs = new HashSet<Thing>(System.Collections.Generic.ReferenceEqualityComparer.Instance);
            for (int i = 0; i < owners.Count; i++)
            {
                report.stage2DedupedReferences += DeduplicateReferences(owners[i], seenRefs);
            }

            // Stage 3: rehome any residual staging/pending items.
            report.stage3RehomedOrphans = pool.FlushStagingForSelfHeal();

            // Stage 4: prune stale outgoing claims & expired reabsorb leases.
            report.stage4PrunedStaleClaimsAndLeases = pool.PruneStaleClaimsAndLeasesForSelfHeal();

            pool.MarkDirty();
            pool.SetSelfHealReport(report);
            if (report.TotalHealed > 0)
            {
                pool.RecordAudit(SMAuditKind.SelfHeal, null, report.TotalHealed, "staged self-heal");
            }
            return report;
        }

        private static int PurgeInvalid(ThingOwner<Thing> owner)
        {
            if (owner == null) return 0;
            int removed = 0;
            for (int i = owner.Count - 1; i >= 0; i--)
            {
                Thing t = owner[i];
                if (t == null || t.Destroyed || t.stackCount <= 0)
                {
                    if (t != null && ReferenceEquals(t.holdingOwner, owner)) owner.Remove(t);
                    else owner.InnerListForReading.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        private static bool ActuallyContainsByRef(ThingOwner owner, Thing target)
        {
            if (owner == null || target == null) return false;
            for (int j = 0; j < owner.Count; j++)
            {
                if (ReferenceEquals(owner[j], target)) return true;
            }
            return false;
        }

        private static int DeduplicateReferences(ThingOwner<Thing> owner, HashSet<Thing> seenRefs)
        {
            if (owner == null || seenRefs == null) return 0;
            int removed = 0;
            for (int i = owner.Count - 1; i >= 0; i--)
            {
                Thing t = owner[i];
                if (t == null) continue;
                ThingOwner realOwner = t.holdingOwner;
                // Check authoritative owner FIRST without polluting seenRefs, verifying it actually
                // contains the reference so a stale holdingOwner pointer never drops the sole copy.
                if (realOwner != null && !ReferenceEquals(realOwner, owner))
                {
                    if (ActuallyContainsByRef(realOwner, t))
                    {
                        owner.InnerListForReading.RemoveAt(i);
                        removed++;
                        continue;
                    }
                    t.holdingOwner = owner;
                    realOwner = owner;
                }
                if (!seenRefs.Add(t))
                {
                    // Keep the surviving entry's owner pointer intact.
                    owner.InnerListForReading.RemoveAt(i);
                    removed++;
                }
                else if (realOwner == null) t.holdingOwner = owner;
            }
            return removed;
        }
    }
}
