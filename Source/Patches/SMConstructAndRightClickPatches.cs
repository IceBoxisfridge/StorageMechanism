using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Unblocks RimWorld 1.7's GenConstruct.CanGetResources_NewTemp gate so both right-click
    // force-build orders (FloatMenuOptionProvider_WorkGivers) and autonomous builders can
    // see construction materials stored inside the map's Void Pool.
    [HarmonyPatch(typeof(GenConstruct), "CanGetResources_NewTemp")]
    internal static class Patch_GenConstructCanGetResources
    {
        private static void Postfix(Thing thing, Pawn pawn, bool forced, ref bool __result)
        {
            if (__result || thing == null || pawn == null || !(thing is IConstructible c))
            {
                return;
            }
            if (pawn.Faction != Faction.OfPlayer || !pawn.Spawned || thing.Map == null || pawn.Map != thing.Map)
            {
                return;
            }
            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0 || !pool.HasAnyActiveTerminal)
                {
                    return;
                }
                if (pool.TryGetCachedConstructResult(pawn, thing, forced, out bool cached))
                {
                    if (cached)
                    {
                        __result = true;
                        JobFailReason.Clear();
                    }
                    return;
                }

                Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
                if (pool.FindNearestTerminal(pawn, thing.Position, maxDanger) == null)
                {
                    pool.StoreCachedConstructResult(pawn, thing, forced, false);
                    return;
                }

                if (thing is Blueprint_Install install)
                {
                    Thing mini = install.MiniToInstallOrBuildingToReinstall;
                    bool ok = mini is MinifiedThing && !mini.Destroyed && !mini.Spawned &&
                        mini.holdingOwner?.Owner is Building_SMStorageUnit &&
                        pool.IsStackUsable(mini, pawn) && pool.AvailableToWithdraw(mini, null) >= 1;
                    pool.StoreCachedConstructResult(pawn, thing, forced, ok);
                    if (ok)
                    {
                        __result = true;
                        JobFailReason.Clear();
                    }
                    return;
                }

                List<ThingDefCountClass> cost = c.TotalMaterialCost();
                if (cost == null || cost.Count == 0)
                {
                    pool.StoreCachedConstructResult(pawn, thing, forced, false);
                    return;
                }

                bool anyNeeded = false;
                bool allSatisfied = true;
                for (int i = 0; i < cost.Count; i++)
                {
                    ThingDefCountClass entry = cost[i];
                    if (entry?.thingDef == null) continue;
                    int needed = GetDeliverableNeed(c, entry.thingDef, pawn, forced);
                    if (needed <= 0) continue;
                    anyNeeded = true;

                    long poolAvail = pool.GetUsableDefSummary(entry.thingDef, pawn).TotalAvail;
                    if (forced)
                    {
                        if (poolAvail > 0L)
                        {
                            pool.StoreCachedConstructResult(pawn, thing, forced, true);
                            __result = true;
                            JobFailReason.Clear();
                            return;
                        }
                        continue;
                    }

                    if (poolAvail >= needed) continue;

                    long groundAvail = CountGroundNonForbidden(pawn.Map, pawn, entry.thingDef, needed - poolAvail);
                    if (groundAvail + poolAvail < needed)
                    {
                        allSatisfied = false;
                        break;
                    }
                }

                bool satisfied = anyNeeded && !forced && allSatisfied;
                pool.StoreCachedConstructResult(pawn, thing, forced, satisfied);
                if (satisfied)
                {
                    __result = true;
                    JobFailReason.Clear();
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("GenConstructCanGetResources", ex);
            }
        }

        internal static int GetDeliverableNeed(IConstructible c, ThingDef def, Pawn pawn, bool forced = false)
        {
            if (c == null || def == null) return 0;
            int needed = c.ThingCountNeeded(def);
            if (!forced && needed > 0 && pawn != null && c is IHaulEnroute enroute)
            {
                needed = Math.Min(needed, enroute.GetSpaceRemainingWithEnroute(def, pawn));
            }
            return needed > 0 ? needed : 0;
        }

        private static long CountGroundNonForbidden(Map map, Pawn pawn, ThingDef def, long stopAt)
        {
            if (stopAt <= 0L) return 0L;
            List<Thing> list = map.listerThings.ThingsOfDef(def);
            long total = 0L;
            for (int i = 0; i < list.Count; i++)
            {
                Thing t = list[i];
                if (t == null || t.Destroyed || t.IsForbidden(pawn)) continue;
                total += t.stackCount;
                if (total >= stopAt) break;
            }
            return total;
        }
    }

    public static class SMBuildStuffLogic
    {
        // Visibility is a map-level query. A particular builder's access and reservations
        // are checked separately when dispatching a delivery job.
        internal static long VisibleCount(Map map, MapComponent_StoragePool pool, ThingDef def, long limit)
        {
            List<Thing> stacks = pool?.GetStacksOfDef(def);
            if (stacks == null) return 0L;
            long total = 0L;
            for (int i = 0; i < stacks.Count; i++)
            {
                Thing s = stacks[i];
                if (s == null || s.Destroyed || s.stackCount <= 0) continue;
                Building_SMStorageUnit unit = s.holdingOwner?.Owner as Building_SMStorageUnit;
                if (unit == null || unit.Map != map || !unit.IsActive || unit.Position.Fogged(map)) continue;
                if (RottableUtility.GetRotStage(s) != RotStage.Fresh) continue;
                total += s.stackCount;
                if (total >= limit) break;
            }
            return total;
        }

        public static int ComputeEffectiveStuffCount(bool isStuff, int vanillaCount, long poolCount)
        {
            if (!isStuff || vanillaCount > 0 || poolCount <= 0L) return vanillaCount;
            return poolCount > int.MaxValue ? int.MaxValue : (int)poolCount;
        }
    }

    [HarmonyPatch(typeof(ResourceCounter), "GetCount", new[] { typeof(ThingDef) })]
    internal static class Patch_BuildStuffFromPool
    {
        private static void Postfix(Map ___map, ThingDef rDef, ref int __result)
        {
            if (___map == null || rDef == null || !rDef.IsStuff || __result > 0) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(___map);
            long visibleCount = SMBuildStuffLogic.VisibleCount(___map, pool, rDef, int.MaxValue);
            __result = SMBuildStuffLogic.ComputeEffectiveStuffCount(rDef.IsStuff, __result, visibleCount);
        }
    }
}
