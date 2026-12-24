using System;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public static class SMFixAndFeedLogic
    {
        public static int ComputeFeedStackCount(float singleNutrition, float nutritionWanted, int available, int stackLimit)
        {
            if (available <= 0 || stackLimit <= 0) return 0;
            int want = singleNutrition > 0f ? Math.Max(1, (int)Math.Ceiling(nutritionWanted / singleNutrition)) : 1;
            return Math.Min(want, Math.Min(available, stackLimit));
        }

        public static bool CanConsumeRepairComponent(bool isBrokenDown, bool hasComponent, int carriedCount)
        {
            return isBrokenDown && hasComponent && carriedCount >= 1;
        }
    }

    internal static class SMFixAndFeedPlanner
    {
        private static bool IsPlayerWorker(Pawn pawn)
        {
            return pawn != null && pawn.Faction == Faction.OfPlayer && pawn.Spawned && pawn.Map != null;
        }

        public static bool TryPlanFixFromPool(Pawn pawn, Thing t, bool forced,
            out ISMTerminal terminal, out Thing compStack)
        {
            terminal = null;
            compStack = null;
            Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : Danger.Some;
            if (!IsPlayerWorker(pawn) || pawn.carryTracker == null || t is not Building b
                || b.Faction != pawn.Faction || !b.Spawned || b.Destroyed || b.Map != pawn.Map || (!forced && b.IsForbidden(pawn))
                || b.def.building?.repairable != true || b.TryGetComp<CompBreakdownable>()?.BrokenDown != true
                || !pawn.Map.areaManager.Home[b.Position] || b.IsBurning()
                || pawn.Map.designationManager.DesignationOn(b, DesignationDefOf.Deconstruct) != null
                || !pawn.CanReserveAndReach(b, PathEndMode.Touch, maxDanger, 1, -1, null, forced)
                || pawn.carryTracker.AvailableStackSpace(ThingDefOf.ComponentIndustrial) < 1) return false;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            return pool != null && pool.AllowsAutoWithdraw
                && pool.TryFindStackOfDef(pawn, ThingDefOf.ComponentIndustrial, out terminal, out compStack, out int avail, maxDanger)
                && avail >= 1;
        }

        public static bool TryPlanFeedPatientFromPool(WorkGiver_FeedPatient giver, Pawn pawn, Thing t, bool forced,
            out ISMTerminal terminal, out Thing foodStack, out int takeCount)
        {
            terminal = null;
            foodStack = null;
            takeCount = 0;
            Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : Danger.Some;
            if (!IsPlayerWorker(pawn) || pawn.inventory == null || t is not Pawn patient || patient == pawn
                || patient.Dead || !patient.Spawned || patient.Map != pawn.Map || (!forced && patient.IsForbidden(pawn))
                || patient.DevelopmentalStage.Baby() || (giver.def.feedHumanlikesOnly && !patient.RaceProps.Humanlike)
                || (giver.def.feedAnimalsOnly && !patient.IsAnimal)
                || (WardenFeedUtility.ShouldBeFed(patient) && !pawn.IsColonyMech)
                || !FeedPatientUtility.IsHungry(patient) || !FeedPatientUtility.ShouldBeFed(patient)
                || !pawn.CanReserveAndReach(patient, PathEndMode.ClosestTouch, maxDanger, 1, -1, null, forced)) return false;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            return pool != null && pool.AllowsAutoWithdraw
                && TryFindFood(pool, pawn, patient, false, maxDanger, out terminal, out foodStack, out takeCount);
        }

        private static bool TryFindFood(MapComponent_StoragePool pool, Pawn pawn, Pawn recipient, bool baby, Danger maxDanger,
            out ISMTerminal terminal, out Thing foodStack, out int takeCount)
        {
            takeCount = 0;
            if (!pool.TryFindBestStack(pawn,
                def => def.IsNutritionGivingIngestible && (!def.IsDrug || (!baby && !recipient.IsTeetotaler())),
                stack =>
                {
                    if (stack is Corpse || !stack.IngestibleNow || RottableUtility.GetRotStage(stack) != RotStage.Fresh
                        || !FoodUtility.WillEat(recipient, stack, pawn, true, false)) return float.NegativeInfinity;
                    float nutrition = FoodUtility.GetNutrition(recipient, stack, stack.def);
                    if (nutrition <= 0f) return float.NegativeInfinity;
                    return (int)stack.def.ingestible.preferability * 100f + nutrition
                        + (baby && stack.def == ThingDefOf.BabyFood ? 500f : 0f);
                }, out terminal, out foodStack, out int avail, maxDanger)) return false;

            float singleNut = FoodUtility.GetNutrition(recipient, foodStack, foodStack.def);
            takeCount = baby
                ? SMFixAndFeedLogic.ComputeFeedStackCount(singleNut, recipient.needs.food.NutritionWanted, avail, foodStack.def.stackLimit)
                : Math.Min(FoodUtility.WillIngestStackCountOf(recipient, foodStack.def, singleNut), Math.Min(avail, foodStack.def.stackLimit));
            return takeCount > 0;
        }

        public static Job PlanBottleFeed(Pawn pawn, Pawn baby, bool forced)
        {
            Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : Danger.Some;
            if (!SMFeatureGate.Biotech || SMJobDefOf.SM_BottleFeedBabyFromPool == null
                || !IsPlayerWorker(pawn) || !pawn.IsColonist || pawn.inventory == null
                || baby == null || !baby.Spawned || baby.Map != pawn.Map || baby.needs?.food == null
                || !ChildcareUtility.CanFeedBaby(pawn, baby, out _) || !ChildcareUtility.CanSuckle(baby, out _)
                || !ChildcareUtility.CanSuckleNow(baby, out _) || !ChildcareUtility.CanHaulBaby(pawn, baby, out _)
                || (!forced && !ChildcareUtility.WantsSuckle(baby, out _))
                || !pawn.CanReserveAndReach(baby, PathEndMode.Touch, maxDanger, 1, -1, null, forced)) return null;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.AllowsAutoWithdraw
                || !TryFindFood(pool, pawn, baby, true, maxDanger, out ISMTerminal term, out Thing food, out int take)) return null;
            return MakeJob(SMJobDefOf.SM_BottleFeedBabyFromPool, term, baby, food, take);
        }

        public static Job PlanAutofeed(Pawn pawn)
        {
            if (!SMFeatureGate.Biotech || SMJobDefOf.SM_BottleFeedBabyFromPool == null
                || !IsPlayerWorker(pawn) || pawn.Drafted || pawn.inventory == null || !pawn.CanReserve(pawn)) return null;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.AllowsAutoWithdraw) return null;

            foreach (Pawn baby in pawn.Map.mapPawns.FreeHumanlikesSpawnedOfFaction(Faction.OfPlayer))
            {
                if (!baby.DevelopmentalStage.Baby() || baby.mindState == null
                    || baby.mindState.AutofeedSetting(pawn) != AutofeedMode.Urgent) continue;
                Job job = PlanBottleFeed(pawn, baby, false);
                if (job != null) return job;
            }
            return null;
        }

        public static Job MakeJob(JobDef def, ISMTerminal terminal, Thing recipient, Thing stack, int count)
        {
            Job job = JobMaker.MakeJob(def, terminal?.AsBuilding, recipient, stack);
            job.count = count;
            return job;
        }
    }

    [HarmonyPatch(typeof(WorkGiver_FixBrokenDownBuilding), "HasJobOnThing")]
    internal static class Patch_HasFixFromPool
    {
        private static void Postfix(Pawn pawn, Thing t, bool forced, ref bool __result)
        {
            if (__result || SMJobDefOf.SM_FixBrokenDownFromPool == null) return;
            try
            {
                if (SMFixAndFeedPlanner.TryPlanFixFromPool(pawn, t, forced, out _, out _)) { JobFailReason.Clear(); __result = true; }
            }
            catch (Exception ex) { Bootstrap.ReportError("HasFixFromPool", ex); }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_FixBrokenDownBuilding), "JobOnThing")]
    internal static class Patch_FixFromPool
    {
        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            // Vanilla constructs a repair job even when its component search returns null.
            if (__result != null && (__result.def != JobDefOf.FixBrokenDownBuilding || __result.targetB.IsValid)) return;
            __result = null;
            if (SMJobDefOf.SM_FixBrokenDownFromPool == null) return;
            try
            {
                if (SMFixAndFeedPlanner.TryPlanFixFromPool(pawn, t, forced, out ISMTerminal term, out Thing stack))
                {
                    JobFailReason.Clear();
                    __result = SMFixAndFeedPlanner.MakeJob(SMJobDefOf.SM_FixBrokenDownFromPool, term, t, stack, 1);
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("FixFromPool", ex); }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_FeedPatient), "HasJobOnThing")]
    internal static class Patch_HasFeedPatientFromPool
    {
        private static void Postfix(WorkGiver_FeedPatient __instance, Pawn pawn, Thing t, bool forced, ref bool __result)
        {
            if (__result || SMJobDefOf.SM_FeedPatientFromPool == null) return;
            try
            {
                if (SMFixAndFeedPlanner.TryPlanFeedPatientFromPool(__instance, pawn, t, forced, out _, out _, out _)) { JobFailReason.Clear(); __result = true; }
            }
            catch (Exception ex) { Bootstrap.ReportError("HasFeedPatientFromPool", ex); }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_FeedPatient), "JobOnThing")]
    internal static class Patch_FeedPatientFromPool
    {
        private static void Postfix(WorkGiver_FeedPatient __instance, Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result != null || SMJobDefOf.SM_FeedPatientFromPool == null) return;
            try
            {
                if (SMFixAndFeedPlanner.TryPlanFeedPatientFromPool(__instance, pawn, t, forced, out ISMTerminal term, out Thing stack, out int count))
                {
                    JobFailReason.Clear();
                    __result = SMFixAndFeedPlanner.MakeJob(SMJobDefOf.SM_FeedPatientFromPool, term, t, stack, count);
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("FeedPatientFromPool", ex); }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_FeedPatient), "JobInfo")]
    internal static class Patch_FeedPatientFromPoolJobInfo
    {
        private static bool Prefix(Job job, ref string __result)
        {
            if (job.def != SMJobDefOf.SM_FeedPatientFromPool) return true;
            // The vanilla job stores food in A; the pool job stores it in C.
            Thing food = job.targetC.Thing;
            Pawn patient = job.targetB.Thing as Pawn;
            __result = food != null && !food.Destroyed && patient != null
                && FoodUtility.MoodFromIngesting(patient, food, food.def) < 0f
                ? "(" + "WarningFoodDisliked".Translate() + ")" : string.Empty;
            return false;
        }
    }

    [HarmonyPatch(typeof(WorkGiver_BottleFeedBaby), "JobOnThing")]
    internal static class Patch_BottleFeedFromPool
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result != null) return;
            try
            {
                if (t is not Pawn baby || ChildcareUtility.CanMomAutoBreastfeedBabyNow(pawn, baby, false, out _)) return;
                if (!forced)
                    foreach (Pawn mother in ChildcareUtility.CanBreastfeedMothers(baby))
                        if (ChildcareUtility.CanMomAutoBreastfeedBabyNow(mother, baby, false, out _)) return;
                Job babyJob = SMFixAndFeedPlanner.PlanBottleFeed(pawn, baby, forced);
                if (babyJob != null) { JobFailReason.Clear(); __result = babyJob; }
            }
            catch (Exception ex) { Bootstrap.ReportError("BottleFeedFromPool", ex); }
        }
    }

    [HarmonyPatch(typeof(JobGiver_Autofeed), "TryGiveJob")]
    internal static class Patch_AutofeedFromPool
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Pawn pawn, ref Job __result)
        {
            if (__result != null) return;
            try { __result = SMFixAndFeedPlanner.PlanAutofeed(pawn); }
            catch (Exception ex) { Bootstrap.ReportError("AutofeedFromPool", ex); }
        }
    }
}
