using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Shared eligibility & withdrawal re-validation for chemical dependency, addiction,
    // scheduled drug policy, hemogen self-consumption, and joy drugs/snacks.
    internal static class SMDrugAndJoyEligibility
    {
        internal static bool IsEligibleSelfCarePawn(Pawn pawn)
            => pawn != null && pawn.Faction == Faction.OfPlayer && pawn.Spawned && pawn.Map != null &&
               !pawn.Drafted && !pawn.Downed && !pawn.InMentalState && pawn.inventory != null;

        internal static int DrugDesireDegree(Pawn pawn)
            => pawn?.story?.traits != null ? pawn.story.traits.DegreeOfTrait(TraitDefOf.DrugDesire) : 0;

        internal static bool IsAllowedForJoyDef(Pawn pawn, ThingDef def, bool requireDrugCategory)
        {
            if (pawn == null || def == null || !def.IsIngestible || def.ingestible == null ||
                def.ingestible.joyKind == null || def.ingestible.joy <= 0f)
                return false;
            if (pawn.needs?.joy == null || pawn.needs.joy.tolerances.BoredOf(def.ingestible.joyKind))
                return false;
            if (requireDrugCategory && def.ingestible.drugCategory == DrugCategory.None)
                return false;
            if (def.IsDrug)
            {
                int desire = DrugDesireDegree(pawn);
                if (desire < 0 || (def.IsNonMedicalDrug && !pawn.CanTakeDrug(def))) return false;
                DrugPolicy policy = pawn.drugs?.CurrentPolicy;
                if (policy == null || (!(desire > 0) && !policy[def].allowedForJoy))
                    return false;
            }
            return true;
        }

        internal static bool IsValidJoyStack(Pawn pawn, Thing stack)
        {
            if (stack == null || stack.Destroyed || stack is Corpse || !stack.IngestibleNow) return false;
            if (RottableUtility.GetRotStage(stack) != RotStage.Fresh) return false;
            return pawn.WillEat(stack);
        }

        internal static bool CanTakeScheduledDrugNow(Pawn pawn, ThingDef def)
            => def != null && def.IsDrug && pawn?.drugs?.CurrentPolicy != null &&
               (!def.IsNonMedicalDrug || (DrugDesireDegree(pawn) >= 0 && pawn.CanTakeDrug(def))) &&
               pawn.drugs.ShouldTryToTakeScheduledNow(def) &&
               SMChipWorkCoordinator.IsDrugWithdrawalSafeForChip(pawn, def);

        internal static bool CanWithdrawAndIngestNow(Pawn pawn, Thing stack)
        {
            if (!IsEligibleSelfCarePawn(pawn) || stack == null || stack.Destroyed || stack is Corpse || !stack.IngestibleNow)
                return false;
            ThingDef def = stack.def;
            if (def == null) return false;
            if (def == ThingDefOf.HemogenPack)
            {
                Gene_Hemogen gene = pawn.genes?.GetFirstGeneOfType<Gene_Hemogen>();
                return gene != null && gene.hemogenPacksAllowed && gene.ShouldConsumeHemogenNow();
            }
            if (def.IsDrug)
            {
                bool teetotalerBlocked = def.IsNonMedicalDrug && (DrugDesireDegree(pawn) < 0 || !pawn.CanTakeDrug(def));
                DrugPolicy policy = pawn.drugs?.CurrentPolicy;
                if (CanTakeScheduledDrugNow(pawn, def)) return true;

                // Vanilla JobGiver_SatifyChemicalDependency & JobGiver_SatisfyChemicalNeed intentionally check
                // allowedForAddiction rather than Teetotaler so dependent/addicted pawns do not starve/die when permitted.
                CompDrug comp = stack.TryGetComp<CompDrug>();
                ChemicalDef chem = comp?.Props?.chemical;
                if (chem != null)
                {
                    if (SMFeatureGate.Biotech && pawn.health?.hediffSet != null)
                    {
                        List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
                        for (int i = 0; i < hediffs.Count; i++)
                        {
                            if (hediffs[i] is Hediff_ChemicalDependency dep && dep.ShouldSatify && dep.chemical == chem &&
                                (policy == null || policy[def].allowedForAddiction))
                                return true;
                        }
                    }
                    if (pawn.needs?.AllNeeds != null)
                    {
                        bool ignorePolicyByTrait = DrugDesireDegree(pawn) > 0;
                        List<Need> allNeeds = pawn.needs.AllNeeds;
                        for (int i = 0; i < allNeeds.Count; i++)
                        {
                            if (allNeeds[i] is Need_Chemical nc && nc.CurCategory <= DrugDesireCategory.Desire &&
                                nc.AddictionHediff != null && chem.addictionHediff == nc.AddictionHediff.def &&
                                (ignorePolicyByTrait || (policy != null && policy[def].allowedForAddiction)))
                                return SMChipWorkCoordinator.IsDrugWithdrawalSafeForChip(pawn, def);
                        }
                    }
                }
                if (teetotalerBlocked) return false;
                return pawn.needs?.joy != null &&
                    SMChipWorkCoordinator.IsJoyDrugStillNeeded(pawn.needs.joy.CurLevelPercentage) &&
                    SMChipWorkCoordinator.IsDrugWithdrawalSafeForChip(pawn, def) &&
                    IsAllowedForJoyDef(pawn, def, requireDrugCategory: true) && IsValidJoyStack(pawn, stack);
            }
            return pawn.needs?.joy != null &&
                SMChipWorkCoordinator.IsJoyDrugStillNeeded(pawn.needs.joy.CurLevelPercentage) &&
                IsAllowedForJoyDef(pawn, def, requireDrugCategory: false) && IsValidJoyStack(pawn, stack);
        }
    }

    [HarmonyPatch(typeof(JobGiver_SatifyChemicalDependency), "TryGiveJob")]
    internal static class Patch_ChemicalDependencyFromPool
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Pawn pawn, ref Job __result)
        {
            if (__result != null || !SMDrugAndJoyEligibility.IsEligibleSelfCarePawn(pawn) ||
                SMJobDefOf.SM_TakeDrugFromPool == null || pawn.health?.hediffSet == null) return;
            try
            {
                List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
                List<Hediff_ChemicalDependency> deps = null;
                for (int i = 0; i < hediffs.Count; i++)
                {
                    if (hediffs[i] is Hediff_ChemicalDependency dep && dep.ShouldSatify && dep.chemical != null)
                    {
                        if (deps == null) deps = new List<Hediff_ChemicalDependency>(2);
                        deps.Add(dep);
                    }
                }
                if (deps == null) return;
                if (deps.Count > 1) deps.Sort((a, b) => b.Severity.CompareTo(a.Severity));

                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw) return;
                DrugPolicy policy = pawn.drugs?.CurrentPolicy;

                for (int d = 0; d < deps.Count; d++)
                {
                    ChemicalDef chem = deps[d].chemical;
                    if (pool.TryFindBestStack(
                        pawn,
                        def => def.IsDrug && (policy == null || policy[def].allowedForAddiction),
                        stack =>
                        {
                            if (!stack.IngestibleNow) return float.NegativeInfinity;
                            CompDrug comp = stack.TryGetComp<CompDrug>();
                            return comp?.Props?.chemical == chem ? 1f : float.NegativeInfinity;
                        },
                        out ISMTerminal term, out Thing drugStack, out int avail) && avail >= 1)
                    {
                        Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeDrugFromPool, term.AsBuilding, LocalTargetInfo.Invalid, drugStack);
                        job.count = 1;
                        __result = job;
                        return;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("ChemicalDependencyFromPool", ex); }
        }
    }

    [HarmonyPatch(typeof(JobGiver_SatisfyChemicalNeed), "TryGiveJob")]
    internal static class Patch_ChemicalNeedFromPool
    {
        private static void Postfix(Pawn pawn, ref Job __result)
        {
            if (__result != null || !SMDrugAndJoyEligibility.IsEligibleSelfCarePawn(pawn) ||
                SMJobDefOf.SM_TakeDrugFromPool == null || pawn.needs?.AllNeeds == null) return;
            try
            {
                List<Need> allNeeds = pawn.needs.AllNeeds;
                List<Need_Chemical> needs = null;
                for (int i = 0; i < allNeeds.Count; i++)
                {
                    if (allNeeds[i] is Need_Chemical nc && nc.CurCategory <= DrugDesireCategory.Desire && nc.AddictionHediff != null)
                    {
                        if (needs == null) needs = new List<Need_Chemical>(2);
                        needs.Add(nc);
                    }
                }
                if (needs == null) return;
                if (needs.Count > 1) needs.Sort((a, b) => a.CurLevel.CompareTo(b.CurLevel));

                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw) return;
                DrugPolicy policy = pawn.drugs?.CurrentPolicy;
                bool ignorePolicyByTrait = SMDrugAndJoyEligibility.DrugDesireDegree(pawn) > 0;

                for (int n = 0; n < needs.Count; n++)
                {
                    HediffDef addictionDef = needs[n].AddictionHediff.def;
                    if (pool.TryFindBestStack(
                        pawn,
                        def => def.IsDrug && (ignorePolicyByTrait || (policy != null && policy[def].allowedForAddiction)),
                        stack =>
                        {
                            if (!stack.IngestibleNow) return float.NegativeInfinity;
                            CompDrug comp = stack.TryGetComp<CompDrug>();
                            return comp?.Props?.chemical?.addictionHediff == addictionDef ? 1f : float.NegativeInfinity;
                        },
                        out ISMTerminal term, out Thing drugStack, out int avail) && avail >= 1)
                    {
                        Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeDrugFromPool, term.AsBuilding, LocalTargetInfo.Invalid, drugStack);
                        job.count = 1;
                        __result = job;
                        return;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("ChemicalNeedFromPool", ex); }
        }
    }

    [HarmonyPatch(typeof(JoyGiver_Ingest), nameof(JoyGiver_Ingest.TryGiveJob))]
    internal static class Patch_JoyIngestFromPool
    {
        private static void Postfix(JoyGiver_Ingest __instance, Pawn pawn, ref Job __result)
        {
            if (__result != null || __instance == null || !SMDrugAndJoyEligibility.IsEligibleSelfCarePawn(pawn) ||
                SMJobDefOf.SM_TakeDrugFromPool == null || pawn.needs?.joy == null) return;
            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw) return;

                if (__instance is JoyGiver_TakeDrug)
                {
                    DrugPolicy policy = pawn.drugs?.CurrentPolicy;
                    if (policy == null) return;
                    List<ThingDef> candidates = null;
                    for (int i = 0; i < policy.Count; i++)
                    {
                        ThingDef drug = policy[i]?.drug;
                        if (drug == null || pool.GetTotalCount(drug) <= 0) continue;
                        if (!SMDrugAndJoyEligibility.IsAllowedForJoyDef(pawn, drug, requireDrugCategory: true)) continue;
                        if (candidates == null) candidates = new List<ThingDef>(4);
                        candidates.Add(drug);
                    }
                    if (candidates == null) return;
                    candidates.Shuffle();
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        if (pool.TryFindBestStack(
                            pawn,
                            def => def == candidates[i],
                            stack => SMDrugAndJoyEligibility.IsValidJoyStack(pawn, stack) ? 1f : float.NegativeInfinity,
                            out ISMTerminal term, out Thing drugStack, out int avail) && avail >= 1)
                        {
                            Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeDrugFromPool, term.AsBuilding, LocalTargetInfo.Invalid, drugStack);
                            job.count = 1;
                            __result = job;
                            return;
                        }
                    }
                    return;
                }

                List<ThingDef> allowedDefs = __instance.def?.thingDefs;
                if (allowedDefs == null || allowedDefs.Count == 0) return;
                if (pool.TryFindBestStack(
                    pawn,
                    def => allowedDefs.Contains(def) &&
                           SMDrugAndJoyEligibility.IsAllowedForJoyDef(pawn, def, requireDrugCategory: def.IsDrug),
                    stack => SMDrugAndJoyEligibility.IsValidJoyStack(pawn, stack) ? stack.def.ingestible.joy : float.NegativeInfinity,
                    out ISMTerminal joyTerm, out Thing joyStack, out int joyAvail) && joyAvail >= 1)
                {
                    int maxAtOnce = joyStack.def.ingestible.maxNumToIngestAtOnce > 0
                        ? joyStack.def.ingestible.maxNumToIngestAtOnce : 1;
                    int take = Math.Min(joyAvail, Math.Max(1, Math.Min(maxAtOnce, joyStack.def.stackLimit)));
                    Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeDrugFromPool, joyTerm.AsBuilding, LocalTargetInfo.Invalid, joyStack);
                    job.count = take;
                    __result = job;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("JoyIngestFromPool", ex); }
        }
    }
}
