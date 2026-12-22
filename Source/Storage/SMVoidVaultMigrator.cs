using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Verse;

namespace StorageMechanism
{
    // Zero-hard-dependency soft-reflection migrator from legacy local.voidvault
    // (VoidVault.MapComponent_VoidVault) into MapComponent_StoragePool.
    public static partial class SMVoidVaultMigrator
    {
        private const string VoidVaultCompTypeName = "VoidVault.MapComponent_VoidVault";
        private const string VoidVaultUnitTypeName = "VoidVault.Building_VoidStorageUnit";

        private static bool reflectionResolved;
        private static Type voidVaultCompType;
        private static Type voidVaultUnitType;
        private static PropertyInfo unitsProp;
        private static FieldInfo unitsField;
        private static PropertyInfo revisionProp;
        private static PropertyInfo unitInnerContainerProp;
        private static MethodInfo markDirtyMethod;
        private static MethodInfo releaseClaimsMethod;
        private static bool isMigrating;

        private static int cachedHasMapId = -1;
        private static long cachedHasRevision = -1L;
        private static int cachedHasRecoveryCount = -1;
        private static int cachedHasTickBucket = -1;
        private static bool cachedHasResult;

        public static bool IsVoidVaultLoaded
        {
            get
            {
                EnsureReflection();
                return voidVaultCompType != null;
            }
        }

        private static void InvalidateCache()
        {
            cachedHasMapId = -1;
        }

