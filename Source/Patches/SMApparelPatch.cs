using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // ==================== 6. Apparel Optimization ====================

    [HarmonyPatch(typeof(JobGiver_OptimizeApparel), "TryGiveJob")]
    internal static class Patch_OptimizeApparelFromPool
    {
        private const float MinApparelScoreGain = 0.05f;
        private const int PerPawnCheckIntervalTicks = 120;
        private const int FailureBackoffTicks = 600;

        private static readonly FieldInfo NeededWarmthField =
            AccessTools.Field(typeof(JobGiver_OptimizeApparel), "neededWarmth");

        private static readonly ConditionalWeakTable<Pawn, TickStamp> LastChecks =
            new ConditionalWeakTable<Pawn, TickStamp>();

        private sealed class TickStamp
        {
            public int NextCheckTick;
            public Dictionary<int, int> FailedItemUntil;
        }

        private static void Postfix(Pawn pawn, ref Job __result)
        {
            if (__result != null || pawn == null || SMJobDefOf.SM_TakeApparelAndWear == null)
            {
                return;
            }
            try
            {
                MapComponent_StoragePool readinessPool = MapComponent_StoragePool.Get(pawn.Map);
                if (readinessPool != null && !readinessPool.AllowsAutoWithdraw) return;
                if (!pawn.Spawned || pawn.Map == null || pawn.Drafted || pawn.Downed || pawn.InMentalState)
                {
                    return;
                }
                if (!pawn.IsColonistPlayerControlled)
                {
                    return;
                }
                if (pawn.outfits == null || pawn.apparel == null || pawn.RaceProps?.body == null)
                {
                    return;
                }
                var policy = pawn.outfits.CurrentApparelPolicy;
                if (policy == null || policy.filter == null)
                {
                    return;
                }
                if (pawn.carryTracker == null || pawn.carryTracker.CarriedThing != null)
                {
                    return;
                }
                if (!ShouldCheckNow(pawn))
                {
                    return;
                }

                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || pool.ActiveUnitCount <= 0 || pool.ActiveTerminalCount <= 0)
                {
                    return;
                }
                ISMTerminal terminal = pool.FindNearestTerminal(pawn);
                if (terminal == null || terminal.AsBuilding == null || terminal.AsBuilding.Destroyed || !terminal.IsActive || terminal.AsBuilding.IsForbidden(pawn))
                {
                    return;
                }
                bool canReachTerminal = terminal.TerminalKind == SMTerminalKind.BulkheadPort
                    ? terminal.AccessCell.IsValid && pawn.CanReach(terminal.AccessCell, PathEndMode.OnCell, Danger.Some)
                    : pawn.CanReserveAndReach(terminal.AsBuilding, terminal.AccessPathMode, Danger.Some, 1, -1, null, false);
                if (!canReachTerminal)
                {
                    return;
                }

                IReadOnlyDictionary<ThingDef, List<Thing>> index = pool.GetIndexedStacks();
                if (index == null || index.Count == 0)
                {
                    return;
                }

                object prevWarmth = null;
                bool warmthChanged = false;
                if (NeededWarmthField != null)
                {
                    try
                    {
                        prevWarmth = NeededWarmthField.GetValue(null);
                        NeededWarmth warmth = PawnApparelGenerator.CalculateNeededWarmth(
                            pawn, pawn.Map.TileInfo.tile, GenLocalDate.Twelfth(pawn));
                        NeededWarmthField.SetValue(null, warmth);
                        warmthChanged = true;
                    }
                    catch (Exception ex)
                    {
                        Bootstrap.ReportError("ApparelWarmth", ex);
                    }
                }

                Apparel bestApparel = null;
                float bestGain = MinApparelScoreGain;
                try
                {
                    List<Apparel> worn = pawn.apparel.WornApparel;
                    List<float> wornScores = new List<float>(worn.Count);
                    for (int i = 0; i < worn.Count; i++)
                    {
                        wornScores.Add(worn[i] != null ? JobGiver_OptimizeApparel.ApparelScoreRaw(pawn, worn[i]) : 0f);
                    }
                    int nowTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
                    foreach (KeyValuePair<ThingDef, List<Thing>> kv in index)
                    {
                        ThingDef def = kv.Key;
                        if (def == null || !def.IsApparel || kv.Value == null)
                        {
                            continue;
                        }
                        List<Thing> bucket = kv.Value;
                        for (int i = 0; i < bucket.Count; i++)
                        {
                            Apparel apparel = bucket[i] as Apparel;
                            if (apparel == null || apparel.Destroyed || apparel.def == null || apparel.def.apparel == null)
                            {
                                continue;
                            }
                            if (IsItemBackedOff(pawn, apparel, nowTick))
                            {
                                continue;
                            }
                            if (!policy.filter.Allows(apparel))
                            {
                                continue;
                            }
                            if (!pool.IsStackUsable(apparel, pawn))
                            {
                                continue;
                            }
                            if (pool.AvailableToWithdraw(apparel, pawn) < 1)
                            {
                                continue;
                            }
                            if (apparel.IsBurning())
                            {
                                continue;
                            }
                            if (!PassesWearChecks(pawn, apparel))
                            {
                                continue;
                            }
                            float gain = JobGiver_OptimizeApparel.ApparelScoreGain(pawn, apparel, wornScores);
                            if (gain > MinApparelScoreGain && gain > bestGain)
                            {
                                bestApparel = apparel;
                                bestGain = gain;
                            }
                        }
                    }
                }
                finally
                {
                    if (warmthChanged)
                    {
                        try
                        {
                            NeededWarmthField.SetValue(null, prevWarmth);
                        }
                        catch (Exception ex)
                        {
                            Bootstrap.ReportError("ApparelWarmthRestore", ex);
                        }
                    }
                }

                if (bestApparel == null)
                {
                    return;
                }
                Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeApparelAndWear, terminal.AsBuilding, bestApparel);
                job.count = 1;
                __result = job;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("OptimizeApparelFromPool", ex);
            }
        }

        private static bool ShouldCheckNow(Pawn pawn)
        {
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (LastChecks.TryGetValue(pawn, out TickStamp stamp))
            {
                if (now < stamp.NextCheckTick && stamp.NextCheckTick - now <= PerPawnCheckIntervalTicks)
                {
                    return false;
                }
                stamp.NextCheckTick = now + PerPawnCheckIntervalTicks;
                return true;
            }
            LastChecks.Add(pawn, new TickStamp { NextCheckTick = now + PerPawnCheckIntervalTicks });
            return true;
        }

        private static bool IsItemBackedOff(Pawn pawn, Apparel apparel, int now)
        {
            if (pawn == null || apparel == null || !LastChecks.TryGetValue(pawn, out TickStamp stamp) || stamp.FailedItemUntil == null)
            {
                return false;
            }
            if (!stamp.FailedItemUntil.TryGetValue(apparel.thingIDNumber, out int until))
            {
                return false;
            }
            if (now < until && until - now <= FailureBackoffTicks)
            {
                return true;
            }
            stamp.FailedItemUntil.Remove(apparel.thingIDNumber);
            return false;
        }

        internal static void NotifyWearFailed(Pawn pawn, Apparel apparel)
        {
            if (pawn == null || apparel == null)
            {
                return;
            }
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            int until = now + FailureBackoffTicks;
            if (!LastChecks.TryGetValue(pawn, out TickStamp stamp))
            {
                stamp = new TickStamp { NextCheckTick = now + PerPawnCheckIntervalTicks };
                LastChecks.Add(pawn, stamp);
            }
            if (stamp.FailedItemUntil == null)
            {
                stamp.FailedItemUntil = new Dictionary<int, int>(4);
            }
            stamp.FailedItemUntil[apparel.thingIDNumber] = until;
        }

        private static bool PassesWearChecks(Pawn pawn, Apparel apparel)
        {
            if (apparel.def.apparel.gender != Gender.None && apparel.def.apparel.gender != pawn.gender)
            {
                return false;
            }
            if (!DevelopmentalStageExtensions.Has(apparel.def.apparel.developmentalStageFilter, pawn.DevelopmentalStage))
            {
                return false;
            }
            if (CompBiocodable.IsBiocoded(apparel) && !CompBiocodable.IsBiocodedFor(apparel, pawn))
            {
                return false;
            }
            if (!ApparelUtility.HasPartsToWear(pawn, apparel.def))
            {
                return false;
            }
            if (!EquipmentUtility.CanEquip(apparel, pawn) || !apparel.PawnCanWear(pawn, ignoreGender: true))
            {
                return false;
            }
            return !HasProtectedApparelConflict(pawn, apparel);
        }

        internal static bool HasProtectedApparelConflict(Pawn pawn, Apparel candidate)
        {
            if (pawn?.apparel == null || candidate?.def == null) return false;
            List<Apparel> worn = pawn.apparel.WornApparel;
            for (int i = 0; i < worn.Count; i++)
            {
                Apparel wornApparel = worn[i];
                if (wornApparel == null || wornApparel == candidate)
                {
                    continue;
                }
                bool protectedWorn = pawn.apparel.IsLocked(wornApparel)
                    || (pawn.outfits?.forcedHandler != null && !pawn.outfits.forcedHandler.AllowedToAutomaticallyDrop(wornApparel));
                if (protectedWorn && !ApparelUtility.CanWearTogether(candidate.def, wornApparel.def, pawn.RaceProps.body))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
