using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Pure RimWorld 1.7 core facility & care workflow patches reusing existing SM JobDefs (zero schema changes):
    // 1. Biotech Dialog_CreateXenogerm ArchiteCapsule check & WorkGiver_CreateXenogerm direct delivery.
    // 2. WorkGiver_Warden_Feed (bedridden prisoners) + JobInfo.
    // 3. Biotech WorkGiver_Warden_DeliverHemogen & Workgiver_AdministerHemogen.
    internal static class SMCoreFacilitiesCareHelper
    {
        internal static bool TryPlanArchiteDelivery(Pawn pawn, Building_GeneAssembler assembler, bool forced,
            out ISMTerminal term, out Thing stack, out int take)
        {
            term = null;
            stack = null;
            take = 0;
            if (!SMFeatureGate.Biotech || pawn == null || assembler == null || ThingDefOf.ArchiteCapsule == null ||
                SMJobDefOf.SM_DeliverFacilityNutritionFromPool == null) return false;
            if (pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.carryTracker == null)
                return false;
            if (!SMFacilityNutritionHelper.IsFacilityValidForDelivery(assembler) || assembler.Map != pawn.Map ||
                assembler.Faction != pawn.Faction || assembler.ArchitesRequiredNow <= 0) return false;

            Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
            if ((!forced && assembler.IsForbidden(pawn)) ||
                !pawn.CanReserve(assembler, 1, -1, null, forced) ||
                !pawn.CanReserveSittableOrSpot(assembler.InteractionCell, forced) ||
                !pawn.CanReach(assembler, PathEndMode.Touch, maxDanger))
                return false;

            int maxCarry = pawn.carryTracker.AvailableStackSpace(ThingDefOf.ArchiteCapsule);
            if (maxCarry <= 0) return false;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return false;
            if (!pool.TryFindStackOfDef(pawn, ThingDefOf.ArchiteCapsule, out term, out stack, out int avail, maxDanger))
                return false;

            take = Math.Min(assembler.ArchitesRequiredNow, Math.Min(avail, maxCarry));
            return take > 0;
        }

        internal static bool HemogenPackAlreadyAvailableFor(Pawn prisoner)
        {
            if (prisoner == null || ThingDefOf.HemogenPack == null) return false;
            if (prisoner.carryTracker != null && prisoner.carryTracker.CarriedCount(ThingDefOf.HemogenPack) > 0)
                return true;
            if (prisoner.inventory != null && prisoner.inventory.Count(ThingDefOf.HemogenPack) > 0)
                return true;
            Room room = prisoner.GetRoom();
            if (room != null)
            {
                List<Region> regions = room.Regions;
                for (int i = 0; i < regions.Count; i++)
                {
                    if (regions[i].ListerThings.ThingsOfDef(ThingDefOf.HemogenPack).Count > 0)
                        return true;
                }
            }
            return false;
        }

        internal static bool CanAdministerHemogenNow(Pawn patient, bool forced)
        {
            if (patient == null || patient.Dead || !patient.Spawned) return false;
            Gene_Hemogen gene = patient.genes?.GetFirstGeneOfType<Gene_Hemogen>();
            return gene != null && gene.ValuePercent < 0.95f && (forced || gene.Value < 0.25f) &&
                   FeedPatientUtility.ShouldBeFed(patient) && gene.hemogenPacksAllowed && gene.ShouldConsumeHemogenNow();
        }

        internal static bool TryPlanAdministerHemogen(Pawn pawn, Thing t, bool forced,
            out ISMTerminal term, out Thing stack)
        {
            term = null;
            stack = null;
            if (!SMFeatureGate.Biotech || pawn == null || t == null || ThingDefOf.HemogenPack == null ||
                SMJobDefOf.SM_FeedPatientFromPool == null) return false;
            if (pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.inventory == null)
                return false;
            if (!(t is Pawn patient) || patient == pawn || patient.Dead || !patient.Spawned || patient.Map != pawn.Map)
                return false;
            if (!forced && patient.IsForbidden(pawn)) return false;
            if (patient.IsPrisonerOfColony &&
                (patient.guest == null || !patient.guest.PrisonerIsSecure || patient.InAggroMentalState || patient.IsFormingCaravan()))
                return false;

            if (!CanAdministerHemogenNow(patient, forced)) return false;

            Danger maxDanger = forced ? Danger.Deadly : pawn.NormalMaxDanger();
            if (!pawn.CanReserveAndReach(patient, PathEndMode.ClosestTouch, maxDanger, 1, -1, null, forced))
                return false;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.AllowsAutoWithdraw) return false;
            return pool.TryFindStackOfDef(pawn, ThingDefOf.HemogenPack, out term, out stack, out int avail, maxDanger) &&
                   avail >= 1;
        }
    }

    // ==================== 1. Biotech Archite Xenogerm ====================

    [HarmonyPatch(typeof(Dialog_CreateXenogerm), "ColonyHasEnoughArchites")]
    internal static class Patch_CreateXenogermArchitesFromPool
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Building_GeneAssembler ___geneAssembler, int ___arc, ref bool __result)
        {
            if (__result || ___arc <= 0 || ___geneAssembler?.MapHeld == null || ThingDefOf.ArchiteCapsule == null)
                return;
            try
            {
                Map map = ___geneAssembler.MapHeld;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
                if (pool == null || !pool.AllowsAutoWithdraw || !pool.HasAnyActiveTerminal) return;

                long total = 0L;
                List<Thing> ground = map.listerThings?.ThingsOfDef(ThingDefOf.ArchiteCapsule);
                if (ground != null)
                {
                    for (int i = 0; i < ground.Count; i++)
                    {
                        Thing item = ground[i];
                        if (item != null && !item.Destroyed && !item.Position.Fogged(map))
                            total += item.stackCount;
                    }
                }
                List<Thing> stacks = pool.GetStacksOfDef(ThingDefOf.ArchiteCapsule);
                if (stacks != null)
                {
                    for (int i = 0; i < stacks.Count; i++)
                    {
                        Thing s = stacks[i];
                        if (s == null || s.Destroyed || !pool.IsStackUsable(s, null)) continue;
                        if (!(s.holdingOwner?.Owner is Building_SMStorageUnit u) || !u.IsActive || u.Position.Fogged(map))
                            continue;
                        int avail = pool.AvailableToWithdraw(s, null);
                        if (avail > 0)
                        {
                            total += avail;
                            if (total >= ___arc)
                            {
                                __result = true;
                                return;
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CreateXenogerm.Archites", ex); }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_CreateXenogerm), nameof(WorkGiver_CreateXenogerm.HasJobOnThing))]
    internal static class Patch_CreateXenogermHasJobFromPool
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Pawn pawn, Thing t, bool forced, ref bool __result)
        {
            if (__result || !(t is Building_GeneAssembler assembler) || assembler.ArchitesRequiredNow <= 0) return;
            try
            {
                if (SMCoreFacilitiesCareHelper.TryPlanArchiteDelivery(pawn, assembler, forced, out _, out _, out _))
                {
                    JobFailReason.Clear();
                    __result = true;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CreateXenogerm.HasJob", ex); }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_CreateXenogerm), nameof(WorkGiver_CreateXenogerm.JobOnThing))]
    internal static class Patch_CreateXenogermJobFromPool
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (!(t is Building_GeneAssembler assembler) || assembler.ArchitesRequiredNow <= 0) return;
            if (__result != null && __result.def == JobDefOf.HaulToContainer) return;
            try
            {
                if (SMCoreFacilitiesCareHelper.TryPlanArchiteDelivery(pawn, assembler, forced,
                    out ISMTerminal term, out Thing stack, out int take))
                {
                    Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverFacilityNutritionFromPool, term.AsBuilding, assembler, stack);
                    job.count = take;
                    JobFailReason.Clear();
                    __result = job;
                }
                else if (__result != null && __result.def == JobDefOf.CreateXenogerm &&
                    pawn?.Faction == Faction.OfPlayer && assembler.Faction == Faction.OfPlayer &&
                    pawn.Map != null && MapComponent_StoragePool.Get(pawn.Map)?.AllowsAutoWithdraw == true)
                {
                    // Vanilla falls through to CreateXenogerm only when our HasJobOnThing enabled the job without ground capsules.
                    __result = null;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CreateXenogerm.Job", ex); }
        }
    }

    // ==================== 2. Warden Feed Bedridden Prisoner ====================

    [HarmonyPatch(typeof(WorkGiver_Warden_Feed), nameof(WorkGiver_Warden_Feed.JobOnThing))]
    internal static class Patch_WardenFeedFromPool
    {
        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result != null || pawn == null || SMJobDefOf.SM_FeedPatientFromPool == null) return;
            try
            {
                if (pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.inventory == null)
                    return;
                if (!(t is Pawn prisoner) || !prisoner.Spawned || prisoner.Dead || prisoner.Map != pawn.Map ||
                    !prisoner.IsPrisonerOfColony || prisoner.guest == null || !prisoner.guest.PrisonerIsSecure ||
                    prisoner.InAggroMentalState || (!forced && prisoner.IsForbidden(pawn)) ||
                    prisoner.IsFormingCaravan() || !WardenFeedUtility.ShouldBeFed(prisoner))
                    return;
                if (prisoner.needs?.food == null ||
                    prisoner.needs.food.CurLevelPercentage >= prisoner.needs.food.PercentageThreshHungry + 0.02f)
                    return;

                Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
                if (!pawn.CanReserveAndReach(prisoner, PathEndMode.ClosestTouch, maxDanger, 1, -1, null, forced))
                    return;

                FoodPolicy policy = prisoner.foodRestriction?.GetCurrentRespectedRestriction(pawn);
                if (policy != null && policy.filter.AllowedDefCount == 0) return;

                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw) return;

                if (!pool.TryFindBestStack(
                    pawn,
                    def => def.IsNutritionGivingIngestible && !def.IsDrug &&
                           def.ingestible != null && def.ingestible.preferability > FoodPreferability.DesperateOnly &&
                           (policy == null || policy.Allows(def)),
                    stack =>
                    {
                        if (stack is Corpse || !stack.IngestibleNow || RottableUtility.GetRotStage(stack) != RotStage.Fresh)
                            return float.NegativeInfinity;
                        if (policy != null && !policy.Allows(stack)) return float.NegativeInfinity;
                        if (!FoodUtility.WillEat(prisoner, stack, pawn, true, false)) return float.NegativeInfinity;
                        float nut = FoodUtility.GetNutrition(prisoner, stack, stack.def);
                        return nut > 0f ? (int)stack.def.ingestible.preferability * 100f + nut : float.NegativeInfinity;
                    },
                    out ISMTerminal term, out Thing foodStack, out int avail, maxDanger))
                    return;

                float singleNut = FoodUtility.GetNutrition(prisoner, foodStack, foodStack.def);
                int want = singleNut > 0f ? Math.Max(1, FoodUtility.WillIngestStackCountOf(prisoner, foodStack.def, singleNut)) : 1;
                int take = Math.Min(want, Math.Min(avail, foodStack.def.stackLimit));
                if (take <= 0) return;

                Job job = JobMaker.MakeJob(SMJobDefOf.SM_FeedPatientFromPool, term.AsBuilding, prisoner, foodStack);
                job.count = take;
                JobFailReason.Clear();
                __result = job;
            }
            catch (Exception ex) { Bootstrap.ReportError("WardenFeedFromPool", ex); }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_Warden_Feed), nameof(WorkGiver_Warden_Feed.JobInfo))]
    internal static class Patch_WardenFeedFromPoolJobInfo
    {
        private static bool Prefix(Job job, ref string __result)
        {
            if (job == null || job.def != SMJobDefOf.SM_FeedPatientFromPool) return true;
            Thing food = job.targetC.Thing;
            Pawn prisoner = job.targetB.Thing as Pawn;
            __result = food != null && !food.Destroyed && prisoner != null &&
                FoodUtility.MoodFromIngesting(prisoner, food, food.def) < 0f
                ? "(" + "WarningFoodDisliked".Translate() + ")" : string.Empty;
            return false;
        }
    }

    // ==================== 3. Biotech Hemogen Care (Warden Deliver & Administer) ====================

    [HarmonyPatch(typeof(WorkGiver_Warden_DeliverHemogen), nameof(WorkGiver_Warden_DeliverHemogen.JobOnThing))]
    internal static class Patch_WardenDeliverHemogenFromPool
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result != null || pawn == null || ThingDefOf.HemogenPack == null ||
                SMJobDefOf.SM_DeliverPrisonerFoodFromPool == null) return;
            try
            {
                if (!(t is Pawn prisoner) || !Patch_WardenDeliverFoodFromPool.CanDeliverTo(pawn, prisoner, forHemogen: true))
                    return;
                if (SMCoreFacilitiesCareHelper.HemogenPackAlreadyAvailableFor(prisoner)) return;

                Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
                if (!pawn.CanReserveAndReach(prisoner, PathEndMode.OnCell, maxDanger, 1, -1, null, forced))
                    return;

                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw) return;
                if (!pool.TryFindStackOfDef(pawn, ThingDefOf.HemogenPack, out ISMTerminal term, out Thing stack, out int avail, maxDanger) ||
                    avail < 1)
                    return;

                Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverPrisonerFoodFromPool, term.AsBuilding, prisoner, stack);
                job.count = 1;
                JobFailReason.Clear();
                __result = job;
            }
            catch (Exception ex) { Bootstrap.ReportError("WardenDeliverHemogenFromPool", ex); }
        }
    }

    [HarmonyPatch(typeof(Workgiver_AdministerHemogen), nameof(Workgiver_AdministerHemogen.HasJobOnThing))]
    internal static class Patch_HasAdministerHemogenFromPool
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Pawn pawn, Thing t, bool forced, ref bool __result)
        {
            if (__result) return;
            try
            {
                if (SMCoreFacilitiesCareHelper.TryPlanAdministerHemogen(pawn, t, forced, out _, out _))
                {
                    JobFailReason.Clear();
                    __result = true;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("HasAdministerHemogenFromPool", ex); }
        }
    }

    [HarmonyPatch(typeof(Workgiver_AdministerHemogen), nameof(Workgiver_AdministerHemogen.JobOnThing))]
    internal static class Patch_AdministerHemogenFromPool
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result != null) return;
            try
            {
                if (SMCoreFacilitiesCareHelper.TryPlanAdministerHemogen(pawn, t, forced, out ISMTerminal term, out Thing stack))
                {
                    Job job = JobMaker.MakeJob(SMJobDefOf.SM_FeedPatientFromPool, term.AsBuilding, t, stack);
                    job.count = 1;
                    job.playerForced = forced;
                    JobFailReason.Clear();
                    __result = job;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("AdministerHemogenFromPool", ex); }
        }
    }
}
