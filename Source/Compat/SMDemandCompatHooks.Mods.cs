using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    internal static partial class SMDemandCompatHooks
    {
        // 5. DMSAM AirAmmoPoolUtility
        private static MethodInfo dmsamEffectiveFilterMethod;

        // 6. DMS Legion AXF12
        private static Type axf12CompType;
        private static PropertyInfo axf12BuildingDefsProp;
        private static PropertyInfo axf12ReserveDefProp;
        private static PropertyInfo axf12AutofillProp;

        // 7. Dubs Bad Hygiene WorkGiver_PlaceFertilizer
        private static FieldInfo dbhLiteModeField;
        private static FieldInfo dbhBiosolidsField;
        private static Type dbhAreaFertType;
        private static Type dbhMapCompType;
        private static FieldInfo dbhWgHyField;
        private static MethodInfo dbhPotentialCellsMethod;
        private static MethodInfo dbhCanDesignateCellMethod;

        private static int TryPatchDmsamAirAmmo(Harmony harmony)
        {
            try
            {
                Type utilType = AccessTools.TypeByName("DMSAM.AirAmmoPoolUtility");
                Type compType = AccessTools.TypeByName("DMSAM.CompAirAmmoPools");
                Type stateType = AccessTools.TypeByName("DMSAM.AirAmmoPoolState");
                if (utilType == null || compType == null || stateType == null) return 0;
                MethodInfo m = AccessTools.Method(utilType, "FindBestAmmo",
                    new[] { typeof(Pawn), compType, stateType });
                dmsamEffectiveFilterMethod = stateType.GetMethod("EffectiveFilter", AnyInstance, null, Type.EmptyTypes, null);
                if (m == null || m.ReturnType != typeof(Thing) || dmsamEffectiveFilterMethod == null) return 0;
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(SMDemandCompatHooks), nameof(DmsamAirAmmo_Postfix)));
                return 1;
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.DmsamAirAmmo", ex); return 0; }
        }

        private static void DmsamAirAmmo_Postfix(Thing __result, Pawn pawn, object pool)
        {
            if (pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || pawn.Map == null || pool == null) return;
            try
            {
                var storagePool = MapComponent_StoragePool.Get(pawn.Map);
                if (storagePool == null || !storagePool.HasDemandDeliveryEnabled) return;
                if (__result != null) { storagePool.ResolveDemand(pawn, __result.def); return; }
                var filter = dmsamEffectiveFilterMethod.Invoke(pool, null) as ThingFilter;
                if (filter == null) return;
                ThingDef chosen = storagePool.PickAvailableDemandDef(pawn, filter.AllowedThingDefs, null, 1);
                if (chosen != null)
                    storagePool.NoteClosest(chosen, pawn, pawn.Position, 9999f);
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.DmsamAirAmmoPost", ex); }
        }

        private static int TryPatchDmsLegionAxf12(Harmony harmony)
        {
            try
            {
                Type wgType = AccessTools.TypeByName("DMS_Legion.AXF12.WorkGiver_FillAXF12Ammo");
                axf12CompType = AccessTools.TypeByName("DMS_Legion.AXF12.CompAXF12AmmoReserve");
                if (wgType == null || axf12CompType == null) return 0;
                MethodInfo m = AccessTools.Method(wgType, "ShouldSkip", new[] { typeof(Pawn), typeof(bool) });
                axf12BuildingDefsProp = wgType.GetProperty("ReserveBuildingDefs", AnyStatic);
                axf12ReserveDefProp = axf12CompType.GetProperty("ReserveThingDef", AnyInstance);
                axf12AutofillProp = axf12CompType.GetProperty("AmountToAutofill", AnyInstance);
                if (m == null || axf12BuildingDefsProp == null || axf12ReserveDefProp == null || axf12AutofillProp == null)
                    return 0;
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(SMDemandCompatHooks), nameof(DmsLegionAxf12_Postfix)));
                return 1;
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.DmsLegionAxf12", ex); return 0; }
        }

        private static void DmsLegionAxf12_Postfix(Pawn pawn, bool forced, bool __result)
        {
            if (!__result || pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || pawn.Map == null) return;
            try
            {
                var pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled) return;
                var defs = axf12BuildingDefsProp.GetValue(null, null) as ThingDef[];
                if (defs == null || defs.Length == 0) return;
                ListerThings lister = pawn.Map.listerThings;
                for (int i = 0; i < defs.Length; i++)
                {
                    List<Thing> buildings = lister.ThingsOfDef(defs[i]);
                    for (int j = 0; j < buildings.Count; j++)
                    {
                        Thing b = buildings[j];
                        if (b == null || !b.Spawned || b.Faction != pawn.Faction || b.IsForbidden(pawn)) continue;
                        ThingComp comp = FindCompOfType(b, axf12CompType);
                        if (comp == null) continue;
                        int want = axf12AutofillProp.GetValue(comp, null) is int w ? w : 0;
                        ThingDef ammoDef = axf12ReserveDefProp.GetValue(comp, null) as ThingDef;
                        if (want <= 0 || ammoDef == null || pool.HasReachableGroundCandidate(pawn, ammoDef)) continue;
                        if (!pawn.CanReserveAndReach(b, PathEndMode.Touch, Danger.Deadly, 1, -1, null, forced)) continue;
                        if (pool.CanAcceptDemandMaterial(ammoDef) && pool.PoolDeliverableCount(pawn, ammoDef, 1) > 0)
                        {
                            pool.NoteFixedDemand(pawn, ammoDef, want, minCount: 1, targetId: b.thingIDNumber);
                            return;
                        }
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.DmsLegionAxf12Post", ex); }
        }

        private static int TryPatchDbhFertilizer(Harmony harmony)
        {
            try
            {
                Type wgType = AccessTools.TypeByName("DubsBadHygiene.WorkGiver_PlaceFertilizer");
                Type settingsType = AccessTools.TypeByName("DubsBadHygiene.Settings");
                Type dubDefType = AccessTools.TypeByName("DubsBadHygiene.DubDef");
                dbhAreaFertType = AccessTools.TypeByName("DubsBadHygiene.Area_Fertilizer");
                dbhMapCompType = AccessTools.TypeByName("DubsBadHygiene.MapComponent_Hygiene");
                if (wgType == null || settingsType == null || dubDefType == null ||
                    dbhAreaFertType == null || dbhMapCompType == null) return 0;
                MethodInfo m = AccessTools.Method(wgType, "ShouldSkip", new[] { typeof(Pawn), typeof(bool) });
                dbhLiteModeField = settingsType.GetField("LiteMode", AnyStatic);
                dbhBiosolidsField = dubDefType.GetField("Biosolids", AnyStatic);
                dbhWgHyField = wgType.GetField("hy", AnyInstance);
                dbhPotentialCellsMethod = wgType.GetMethod("PotentialWorkCellsGlobal", AnyInstance, null, new[] { typeof(Pawn) }, null);
                dbhCanDesignateCellMethod = wgType.GetMethod("CanDesignateCell", AnyInstance, null, new[] { typeof(Pawn), typeof(IntVec3), typeof(Map) }, null);
                if (m == null || dbhBiosolidsField == null || dbhWgHyField == null ||
                    dbhPotentialCellsMethod == null || dbhCanDesignateCellMethod == null) return 0;
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(SMDemandCompatHooks), nameof(DbhFertilizer_Postfix)));
                return 1;
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.DbhFertilizer", ex); return 0; }
        }

        private static void DbhFertilizer_Postfix(object __instance, Pawn pawn, bool __result)
        {
            if (!__result || __instance == null || pawn?.Spawned != true ||
                pawn.Faction != Faction.OfPlayer || pawn.Map == null || pawn.carryTracker == null) return;
            try
            {
                var pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled) return;
                if (dbhLiteModeField != null && dbhLiteModeField.GetValue(null) is bool lite && lite) return;
                ThingDef biosolids = dbhBiosolidsField.GetValue(null) as ThingDef;
                if (biosolids == null || !pool.CanAcceptDemandMaterial(biosolids)) return;
                int maxCarry = pawn.carryTracker.MaxStackSpaceEver(biosolids);
                if (maxCarry < 10 || pool.PoolDeliverableCount(pawn, biosolids, 10) < 10) return;

                Area area = null;
                List<Area> areas = pawn.Map.areaManager?.AllAreas;
                if (areas != null)
                {
                    for (int i = 0; i < areas.Count; i++)
                        if (dbhAreaFertType.IsInstanceOfType(areas[i])) { area = areas[i]; break; }
                }
                if (area == null) return;

                MapComponent hy = pawn.Map.GetComponent(dbhMapCompType);
                if (hy == null) return;
                dbhWgHyField.SetValue(__instance, hy);

                bool hasWorkCell = false;
                if (dbhPotentialCellsMethod.Invoke(__instance, new object[] { pawn }) is IEnumerable<IntVec3> cells)
                {
                    int checkedCount = 0;
                    foreach (IntVec3 c in cells)
                    {
                        if (++checkedCount > 256) break;
                        if (c.IsForbidden(pawn) || !pawn.CanReach(c, PathEndMode.Touch, Danger.Deadly)) continue;
                        if (dbhCanDesignateCellMethod.Invoke(__instance, new object[] { pawn, c, pawn.Map }) is bool ok && ok)
                        {
                            hasWorkCell = true;
                            break;
                        }
                    }
                }
                if (!hasWorkCell) return;
                int want = Math.Min(biosolids.stackLimit, Math.Max(10, maxCarry));
                pool.NoteFixedDemand(pawn, biosolids, want, minCount: 10);
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.DbhFertilizerPost", ex); }
        }

        private static int TryPatchThirdPartyPaint(Harmony harmony)
        {
            int count = 0;
            var targets = new[]
            {
                ("DubRoss.WorkGiver_PaintFloors", "HasJobOnCell", new[] { typeof(Pawn), typeof(IntVec3), typeof(bool) }),
                ("DubRoss.WorkGiver_PaintThings", "HasJobOnThing", new[] { typeof(Pawn), typeof(Thing), typeof(bool) }),
                ("NanameFloors.WorkGiver_PaintCoverFloor", "HasJobOnCell", new[] { typeof(Pawn), typeof(IntVec3), typeof(bool) })
            };
            var postfix = new HarmonyMethod(typeof(SMDemandCompatHooks), nameof(ThirdPartyPaint_Postfix));
            for (int i = 0; i < targets.Length; i++)
            {
                try
                {
                    Type t = AccessTools.TypeByName(targets[i].Item1);
                    MethodInfo m = t != null ? AccessTools.Method(t, targets[i].Item2, targets[i].Item3) : null;
                    if (m != null) { harmony.Patch(m, postfix: postfix); count++; }
                }
                catch (Exception ex) { Bootstrap.ReportError("CompatDemand.Paint" + i, ex); }
            }
            return count;
        }

        private static void ThirdPartyPaint_Postfix(Pawn pawn, bool __result)
            => SMPaintDyeDemand.NoteIfMissingDye(pawn, __result);

        private static int TryPatchAlphaGenesMetal(Harmony harmony)
        {
            try
            {
                Type jgType = AccessTools.TypeByName("AlphaGenes.JobGiver_GetMetalicResource");
                MethodInfo m = jgType != null
                    ? AccessTools.Method(jgType, "GetMetalsForMass", new[] { typeof(Pawn), typeof(float), typeof(int).MakeByRefType() })
                    : null;
                if (m == null) return 0;
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(SMDemandCompatHooks), nameof(AlphaGenesMetal_Postfix)));
                return 1;
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.AlphaGenes", ex); return 0; }
        }

        private static void AlphaGenesMetal_Postfix(Thing __result, Pawn pawn, float mass)
        {
            if (pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || pawn.Map == null || !(mass > 0f)) return;
            try
            {
                var pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled) return;
                if (__result != null) { pool.ResolveDemand(pawn, __result.def); return; }
                ThingDef bestDef = null;
                int bestCount = 0;
                float bestCost = float.PositiveInfinity;
                foreach (var pair in pool.GetIndexedStacks())
                {
                    ThingDef def = pair.Key;
                    if (def == null || !def.IsMetal || def.defName == "Bioferrite" ||
                        !pool.CanAcceptDemandMaterial(def)) continue;
                    float unitMass = def.GetStatValueAbstract(StatDefOf.Mass);
                    if (!(unitMass > 0f)) continue;
                    int needed = Mathf.CeilToInt(mass / unitMass) + 1;
                    if (needed <= 0 || needed > def.stackLimit) continue;
                    if (pool.PoolDeliverableCount(pawn, def, needed) < needed) continue;
                    float cost = def.GetStatValueAbstract(StatDefOf.MarketValue) * needed;
                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        bestDef = def;
                        bestCount = needed;
                    }
                }
                if (bestDef != null && bestCount > 0)
                    pool.NoteFixedDemand(pawn, bestDef, bestCount, minCount: bestCount);
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.AlphaGenesPost", ex); }
        }
    }
}
