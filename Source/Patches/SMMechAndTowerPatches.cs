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
    // 1. Subcore Scanners (Biotech + modded towers), Altered Carbon 2 Neural Connector (Neutroamine/fixed ingredients),
    //    and universal right-click FloatMenu support for Building_SMMechModBay across all mechs / HumanlikeMechs / Exosuit drones.
    internal static class SMMechAndTowerPatches
    {
        private static Type acNeuralConnectorType;
        private static PropertyInfo acStateProp;
        private static MethodInfo acGetRequiredCountMethod;

        public static void TryApply(Harmony harmony)
        {
            if (harmony == null) return;
            try
            {
                TryPatchAlteredCarbonNeuralConnector(harmony);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("SMMechAndTowerPatches.TryApply", ex);
            }
        }

        private static void TryPatchAlteredCarbonNeuralConnector(Harmony harmony)
        {
            Type wgType = AccessTools.TypeByName("AlteredCarbon.WorkGiver_HaulToNeuralConnector");
            acNeuralConnectorType = AccessTools.TypeByName("AlteredCarbon.Building_NeuralConnector");
            if (wgType == null || acNeuralConnectorType == null) return;

            acStateProp = AccessTools.Property(acNeuralConnectorType, "State");
            acGetRequiredCountMethod = AccessTools.Method(acNeuralConnectorType, "GetRequiredCountOf", new[] { typeof(ThingDef) });
            MethodInfo hasJob = AccessTools.Method(wgType, "HasJobOnThing", new[] { typeof(Pawn), typeof(Thing), typeof(bool) });
            MethodInfo jobOn = AccessTools.Method(wgType, "JobOnThing", new[] { typeof(Pawn), typeof(Thing), typeof(bool) });
            if (acStateProp == null || acGetRequiredCountMethod == null || hasJob == null || jobOn == null) return;

            harmony.Patch(hasJob, postfix: new HarmonyMethod(typeof(SMMechAndTowerPatches), nameof(ACNeuralConnector_HasJob_Postfix)));
            harmony.Patch(jobOn, postfix: new HarmonyMethod(typeof(SMMechAndTowerPatches), nameof(ACNeuralConnector_JobOn_Postfix)));
        }

        private static bool TryPlanFixedIngredientsDelivery(
            Pawn pawn,
            Thing tower,
            Func<ThingDef, int> getRequiredCount,
            bool forced,
            out ISMTerminal term,
            out Thing stack,
            out int take)
        {
            term = null;
            stack = null;
            take = 0;
            if (pawn == null || tower == null || getRequiredCount == null || pawn.Faction != Faction.OfPlayer ||
                pawn.Map == null || pawn.carryTracker == null || !SMFacilityNutritionHelper.IsFacilityValidForDelivery(tower))
                return false;

            List<IngredientCount> fixedIngs = tower.def?.building?.subcoreScannerFixedIngredients;
            if (fixedIngs == null || fixedIngs.Count == 0) return false;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return false;

            Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
            if ((!forced && tower.IsForbidden(pawn)) || !pawn.CanReserveAndReach(tower, PathEndMode.Touch, maxDanger, 1, -1, null, forced))
                return false;

            for (int i = 0; i < fixedIngs.Count; i++)
            {
                IngredientCount ic = fixedIngs[i];
                ThingDef ingDef = ic?.FixedIngredient;
                if (ingDef == null) continue;
                int needed = getRequiredCount(ingDef);
                if (needed <= 0) continue;
                int maxCarry = pawn.carryTracker.AvailableStackSpace(ingDef);
                if (maxCarry <= 0) continue;
                if (pool.TryFindStackOfDef(pawn, ingDef, out ISMTerminal foundTerm, out Thing foundStack, out int avail, maxDanger))
                {
                    int amount = Math.Min(needed, Math.Min(avail, maxCarry));
                    if (amount > 0)
                    {
                        term = foundTerm;
                        stack = foundStack;
                        take = amount;
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsACNeuralConnectorWaitingIngredients(Thing t)
        {
            if (t == null || acNeuralConnectorType == null || !acNeuralConnectorType.IsInstanceOfType(t) || acStateProp == null)
                return false;
            try
            {
                object st = acStateProp.GetValue(t, null);
                return st != null && Convert.ToInt32(st) == 1; // WaitingForIngredients
            }
            catch { return false; }
        }

        private static int GetACRequiredCount(Thing tower, ThingDef def)
        {
            if (tower == null || def == null || acGetRequiredCountMethod == null) return 0;
            try
            {
                object r = acGetRequiredCountMethod.Invoke(tower, new object[] { def });
                return r is int n ? n : 0;
            }
            catch { return 0; }
        }

        private static void ACNeuralConnector_HasJob_Postfix(Pawn pawn, Thing t, bool forced, ref bool __result)
        {
            if (__result || SMJobDefOf.SM_DeliverFacilityNutritionFromPool == null) return;
            try
            {
                if (!IsACNeuralConnectorWaitingIngredients(t)) return;
                if (TryPlanFixedIngredientsDelivery(pawn, t, d => GetACRequiredCount(t, d), forced, out _, out _, out _))
                {
                    JobFailReason.Clear();
                    __result = true;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("ACNeuralConnectorHasJob", ex); }
        }

        private static void ACNeuralConnector_JobOn_Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result != null || SMJobDefOf.SM_DeliverFacilityNutritionFromPool == null) return;
            try
            {
                if (!IsACNeuralConnectorWaitingIngredients(t)) return;
                if (TryPlanFixedIngredientsDelivery(pawn, t, d => GetACRequiredCount(t, d), forced,
                    out ISMTerminal term, out Thing stack, out int take))
                {
                    Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverFacilityNutritionFromPool, term.AsBuilding, t, stack);
                    job.count = take;
                    JobFailReason.Clear();
                    __result = job;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("ACNeuralConnectorJob", ex); }
        }

        internal static bool TryPlanSubcoreScannerDelivery(
            Pawn pawn, Building_SubcoreScanner scanner, bool forced, out ISMTerminal term, out Thing stack, out int take)
        {
            term = null;
            stack = null;
            take = 0;
            if (scanner == null || scanner.State != SubcoreScannerState.WaitingForIngredients) return false;
            return TryPlanFixedIngredientsDelivery(pawn, scanner, scanner.GetRequiredCountOf, forced, out term, out stack, out take);
        }
    }

    [HarmonyPatch(typeof(WorkGiver_HaulToSubcoreScanner), "HasJobOnThing")]
    internal static class Patch_SubcoreScannerHasJob
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Pawn pawn, Thing t, bool forced, ref bool __result)
        {
            if (__result || !(t is Building_SubcoreScanner scanner) || SMJobDefOf.SM_DeliverFacilityNutritionFromPool == null) return;
            try
            {
                if (SMMechAndTowerPatches.TryPlanSubcoreScannerDelivery(pawn, scanner, forced, out _, out _, out _))
                {
                    JobFailReason.Clear();
                    __result = true;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("SubcoreScannerHasJob", ex); }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_HaulToSubcoreScanner), "JobOnThing")]
    internal static class Patch_SubcoreScannerJob
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result != null || !(t is Building_SubcoreScanner scanner) || SMJobDefOf.SM_DeliverFacilityNutritionFromPool == null) return;
            try
            {
                if (SMMechAndTowerPatches.TryPlanSubcoreScannerDelivery(pawn, scanner, forced,
                    out ISMTerminal term, out Thing stack, out int take))
                {
                    Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverFacilityNutritionFromPool, term.AsBuilding, scanner, stack);
                    job.count = take;
                    JobFailReason.Clear();
                    __result = job;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("SubcoreScannerJob", ex); }
        }
    }

    // Guarantees right-click docking onto Building_SMMechModBay for ALL friendly mechs, DMS HumanlikeMechs,
    // Exosuit pilots, and Exosuit drones (even when drafted or when Exosuit.Patch_Drone_FloatMenu suppresses providers).
    [HarmonyPatch(typeof(FloatMenuMakerMap), nameof(FloatMenuMakerMap.GetOptions))]
    internal static class Patch_MechBayUniversalFloatMenu
    {
        private static bool Prepare() => SMFeatureGate.MechBay;

        private static void Postfix(List<Pawn> selectedPawns, Vector3 clickPos, ref List<FloatMenuOption> __result)
        {
            try
            {
                if (__result == null || selectedPawns == null || selectedPawns.Count != 1) return;
                Pawn pawn = selectedPawns[0];
                if (pawn == null || !pawn.Spawned || pawn.Map == null || pawn.Faction != Faction.OfPlayer) return;
                if (!SMMechModSoftBridge.IsMechOrExosuitUnit(pawn)) return;

                IntVec3 cell = IntVec3.FromVector3(clickPos);
                if (!cell.InBounds(pawn.Map)) return;

                List<Thing> things = cell.GetThingList(pawn.Map);
                Building_SMMechModBay bay = null;
                for (int i = 0; i < things.Count; i++)
                {
                    if (things[i] is Building_SMMechModBay b && b.Faction == Faction.OfPlayer)
                    {
                        bay = b;
                        break;
                    }
                }
                if (bay == null) return;

                string enterLabel = "SM_MechBayFloatEnter".Translate(bay.LabelShort).ToString();
                string undockLabel = "SM_MechBayFloatUndock".Translate(bay.LabelShort).ToString();
                for (int i = 0; i < __result.Count; i++)
                {
                    string lbl = __result[i]?.Label;
                    if (string.IsNullOrEmpty(lbl)) continue;
                    if (lbl.StartsWith(enterLabel, StringComparison.Ordinal) ||
                        lbl.StartsWith(undockLabel, StringComparison.Ordinal))
                    {
                        return; // Already emitted by Building_SMMechModBay.GetFloatMenuOptions.
                    }
                }

                FloatMenuOption opt = bay.BuildMechFloatOption(pawn);
                if (opt != null) __result.Add(opt);
            }
            catch (Exception ex) { Bootstrap.ReportError("MechBayUniversalFloatMenu", ex); }
        }
    }
}
