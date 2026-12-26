using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public struct SMOverloadOutcome
    {
        public bool Triggered;
        public Building_SMStorageUnit TargetCore;
        public int ThrottleTicks;
        public int VentedStacks;
        public int VentedItems;
        public int ProtectedSkippedStacks;
    }

    // Classifies real RimWorld Thing instances against SMResilienceLogic.IsOverloadProtected.
    // Void Overload NEVER destroys any item; unique/quest items are strictly skipped even for safe venting.
    public static class SMOverloadProtection
    {
        private static bool questReserveMethodProbed;
        private static MethodInfo isReservedByQuestMethod;

        public static SMOverloadItemFacts InspectItem(Thing item, int availableToWithdraw)
        {
            if (item == null || item.Destroyed || item.def == null)
            {
                return new SMOverloadItemFacts { IsUniqueInstance = true, StackLimit = 1, AvailableToWithdraw = 0 };
            }

            bool hasHeld = false;
            if (item is IThingHolder directHolder)
            {
                ThingOwner held = directHolder.GetDirectlyHeldThings();
                if (held != null && held.Count > 0) hasHeld = true;
            }

            bool hasQualityOrArtOrBiocode = false;
            if (item is ThingWithComps twc && twc.AllComps != null)
            {
                for (int i = 0; i < twc.AllComps.Count; i++)
                {
                    ThingComp c = twc.AllComps[i];
                    if (c == null) continue;
                    if (c is CompQuality || c is CompArt || c is CompBiocodable || c is CompGeneratedNames)
                    {
                        hasQualityOrArtOrBiocode = true;
                    }
                    string tn = c.GetType().Name;
                    if (tn.IndexOf("Bladelink", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tn.IndexOf("Relic", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tn.IndexOf("Quest", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hasQualityOrArtOrBiocode = true;
                    }
                    if (!hasHeld && c is IThingHolder compHolder)
                    {
                        ThingOwner compHeld = compHolder.GetDirectlyHeldThings();
                        if (compHeld != null && compHeld.Count > 0) hasHeld = true;
                    }
                }
            }

            bool hasSpecialTradeTag = false;
            if (item.def.tradeTags != null)
            {
                for (int i = 0; i < item.def.tradeTags.Count; i++)
                {
                    string tag = item.def.tradeTags[i];
                    if (string.IsNullOrEmpty(tag)) continue;
                    if (tag.IndexOf("Quest", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tag.IndexOf("Relic", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tag.IndexOf("Persona", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tag.IndexOf("Artifact", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hasSpecialTradeTag = true;
                        break;
                    }
                }
            }

            float mv = 0f;
            try { mv = item.MarketValue; }
            catch { mv = SMResilienceLogic.OverloadSafeMarketValueThreshold; }

            bool isQuestLodger = false;
            try
            {
                if (item is Pawn pawn && pawn.IsQuestLodger()) isQuestLodger = true;
            }
            catch
            {
                isQuestLodger = true; // Fail-closed on uncertain quest lodger check.
            }

            return new SMOverloadItemFacts
            {
                IsUniqueInstance = SMThingLedgerItemOps.IsUniqueInstance(item),
                StackLimit = item.def.stackLimit,
                HasQuestTags = item.questTags != null && item.questTags.Count > 0,
                IsQuestReserved = IsReservedByQuestSafe(item),
                IsQuestLodger = isQuestLodger,
                IsPawnOrCorpse = item is Pawn || item is Corpse,
                IsWeaponOrApparelOrArt = item.def.IsWeapon || item.def.IsApparel || item.def.IsArt,
                HasQualityOrArtOrBiocode = hasQualityOrArtOrBiocode,
                HasHeldContents = hasHeld,
                IsNonTradeable = item.def.tradeability == Tradeability.None,
                HasSpecialTradeTag = hasSpecialTradeTag,
                MarketValue = mv,
                AvailableToWithdraw = availableToWithdraw,
                HasActiveReservation = availableToWithdraw < item.stackCount
            };
        }

        public static bool IsProtected(Thing item, int availableToWithdraw)
        {
            return SMResilienceLogic.IsOverloadProtected(InspectItem(item, availableToWithdraw));
        }

        private static bool IsReservedByQuestSafe(Thing item)
        {
            if (item == null) return true; // Fail-closed
            try
            {
                if (item is Pawn pawn)
                {
                    return pawn.IsQuestLodger() || QuestUtility.IsReservedByQuestOrQuestBeingGenerated(pawn);
                }
                if (item.questTags != null && item.questTags.Count > 0) return true;
                if (!questReserveMethodProbed)
                {
                    questReserveMethodProbed = true;
                    isReservedByQuestMethod = typeof(QuestUtility).GetMethod(
                        "IsReservedByQuestOrQuestBeingGenerated",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(Thing) },
                        null);
                }
                if (isReservedByQuestMethod != null)
                {
                    object res = isReservedByQuestMethod.Invoke(null, new object[] { item });
                    if (res is bool b) return b;
                    return true; // Fail-closed on unexpected return type
                }
                // Check active quests' LookTargets for direct references to this Thing.
                QuestManager qm = Find.QuestManager;
                if (qm != null)
                {
                    List<Quest> quests = qm.QuestsListForReading;
                    for (int i = 0; i < quests.Count; i++)
                    {
                        Quest q = quests[i];
                        if (q == null || q.State != QuestState.Ongoing) continue;
                        if (q.QuestLookTargets != null)
                        {
                            foreach (RimWorld.Planet.GlobalTargetInfo target in q.QuestLookTargets)
                            {
                                if (target.HasThing && ReferenceEquals(target.Thing, item)) return true;
                            }
                        }
                    }
                }
                return false;
            }
            catch
            {
                return true; // Fail-closed: any uncertainty treats item as quest-protected.
            }
        }
    }

    public static class SMVoidOverloadController
    {
        public static Building_SMStorageUnit PickOverloadTarget(MapComponent_StoragePool pool)
        {
            if (pool == null) return null;
            IReadOnlyList<Building_SMStorageUnit> units = pool.Units;
            Building_SMStorageUnit best = null;
            int bestScore = int.MinValue;
            for (int i = 0; i < units.Count; i++)
            {
                Building_SMStorageUnit u = units[i];
                if (u == null || !u.IsActive) continue;
                int score = (u.IsCore ? 1000 : 0) + (u.IsEmpImmune ? 0 : 200) + u.UsedSlots;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = u;
                }
            }
            return best;
        }

        public static SMOverloadOutcome TriggerOverload(Map map, Building_SMStorageUnit preferredTarget = null)
        {
            SMOverloadOutcome outcome = default(SMOverloadOutcome);
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (map == null || pool == null) return outcome;

            Building_SMStorageUnit target = (preferredTarget != null && preferredTarget.IsActive && preferredTarget.Map == map)
                ? preferredTarget
                : PickOverloadTarget(pool);
            if (target == null) return outcome;

            int throttleTicks = SMResilienceLogic.ComputeOverloadThrottleTicks(target.Tier, target.EmShieldCoated);
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;

            // Snapshot active pool stacks so safe venting cannot invalidate enumeration.
            List<Thing> snapshot = new List<Thing>(32);
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
            if (indexed != null)
            {
                foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
                {
                    List<Thing> bucket = kv.Value;
                    if (bucket == null) continue;
                    for (int i = 0; i < bucket.Count; i++)
                    {
                        if (bucket[i] != null && !bucket[i].Destroyed) snapshot.Add(bucket[i]);
                    }
                }
            }

            int protectedSkipped = 0;
            int ventedStacks = 0;
            int ventedItems = 0;

            for (int i = 0; i < snapshot.Count; i++)
            {
                Thing stack = snapshot[i];
                if (stack == null || stack.Destroyed || !pool.IsStackUsable(stack, null)) continue;
                int avail = pool.AvailableToWithdraw(stack, null);
                if (SMOverloadProtection.IsProtected(stack, avail))
                {
                    protectedSkipped++;
                    continue;
                }
                if (ventedStacks >= SMResilienceLogic.OverloadMaxEjectStacks) continue;

                int want = SMResilienceLogic.ComputeSafeEjectCount(avail, SMResilienceLogic.OverloadMaxEjectPerStack);
                if (want <= 0) continue;
                int dumped = pool.TryDumpToSafeGround(stack, want, target.Position, out _, leaseTicks: 2400, requireCurrentMap: false);
                if (dumped > 0)
                {
                    ventedStacks++;
                    ventedItems += dumped;
                }
            }

            target.ApplyOverloadThrottle(throttleTicks);
            pool.SetOverloadThrottleUntil(SMResilienceLogic.MergeEmpOfflineUntil(pool.OverloadThrottleUntilTick, now, throttleTicks));
            GenTemperature.PushHeat(target.Position, map, 120f);
            pool.RecordAudit(SMAuditKind.VoidOverload, target.def?.defName, ventedItems,
                "protected=" + protectedSkipped + ",throttle=" + throttleTicks);

            int throttleSec = Math.Max(1, throttleTicks / 60);
            Find.LetterStack?.ReceiveLetter(
                "SM_OverloadLetterTitle".Translate(),
                "SM_OverloadLetterBody".Translate(target.LabelCap, throttleSec, SMFormat.Exact(ventedItems), protectedSkipped),
                LetterDefOf.ThreatSmall,
                target);

            outcome.Triggered = true;
            outcome.TargetCore = target;
            outcome.ThrottleTicks = throttleTicks;
            outcome.VentedStacks = ventedStacks;
            outcome.VentedItems = ventedItems;
            outcome.ProtectedSkippedStacks = protectedSkipped;
            return outcome;
        }
    }

    public sealed class IncidentWorker_SMVoidOverload : IncidentWorker
    {
        protected override bool CanFireNowSub(IncidentParms parms)
        {
            if (!base.CanFireNowSub(parms)) return false;
            if (!(parms.target is Map map)) return false;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null || pool.ActiveCoreCount <= 0 || pool.IsOverloadThrottled || pool.HasInfiniteCapacity) return false;
            for (int i = 0; i < pool.Units.Count; i++)
            {
                Building_SMStorageUnit u = pool.Units[i];
                if (u != null && u.IsActive && u.IsCore && u.Tier >= 5) return false;
            }

            pool.GetTotalSlotStats(out long used, out long total);
            bool highLoad = total > 0L && (double)used / (double)total >= SMResilienceLogic.OverloadMinFillRatioForIncident;
            bool stressed = SMResilienceLogic.IsSolarFlareActive(map);
            return highLoad || stressed;
        }

        protected override bool TryExecuteWorker(IncidentParms parms)
        {
            if (!(parms.target is Map map)) return false;
            return SMVoidOverloadController.TriggerOverload(map).Triggered;
        }
    }

    // Resilience state & periodic maintenance for MapComponent_StoragePool (kept in a partial
    // file so MapComponent_StoragePool.Core.cs stays comfortably within the 500-line cap).
    public sealed partial class MapComponent_StoragePool
    {
        private int overloadThrottleUntilTick;
        private int lastResilienceTick = -1;
        private bool lastSolarFlareActive;
        private bool lastSupercapBackupActive;

        public int OverloadThrottleUntilTick => overloadThrottleUntilTick;

        public bool IsOverloadThrottled => overloadThrottleUntilTick > NowTick();

        public void SetOverloadThrottleUntil(int untilTick)
        {
            if (untilTick > overloadThrottleUntilTick) overloadThrottleUntilTick = untilTick;
        }

        public bool HasActiveSupercapBackup
        {
            get
            {
                if (!SMResilienceLogic.IsSolarFlareActive(map)) return false;
                for (int i = 0; i < units.Count; i++)
                {
                    Building_SMStorageUnit u = units[i];
                    if (u != null && u.IsRunningOnSupercapacitor) return true;
                }
                return false;
            }
        }

        public bool HasActiveSupercapBackupOnNet(PowerNet net)
        {
            if (net == null || !SMResilienceLogic.IsSolarFlareActive(map)) return false;
            for (int i = 0; i < units.Count; i++)
            {
                Building_SMStorageUnit u = units[i];
                if (u != null && u.IsRunningOnSupercapacitor && ReferenceEquals(u.PowerNet, net)) return true;
            }
            return false;
        }

        internal void ExposeResilienceData()
        {
            Scribe_Values.Look(ref overloadThrottleUntilTick, "overloadThrottleUntilTick", 0);
            ExposeOrbitalScanData();
            ExposeChipPolicyData();
            ExposeTelemetryData();
            ExposeGlobalGridData();
            ExposeBlackMarketData();
        }

        internal void TickResilienceMaintenance(int tick)
        {
            if (tick % 30 != 0) return;
            int delta = lastResilienceTick >= 0 && tick > lastResilienceTick
                ? Math.Min(300, tick - lastResilienceTick)
                : 30;
            lastResilienceTick = tick;

            bool solarFlare = SMResilienceLogic.IsSolarFlareActive(map);
            bool anyChanged = false;
            for (int i = 0; i < units.Count; i++)
            {
                Building_SMStorageUnit u = units[i];
                if (u != null && u.Spawned && !u.Destroyed)
                {
                    if (u.TickResilience(tick, delta, solarFlare)) anyChanged = true;
                    SMCryoCoolingLogic.TickUnitCooling(u);
                }
            }

            if (overloadThrottleUntilTick > 0 && tick >= overloadThrottleUntilTick)
            {
                overloadThrottleUntilTick = 0;
            }

            bool backupNow = solarFlare && HasActiveSupercapBackup;
            if (backupNow && !lastSupercapBackupActive)
            {
                RecordAudit(SMAuditKind.SupercapActive, null, 1, "solar_flare_backup");
            }
            if (anyChanged || solarFlare != lastSolarFlareActive || backupNow != lastSupercapBackupActive)
            {
                lastSolarFlareActive = solarFlare;
                lastSupercapBackupActive = backupNow;
                // Release outgoing claims on any storage unit that transitioned offline (including
                // dependent units on a grid whose emergency supercapacitor just ran dry).
                for (int i = 0; i < units.Count; i++)
                {
                    Building_SMStorageUnit u = units[i];
                    if (u != null && !u.IsActive) ReleaseClaimsForUnit(u);
                }
                MarkDirty();
                map?.resourceCounter?.UpdateResourceCounts();
            }
            TickChipPolicyMonitor(tick);
            TickTelemetrySampling(tick);
            TickBlackMarketHeat(tick);
            TickOrbitalScan(tick);
        }
    }
}
