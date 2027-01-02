using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Zero-hard-dependency soft-reflection bridges for additional popular RimWorld 1.7 mods:
    // 1. Universal Blueprints (RimworldPrefabProject): material counts in PrefabPlaceFilterWindow & DesignatorPlacePrefab.
    // 2. Vanilla Cooking Expanded (VCE): count upgraded meals/soups/stews stored in vault for Do-Until-X bills.
    // 3. [A6K] Shared Tools: demand-hint replenishment for ToolRack missing quota tools when demand delivery enabled.
    // 4. Livestock Automation (DiceLivestockAutomation): demand-hint DLA_FeedMash when troughs need feed.
    internal static class Compat_ExtraMods
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        // Universal Blueprints
        private static Func<object, Dictionary<ThingDef, int>> ubGetPreviewInv;
        private static Func<object, List<KeyValuePair<ThingDef, int>>> ubGetPreviewReqs;

        // Vanilla Cooking Expanded
        private static Dictionary<ThingDef, ThingDef> vceMealUpgrades;
        private static Type vceCompMealUpgradeType;
        private static Func<object, ThingDef> vceGetOriginalDef;

        // [A6K] Shared Tools
        private static Type stRackType;
        private static Func<object, int> stGetSlotsLeft;
        private static Func<object, bool> stGetForbidden;
        private static Func<object, Dictionary<ThingDef, int>> stGetQuota;
        private static FastInvokeHandler stInvokeOwned;

        // Livestock Automation
        private static ThingDef dlaFeedMashDef;
        private static ThingDef dlaFeedTroughDef;
        private static FastInvokeHandler dlaCanAcceptHaulNow;

        internal static void TryApply(Harmony harmony)
        {
            if (harmony == null) return;
            int applied = 0;
            applied += TryPatchUniversalBlueprints(harmony);
            applied += TryPatchVceMealUpgrades(harmony);
            applied += TryPatchSharedTools(harmony);
            applied += TryPatchLivestockAutomation(harmony);
            if (applied > 0)
            {
                Log.Message("[StorageMechanism] Extended mod compat bridges active: " + applied);
            }
        }

        // ==================== 1. Universal Blueprints ====================

        private static int TryPatchUniversalBlueprints(Harmony harmony)
        {
            int count = 0;
            try
            {
                Type filterWin = AccessTools.TypeByName("RimworldPrefabProject.UI.PrefabPlaceFilterWindow");
                MethodInfo countMat = filterWin != null
                    ? AccessTools.Method(filterWin, "CountAvailableMaterial", new[] { typeof(Map), typeof(ThingDef) })
                    : null;
                if (countMat != null && countMat.ReturnType == typeof(int))
                {
                    harmony.Patch(countMat, postfix: new HarmonyMethod(typeof(Compat_ExtraMods), nameof(UB_CountMaterial_Postfix)));
                    count++;
                }

                Type placeDes = AccessTools.TypeByName("RimworldPrefabProject.Core.Designators.DesignatorPlacePrefab");
                MethodInfo refreshInv = placeDes != null
                    ? AccessTools.Method(placeDes, "RefreshPreviewMaterialInventory", new[] { typeof(Map) })
                    : null;
                if (refreshInv != null)
                {
                    ubGetPreviewInv = SMFastReflect.CompileFieldGetter<Dictionary<ThingDef, int>>(
                        placeDes.GetField("previewMaterialInventory", AnyInstance));
                    ubGetPreviewReqs = SMFastReflect.CompileFieldGetter<List<KeyValuePair<ThingDef, int>>>(
                        placeDes.GetField("sortedPreviewMaterialRequirements", AnyInstance));
                    if (ubGetPreviewInv != null && ubGetPreviewReqs != null)
                    {
                        harmony.Patch(refreshInv, postfix: new HarmonyMethod(typeof(Compat_ExtraMods), nameof(UB_RefreshPreview_Postfix)));
                        count++;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatExtra.UniversalBlueprints", ex); }
            return count;
        }

        private static void UB_CountMaterial_Postfix(Map map, ThingDef material, ref int __result)
        {
            if (map == null || material == null || material.category != ThingCategory.Item) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return;
            long vault = pool.GetUsableDefSummary(material, null).TotalAvail;
            if (vault > 0L)
            {
                __result = SMCapacityMath.ClampToInt((long)__result + vault);
            }
        }

        private static void UB_RefreshPreview_Postfix(object __instance, Map map, bool __result)
        {
            if (!__result || __instance == null || map == null) return;
            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
                if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return;
                Dictionary<ThingDef, int> inv = ubGetPreviewInv(__instance);
                List<KeyValuePair<ThingDef, int>> reqs = ubGetPreviewReqs(__instance);
                if (inv == null || reqs == null) return;
                for (int i = 0; i < reqs.Count; i++)
                {
                    ThingDef key = reqs[i].Key;
                    if (key == null || key.category != ThingCategory.Item) continue;
                    long vault = pool.GetUsableDefSummary(key, null).TotalAvail;
                    if (vault > 0L)
                    {
                        inv.TryGetValue(key, out int cur);
                        inv[key] = SMCapacityMath.ClampToInt((long)cur + vault);
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatExtra.UBPreview", ex); }
        }

        // ==================== 2. Vanilla Cooking Expanded ====================

        private static int TryPatchVceMealUpgrades(Harmony harmony)
        {
            try
            {
                Type staticCol = AccessTools.TypeByName("VanillaCookingExpanded.StaticCollections");
                FieldInfo field = staticCol?.GetField("MealUpgrades", AnyStatic);
                vceMealUpgrades = field?.GetValue(null) as Dictionary<ThingDef, ThingDef>;
                vceCompMealUpgradeType = AccessTools.TypeByName("VanillaCookingExpanded.CompMealUpgrade");
                vceGetOriginalDef = SMFastReflect.CompileFieldGetter<ThingDef>(
                    vceCompMealUpgradeType?.GetField("OriginalDef", AnyInstance))
                    ?? SMFastReflect.CompilePropertyGetter<ThingDef>(
                    vceCompMealUpgradeType?.GetProperty("OriginalDef", AnyInstance));
                if (vceMealUpgrades == null || vceCompMealUpgradeType == null || vceGetOriginalDef == null) return 0;
                MethodInfo m = AccessTools.Method(typeof(RecipeWorkerCounter), nameof(RecipeWorkerCounter.CountProducts));
                if (m == null) return 0;
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(Compat_ExtraMods), nameof(VCE_CountProducts_Postfix)));
                return 1;
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatExtra.VCE", ex); return 0; }
        }

        private static bool IsVceUpgradedFrom(Thing t, ThingDef original)
        {
            if (!(t is ThingWithComps twc) || twc.AllComps == null) return false;
            List<ThingComp> comps = twc.AllComps;
            for (int i = 0; i < comps.Count; i++)
            {
                ThingComp c = comps[i];
                if (c != null && vceCompMealUpgradeType.IsInstanceOfType(c))
                {
                    return vceGetOriginalDef(c) == original;
                }
            }
            return false;
        }

        private static void VCE_CountProducts_Postfix(RecipeWorkerCounter __instance, Bill_Production bill, ref int __result)
        {
            if (vceMealUpgrades == null || __instance?.recipe?.products == null ||
                __instance.recipe.products.Count == 0 || bill?.Map == null || bill.GetIncludeSlotGroup() != null)
            {
                return;
            }
            ThingDef prod = __instance.recipe.products[0].thingDef;
            if (prod == null || !vceMealUpgrades.TryGetValue(prod, out ThingDef upgraded) || upgraded == null) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(bill.Map);
            if (pool == null || pool.ActiveUnitCount <= 0) return;
            List<Thing> stacks = pool.GetStacksOfDef(upgraded);
            if (stacks == null || stacks.Count == 0) return;
            bool freshOnly = prod.CountAsResource && !bill.includeEquipped &&
                bill.hpRange.min == 0f && bill.hpRange.max == 1f &&
                bill.qualityRange.min == QualityCategory.Awful && bill.qualityRange.max == QualityCategory.Legendary &&
                !bill.limitToAllowedStuff;
            long add = 0L;
            for (int i = 0; i < stacks.Count; i++)
            {
                Thing t = stacks[i];
                if (t == null || t.Destroyed || t.stackCount <= 0) continue;
                if (!(t.holdingOwner?.Owner is Building_SMStorageUnit u) || !u.IsActive || u.Map != bill.Map || u.Position.Fogged(bill.Map))
                    continue;
                if (freshOnly && RottableUtility.IsNotFresh(t)) continue;
                if (!IsVceUpgradedFrom(t, prod)) continue;
                if (!__instance.CountValidThing(t, bill, upgraded)) continue;
                add += t.stackCount;
                if (add >= int.MaxValue) { add = int.MaxValue; break; }
            }
            if (add > 0L)
            {
                __result = SMCapacityMath.ClampToInt((long)__result + add);
            }
        }

        // ==================== 3. [A6K] Shared Tools ====================

        private static int TryPatchSharedTools(Harmony harmony)
        {
            try
            {
                Type wgType = AccessTools.TypeByName("A6K.SharedTools.Supply");
                stRackType = AccessTools.TypeByName("A6K.SharedTools.ToolRack");
                if (wgType == null || stRackType == null) return 0;
                MethodInfo m = AccessTools.Method(wgType, "JobOnThing", new[] { typeof(Pawn), typeof(Thing), typeof(bool) });
                stGetSlotsLeft = SMFastReflect.CompilePropertyGetter<int>(stRackType.GetProperty("SlotsLeft", AnyInstance));
                stGetForbidden = SMFastReflect.CompilePropertyGetter<bool>(stRackType.GetProperty("Forbidden", AnyInstance));
                stGetQuota = SMFastReflect.CompileFieldGetter<Dictionary<ThingDef, int>>(stRackType.GetField("quota", AnyInstance));
                stInvokeOwned = SMFastReflect.CompileMethod(stRackType.GetMethod("Owned", AnyInstance, null, new[] { typeof(ThingDef) }, null));
                if (m == null || stGetSlotsLeft == null || stGetQuota == null || stInvokeOwned == null) return 0;
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(Compat_ExtraMods), nameof(SharedTools_Postfix)));
                return 1;
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatExtra.SharedTools", ex); return 0; }
        }

        private static void SharedTools_Postfix(Job __result, Pawn pawn, Thing t)
        {
            if (__result != null || pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer ||
                pawn.Map == null || t == null || !stRackType.IsInstanceOfType(t)) return;
            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled || !pool.AllowsAutoWithdraw) return;
                if ((stGetForbidden != null && stGetForbidden(t)) || stGetSlotsLeft(t) <= 0) return;
                Dictionary<ThingDef, int> quota = stGetQuota(t);
                if (quota == null || quota.Count == 0) return;
                foreach (KeyValuePair<ThingDef, int> kv in quota)
                {
                    if (kv.Key == null || kv.Value <= 0) continue;
                    int owned = stInvokeOwned(t, kv.Key) is int o ? o : 0;
                    if (owned >= kv.Value) continue;
                    if (!pool.CanAcceptDemandMaterial(kv.Key)) continue;
                    if (pool.GetUsableDefSummary(kv.Key, pawn).TotalAvail > 0L)
                    {
                        pool.NoteFixedDemand(pawn, kv.Key, Math.Min(kv.Value - owned, kv.Key.stackLimit), minCount: 1, targetId: t.thingIDNumber);
                        return;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatExtra.SharedToolsPost", ex); }
        }

        // ==================== 4. Livestock Automation ====================

        private static int TryPatchLivestockAutomation(Harmony harmony)
        {
            try
            {
                Type wgType = AccessTools.TypeByName("DiceLivestockAutomation.WorkGiver_HaulFeedToTrough");
                Type defOfType = AccessTools.TypeByName("DiceLivestockAutomation.LivestockDefOf");
                Type troughType = AccessTools.TypeByName("DiceLivestockAutomation.Building_FeedTrough");
                if (wgType == null || defOfType == null || troughType == null) return 0;
                MethodInfo m = AccessTools.Method(wgType, "ShouldSkip", new[] { typeof(Pawn), typeof(bool) });
                dlaFeedMashDef = defOfType.GetField("DLA_FeedMash", AnyStatic)?.GetValue(null) as ThingDef;
                dlaFeedTroughDef = defOfType.GetField("DLA_FeedTrough", AnyStatic)?.GetValue(null) as ThingDef;
                dlaCanAcceptHaulNow = SMFastReflect.CompileMethod(
                    troughType.GetMethod("CanAcceptHaulNow", AnyInstance, null, new[] { typeof(bool), typeof(bool) }, null));
                if (m == null || dlaFeedMashDef == null || dlaFeedTroughDef == null || dlaCanAcceptHaulNow == null) return 0;
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(Compat_ExtraMods), nameof(LivestockFeed_Postfix)));
                return 1;
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatExtra.LivestockAuto", ex); return 0; }
        }

        private static void LivestockFeed_Postfix(Pawn pawn, bool forced, bool __result)
        {
            if (!__result || pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || pawn.Map == null) return;
            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled || !pool.AllowsAutoWithdraw) return;
                if (pool.GetUsableDefSummary(dlaFeedMashDef, pawn).TotalAvail <= 0L) return;
                if (pool.HasReachableGroundCandidate(pawn, dlaFeedMashDef)) return;

                List<Thing> troughs = pawn.Map.listerThings.ThingsOfDef(dlaFeedTroughDef);
                for (int i = 0; i < troughs.Count; i++)
                {
                    Thing t = troughs[i];
                    if (t == null || !t.Spawned || t.IsForbidden(pawn)) continue;
                    if (dlaCanAcceptHaulNow(t, forced, true) is bool canAccept && canAccept)
                    {
                        pool.NoteFixedDemand(pawn, dlaFeedMashDef, Math.Min(75, dlaFeedMashDef.stackLimit), minCount: 1, targetId: t.thingIDNumber);
                        return;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatExtra.LivestockPost", ex); }
        }
    }
}
