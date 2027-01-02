using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Zero-hard-dependency soft-reflection bridge for Vehicle Framework manual & automatic
    // colonist refueling (Vehicles.WorkGiver_RefuelVehicle / Vehicles.CompFueledTravel).
    // Uses compiled SMFastReflect delegates for native-speed zero-boxing property/method access.
    internal static class Compat_VehicleRefuel
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static bool active;
        private static Type vehiclePawnType;
        private static Func<object, object> getCompFueledTravel;
        private static Func<object, object> getVehiclePather;
        private static Func<object, bool> getPatherMoving;
        private static Func<object, object> getFueledProps;
        private static Func<object, ThingDef> getFuelType;
        private static Func<object, bool> getElectricPowered;
        private static Func<object, bool> getFullTank;
        private static Func<object, bool> getFuelLeaking;
        private static Func<object, bool> getShouldAutoRefuel;
        private static Func<object, int> getFuelCountToFull;
        private static FastInvokeHandler invokeRefuelList;

        internal static void TryApply(Harmony harmony)
        {
            if (harmony == null || !SMFeatureGate.Vehicles) return;
            try
            {
                vehiclePawnType = AccessTools.TypeByName("Vehicles.VehiclePawn");
                Type wgType = AccessTools.TypeByName("Vehicles.WorkGiver_RefuelVehicle");
                Type compType = AccessTools.TypeByName("Vehicles.CompFueledTravel");
                if (vehiclePawnType == null || wgType == null || compType == null) return;

                PropertyInfo compProp = vehiclePawnType.GetProperty("CompFueledTravel", AnyInstance);
                FieldInfo patherField = vehiclePawnType.GetField("vehiclePather", AnyInstance);
                PropertyInfo movingProp = patherField?.FieldType.GetProperty("Moving", AnyInstance);
                PropertyInfo propsProp = compType.GetProperty("Props", AnyInstance);
                FieldInfo fuelField = propsProp?.PropertyType.GetField("fuelType", AnyInstance);
                PropertyInfo elecProp = propsProp?.PropertyType.GetProperty("ElectricPowered", AnyInstance);
                PropertyInfo fullProp = compType.GetProperty("FullTank", AnyInstance);
                PropertyInfo leakProp = compType.GetProperty("FuelLeaking", AnyInstance);
                PropertyInfo autoProp = compType.GetProperty("ShouldAutoRefuelNow", AnyInstance);
                PropertyInfo countProp = compType.GetProperty("FuelCountToFull", AnyInstance);
                MethodInfo refuelMethod = compType.GetMethod("Refuel", AnyInstance, null, new[] { typeof(List<Thing>) }, null);

                MethodInfo canRefuel = AccessTools.Method(wgType, "CanRefuel", new[] { typeof(Pawn), vehiclePawnType, typeof(bool) });
                MethodInfo jobOnThing = AccessTools.Method(wgType, "JobOnThing", new[] { typeof(Pawn), typeof(Thing), typeof(bool) });

                getCompFueledTravel = SMFastReflect.CompilePropertyGetter<object>(compProp);
                getVehiclePather = SMFastReflect.CompileFieldGetter<object>(patherField);
                getPatherMoving = SMFastReflect.CompilePropertyGetter<bool>(movingProp);
                getFueledProps = SMFastReflect.CompilePropertyGetter<object>(propsProp);
                getFuelType = SMFastReflect.CompileFieldGetter<ThingDef>(fuelField);
                getElectricPowered = SMFastReflect.CompilePropertyGetter<bool>(elecProp);
                getFullTank = SMFastReflect.CompilePropertyGetter<bool>(fullProp);
                getFuelLeaking = SMFastReflect.CompilePropertyGetter<bool>(leakProp);
                getShouldAutoRefuel = SMFastReflect.CompilePropertyGetter<bool>(autoProp);
                getFuelCountToFull = SMFastReflect.CompilePropertyGetter<int>(countProp);
                invokeRefuelList = SMFastReflect.CompileMethod(refuelMethod);

                if (getCompFueledTravel == null || getFueledProps == null || getFuelType == null ||
                    getFullTank == null || getFuelCountToFull == null || invokeRefuelList == null ||
                    canRefuel == null || jobOnThing == null)
                {
                    return;
                }

                harmony.Patch(canRefuel, postfix: new HarmonyMethod(typeof(Compat_VehicleRefuel), nameof(CanRefuelVehicle_Postfix)));
                harmony.Patch(jobOnThing, postfix: new HarmonyMethod(typeof(Compat_VehicleRefuel), nameof(JobOnVehicle_Postfix)));
                active = true;
                Log.Message("[StorageMechanism] Vehicle Framework manual/auto refuel bridge enabled (fast delegates).");
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CompatVehicleRefuel.Init", ex);
            }
        }

        private static bool IsMoving(Thing target)
        {
            if (target is Pawn p && p.pather != null && p.pather.Moving) return true;
            if (getVehiclePather != null && getPatherMoving != null)
            {
                object vp = getVehiclePather(target);
                if (vp != null && getPatherMoving(vp)) return true;
            }
            return false;
        }

        internal static bool IsValidRefuelTarget(Thing target)
        {
            if (!active || target == null || target.Destroyed || !target.Spawned) return false;
            if (!vehiclePawnType.IsInstanceOfType(target) || IsMoving(target)) return false;
            object comp = getCompFueledTravel(target);
            if (comp == null) return false;
            if (getFuelLeaking != null && getFuelLeaking(comp)) return false;
            return true;
        }

        internal static bool TryReadVehicleFuelState(Thing target, out bool isFull, out int needed, out ThingDef fuelDef)
        {
            isFull = true;
            needed = 0;
            fuelDef = null;
            if (!IsValidRefuelTarget(target)) return false;
            try
            {
                object comp = getCompFueledTravel(target);
                if (comp == null) return false;
                object props = getFueledProps(comp);
                if (props == null) return false;
                if (getElectricPowered != null && getElectricPowered(props)) return false;
                fuelDef = getFuelType(props);
                if (fuelDef == null) return false;
                isFull = getFullTank(comp);
                needed = getFuelCountToFull(comp);
                return true;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CompatVehicleRefuel.ReadState", ex);
                return false;
            }
        }

        internal static bool RefuelVehicle(Thing target, List<Thing> fuelThings)
        {
            if (!IsValidRefuelTarget(target) || fuelThings == null || fuelThings.Count == 0) return false;
            try
            {
                object comp = getCompFueledTravel(target);
                if (comp == null) return false;
                invokeRefuelList(comp, fuelThings);
                return true;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CompatVehicleRefuel.Refuel", ex);
                return false;
            }
        }

        private static bool TryPlanVehicleRefuel(
            Pawn pawn,
            Thing vehicle,
            bool forced,
            out ISMTerminal terminal,
            out Thing fuelStack,
            out int count)
        {
            terminal = null;
            fuelStack = null;
            count = 0;
            if (!active || SMJobDefOf.SM_DeliverRefuel == null || pawn == null || vehicle == null ||
                pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.carryTracker == null)
            {
                return false;
            }
            if (!IsValidRefuelTarget(vehicle) || vehicle.Map != pawn.Map || vehicle.Faction != pawn.Faction) return false;
            if (!TryReadVehicleFuelState(vehicle, out bool isFull, out int needed, out ThingDef fuelDef)) return false;
            if (isFull || needed <= 0 || fuelDef == null) return false;

            object comp = getCompFueledTravel(vehicle);
            bool shouldAuto = getShouldAutoRefuel == null || getShouldAutoRefuel(comp);
            if (!forced && !shouldAuto) return false;

            Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
            if ((!forced && vehicle.IsForbidden(pawn)) || !pawn.CanReserveAndReach(vehicle, PathEndMode.Touch, maxDanger, 1, -1, null, forced))
            {
                return false;
            }
            int maxCarry = pawn.carryTracker.AvailableStackSpace(fuelDef);
            if (maxCarry <= 0) return false;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.AllowsAutoWithdraw) return false;
            if (!pool.TryFindStackOfDef(pawn, fuelDef, out ISMTerminal term, out Thing stack, out int avail, maxDanger))
            {
                return false;
            }
            int take = Math.Min(needed, Math.Min(maxCarry, avail));
            if (take <= 0) return false;

            terminal = term;
            fuelStack = stack;
            count = take;
            return true;
        }

        private static void CanRefuelVehicle_Postfix(Pawn pawn, Thing vehicle, bool forced, bool __runOriginal, ref bool __result)
        {
            if (!__runOriginal || __result) return;
            try
            {
                if (TryPlanVehicleRefuel(pawn, vehicle, forced, out _, out _, out _))
                {
                    JobFailReason.Clear();
                    __result = true;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatVehicleRefuel.CanRefuel", ex); }
        }

        private static void JobOnVehicle_Postfix(Pawn pawn, Thing t, bool forced, bool __runOriginal, ref Job __result)
        {
            if (!__runOriginal || __result != null) return;
            try
            {
                if (TryPlanVehicleRefuel(pawn, t, forced, out ISMTerminal term, out Thing stack, out int count))
                {
                    Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverRefuel, term.AsBuilding, t, stack);
                    job.count = count;
                    JobFailReason.Clear();
                    __result = job;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatVehicleRefuel.JobOnThing", ex); }
        }
    }
}
