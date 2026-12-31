using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Zero-hard-dependency demand-hint bridges for third-party jobs that scan ListerThings directly,
    // use multi-def ThingFilter.BestThingRequest (ThingRequestGroup), or use ClosestThing_Global_Reachable.
    // Never mutates third-party return values or runs validators on unspawned stacks; all deliveries
    // flow through SMShelfDemand / SMTerminalDemand and D0 SMStockAccess.Deliver.
    internal static partial class SMDemandCompatHooks
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        // 1. VEF PipeSystem.WorkGiver_BringToProcessor.FindCategoryIngredient
        private static PropertyInfo psProcessProp;
        private static PropertyInfo psProcessDefProp;
        private static FieldInfo psDisallowMixingField;
        private static MethodInfo psGetLastStoredMethod;
        private static FieldInfo psIngredientsField;
        private static FieldInfo psIngCategoryField;
        private static FieldInfo psIngDisallowedField;
        private static FieldInfo psIngOnlySmeltableField;
        private static FieldInfo psIngOnlyFreshCorpsesField;

        // 2. VEF WorkGiver_RefuelSecondary
        private static PropertyInfo vefDualPropsProp;
        private static FieldInfo vefSecondaryFilterField;
        private static MethodInfo vefGetSecondaryCountMethod;

        // 3. VQE Generator WorkGiver_RefuelWithOverdrive
        private static Type vqeOverdriveCompType;

        // 4. Fortified WorkGiver_DeliverPileBeamMaterials
        private static Type fffPileCompType;
        private static PropertyInfo fffPileNeedsProp;
        private static PropertyInfo fffPileOrderProp;
        private static MethodInfo fffPileCostOfMethod;
        private static MethodInfo fffPileMissingMethod;

        internal static void TryApply(Harmony harmony)
        {
            if (harmony == null) return;
            int applied = 0;
            applied += TryPatchPipeSystem(harmony);
            applied += TryPatchVefSecondaryRefuel(harmony);
            applied += TryPatchVqeOverdriveRefuel(harmony);
            applied += TryPatchFortifiedPaintAndPile(harmony);
            applied += TryPatchDmsamAirAmmo(harmony);
            applied += TryPatchDmsLegionAxf12(harmony);
            applied += TryPatchDbhFertilizer(harmony);
            applied += TryPatchThirdPartyPaint(harmony);
            applied += TryPatchAlphaGenesMetal(harmony);
            applied += Compat_DMSSynthriada.TryApply(harmony);
            if (applied > 0)
                Log.Message("[StorageMechanism] Demand compat bridges active: " + applied);
        }

        private static int TryPatchPipeSystem(Harmony harmony)
        {
            try
            {
                Type wgType = AccessTools.TypeByName("PipeSystem.WorkGiver_BringToProcessor");
                Type compType = AccessTools.TypeByName("PipeSystem.CompAdvancedResourceProcessor");
                if (wgType == null || compType == null) return 0;
                MethodInfo m = AccessTools.Method(wgType, "FindCategoryIngredient",
                    new[] { typeof(Pawn), compType, typeof(ThingCategoryDef) });
                if (m == null || m.ReturnType != typeof(Thing)) return 0;
                psProcessProp = compType.GetProperty("Process", AnyInstance);
                psProcessDefProp = compType.GetProperty("ProcessDef", AnyInstance);
                Type procType = psProcessProp?.PropertyType;
                Type procDefType = psProcessDefProp?.PropertyType;
                if (procType == null || procDefType == null) return 0;
                psDisallowMixingField = procDefType.GetField("disallowMixing", AnyInstance);
                psGetLastStoredMethod = procType.GetMethod("GetLastStoredIngredient", AnyInstance, null, Type.EmptyTypes, null);
                psIngredientsField = procDefType.GetField("ingredients", AnyInstance);
                Type ingType = AccessTools.TypeByName("PipeSystem.ProcessDef+Ingredient");
                if (ingType == null) return 0;
                psIngCategoryField = ingType.GetField("thingCategory", AnyInstance);
                psIngDisallowedField = ingType.GetField("disallowedThingDefs", AnyInstance);
                psIngOnlySmeltableField = ingType.GetField("onlySmeltable", AnyInstance);
                psIngOnlyFreshCorpsesField = ingType.GetField("onlyFreshCorpses", AnyInstance);
                if (psIngredientsField == null || psIngCategoryField == null) return 0;
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(SMDemandCompatHooks), nameof(PipeSystemCategory_Postfix)));
                return 1;
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.PipeSystem", ex); return 0; }
        }

        private static void PipeSystemCategory_Postfix(Thing __result, Pawn pawn, object comp, ThingCategoryDef firstCategoryMissing)
        {
            if (__result != null || pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer ||
                pawn.Map == null || comp == null || firstCategoryMissing == null) return;
            try
            {
                var pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled) return;
                object proc = psProcessProp.GetValue(comp, null);
                object procDef = psProcessDefProp.GetValue(comp, null);
                if (proc == null || procDef == null) return;

                object matchedIng = null;
                if (psIngredientsField.GetValue(procDef) is IList ings)
                {
                    for (int i = 0; i < ings.Count; i++)
                    {
                        if (ings[i] != null && ReferenceEquals(psIngCategoryField.GetValue(ings[i]), firstCategoryMissing))
                        {
                            matchedIng = ings[i];
                            break;
                        }
                    }
                }
                if (matchedIng == null) return;
                if (psIngOnlyFreshCorpsesField != null && psIngOnlyFreshCorpsesField.GetValue(matchedIng) is bool fresh && fresh) return;

                bool onlySmeltable = psIngOnlySmeltableField != null &&
                    psIngOnlySmeltableField.GetValue(matchedIng) is bool sm && sm;
                var disallowed = psIngDisallowedField?.GetValue(matchedIng) as List<ThingDef>;
                bool disallowMixing = psDisallowMixingField != null &&
                    psDisallowMixingField.GetValue(procDef) is bool dm && dm;

                ThingDef lockedDef = null;
                if (disallowMixing && psGetLastStoredMethod != null)
                    lockedDef = psGetLastStoredMethod.Invoke(proc, null) as ThingDef;

                bool Allowed(ThingDef d) =>
                    (disallowed == null || !disallowed.Contains(d)) &&
                    (!onlySmeltable || d.smeltable);

                ThingDef chosen = lockedDef != null
                    ? (Allowed(lockedDef) && pool.CanAcceptDemandMaterial(lockedDef) && pool.PoolDeliverableCount(pawn, lockedDef, 1) > 0 ? lockedDef : null)
                    : pool.PickAvailableDemandDef(pawn, firstCategoryMissing.DescendantThingDefs, Allowed, 1);

                int targetId = comp is ThingComp tc && tc.parent is Building b ? b.thingIDNumber : -1;
                if (chosen != null)
                    pool.NoteClosest(chosen, pawn, pawn.Position, 9999f, targetId: targetId);
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.PipeSystemPost", ex); }
        }

        private static int TryPatchVefSecondaryRefuel(Harmony harmony)
        {
            try
            {
                Type wgType = AccessTools.TypeByName("VEF.Buildings.WorkGiver_RefuelSecondary");
                Type compType = AccessTools.TypeByName("VEF.Buildings.CompRefuelable_DualFuel");
                if (wgType == null || compType == null) return 0;
                MethodInfo m = AccessTools.Method(wgType, "FindBestSecondaryFuel",
                    new[] { typeof(Pawn), typeof(Thing), compType });
                vefDualPropsProp = AccessTools.DeclaredProperty(compType, "Props")
                    ?? compType.GetProperty("Props", AnyInstance | BindingFlags.DeclaredOnly);
                vefGetSecondaryCountMethod = compType.GetMethod("GetSecondaryFuelCountToFullyRefuel", AnyInstance, null, Type.EmptyTypes, null);
                vefSecondaryFilterField = vefDualPropsProp?.PropertyType.GetField("secondaryFuelFilter", AnyInstance);
                if (m == null || m.ReturnType != typeof(Thing) || vefSecondaryFilterField == null || vefGetSecondaryCountMethod == null) return 0;
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(SMDemandCompatHooks), nameof(VefSecondaryRefuel_Postfix)));
                return 1;
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.VefSecondary", ex); return 0; }
        }

        private static void VefSecondaryRefuel_Postfix(Thing __result, Pawn pawn, Thing refuelable, object comp)
        {
            if (pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || pawn.Map == null || comp == null) return;
            try
            {
                var pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled) return;
                if (__result != null) { pool.ResolveDemand(pawn, __result.def); return; }
                object props = vefDualPropsProp.GetValue(comp, null);
                var filter = props != null ? vefSecondaryFilterField.GetValue(props) as ThingFilter : null;
                if (filter == null) return;
                int needed = vefGetSecondaryCountMethod.Invoke(comp, null) is int n ? n : 0;
                if (needed <= 0) return;
                ThingDef chosen = pool.PickAvailableDemandDef(pawn, filter.AllowedThingDefs, null, 1);
                if (chosen != null)
                    pool.NoteFixedDemand(pawn, chosen, Math.Min(needed, chosen.stackLimit), minCount: 1,
                        targetId: refuelable is Building ? refuelable.thingIDNumber : -1);
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.VefSecondaryPost", ex); }
        }

        private static int TryPatchVqeOverdriveRefuel(Harmony harmony)
        {
            try
            {
                Type wgType = AccessTools.TypeByName("VanillaQuestsExpandedTheGenerator.WorkGiver_RefuelWithOverdrive");
                vqeOverdriveCompType = AccessTools.TypeByName("VanillaQuestsExpandedTheGenerator.CompRefuelableWithOverdrive");
                if (wgType == null || vqeOverdriveCompType == null) return 0;
                MethodInfo mBest = AccessTools.Method(wgType, "FindBestFuel", new[] { typeof(Pawn), typeof(Thing) });
                MethodInfo mAll = AccessTools.Method(wgType, "FindAllFuel", new[] { typeof(Pawn), typeof(Thing) });
                int count = 0;
                if (mBest != null)
                {
                    harmony.Patch(mBest, postfix: new HarmonyMethod(typeof(SMDemandCompatHooks), nameof(VqeOverdriveBest_Postfix)));
                    count++;
                }
                if (mAll != null)
                {
                    harmony.Patch(mAll, postfix: new HarmonyMethod(typeof(SMDemandCompatHooks), nameof(VqeOverdriveAll_Postfix)));
                    count++;
                }
                return count;
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.VqeOverdrive", ex); return 0; }
        }

        private static void VqeOverdriveBest_Postfix(Thing __result, Pawn pawn, Thing refuelable)
            => HandleVqeOverdrive(pawn, refuelable, __result != null, atomic: false, foundDef: __result?.def);

        private static void VqeOverdriveAll_Postfix(List<Thing> __result, Pawn pawn, Thing refuelable)
            => HandleVqeOverdrive(pawn, refuelable, !__result.NullOrEmpty(), atomic: true,
                foundDef: !__result.NullOrEmpty() ? __result[0]?.def : null);

        private static void HandleVqeOverdrive(Pawn pawn, Thing refuelable, bool succeeded, bool atomic, ThingDef foundDef)
        {
            if (pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || pawn.Map == null || refuelable == null) return;
            try
            {
                var pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled) return;
                if (succeeded) { if (foundDef != null) pool.ResolveDemand(pawn, foundDef); return; }
                CompRefuelable comp = refuelable.TryGetComp<CompRefuelable>();
                if (comp == null || !vqeOverdriveCompType.IsInstanceOfType(comp) || comp.Props?.fuelFilter == null) return;
                int needed = comp.GetFuelCountToFullyRefuel();
                if (needed <= 0) return;
                bool isAtomic = atomic || comp.Props.atomicFueling;
                ThingDef chosen = null;
                int minReq = 1;
                if (!isAtomic)
                {
                    chosen = pool.PickAvailableDemandDef(pawn, comp.Props.fuelFilter.AllowedThingDefs, null, 1);
                }
                else
                {
                    // Atomic fueling needs the full count across ground + delivered fuel; pick a single def
                    // that can bridge the remaining deficit (accounting for ground stock of that def).
                    minReq = needed;
                    foreach (ThingDef def in comp.Props.fuelFilter.AllowedThingDefs)
                    {
                        if (def == null || !pool.CanAcceptDemandMaterial(def)) continue;
                        int onGround = pool.CountGroundIngredientsSafe(pawn, def, needed);
                        int deficit = needed - onGround;
                        if (deficit <= 0) return;
                        if (pool.PoolDeliverableCount(pawn, def, deficit) >= deficit)
                        {
                            chosen = def;
                            break;
                        }
                    }
                }
                if (chosen != null)
                    pool.NoteFixedDemand(pawn, chosen, needed, minCount: minReq,
                        targetId: refuelable is Building ? refuelable.thingIDNumber : -1);
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.VqeOverdrivePost", ex); }
        }

        private static int TryPatchFortifiedPaintAndPile(Harmony harmony)
        {
            int count = 0;
            try
            {
                Type paintType = AccessTools.TypeByName("Fortified.PaintWork");
                MethodInfo mDye = paintType != null
                    ? AccessTools.Method(paintType, "TryFindDye", new[] { typeof(Pawn), typeof(int), typeof(Thing).MakeByRefType() })
                    : null;
                if (mDye != null)
                {
                    harmony.Patch(mDye, postfix: new HarmonyMethod(typeof(SMDemandCompatHooks), nameof(FortifiedTryFindDye_Postfix)));
                    count++;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.FortifiedPaint", ex); }

            try
            {
                Type pileWg = AccessTools.TypeByName("Fortified.WorkGiver_DeliverPileBeamMaterials");
                fffPileCompType = AccessTools.TypeByName("Fortified.CompStructuralPile");
                if (pileWg != null && fffPileCompType != null)
                {
                    MethodInfo mJob = AccessTools.Method(pileWg, "JobOnThing", new[] { typeof(Pawn), typeof(Thing), typeof(bool) });
                    fffPileNeedsProp = fffPileCompType.GetProperty("NeedsMaterials", AnyInstance);
                    fffPileOrderProp = fffPileCompType.GetProperty("CurrentOrder", AnyInstance);
                    fffPileCostOfMethod = fffPileCompType.GetMethod("CostOf", AnyInstance);
                    fffPileMissingMethod = fffPileCompType.GetMethod("MaterialMissing", AnyInstance, null, new[] { typeof(ThingDefCountClass) }, null);
                    if (mJob != null && fffPileNeedsProp != null && fffPileOrderProp != null &&
                        fffPileCostOfMethod != null && fffPileMissingMethod != null)
                    {
                        harmony.Patch(mJob, postfix: new HarmonyMethod(typeof(SMDemandCompatHooks), nameof(FortifiedPileDeliver_Postfix)));
                        count++;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.FortifiedPile", ex); }
            return count;
        }

        private static void FortifiedTryFindDye_Postfix(Pawn pawn, int needed, bool __result)
        {
            if (pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || pawn.Map == null || needed <= 0) return;
            ThingDef dye = ThingDefOf.Dye;
            if (dye == null) return;
            var pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.HasDemandDeliveryEnabled) return;
            if (__result) { pool.ResolveDemand(pawn, dye); return; }
            if (needed <= dye.stackLimit)
                pool.NoteFixedDemand(pawn, dye, needed, minCount: needed, singleStack: true);
        }

        private static void FortifiedPileDeliver_Postfix(Job __result, Pawn pawn, Thing t, bool forced)
        {
            if (__result != null || pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer ||
                pawn.Map == null || t == null || !t.Spawned || t.Faction != pawn.Faction) return;
            try
            {
                var pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled) return;
                if (t.IsForbidden(pawn) || t.IsBurning() ||
                    !pawn.CanReserveAndReach(t, PathEndMode.Touch, forced ? Danger.Deadly : pawn.NormalMaxDanger(), 1, 1, null, forced))
                    return;
                ThingComp comp = FindCompOfType(t, fffPileCompType);
                if (comp == null || !(fffPileNeedsProp.GetValue(comp, null) is bool needs) || !needs) return;
                object order = fffPileOrderProp.GetValue(comp, null);
                if (order == null) return;
                var cost = fffPileCostOfMethod.Invoke(comp, new[] { order }) as List<ThingDefCountClass>;
                if (cost == null) return;
                for (int i = 0; i < cost.Count; i++)
                {
                    ThingDefCountClass entry = cost[i];
                    if (entry?.thingDef == null) continue;
                    int missing = fffPileMissingMethod.Invoke(comp, new object[] { entry }) is int m ? m : 0;
                    if (missing <= 0) continue;
                    if (pool.CanAcceptDemandMaterial(entry.thingDef) && pool.PoolDeliverableCount(pawn, entry.thingDef, 1) > 0)
                    {
                        pool.NoteFixedDemand(pawn, entry.thingDef, missing, minCount: 1,
                            targetId: t is Building ? t.thingIDNumber : -1);
                        return;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.FortifiedPilePost", ex); }
        }

        private static ThingComp FindCompOfType(Thing t, Type compType)
        {
            if (!(t is ThingWithComps twc) || compType == null || twc.AllComps == null) return null;
            List<ThingComp> comps = twc.AllComps;
            for (int i = 0; i < comps.Count; i++)
                if (compType.IsInstanceOfType(comps[i])) return comps[i];
            return null;
        }
    }
}
