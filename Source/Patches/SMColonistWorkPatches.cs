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
    // ==================== 1. Construction Delivery ====================

    [HarmonyPatch(typeof(WorkGiver_ConstructDeliverResources), "ResourceDeliverJobFor")]
    internal static class Patch_ConstructDeliverFromVault
    {
        private static void Postfix(Pawn pawn, IConstructible c, bool forced, ref Job __result)
        {
            if (__result != null || pawn == null || c == null || SMJobDefOf.SM_DeliverConstruction == null)
            {
                return;
            }
            try
            {
                if (pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.carryTracker == null)
                {
                    return;
                }
                Thing target = c as Thing;
                if (target == null || !target.Spawned || target.Destroyed || target.Map != pawn.Map || (!forced && target.IsForbidden(pawn)))
                {
                    return;
                }
                Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
                if (!pawn.CanReserveAndReach(target, PathEndMode.Touch, maxDanger, 1, -1, null, forced))
                {
                    return;
                }
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw)
                {
                    return;
                }
                List<ThingDefCountClass> cost = c.TotalMaterialCost();
                if (cost == null || cost.Count == 0)
                {
                    return;
                }
                for (int i = 0; i < cost.Count; i++)
                {
                    ThingDefCountClass entry = cost[i];
                    if (entry?.thingDef == null)
                    {
                        continue;
                    }
                    int needed = Patch_GenConstructCanGetResources.GetDeliverableNeed(c, entry.thingDef, pawn);
                    if (needed <= 0)
                    {
                        continue;
                    }
                    int maxCarry = pawn.carryTracker.AvailableStackSpace(entry.thingDef);
                    if (maxCarry <= 0)
                    {
                        continue;
                    }
                    if (pool.TryFindStackOfDef(pawn, entry.thingDef, out ISMTerminal term, out Thing stack, out int avail, maxDanger))
                    {
                        int take = Math.Min(needed, Math.Min(maxCarry, avail));
                        if (take <= 0)
                        {
                            continue;
                        }
                        Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverConstruction, term.AsBuilding, target, stack);
                        job.count = take;
                        job.haulMode = HaulMode.ToContainer;
                        JobFailReason.Clear();
                        __result = job;
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("ConstructDeliver", ex);
            }
        }
    }

    // ==================== 3. Medical Tending ====================

    [HarmonyPatch(typeof(WorkGiver_Tend), "JobOnThing")]
    internal static class Patch_TendMedicineFromVault
    {
        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result == null || __result.def != JobDefOf.TendPatient || __result.targetB.IsValid || SMJobDefOf.SM_TakeMedicineAndTend == null)
            {
                return;
            }
            try
            {
                Pawn patient = t as Pawn;
                if (pawn == null || patient == null || pawn.Faction != Faction.OfPlayer || pawn.inventory == null || pawn.Map == null)
                {
                    return;
                }
                MedicalCareCategory care = patient.playerSettings != null ? patient.playerSettings.medCare : MedicalCareCategory.Best;
                if (care <= MedicalCareCategory.NoMeds)
                {
                    return;
                }
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw)
                {
                    return;
                }
                int needed = Math.Max(1, Medicine.GetMedicineCountToFullyHeal(patient));
                bool hasDirectChip = SMDirectLinkHelper.HasActiveDirectLinkChip(pawn);
                if (SMDirectLinkLogic.CanUseDirectTendMedicine(hasDirectChip, pool.ActiveUnitCount > 0, pool.AllowsAutoWithdraw, needed))
                {
                    Thing directMed = FindBestPoolMedicineNoTerminal(pool, pawn, care, out int directAvail);
                    int directTake = directMed != null
                        ? SMDirectLinkLogic.ComputeDirectMedTakeCount(needed, directAvail, directMed.def.stackLimit)
                        : 0;
                    if (directTake > 0)
                    {
                        __result.targetB = directMed;
                        __result.count = directTake;
                        return;
                    }
                }
                Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : Danger.Some;
                if (pool.TryFindBestStack(
                    pawn,
                    def => def.IsMedicine && care.AllowsMedicine(def),
                    stack => Mathf.Max(0.01f, stack.GetStatValue(StatDefOf.MedicalPotency)),
                    out ISMTerminal term,
                    out Thing medStack,
                    out int avail,
                    maxDanger))
                {
                    int take = Math.Min(needed, Math.Min(avail, medStack.def.stackLimit));
                    if (take > 0)
                    {
                        Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeMedicineAndTend, term.AsBuilding, patient, medStack);
                        job.count = take;
                        __result = job;
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("TendFromVault", ex);
            }
        }

        private static Thing FindBestPoolMedicineNoTerminal(MapComponent_StoragePool pool, Pawn doctor, MedicalCareCategory care, out int bestAvail)
        {
            bestAvail = 0;
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
            if (indexed == null) return null;
            Thing best = null;
            float bestPot = -1f;
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                ThingDef d = kv.Key;
                if (d == null || !d.IsMedicine || !care.AllowsMedicine(d)) continue;
                List<Thing> bucket = kv.Value;
                if (bucket == null) continue;
                for (int i = 0; i < bucket.Count; i++)
                {
                    Thing s = bucket[i];
                    if (s == null || s.Destroyed || !pool.IsStackUsable(s, doctor)) continue;
                    int av = pool.AvailableToWithdraw(s, null);
                    if (av <= 0) continue;
                    float pot = Mathf.Max(0.01f, s.GetStatValue(StatDefOf.MedicalPotency));
                    if (pot > bestPot)
                    {
                        bestPot = pot;
                        best = s;
                        bestAvail = av;
                    }
                }
            }
            return best;
        }
    }

    [HarmonyPatch(typeof(JobDriver_TendPatient), "TryMakePreToilReservations")]
    internal static class Patch_DirectLinkTendPreToil
    {
        private sealed class DirectTendState
        {
            public MapComponent_StoragePool Pool;
            public Hediff_SMDirectLinkChip Chip;
            public Pawn Doctor;
            public Thing OriginalMed;
            public Thing ReceivedMed;
            public int MovedCount;
        }

        private static bool Prefix(JobDriver_TendPatient __instance, bool errorOnFailed, ref bool __result, out DirectTendState __state)
        {
            __state = null;
            Job job = __instance?.job;
            Pawn pawn = __instance?.pawn;
            if (job == null || pawn == null || !job.targetB.IsValid) return true;
            Thing medStack = job.targetB.Thing;
            if (!SMDoBillPatches.IsVaultStoredThing(medStack)) return true;

            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                Hediff_SMDirectLinkChip chip = SMDirectLinkHelper.GetActiveDirectLinkChip(pawn);
                Pawn patient = job.targetA.Thing as Pawn;
                if (pool == null || chip == null || !pool.AllowsAutoWithdraw || pawn.inventory == null || patient == null || patient.Dead)
                {
                    __result = false;
                    return false;
                }
                MedicalCareCategory care = patient.playerSettings != null ? patient.playerSettings.medCare : MedicalCareCategory.Best;
                if (medStack.def == null || !medStack.def.IsMedicine || !care.AllowsMedicine(medStack.def) || !pool.IsStackUsable(medStack, pawn))
                {
                    __result = false;
                    return false;
                }
                int want = job.count > 0 ? job.count : 1;
                int moved = pool.TryWithdrawToContainer(__instance, medStack, want, pawn.inventory.innerContainer, out Thing received);
                if (moved <= 0 || received == null || received.Destroyed)
                {
                    __result = false;
                    return false;
                }
                job.targetB = received;
                job.count = moved;
                // Defer delivery accounting until vanilla patient reservation succeeds.
                __state = new DirectTendState
                {
                    Pool = pool,
                    Chip = chip,
                    Doctor = pawn,
                    OriginalMed = medStack,
                    ReceivedMed = received,
                    MovedCount = moved
                };
                return true;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("DirectLinkTendPreToil", ex);
                __result = false;
                return false;
            }
        }

        private static void Postfix(JobDriver_TendPatient __instance, bool __result, DirectTendState __state)
        {
            if (__state == null) return;
            if (__result)
            {
                __state.Chip?.RecordDirectDelivery(__state.ReceivedMed?.LabelShortCap);
                __state.Pool?.RecordAudit(SMAuditKind.ChipDirectLink, __state.ReceivedMed?.def?.defName, __state.MovedCount,
                    (__state.Doctor != null ? __state.Doctor.LabelShort : "doctor") + ":tend");
                return;
            }
            // Patient reservation failed: roll back withdrawn medicine from doctor inventory to pool.
            if (__state.Doctor?.inventory?.innerContainer != null && __state.ReceivedMed != null &&
                !__state.ReceivedMed.Destroyed && __state.Doctor.inventory.innerContainer.Contains(__state.ReceivedMed))
            {
                __state.Pool?.TryStoreFromOwner(__state.Doctor.inventory.innerContainer, __state.ReceivedMed, __state.ReceivedMed.stackCount);
            }
            if (__instance?.job != null)
            {
                __instance.job.targetB = __state.OriginalMed;
            }
        }
    }

    // ==================== 4. Eating ====================

    [HarmonyPatch(typeof(JobGiver_GetFood), "TryGiveJob")]
    internal static class Patch_FoodFromVault
    {
        private static void Postfix(Pawn pawn, ref Job __result)
        {
            if (pawn == null || SMJobDefOf.SM_TakeFoodAndEat == null) return;
            try
            {
                if (pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.Drafted) return;
                if (!pawn.RaceProps.Humanlike || pawn.inventory == null || pawn.needs?.food == null) return;
                FoodPreferability existingPref = FoodPreferability.Undefined;
                if (__result != null)
                {
                    if (__result.def != JobDefOf.Ingest) return;
                    Thing existingTarget = __result.targetA.Thing;
                    ThingDef existingDef = existingTarget != null ? FoodUtility.GetFinalIngestibleDef(existingTarget) : null;
                    existingPref = existingDef?.ingestible != null ? existingDef.ingestible.preferability : FoodPreferability.Undefined;
                    if (existingPref >= FoodPreferability.MealSimple) return;
                }
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw) return;
                FoodPolicy policy = pawn.foodRestriction?.CurrentFoodPolicy;

                if (pool.TryFindBestStack(
                    pawn,
                    def => def.IsNutritionGivingIngestible && def.ingestible != null &&
                        def.ingestible.preferability > FoodPreferability.DesperateOnly &&
                        (existingPref == FoodPreferability.Undefined || def.ingestible.preferability > existingPref) &&
                        (policy == null || policy.Allows(def)),
                    stack =>
                    {
                        if (stack is Corpse || !stack.IngestibleNow || (stack.def.IsDrug && pawn.IsTeetotaler()) ||
                            RottableUtility.GetRotStage(stack) != RotStage.Fresh) return float.NegativeInfinity;
                        if ((policy != null && !policy.Allows(stack)) || !FoodUtility.WillEat(pawn, stack, pawn, true, false))
                            return float.NegativeInfinity;
                        float nut = FoodUtility.GetNutrition(pawn, stack, stack.def);
                        return nut > 0f ? (int)stack.def.ingestible.preferability * 100f + SMNutritionFoodChoiceLogic.ScoreVaultFoodBonus(stack.def, SMNutrientPasteBridge.ResolveIceboxPasteDef()) + nut : float.NegativeInfinity;
                    },
                    out ISMTerminal term, out Thing foodStack, out int avail))
                {
                    term = SMDiningRoomFoodHelper.PreferDiningRoomTerminal(pool, pawn, term);
                    if (term?.AsBuilding == null) return;
                    float singleNut = FoodUtility.GetNutrition(pawn, foodStack, foodStack.def);
                    int want = singleNut > 0f ? Math.Max(1, FoodUtility.WillIngestStackCountOf(pawn, foodStack.def, singleNut)) : 1;
                    int take = Math.Min(want, Math.Min(avail, foodStack.def.stackLimit));
                    if (take > 0)
                    {
                        Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeFoodAndEat, term.AsBuilding, LocalTargetInfo.Invalid, foodStack);
                        job.count = take;
                        __result = job;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("FoodFromVault", ex); }
        }
    }

    // ==================== 5. Refueling ====================

    internal static class VaultRefuelHelper
    {
        public static bool TryPlanRefuel(
            Pawn pawn,
            Thing target,
            bool forced,
            out ISMTerminal terminal,
            out Thing fuelStack,
            out int count)
        {
            terminal = null;
            fuelStack = null;
            count = 0;

            if (pawn == null || target == null || pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.carryTracker == null)
            {
                return false;
            }
            CompRefuelable comp = target.TryGetComp<CompRefuelable>();
            if (comp == null || comp.IsFull || (!comp.allowAutoRefuel && !forced) || !target.Spawned ||
                target.Map != pawn.Map || target.Faction != pawn.Faction || target.Fogged() ||
                (comp.FuelPercentOfMax > 0f && !comp.Props.allowRefuelIfNotEmpty) ||
                (target.TryGetComp(out CompInteractable interact) && interact.Props.cooldownPreventsRefuel && interact.OnCooldown))
            {
                return false;
            }
            if (!forced && !comp.ShouldAutoRefuelNow) return false;
            Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
            if ((!forced && target.IsForbidden(pawn)) || !pawn.CanReserveAndReach(target, PathEndMode.Touch, maxDanger, 1, -1, null, forced))
            {
                return false;
            }
            int needed = comp.GetFuelCountToFullyRefuel();
            ThingFilter filter = comp.Props.fuelFilter;
            if (needed <= 0 || filter == null)
            {
                return false;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.AllowsAutoWithdraw)
            {
                return false;
            }
            bool atomic = comp.Props.atomicFueling;

            if (!pool.TryFindBestStack(
                pawn,
                def => filter.Allows(def) && pawn.carryTracker.AvailableStackSpace(def) > 0,
                stack =>
                {
                    if (!filter.Allows(stack))
                    {
                        return float.NegativeInfinity;
                    }
                    int space = pawn.carryTracker.AvailableStackSpace(stack.def);
                    int stackAvail = pool.AvailableToWithdraw(stack, null);
                    if (space <= 0 || stackAvail <= 0 || (atomic && Math.Min(space, stackAvail) < needed))
                    {
                        return float.NegativeInfinity;
                    }
                    return 1f;
                },
                out ISMTerminal term,
                out Thing stackFound,
                out int avail,
                maxDanger))
            {
                return false;
            }

            int maxCarry = pawn.carryTracker.AvailableStackSpace(stackFound.def);
            int take = Math.Min(needed, Math.Min(maxCarry, avail));
            if (take <= 0 || (atomic && take < needed))
            {
                return false;
            }
            terminal = term;
            fuelStack = stackFound;
            count = take;
            return true;
        }
    }

    [HarmonyPatch(typeof(RefuelWorkGiverUtility), "CanRefuel")]
    internal static class Patch_CanRefuelFromVault
    {
        private static void Postfix(Pawn pawn, Thing t, bool forced, ref bool __result)
        {
            if (__result) return;
            try { if (VaultRefuelHelper.TryPlanRefuel(pawn, t, forced, out _, out _, out _)) { JobFailReason.Clear(); __result = true; } }
            catch (Exception ex) { Bootstrap.ReportError("CanRefuel", ex); }
        }
    }

    [HarmonyPatch(typeof(RefuelWorkGiverUtility), "RefuelJob")]
    internal static class Patch_RefuelJobFromVault
    {
        private static readonly MethodInfo findAllFuelMethod = AccessTools.Method(typeof(RefuelWorkGiverUtility), "FindAllFuel");

        private static bool Prefix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (SMJobDefOf.SM_DeliverRefuel == null || pawn == null || t == null) return true;
            CompRefuelable comp = t.TryGetComp<CompRefuelable>();
            if (comp == null || !comp.Props.atomicFueling || findAllFuelMethod == null) return true;
            try
            {
                if (findAllFuelMethod.Invoke(null, new object[] { pawn, t }) is List<Thing> groundFuel && groundFuel.Count > 0) return true;
                if (VaultRefuelHelper.TryPlanRefuel(pawn, t, forced, out ISMTerminal term, out Thing stack, out int count))
                {
                    Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverRefuel, term.AsBuilding, t, stack);
                    job.count = count;
                    JobFailReason.Clear();
                    __result = job;
                }
                return false; // Prevent vanilla atomicFueling NRE when ground has no fuel.
            }
            catch (Exception ex) { Bootstrap.ReportError("RefuelJob.Prefix", ex); return true; }
        }

        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            bool hasValidFuel = __result != null && (__result.targetB.IsValid || (__result.targetQueueB != null && __result.targetQueueB.Count > 0));
            if (hasValidFuel || SMJobDefOf.SM_DeliverRefuel == null) return;
            try
            {
                if (VaultRefuelHelper.TryPlanRefuel(pawn, t, forced, out ISMTerminal term, out Thing stack, out int count))
                {
                    Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverRefuel, term.AsBuilding, t, stack);
                    job.count = count;
                    JobFailReason.Clear();
                    __result = job;
                }
                else if (__result != null)
                {
                    __result = null; // Never return a broken vanilla Refuel job with Invalid targetB (causes 250-tick Wait standing loop).
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("RefuelJob", ex); }
        }
    }
}
