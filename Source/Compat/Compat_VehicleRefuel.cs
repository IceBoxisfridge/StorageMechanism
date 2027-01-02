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
    // Reuses existing SMJobDefOf.SM_DeliverRefuel (zero new JobDefs or save fields).
    internal static class Compat_VehicleRefuel
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static bool active;
        private static Type vehiclePawnType;
        private static PropertyInfo compFueledTravelProp;
        private static FieldInfo vehiclePatherField;
        private static PropertyInfo patherMovingProp;
        private static PropertyInfo fueledPropsProp;
        private static FieldInfo fuelTypeField;
        private static PropertyInfo electricPoweredProp;
        private static PropertyInfo fullTankProp;
        private static PropertyInfo fuelLeakingProp;
        private static PropertyInfo shouldAutoRefuelProp;
        private static PropertyInfo fuelCountToFullProp;
        private static MethodInfo refuelListMethod;

        internal static void TryApply(Harmony harmony)
        {
            if (harmony == null || !SMFeatureGate.Vehicles) return;
            try
            {
                vehiclePawnType = AccessTools.TypeByName("Vehicles.VehiclePawn");
                Type wgType = AccessTools.TypeByName("Vehicles.WorkGiver_RefuelVehicle");
                Type compType = AccessTools.TypeByName("Vehicles.CompFueledTravel");
                if (vehiclePawnType == null || wgType == null || compType == null) return;

                compFueledTravelProp = vehiclePawnType.GetProperty("CompFueledTravel", AnyInstance);
                vehiclePatherField = vehiclePawnType.GetField("vehiclePather", AnyInstance);
                patherMovingProp = vehiclePatherField?.FieldType.GetProperty("Moving", AnyInstance);
                fueledPropsProp = compType.GetProperty("Props", AnyInstance);
                fuelTypeField = fueledPropsProp?.PropertyType.GetField("fuelType", AnyInstance);
                electricPoweredProp = fueledPropsProp?.PropertyType.GetProperty("ElectricPowered", AnyInstance);
                fullTankProp = compType.GetProperty("FullTank", AnyInstance);
                fuelLeakingProp = compType.GetProperty("FuelLeaking", AnyInstance);
                shouldAutoRefuelProp = compType.GetProperty("ShouldAutoRefuelNow", AnyInstance);
                fuelCountToFullProp = compType.GetProperty("FuelCountToFull", AnyInstance);
                refuelListMethod = compType.GetMethod("Refuel", AnyInstance, null, new[] { typeof(List<Thing>) }, null);

                MethodInfo canRefuel = AccessTools.Method(wgType, "CanRefuel", new[] { typeof(Pawn), vehiclePawnType, typeof(bool) });
                MethodInfo jobOnThing = AccessTools.Method(wgType, "JobOnThing", new[] { typeof(Pawn), typeof(Thing), typeof(bool) });

                if (compFueledTravelProp == null || fueledPropsProp == null || fuelTypeField == null ||
                    fullTankProp == null || fuelCountToFullProp == null || refuelListMethod == null ||
                    canRefuel == null || jobOnThing == null)
                {
                    return;
                }

                harmony.Patch(canRefuel, postfix: new HarmonyMethod(typeof(Compat_VehicleRefuel), nameof(CanRefuelVehicle_Postfix)));
                harmony.Patch(jobOnThing, postfix: new HarmonyMethod(typeof(Compat_VehicleRefuel), nameof(JobOnVehicle_Postfix)));
                active = true;
                Log.Message("[StorageMechanism] Vehicle Framework manual/auto refuel bridge enabled.");
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CompatVehicleRefuel.Init", ex);
            }
        }

        private static bool IsMoving(Thing target)
        {
            if (target is Pawn p && p.pather != null && p.pather.Moving) return true;
            if (vehiclePatherField != null && patherMovingProp != null)
            {
                object vp = vehiclePatherField.GetValue(target);
                if (vp != null && patherMovingProp.GetValue(vp, null) is bool moving && moving) return true;
            }
            return false;
        }

        internal static bool IsValidRefuelTarget(Thing target)
        {
            if (!active || target == null || target.Destroyed || !target.Spawned) return false;
            if (!vehiclePawnType.IsInstanceOfType(target) || IsMoving(target)) return false;
            object comp = compFueledTravelProp.GetValue(target, null);
            if (comp == null) return false;
            if (fuelLeakingProp != null && fuelLeakingProp.GetValue(comp, null) is bool leaking && leaking) return false;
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
                object comp = compFueledTravelProp.GetValue(target, null);
                if (comp == null) return false;
                object props = fueledPropsProp.GetValue(comp, null);
                if (props == null) return false;
                if (electricPoweredProp != null && electricPoweredProp.GetValue(props, null) is bool elec && elec) return false;
                fuelDef = fuelTypeField.GetValue(props) as ThingDef;
                if (fuelDef == null) return false;
                isFull = fullTankProp.GetValue(comp, null) is bool full && full;
                needed = fuelCountToFullProp.GetValue(comp, null) is int n ? n : 0;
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
                object comp = compFueledTravelProp.GetValue(target, null);
                if (comp == null) return false;
                refuelListMethod.Invoke(comp, new object[] { fuelThings });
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

            object comp = compFueledTravelProp.GetValue(vehicle, null);
            bool shouldAuto = shouldAutoRefuelProp == null || (shouldAutoRefuelProp.GetValue(comp, null) is bool sa && sa);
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
