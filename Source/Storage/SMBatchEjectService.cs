using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public struct SMBatchEjectReport
    {
        public int StacksEjected;
        public long ItemsEjected;
        public int SkippedReserved;
        public int SkippedProtected;
        public bool StoppedByNoSafeCell;
        public string FailReasonKey;
    }

    // S34 Safe Batch Eject Engine:
    // Ejects filtered unreserved pool stacks in bounded batches through D0 TryDumpToSafeGround
    // (pressurized non-vacuum cells via SMSafeDropResolver + persistent reabsorb leases).
    public static class SMBatchEjectEngine
    {
        public static SMBatchEjectCategory ClassifyItem(Thing item)
        {
            if (item == null || item.def == null) return SMBatchEjectCategory.Other;
            ThingDef d = item.def;
            if (d.IsMedicine) return SMBatchEjectCategory.Medicine;
            if (d.IsDrug) return SMBatchEjectCategory.Drugs;
            if (d.IsNutritionGivingIngestible) return SMBatchEjectCategory.Food;
            if (d.IsWeapon) return SMBatchEjectCategory.Weapons;
            if (d.IsApparel) return SMBatchEjectCategory.Apparel;
            if (d.CountAsResource || d.IsStuff) return SMBatchEjectCategory.Resources;
            return SMBatchEjectCategory.Other;
        }

        // Mandatory protection that can NEVER be bypassed (quest items, pawns/corpses, held-entity containers, relics).
        public static bool IsMandatoryProtected(Thing item, int available)
        {
            if (item == null || item.Destroyed) return true;
            SMOverloadItemFacts facts = SMOverloadProtection.InspectItem(item, available);
            return facts.HasQuestTags || facts.IsQuestReserved || facts.IsQuestLodger ||
                   facts.IsPawnOrCorpse || facts.HasHeldContents || facts.HasSpecialTradeTag;
        }

        public static bool IsBlockedByFilter(Thing item, int available, bool includeUniqueItems)
        {
            if (IsMandatoryProtected(item, available)) return true;
            if (!includeUniqueItems && SMThingLedgerItemOps.IsUniqueInstance(item)) return true;
            return false;
        }

        public static void CollectPreviewCandidates(Map map, SMBatchEjectFilter filter, List<Thing> dest, out long totalAvailableItems)
        {
            dest.Clear();
            totalAvailableItems = 0L;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null) return;

            string q = (filter.SearchText ?? string.Empty).Trim();
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
            if (indexed == null) return;

            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                List<Thing> list = kv.Value;
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    Thing t = list[i];
                    if (t == null || t.Destroyed || !pool.IsStackUsable(t, null)) continue;
                    int avail = pool.AvailableToWithdraw(t, null);
                    if (avail <= 0) continue;
                    if (IsBlockedByFilter(t, avail, filter.IncludeUniqueItems)) continue;
                    if (filter.Category != SMBatchEjectCategory.All && ClassifyItem(t) != filter.Category) continue;
                    if (!string.IsNullOrEmpty(q) &&
                        t.LabelNoCount.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                        t.def.defName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }
                    dest.Add(t);
                    totalAvailableItems += avail;
                }
            }
            dest.Sort((a, b) => string.Compare(a.LabelNoCount, b.LabelNoCount, StringComparison.OrdinalIgnoreCase));
        }

        public static SMBatchEjectReport ExecuteBatchEject(Map map, IntVec3 preferredOrigin, SMBatchEjectFilter filter)
        {
            SMBatchEjectReport report = default(SMBatchEjectReport);
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (map == null || pool == null)
            {
                report.FailReasonKey = "SM_DumpErrNotCurrentMap";
                return report;
            }
            if (Find.CurrentMap != map)
            {
                report.FailReasonKey = "SM_DumpErrNotCurrentMap";
                return report;
            }

            int maxStacks = SMMilestoneLogic.ClampBatchStacks(filter.MaxStacks);
            int leaseTicks = SMMilestoneLogic.ClampLeaseTicks(filter.LeaseSeconds);
            int remainingItemBudget = filter.MaxTotalItems > 0 ? filter.MaxTotalItems : 0;

            List<Thing> snapshot = new List<Thing>(32);
            CollectPreviewCandidates(map, filter, snapshot, out _);

            using (pool.BeginGroundDropBatch())
            {
                for (int i = 0; i < snapshot.Count && report.StacksEjected < maxStacks; i++)
                {
                    Thing stack = snapshot[i];
                    if (stack == null || stack.Destroyed || !pool.IsStackUsable(stack, null)) continue;

                    int avail = pool.AvailableToWithdraw(stack, null);
                    if (avail <= 0)
                    {
                        report.SkippedReserved++;
                        continue;
                    }
                    if (IsBlockedByFilter(stack, avail, filter.IncludeUniqueItems))
                    {
                        report.SkippedProtected++;
                        continue;
                    }

                    int want = SMMilestoneLogic.ComputeEjectCount(avail, remainingItemBudget);
                    if (want <= 0) break;

                    int dumped = pool.TryDumpToSafeGround(stack, want, preferredOrigin, out string failKey, leaseTicks, requireCurrentMap: true);
                    if (dumped > 0)
                    {
                        report.StacksEjected++;
                        report.ItemsEjected = SMMilestoneLogic.SaturatingAdd(report.ItemsEjected, dumped);
                        if (remainingItemBudget > 0)
                        {
                            remainingItemBudget -= dumped;
                            if (remainingItemBudget <= 0) break;
                        }
                    }
                    else
                    {
                        if (string.Equals(failKey, "SM_DumpErrReserved", StringComparison.Ordinal))
                        {
                            report.SkippedReserved++;
                            continue;
                        }
                        report.StoppedByNoSafeCell = true;
                        report.FailReasonKey = failKey ?? "SM_DumpErrNoSafeCell";
                        break;
                    }
                }
            }

            if (report.ItemsEjected > 0L)
            {
                int auditCount = report.ItemsEjected > int.MaxValue ? int.MaxValue : (int)report.ItemsEjected;
                pool.RecordAudit(SMAuditKind.BatchEject, null, auditCount, "stacks:" + report.StacksEjected);
            }
            return report;
        }
    }
}
