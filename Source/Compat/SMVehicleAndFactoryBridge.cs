using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public struct SMExternalCompatStatus
    {
        public bool CeleTechDetected;
        public bool PickUpAndHaulDetected;
        public bool VehicleFrameworkDetected;
        public bool VfeFactoriesDetected;
        public bool BiotechGeneAssemblerReady;
    }

    // Pure helpers for S36 external mod compatibility detection & vehicle refuel math.
    public static class SMExternalCompatLogic
    {
        public static bool IsVfeFactoryOrPipeTypeName(string typeOrDefName)
        {
            if (string.IsNullOrEmpty(typeOrDefName)) return false;
            return typeOrDefName.IndexOf("ItemProcessor", StringComparison.OrdinalIgnoreCase) >= 0
                || typeOrDefName.IndexOf("Building_AutoPlant", StringComparison.OrdinalIgnoreCase) >= 0
                || typeOrDefName.IndexOf("VFE_Factory", StringComparison.OrdinalIgnoreCase) >= 0
                || typeOrDefName.IndexOf("CompResourceStorage", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static int ComputeVehicleFuelNeeded(float currentFuel, float fuelCapacity, float threshold, float fuelPerUnit = 1f)
        {
            if (float.IsNaN(currentFuel) || float.IsInfinity(currentFuel)
                || float.IsNaN(fuelCapacity) || float.IsInfinity(fuelCapacity)
                || float.IsNaN(fuelPerUnit) || float.IsInfinity(fuelPerUnit))
            {
                return 0;
            }
            if (fuelCapacity <= 0.001f || fuelPerUnit <= 0.001f) return 0;
            float clampedThreshold = SMStorageApiLogic.ClampRefuelThreshold(threshold);
            if ((currentFuel / fuelCapacity) > clampedThreshold) return 0;
            double deficit = (double)fuelCapacity - Math.Max(0.0, currentFuel);
            if (deficit <= 0.001) return 0;
            double units = Math.Floor(deficit / fuelPerUnit);
            if (units <= 0.0) return 0;
            return units >= int.MaxValue ? int.MaxValue : (int)units;
        }
    }

    /// <summary>
    /// Zero-hard-dependency soft-reflection bridge for Vanilla Vehicles Expanded / Vehicle Framework
    /// (CompFueledTravel), VFE Factories (ItemProcessor / AutoPlant), and Pick Up And Haul status.
    /// Never throws or loads missing assemblies when those optional mods are not installed.
    /// </summary>
    public static class SMVehicleAndFactoryBridge
    {
        private static bool initialized;
        private static SMExternalCompatStatus status;

        private static Type vehiclePawnType;
        private static FieldInfo vehiclePatherField;
        private static PropertyInfo vehiclePatherMovingProp;
        private static Type compFueledTravelType;
        private static PropertyInfo fuelProp;
        private static PropertyInfo fuelCapacityProp;
        private static PropertyInfo targetFuelLevelProp;
        private static FieldInfo allowAutoRefuelField;
        private static PropertyInfo allowAutoRefuelProp;
        private static MethodInfo refuelFloatMethod;
        private static MethodInfo consumeFuelFloatMethod;
        private static PropertyInfo fueledPropsProp;
        private static FieldInfo fuelTypeField;

        public static SMExternalCompatStatus Status => status;

        public static void Initialize()
        {
            if (initialized) return;
            initialized = true;
            try
            {
                status.CeleTechDetected = GenTypes.GetTypeInAnyAssembly("CeleTech.Base.Building_ManagedWorkTable") != null;
                status.PickUpAndHaulDetected = GenTypes.GetTypeInAnyAssembly("PickUpAndHaul.WorkGiver_HaulToInventory") != null
                    || ModsConfig.IsActive("memegoddess.pickupandhaul")
                    || ModsConfig.IsActive("mehni.pickupandhaul");
                status.VfeFactoriesDetected = GenTypes.GetTypeInAnyAssembly("ItemProcessor.Building_ItemProcessor") != null
                    || GenTypes.GetTypeInAnyAssembly("PipeSystem.CompResourceStorage") != null
                    || ModsConfig.IsActive("oskarpotocki.vanillafactionsexpanded.core");
                status.BiotechGeneAssemblerReady = ModsConfig.BiotechActive;

                ProbeVehicleFramework();
                Log.Message(
                    "[StorageMechanism] S36 compat probes: CeleTech=" + status.CeleTechDetected
                    + ", PUAH=" + status.PickUpAndHaulDetected
                    + ", Vehicles=" + status.VehicleFrameworkDetected
                    + ", VFE=" + status.VfeFactoriesDetected
                    + ", BiotechGeneAssembler=" + status.BiotechGeneAssemblerReady);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("SMVehicleAndFactoryBridge.Init", ex);
            }
        }

        private static void ProbeVehicleFramework()
        {
            vehiclePawnType = GenTypes.GetTypeInAnyAssembly("Vehicles.VehiclePawn");
            compFueledTravelType = GenTypes.GetTypeInAnyAssembly("Vehicles.CompFueledTravel");
            if (vehiclePawnType == null || compFueledTravelType == null)
            {
                status.VehicleFrameworkDetected = false;
                return;
            }

            BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            vehiclePatherField = vehiclePawnType.GetField("vehiclePather", flags);
            if (vehiclePatherField != null)
            {
                vehiclePatherMovingProp = vehiclePatherField.FieldType.GetProperty("Moving", flags);
            }

            fuelProp = compFueledTravelType.GetProperty("Fuel", flags);
            fuelCapacityProp = compFueledTravelType.GetProperty("FuelCapacity", flags);
            targetFuelLevelProp = compFueledTravelType.GetProperty("TargetFuelLevel", flags);
            allowAutoRefuelField = compFueledTravelType.GetField("allowAutoRefuel", flags);
            allowAutoRefuelProp = compFueledTravelType.GetProperty("AllowAutoRefuel", flags);
            refuelFloatMethod = compFueledTravelType.GetMethod("Refuel", flags, null, new[] { typeof(float) }, null);
            consumeFuelFloatMethod = compFueledTravelType.GetMethod("ConsumeFuel", flags, null, new[] { typeof(float) }, null);
            fueledPropsProp = compFueledTravelType.GetProperty("Props", flags);

            if (fueledPropsProp != null)
            {
                fuelTypeField = fueledPropsProp.PropertyType.GetField("fuelType", flags);
            }

            status.VehicleFrameworkDetected = fuelProp != null
                && fuelProp.PropertyType == typeof(float)
                && fuelCapacityProp != null
                && fuelCapacityProp.PropertyType == typeof(float)
                && refuelFloatMethod != null
                && fueledPropsProp != null
                && fuelTypeField != null
                && typeof(ThingDef).IsAssignableFrom(fuelTypeField.FieldType);
        }

        private static bool IsVehicleMoving(Pawn vehicle)
        {
            if (vehicle.pather != null && vehicle.pather.Moving) return true;
            if (vehiclePatherField != null && vehiclePatherMovingProp != null)
            {
                object vp = vehiclePatherField.GetValue(vehicle);
                if (vp != null && vehiclePatherMovingProp.GetValue(vp, null) is bool moving && moving)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool AllowsVehicleAutoRefuel(ThingComp fuelComp)
        {
            if (allowAutoRefuelField != null && allowAutoRefuelField.FieldType == typeof(bool))
            {
                if (allowAutoRefuelField.GetValue(fuelComp) is bool b && !b) return false;
            }
            if (allowAutoRefuelProp != null && allowAutoRefuelProp.PropertyType == typeof(bool))
            {
                if (allowAutoRefuelProp.GetValue(fuelComp, null) is bool b && !b) return false;
            }
            return true;
        }

        /// <summary>
        /// Refuels parked player VE vehicles within radius using D0 atomic withdrawal from the map void pool.
        /// Restores fuel state on Refuel(float) exception before refunding items so fuel is never duplicated.
        /// </summary>
        public static int TryRefuelNearbyVehicles(
            MapComponent_StoragePool pool,
            IntVec3 origin,
            float radius,
            object owner,
            float threshold = 0.5f)
        {
            if (!status.VehicleFrameworkDetected || pool == null || pool.map == null || !pool.AllowsAutoWithdraw || owner == null)
            {
                return 0;
            }
            if (!origin.IsValid || !origin.InBounds(pool.map) || radius <= 0f)
            {
                return 0;
            }

            Map map = pool.map;
            IReadOnlyList<Pawn> pawns = map.mapPawns?.AllPawnsSpawned;
            if (pawns == null || pawns.Count == 0) return 0;

            float radiusSq = radius * radius;
            int totalConsumed = 0;

            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p.Destroyed || !p.Spawned || p.Faction != Faction.OfPlayer) continue;
                if (!vehiclePawnType.IsInstanceOfType(p)) continue;
                if (p.Position.DistanceToSquared(origin) > radiusSq) continue;
                if (IsVehicleMoving(p)) continue;

                ThingComp fuelComp = null;
                List<ThingComp> comps = p.AllComps;
                for (int c = 0; c < comps.Count; c++)
                {
                    if (compFueledTravelType.IsInstanceOfType(comps[c]))
                    {
                        fuelComp = comps[c];
                        break;
                    }
                }
                if (fuelComp == null || !AllowsVehicleAutoRefuel(fuelComp)) continue;

                totalConsumed += TryRefuelSingleVehicle(pool, p, fuelComp, threshold);
            }
            return totalConsumed;
        }

        private static int TryRefuelSingleVehicle(
            MapComponent_StoragePool pool,
            Pawn vehicle,
            ThingComp fuelComp,
            float threshold)
        {
            try
            {
                object curObj = fuelProp.GetValue(fuelComp, null);
                object capObj = fuelCapacityProp.GetValue(fuelComp, null);
                object propsObj = fueledPropsProp.GetValue(fuelComp, null);
                if (!(curObj is float curFuel) || !(capObj is float capFuel) || propsObj == null) return 0;

                float effectiveCap = capFuel;
                if (targetFuelLevelProp != null && targetFuelLevelProp.PropertyType == typeof(float))
                {
                    if (targetFuelLevelProp.GetValue(fuelComp, null) is float target && !float.IsNaN(target) && !float.IsInfinity(target) && target >= 0f)
                    {
                        effectiveCap = Math.Min(capFuel, target);
                    }
                }

                ThingDef fuelDef = fuelTypeField.GetValue(propsObj) as ThingDef;
                if (fuelDef == null) return 0;

                int needed = SMExternalCompatLogic.ComputeVehicleFuelNeeded(curFuel, effectiveCap, threshold, 1f);
                if (needed <= 0) return 0;

                ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep) { dontTickContents = true };
                bool consumedTemp = false;
                try
                {
                    SMWithdrawalResult wd = StorageMechanismAPI.TryWithdrawToContainer(pool.map, fuelDef, needed, temp, null, null, respectReadiness: true);
                    if (!wd.Succeeded || temp.Count == 0) return 0;

                    int withdrawn = wd.WithdrawnCount;
                    float prevFuel = curFuel;
                    bool refuelThrew = false;
                    try { refuelFloatMethod.Invoke(fuelComp, new object[] { (float)withdrawn }); }
                    catch (Exception ex) { refuelThrew = true; Bootstrap.ReportError("VehicleBridge.Refuel", ex); }

                    float afterFuel = fuelProp.GetValue(fuelComp, null) is float af ? af : prevFuel;
                    float added = Math.Max(0f, afterFuel - prevFuel);

                    if (refuelThrew)
                    {
                        bool rolledBackFuel = added <= 0.001f;
                        if (!rolledBackFuel && consumeFuelFloatMethod != null)
                        {
                            try
                            {
                                consumeFuelFloatMethod.Invoke(fuelComp, new object[] { added });
                                float postRollback = fuelProp.GetValue(fuelComp, null) is float pr ? pr : afterFuel;
                                rolledBackFuel = (postRollback - prevFuel) <= 0.001f;
                            }
                            catch (Exception rbEx) { Bootstrap.ReportError("VehicleBridge.RollbackFuel", rbEx); }
                        }
                        if (rolledBackFuel) return 0; // finally block drains temp back to pool/rescue
                    }

                    int accepted = Math.Min(withdrawn, Math.Max(0, (int)Math.Ceiling(added - 0.001f)));
                    if (accepted <= 0) return 0; // finally block refunds everything

                    if (accepted >= withdrawn)
                    {
                        temp.ClearAndDestroyContents(DestroyMode.Vanish);
                        consumedTemp = true;
                    }
                    else
                    {
                        int toBurn = accepted;
                        for (int i = temp.Count - 1; i >= 0 && toBurn > 0; i--)
                        {
                            Thing s = temp[i];
                            if (s == null || s.Destroyed) continue;
                            int cut = Math.Min(toBurn, s.stackCount);
                            Thing burned = temp.Take(s, cut);
                            burned?.Destroy(DestroyMode.Vanish);
                            toBurn -= cut;
                        }
                    }
                    pool.RecordAudit(SMAuditKind.EndpointSupply, fuelDef.defName, accepted, vehicle.LabelShort);
                    return accepted;
                }
                finally
                {
                    if (!consumedTemp && temp.Count > 0)
                    {
                        for (int i = temp.Count - 1; i >= 0; i--)
                        {
                            Thing rem = temp[i];
                            if (rem == null || rem.Destroyed) continue;
                            pool.TryStoreFromOwner(temp, rem, rem.stackCount);
                            if (temp.Contains(rem) && !rem.Destroyed && rem.stackCount > 0)
                            {
                                temp.Remove(rem);
                                pool.RescueOrphan(rem, vehicle.Position);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("VehicleBridge.TryRefuelSingleVehicle", ex);
                return 0;
            }
        }
    }
}
