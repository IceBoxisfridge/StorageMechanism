using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // 2. Top-right resource readout & Bill "Do until you have X" product counter.
    [HarmonyPatch(typeof(ResourceCounter), "UpdateResourceCounts")]
    internal static class Patch_ResourceCounter
    {
        private static readonly Func<ResourceCounter, Thing, bool> shouldCountDel =
            AccessTools.Method(typeof(ResourceCounter), "ShouldCount") != null
                ? (Func<ResourceCounter, Thing, bool>)Delegate.CreateDelegate(
                    typeof(Func<ResourceCounter, Thing, bool>),
                    AccessTools.Method(typeof(ResourceCounter), "ShouldCount"))
                : null;

        private static void Postfix(ResourceCounter __instance, Map ___map)
        {
            if (__instance == null || ___map == null)
            {
                return;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(___map);
            if (pool == null)
            {
                return;
            }
            Dictionary<ThingDef, int> counts = __instance.AllCountedAmounts;
            if (counts == null)
            {
                return;
            }
            IReadOnlyList<Building_SMStorageUnit> units = pool.Units;
            for (int u = 0; u < units.Count; u++)
            {
                Building_SMStorageUnit unit = units[u];
                if (unit == null || !unit.IsActive || unit.Position.Fogged(___map))
                {
                    continue;
                }
                ThingOwner<Thing> cont = unit.InnerContainer;
                for (int i = 0; i < cont.Count; i++)
                {
                    Thing item = MinifyUtility.GetInnerIfMinified(cont[i]);
                    if (item == null || item.Destroyed || item.stackCount <= 0 || !item.def.CountAsResource)
                    {
                        continue;
                    }
                    if (!counts.TryGetValue(item.def, out int cur))
                    {
                        continue;
                    }
                    if (shouldCountDel != null && !shouldCountDel(__instance, item))
                    {
                        continue;
                    }
                    counts[item.def] = (int)Math.Min(int.MaxValue, (long)cur + item.stackCount);
                }
            }
        }
    }

    [HarmonyPatch(typeof(RecipeWorkerCounter), "CountProducts")]
    internal static class Patch_RecipeWorkerCounter
    {
        private static void Postfix(RecipeWorkerCounter __instance, Bill_Production bill, ref int __result)
        {
            if (__instance?.recipe?.products == null || __instance.recipe.products.Count == 0 || bill?.Map == null)
            {
                return;
            }
            if (bill.GetIncludeSlotGroup() != null)
            {
                return;
            }
            ThingDef prod = __instance.recipe.products[0].thingDef;
            if (prod == null)
            {
                return;
            }
            // When ResourceCounter already counted this def without extra quality/HP/stuff/tainted filters, skip to avoid double-counting!
            if (prod.CountAsResource
                && !bill.includeEquipped
                && (bill.includeTainted || !prod.IsApparel || !prod.apparel.careIfWornByCorpse)
                && bill.hpRange.min == 0f && bill.hpRange.max == 1f
                && bill.qualityRange.min == QualityCategory.Awful && bill.qualityRange.max == QualityCategory.Legendary
                && !bill.limitToAllowedStuff)
            {
                return;
            }

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(bill.Map);
            if (pool == null)
            {
                return;
            }
            List<Thing> stacks = pool.GetStacksOfDef(prod);
            if (stacks == null || stacks.Count == 0)
            {
                return;
            }

            long add = 0;
            for (int i = 0; i < stacks.Count; i++)
            {
                Thing t = stacks[i];
                if (t == null || t.Destroyed || !MatchesBillFilter(bill, prod, t))
                {
                    continue;
                }
                Building_SMStorageUnit u = t.holdingOwner?.Owner as Building_SMStorageUnit;
                if (u == null || !u.IsActive || u.Position.Fogged(bill.Map))
                {
                    continue;
                }
                add += t.stackCount;
            }
            if (add > 0)
            {
                __result = (int)Math.Min(int.MaxValue, __result + add);
            }
        }

        private static bool MatchesBillFilter(Bill_Production bill, ThingDef prod, Thing t)
        {
            if (!bill.includeTainted && prod.IsApparel && t is Apparel ap && ap.WornByCorpse)
            {
                return false;
            }
            if (prod.useHitPoints && !bill.hpRange.IncludesEpsilon((float)t.HitPoints / t.MaxHitPoints))
            {
                return false;
            }
            CompQuality cq = t.TryGetComp<CompQuality>();
            if (cq != null && !bill.qualityRange.Includes(cq.Quality))
            {
                return false;
            }
            if (bill.limitToAllowedStuff && (bill.ingredientFilter == null || !bill.ingredientFilter.Allows(t.Stuff)))
            {
                return false;
            }
            return true;
        }
    }

    // 3. Prevent haulers from hauling items onto an unpowered or full StorageMechanism hopper.
    [HarmonyPatch(typeof(StoreUtility), "IsGoodStoreCell")]
    internal static class Patch_HopperStoreCellGuard
    {
        private static void Postfix(IntVec3 c, Map map, Thing t, ref bool __result)
        {
            if (!__result || map == null || t == null || !c.InBounds(map))
            {
                return;
            }
            List<Thing> things = c.GetThingList(map);
            for (int i = 0; i < things.Count; i++)
            {
                if (things[i] is Building_SMHopper hopper)
                {
                    if (!hopper.IsActive)
                    {
                        __result = false;
                        return;
                    }
                    MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
                    if (pool == null || !pool.AllowsHopperContactAbsorb || !pool.CanAcceptAnyOf(t))
                    {
                        __result = false;
                        return;
                    }
                }
            }
        }
    }
}
