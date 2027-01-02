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
                        cur = 0;
                    }
                    if (shouldCountDel != null && !shouldCountDel(__instance, item))
                    {
                        continue;
                    }
                    long multiplicity = cont[i] is MinifiedThing ? cont[i].stackCount : 1;
                    counts[item.def] = SMCapacityMath.ClampToInt(cur + multiplicity * item.stackCount);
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
            long add = 0;
            List<Thing> stacks = pool.GetStacksOfDef(prod);
            if (stacks != null) add += CountStored(__instance, bill, prod, stacks, false);
            if (prod.Minifiable)
            {
                // Minified buildings are indexed by the package definition, not by the product.
                foreach (var bucket in pool.GetIndexedStacks())
                {
                    if (bucket.Key == prod || bucket.Key?.thingClass == null ||
                        !typeof(MinifiedThing).IsAssignableFrom(bucket.Key.thingClass)) continue;
                    add += CountStored(__instance, bill, prod, bucket.Value, true);
                }
            }
            if (add > 0)
            {
                __result = (int)Math.Min(int.MaxValue, __result + add);
            }
        }

        private static long CountStored(RecipeWorkerCounter counter, Bill_Production bill, ThingDef prod,
            List<Thing> stacks, bool unpack)
        {
            long sum = 0;
            foreach (Thing t in stacks)
            {
                if (t == null || t.Destroyed || t.stackCount <= 0 ||
                    !(t.holdingOwner?.Owner is Building_SMStorageUnit u) ||
                    !u.IsActive || u.Map != bill.Map || u.Position.Fogged(bill.Map)) continue;
                Thing product = unpack ? (t as MinifiedThing)?.InnerThing : t;
                if (product == null || product.Destroyed || product.def != prod ||
                    (bill.limitToAllowedStuff && bill.ingredientFilter == null) ||
                    !counter.CountValidThing(product, bill, prod)) continue;
                sum += (long)product.stackCount * (unpack ? t.stackCount : 1);
                if (sum >= int.MaxValue) return int.MaxValue;
            }
            return sum;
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
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null)
            {
                return;
            }
            if (SMFeatureGate.Odyssey && pool.HasRegisteredTerminals)
            {
                IReadOnlyList<ISMTerminal> terms = pool.Terminals;
                for (int i = 0; i < terms.Count; i++)
                {
                    if (terms[i] is Building_SMGravPort gp && gp.Spawned && gp.def != null &&
                        gp.def.hasInteractionCell && gp.InteractionCell == c)
                    {
                        __result = false;
                        return;
                    }
                }
            }
            if (!pool.HasRegisteredHoppers)
            {
                return;
            }
            List<Thing> things = c.GetThingList(map);
            for (int i = 0; i < things.Count; i++)
            {
                if (things[i] is Building_SMHopper hopper)
                {
                    if (!hopper.AllowsHaulItem(t, pool))
                    {
                        __result = false;
                        return;
                    }
                }
            }
        }
    }

    // 4. Keep Building_Storage.Accepts in sync with the map-wide terminal filter & anti-reabsorb leases.
    [HarmonyPatch(typeof(Building_Storage), "Accepts", new[] { typeof(Thing) })]
    internal static class Patch_HopperAcceptsGuard
    {
        private static void Postfix(Building_Storage __instance, Thing t, ref bool __result)
        {
            if (!(__instance is Building_SMHopper hopper) || t == null) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(hopper.Map);
            if (__result)
            {
                if (!hopper.AllowsHaulItem(t, pool)) __result = false;
            }
            else if (CompBiocodable.IsBiocoded(t) && SMBiocodedWhitelist.IsWhitelisted(t) && hopper.AllowsHaulItem(t, pool))
            {
                __result = true;
            }
        }
    }
}