        private static void EnsureReflection()
        {
            if (!SMFeatureGate.VoidVault) return;
            if (reflectionResolved) return;
            reflectionResolved = true;
            try
            {
                voidVaultCompType = FindTypeSoft(VoidVaultCompTypeName);
                if (voidVaultCompType == null) return;

                voidVaultUnitType = FindTypeSoft(VoidVaultUnitTypeName);
                unitsProp = voidVaultCompType.GetProperty("Units", BindingFlags.Instance | BindingFlags.Public);
                unitsField = voidVaultCompType.GetField("units", BindingFlags.Instance | BindingFlags.NonPublic);
                revisionProp = voidVaultCompType.GetProperty("Revision", BindingFlags.Instance | BindingFlags.Public);
                markDirtyMethod = voidVaultCompType.GetMethod("MarkDirty", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
                releaseClaimsMethod = voidVaultCompType.GetMethod(
                    "ReleaseClaimsForStack",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                    null, new[] { typeof(Thing) }, null);
                if (voidVaultUnitType != null)
                {
                    unitInnerContainerProp = voidVaultUnitType.GetProperty("InnerContainer", BindingFlags.Instance | BindingFlags.Public);
                }

                if (unitsProp == null && unitsField == null)
                {
                    Log.WarningOnce("[StorageMechanism] VoidVault migrator could not resolve MapComponent_VoidVault.Units.", 0x534D5601);
                }
                if (markDirtyMethod == null)
                {
                    Log.WarningOnce("[StorageMechanism] VoidVault migrator could not resolve MapComponent_VoidVault.MarkDirty.", 0x534D5602);
                }
                if (releaseClaimsMethod == null)
                {
                    Log.WarningOnce("[StorageMechanism] VoidVault migrator could not resolve ReleaseClaimsForStack; old claims will expire naturally.", 0x534D5603);
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("SMVoidVaultMigrator.EnsureReflection", ex);
                voidVaultCompType = null;
                voidVaultUnitType = null;
            }
        }

        private static Type FindTypeSoft(string fullName)
        {
            try
            {
                Type t = SMFeatureGate.OptionalType(SMFeatureGate.VoidVault, fullName);
                if (t != null) return t;
            }
            catch (Exception) { }
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                try
                {
                    Type t = assemblies[i].GetType(fullName, false);
                    if (t != null) return t;
                }
                catch (Exception) { }
            }
            return null;
        }

        private static MapComponent GetVoidVaultComponent(Map map)
        {
            EnsureReflection();
            if (map == null || voidVaultCompType == null) return null;
            try { return map.GetComponent(voidVaultCompType); }
            catch (Exception ex)
            {
                Bootstrap.ReportError("SMVoidVaultMigrator.GetVoidVaultComponent", ex);
                return null;
            }
        }

        private static bool IsEligibleItem(Thing item)
        {
            return item != null && !item.Destroyed && item.stackCount > 0 && !(item is Pawn) && !(item is Corpse);
        }

        private static ThingOwner GetUnitContainer(object unitObj)
        {
            if (unitObj == null || (unitObj is Thing t && t.Destroyed)) return null;
            try
            {
                if (unitObj is IThingHolder holder)
                {
                    ThingOwner direct = holder.GetDirectlyHeldThings();
                    if (direct != null) return direct;
                }
                if (unitInnerContainerProp != null)
                {
                    return unitInnerContainerProp.GetValue(unitObj, null) as ThingOwner;
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("SMVoidVaultMigrator.GetUnitContainer", ex);
            }
            return null;
        }

        private static object GetUnitsCollection(MapComponent voidVaultComp)
        {
            if (voidVaultComp == null) return null;
            try
            {
                if (unitsProp != null) return unitsProp.GetValue(voidVaultComp, null);
                if (unitsField != null) return unitsField.GetValue(voidVaultComp);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("SMVoidVaultMigrator.GetUnitsCollection", ex);
            }
            return null;
        }

        private static long GetVoidVaultRevision(MapComponent voidVaultComp)
        {
            if (voidVaultComp == null || revisionProp == null) return 0L;
            try
            {
                object val = revisionProp.GetValue(voidVaultComp, null);
                return val is long l ? l : 0L;
            }
            catch (Exception) { return 0L; }
        }

        private static bool ContainerHasEligibleItem(ThingOwner container)
        {
            if (container == null || container.Count == 0) return false;
            for (int i = 0; i < container.Count; i++)
            {
                if (IsEligibleItem(container[i])) return true;
            }
            return false;
        }

        // Cached, exception-safe check designed for Building_SMStorageUnit.GetGizmos().
        public static bool HasMigratableItems(Map map)
        {
            try
            {
                MapComponent comp = GetVoidVaultComponent(map);
                if (comp == null) return false;

                long rev = GetVoidVaultRevision(comp);
                ThingOwner rec = comp is IThingHolder ch ? ch.GetDirectlyHeldThings() : null;
                int recCount = rec != null ? rec.Count : 0;
                int tickBucket = Find.TickManager != null ? Find.TickManager.TicksGame / 30 : 0;
                if (map.uniqueID == cachedHasMapId && rev == cachedHasRevision
                    && recCount == cachedHasRecoveryCount && tickBucket == cachedHasTickBucket)
                {
                    return cachedHasResult;
                }

                bool found = ScanMapHasMigratableItems(map, comp, rec);
                cachedHasMapId = map.uniqueID;
                cachedHasRevision = rev;
                cachedHasRecoveryCount = recCount;
                cachedHasTickBucket = tickBucket;
                cachedHasResult = found;
                return found;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("SMVoidVaultMigrator.HasMigratableItems", ex);
                return false;
            }
        }

        private static bool ScanMapHasMigratableItems(Map map, MapComponent comp, ThingOwner recovery)
        {
            object unitsObj = GetUnitsCollection(comp);
            if (unitsObj is IList unitsList)
            {
                for (int i = 0; i < unitsList.Count; i++)
                {
                    if (ContainerHasEligibleItem(GetUnitContainer(unitsList[i]))) return true;
                }
            }
            else if (unitsObj is IEnumerable unitsEnum)
            {
                foreach (object u in unitsEnum)
                {
                    if (ContainerHasEligibleItem(GetUnitContainer(u))) return true;
                }
            }
            if (ContainerHasEligibleItem(recovery)) return true;

            if (voidVaultUnitType != null && map.listerBuildings != null)
            {
                List<Building> buildings = map.listerBuildings.allBuildingsColonist;
                if (buildings != null)
                {
                    for (int i = 0; i < buildings.Count; i++)
                    {
                        Building b = buildings[i];
                        if (b != null && !b.Destroyed && voidVaultUnitType.IsInstanceOfType(b)
                            && ContainerHasEligibleItem(GetUnitContainer(b)))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        public static bool HasMigratableItemsOnAnyOtherMap(Map currentMap)
        {
            try
            {
                if (!IsVoidVaultLoaded) return false;
                List<Map> maps = Find.Maps;
                if (maps == null) return false;
                for (int i = 0; i < maps.Count; i++)
                {
                    Map m = maps[i];
                    if (m != null && m != currentMap)
                    {
                        MapComponent comp = GetVoidVaultComponent(m);
                        if (comp == null) continue;
                        ThingOwner rec = comp is IThingHolder ch ? ch.GetDirectlyHeldThings() : null;
                        if (ScanMapHasMigratableItems(m, comp, rec)) return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("SMVoidVaultMigrator.HasMigratableItemsOnAnyOtherMap", ex);
            }
            return false;
        }

        private static void CollectSourceContainers(Map map, MapComponent voidVaultComp, List<ThingOwner> outContainers)
        {
            outContainers.Clear();
            if (map == null || voidVaultComp == null) return;
            HashSet<ThingOwner> seen = new HashSet<ThingOwner>();
            void Add(ThingOwner c) { if (c != null && seen.Add(c)) outContainers.Add(c); }

            object unitsObj = GetUnitsCollection(voidVaultComp);
            if (unitsObj is IList unitsList)
            {
                for (int i = 0; i < unitsList.Count; i++) Add(GetUnitContainer(unitsList[i]));
            }
            else if (unitsObj is IEnumerable unitsEnum)
            {
                foreach (object u in unitsEnum) Add(GetUnitContainer(u));
            }
            if (voidVaultUnitType != null && map.listerBuildings != null)
            {
                List<Building> buildings = map.listerBuildings.allBuildingsColonist;
                if (buildings != null)
                {
                    for (int i = 0; i < buildings.Count; i++)
                    {
                        Building b = buildings[i];
                        if (b != null && !b.Destroyed && voidVaultUnitType.IsInstanceOfType(b)) Add(GetUnitContainer(b));
                    }
                }
            }
            if (voidVaultComp is IThingHolder compHolder) Add(compHolder.GetDirectlyHeldThings());
        }

        private static void CountContainers(List<ThingOwner> containers, out int stacks, out long items, out int ineligible, out int nonEmpty)
        {
            stacks = 0;
            items = 0L;
            ineligible = 0;
            nonEmpty = 0;
            for (int c = 0; c < containers.Count; c++)
            {
                ThingOwner src = containers[c];
                if (src == null || src.Count == 0) continue;
                bool any = false;
                for (int i = 0; i < src.Count; i++)
                {
                    Thing item = src[i];
                    if (item == null || item.Destroyed || item.stackCount <= 0) continue;
                    if (item is Pawn || item is Corpse)
                    {
                        ineligible++;
                        any = true;
                        continue;
                    }
                    stacks++;
                    items += item.stackCount;
                    any = true;
                }
                if (any) nonEmpty++;
            }
        }

        public static SMVoidVaultSnapshot InspectMap(Map map)
        {
            SMVoidVaultSnapshot snap = default(SMVoidVaultSnapshot);
            MapComponent comp = GetVoidVaultComponent(map);
            if (comp == null) return snap;
            snap.VoidVaultPresent = true;
            List<ThingOwner> containers = new List<ThingOwner>(8);
            CollectSourceContainers(map, comp, containers);
            CountContainers(containers, out snap.StackCount, out snap.ItemCount, out snap.IneligibleStacks, out snap.ContainerCount);
            return snap;
        }

        private static void InvokeReleaseClaims(MapComponent voidVaultComp, Thing stack)
        {
            if (voidVaultComp == null || stack == null || releaseClaimsMethod == null) return;
            try { releaseClaimsMethod.Invoke(voidVaultComp, new object[] { stack }); }
            catch (Exception ex) { Bootstrap.ReportError("SMVoidVaultMigrator.ReleaseClaimsForStack", ex); }
        }

        private static void InvokeMarkDirty(MapComponent voidVaultComp)
        {
            if (voidVaultComp == null || markDirtyMethod == null) return;
            try { markDirtyMethod.Invoke(voidVaultComp, null); }
            catch (Exception ex) { Bootstrap.ReportError("SMVoidVaultMigrator.MarkDirty", ex); }
        }

        // Atomically migrates items stack-by-stack from MapComponent_VoidVault into
        // MapComponent_StoragePool on the same map, verifying exact item conservation.
        public static SMMigrationResult MigrateMap(Map map)
        {
            SMMigrationResult result = default(SMMigrationResult);
            if (isMigrating)
            {
                result.ReentrantRejected = true;
                return result;
            }

            isMigrating = true;
            List<ThingOwner> containers = new List<ThingOwner>(8);
            long beforeEligibleItems = 0L;
            try
            {
                MapComponent voidVaultComp = GetVoidVaultComponent(map);
                if (voidVaultComp == null) return result;
                result.VoidVaultPresent = true;

                CollectSourceContainers(map, voidVaultComp, containers);
                CountContainers(containers, out _, out beforeEligibleItems, out result.SkippedIneligibleStacks, out _);

                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
                if (pool == null || pool.AcceptingUnitCount <= 0)
                {
                    result.NoActiveStorageUnit = true;
                    CountContainers(containers, out result.RemainingStacks, out result.RemainingItems, out result.SkippedIneligibleStacks, out _);
                    return result;
                }

                List<Thing> snapshot = new List<Thing>(64);
                bool stopAll = false;
                for (int c = 0; c < containers.Count && !stopAll; c++)
                {
                    ThingOwner src = containers[c];
                    if (src == null || src.Count == 0) continue;
                    snapshot.Clear();
                    for (int i = src.Count - 1; i >= 0; i--) snapshot.Add(src[i]);

                    for (int i = 0; i < snapshot.Count; i++)
                    {
                        Thing item = snapshot[i];
                        if (item == null || item.Destroyed || item.stackCount <= 0 || !src.Contains(item)) continue;
                        if (item is Pawn || item is Corpse) continue;

                        if (!pool.AllowsIntake(item)) continue;
                        int beforeCount = item.stackCount;
                        int acceptable = pool.ComputeAcceptableCount(item);
                        if (acceptable <= 0)
                        {
                            result.StoppedByCapacity = true;
                            stopAll = true;
                            break;
                        }

                        int want = Math.Min(beforeCount, acceptable);
                        int moved = pool.TryStoreFromOwner(src, item, want);
                        if (moved > 0)
                        {
                            result.MigratedItems += moved;
                            InvokeReleaseClaims(voidVaultComp, item);
                            if (moved >= beforeCount || item.Destroyed || !src.Contains(item))
                            {
                                result.MigratedFullStacks++;
                            }
                            else
                            {
                                result.MigratedPartialStacks++;
                                result.StoppedByCapacity = true;
                                stopAll = true;
                                break;
                            }
                        }
                        else
                        {
                            result.StoppedByCapacity = true;
                            stopAll = true;
                            break;
                        }
                    }
                }

                if (result.MigratedItems > 0)
                {
                    InvokeMarkDirty(voidVaultComp);
                    pool.MarkDirty();
                    map.resourceCounter?.UpdateResourceCounts();
                }

                CountContainers(containers, out result.RemainingStacks, out result.RemainingItems, out result.SkippedIneligibleStacks, out _);
                if (beforeEligibleItems != result.MigratedItems + result.RemainingItems)
                {
                    result.ConservationMismatch = true;
                    result.Aborted = true;
                    Log.Error(string.Format(
                        "[StorageMechanism] VoidVault migration conservation mismatch on map {0}: before={1}, moved={2}, remaining={3}.",
                        map.uniqueID, beforeEligibleItems, result.MigratedItems, result.RemainingItems));
                }
                else
                {
                    Log.Message(string.Format(
                        "[StorageMechanism] VoidVault migration on map {0}: moved {1} stacks ({2} items), remaining {3} stacks ({4} items), ineligible={5}, stoppedByCapacity={6}.",
                        map.uniqueID, result.TotalMigratedStacks, result.MigratedItems,
                        result.RemainingStacks, result.RemainingItems, result.SkippedIneligibleStacks, result.StoppedByCapacity));
                }
            }
            catch (Exception ex)
            {
                result.Aborted = true;
                Log.Error("[StorageMechanism] VoidVault migration aborted with exception: " + ex);
                CountContainers(containers, out result.RemainingStacks, out result.RemainingItems, out result.SkippedIneligibleStacks, out _);
            }
            finally
            {
                InvalidateCache();
                isMigrating = false;
            }
            return result;
        }
    }
}
