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
    // 2. Workbench DoBill & Surgeries & Mech Gestators
    internal static class SMDoBillPatches
    {
        private delegate bool SelectIngredientsDel(
            List<Thing> available,
            Bill bill,
            List<ThingCount> chosen,
            IntVec3 rootCell,
            bool alreadySorted,
            List<IngredientCount> missing);

        private sealed class BillSearchScope
        {
            public BillSearchScope Previous;
            public Bill Bill;
            public IntVec3 RootCell;
            public List<Thing> Ground;
        }

        [ThreadStatic]
        private static BillSearchScope activeScope;

        private static SelectIngredientsDel selectIngredientsDel;
        private static Func<Thing, IEnumerable<IntVec3>> ingredientPlaceCellsDel;

        public static void Apply(Harmony harmony)
        {
            MethodInfo selectMethod = AccessTools.Method(typeof(WorkGiver_DoBill), "TryFindBestBillIngredientsInSet");
            MethodInfo findBestMethod = AccessTools.Method(typeof(WorkGiver_DoBill), "TryFindBestBillIngredients");
            MethodInfo startJobMethod = AccessTools.Method(typeof(WorkGiver_DoBill), "TryStartNewDoBillJob");
            MethodInfo preToilMethod = AccessTools.Method(typeof(JobDriver_DoBill), "TryMakePreToilReservations");
            MethodInfo placeCellsMethod = AccessTools.Method(typeof(Toils_JobTransforms), "IngredientPlaceCellsInOrder");

            if (selectMethod == null || findBestMethod == null || startJobMethod == null || preToilMethod == null)
            {
                Log.Warning("[StorageMechanism] WorkGiver_DoBill methods not found; workbench integration skipped.");
                return;
            }

            selectIngredientsDel = (SelectIngredientsDel)Delegate.CreateDelegate(typeof(SelectIngredientsDel), selectMethod);
            if (placeCellsMethod != null)
            {
                ingredientPlaceCellsDel = (Func<Thing, IEnumerable<IntVec3>>)Delegate.CreateDelegate(typeof(Func<Thing, IEnumerable<IntVec3>>), placeCellsMethod);
            }

            harmony.Patch(
                findBestMethod,
                prefix: new HarmonyMethod(typeof(SMDoBillPatches), nameof(BeginSearch)),
                postfix: new HarmonyMethod(typeof(SMDoBillPatches), nameof(FallbackToVault)),
                finalizer: new HarmonyMethod(typeof(SMDoBillPatches), nameof(EndSearch)));

            harmony.Patch(
                selectMethod,
                prefix: new HarmonyMethod(typeof(SMDoBillPatches), nameof(RecordGround)));

            harmony.Patch(
                startJobMethod,
                postfix: new HarmonyMethod(typeof(SMDoBillPatches), nameof(ConvertOrPrepareDoBillJob)));

            harmony.Patch(
                preToilMethod,
                prefix: new HarmonyMethod(typeof(SMDoBillPatches), nameof(WirelessDoBillPreToil)));
        }

        private static bool SupportsBill(Bill bill, Pawn pawn, Thing giver)
        {
            if (bill?.recipe?.ingredients == null || bill.recipe.ingredients.Count == 0)
            {
                return false;
            }
            if (pawn == null || !pawn.Spawned || pawn.Faction != Faction.OfPlayer || giver == null || !giver.Spawned || giver.Destroyed || pawn.Map != giver.Map)
            {
                return false;
            }
            if (giver is Pawn patient)
            {
                return !patient.Dead && bill is Bill_Medical && bill.recipe.IsSurgery;
            }
            if (giver.Faction != pawn.Faction)
            {
                return false;
            }
            if (giver is Building_WorkTableAutonomous)
            {
                return giver.def.IsMechGestator && bill is Bill_ProductionMech bm && bm.State == FormingState.Gathering && !bill.recipe.allowMixingIngredients;
            }
            return giver is Building_WorkTable && bill is Bill_Production && !(bill is Bill_Autonomous);
        }

        private static bool AllowsBillIngredient(Bill bill, Thing item)
        {
            if (item == null || item.Destroyed || item.stackCount <= 0 || item is Corpse)
            {
                return false;
            }
            if (bill.recipe.interruptIfIngredientIsRotting && RottableUtility.GetRotStage(item) != RotStage.Fresh)
            {
                return false;
            }
            if (bill is Bill_Medical bm && (item == bm.xenogerm || (bm.uniqueRequiredIngredients != null && bm.uniqueRequiredIngredients.Contains(item))))
            {
                return false;
            }
            if (bill.billStack?.billGiver is Pawn patient && item.def.IsMedicine)
            {
                MedicalCareCategory care = WorkGiver_DoBill.GetMedicalCareCategory(patient);
                if (!care.AllowsMedicine(item.def))
                {
                    return false;
                }
            }
            if (!bill.IsFixedOrAllowedIngredient(item))
            {
                return false;
            }
            for (int i = 0; i < bill.recipe.ingredients.Count; i++)
            {
                IngredientCount ic = bill.recipe.ingredients[i];
                if (ic?.filter != null && ic.filter.Allows(item))
                {
                    return true;
                }
            }
            return false;
        }

        private static void BeginSearch(Bill bill, Pawn pawn, Thing billGiver, out BillSearchScope __state)
        {
            __state = new BillSearchScope { Previous = activeScope };
            activeScope = null;
            if (SupportsBill(bill, pawn, billGiver))
            {
                __state.Bill = bill;
                activeScope = __state;
            }
        }

        private static Exception EndSearch(BillSearchScope __state, Exception __exception)
        {
            if (__state != null)
            {
                activeScope = __state.Previous;
            }
            return __exception;
        }

        private static void RecordGround(Bill bill, List<Thing> availableThings, IntVec3 rootCell)
        {
            if (activeScope != null && activeScope.Bill == bill && availableThings != null)
            {
                activeScope.RootCell = rootCell;
                if (activeScope.Ground == null)
                {
                    activeScope.Ground = new List<Thing>(availableThings.Count);
                }
                for (int i = activeScope.Ground.Count; i < availableThings.Count; i++)
                {
                    activeScope.Ground.Add(availableThings[i]);
                }
            }
        }

        private static void FallbackToVault(
            Bill bill,
            Pawn pawn,
            Thing billGiver,
            List<ThingCount> chosen,
            List<IngredientCount> missingIngredients,
            BillSearchScope __state,
            ref bool __result)
        {
            if (__result || __state == null || __state.Bill != bill || selectIngredientsDel == null)
            {
                return;
            }
            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(billGiver.Map);
                if (pool == null || !pool.AllowsAutoWithdraw || pool.FindNearestTerminal(pawn) == null)
                {
                    return;
                }

                List<Thing> vaultCandidates = new List<Thing>(32);
                foreach (KeyValuePair<ThingDef, List<Thing>> kv in pool.GetIndexedStacks())
                {
                    if (!bill.IsFixedOrAllowedIngredient(kv.Key))
                    {
                        continue;
                    }
                    List<Thing> bucket = kv.Value;
                    for (int i = 0; i < bucket.Count; i++)
                    {
                        Thing s = bucket[i];
                        // Require unreserved full stack visibility so vanilla TryFindBestBillIngredientsInSet reads accurate stackCount.
                        if (pool.IsStackUsable(s, pawn)
                            && pool.AvailableToWithdraw(s, null) == s.stackCount
                            && AllowsBillIngredient(bill, s))
                        {
                            vaultCandidates.Add(s);
                        }
                    }
                }
                if (vaultCandidates.Count == 0)
                {
                    return;
                }

                activeScope = null;
                List<Thing> combined = new List<Thing>((__state.Ground?.Count ?? 0) + vaultCandidates.Count);
                if (__state.Ground != null)
                {
                    for (int i = 0; i < __state.Ground.Count; i++)
                    {
                        Thing g = __state.Ground[i];
                        if (g != null && !combined.Contains(g))
                        {
                            combined.Add(g);
                        }
                    }
                }
                if (billGiver is Building_MechGestator gestator && gestator.innerContainer != null)
                {
                    foreach (Thing inner in gestator.innerContainer)
                    {
                        if (inner != null && !combined.Contains(inner))
                        {
                            combined.Add(inner);
                        }
                    }
                }
                for (int i = 0; i < vaultCandidates.Count; i++)
                {
                    combined.Add(vaultCandidates[i]);
                }

                if (billGiver is Pawn)
                {
                    combined.Sort((a, b) =>
                    {
                        int medCmp = b.def.IsMedicine.CompareTo(a.def.IsMedicine);
                        if (medCmp != 0) return medCmp;
                        float pa = a.def.IsMedicine ? a.GetStatValue(StatDefOf.MedicalPotency) : 0f;
                        float pb = b.def.IsMedicine ? b.GetStatValue(StatDefOf.MedicalPotency) : 0f;
                        return pb.CompareTo(pa);
                    });
                }

                chosen.Clear();
                __result = selectIngredientsDel(
                    combined,
                    bill,
                    chosen,
                    __state.RootCell.IsValid ? __state.RootCell : billGiver.Position,
                    billGiver is Pawn,
                    missingIngredients);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("DoBillFallback", ex);
            }
        }

        public static bool IsVaultStoredThing(Thing t)
        {
            return t != null && !t.Spawned && t.holdingOwner?.Owner is Building_SMStorageUnit;
        }

        private static void ConvertOrPrepareDoBillJob(Pawn pawn, Bill bill, IBillGiver giver, ref Job __result)
        {
            if (__result == null || __result.def != JobDefOf.DoBill || __result.targetQueueB == null || __result.countQueue == null)
            {
                return;
            }
            bool hasVaultItem = false;
            for (int i = 0; i < __result.targetQueueB.Count; i++)
            {
                if (IsVaultStoredThing(__result.targetQueueB[i].Thing))
                {
                    hasVaultItem = true;
                    break;
                }
            }
            if (!hasVaultItem)
            {
                return;
            }

            // Default mode: colonist walks to nearest Terminal to pick up ingredients first!
            if (StorageMechanismMod.Settings == null || !StorageMechanismMod.Settings.directWorkbenchSupply)
            {
                if (SMJobDefOf.SM_FetchDoBillIngredients == null)
                {
                    __result = null;
                    return;
                }
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                Thing giverThing = giver as Thing;
                ISMTerminal term = pool != null && pool.AllowsAutoWithdraw ? pool.FindNearestTerminal(pawn, giverThing?.Position) : null;
                if (term == null || term.AsBuilding == null || giverThing == null)
                {
                    __result = null;
                    return;
                }

                Job fetchJob = JobMaker.MakeJob(SMJobDefOf.SM_FetchDoBillIngredients, giverThing, term.AsBuilding);
                fetchJob.bill = bill;
                fetchJob.haulMode = __result.haulMode;
                fetchJob.targetQueueB = new List<LocalTargetInfo>(__result.targetQueueB);
                fetchJob.countQueue = new List<int>(__result.countQueue);
                __result = fetchJob;
            }
        }

        // Optional setting: wireless direct workbench supply (when directWorkbenchSupply == true).
        private static bool WirelessDoBillPreToil(JobDriver_DoBill __instance, bool errorOnFailed, ref bool __result)
        {
            Job job = __instance?.job;
            Pawn pawn = __instance?.pawn;
            if (job == null || pawn == null || job.targetQueueB == null || job.countQueue == null)
            {
                return true;
            }
            bool hasVaultItem = false;
            for (int i = 0; i < job.targetQueueB.Count; i++)
            {
                if (IsVaultStoredThing(job.targetQueueB[i].Thing))
                {
                    hasVaultItem = true;
                    break;
                }
            }
            if (!hasVaultItem)
            {
                return true;
            }

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            Thing giver = job.targetA.Thing;
            if (pool == null || !pool.AllowsAutoWithdraw || giver == null || !pool.HasAnyActiveTerminal)
            {
                __result = false;
                return false;
            }

            IntVec3 placeCell = giver.InteractionCell.InBounds(pawn.Map) ? giver.InteractionCell : giver.Position;
            if (ingredientPlaceCellsDel != null)
            {
                foreach (IntVec3 c in ingredientPlaceCellsDel(giver))
                {
                    if (c.InBounds(pawn.Map))
                    {
                        placeCell = c;
                        break;
                    }
                }
            }

            List<Thing> spawnedThisBatch = new List<Thing>(job.targetQueueB.Count);
            for (int i = 0; i < job.targetQueueB.Count; i++)
            {
                Thing t = job.targetQueueB[i].Thing;
                if (!IsVaultStoredThing(t))
                {
                    continue;
                }
                int count = i < job.countQueue.Count ? job.countQueue[i] : t.stackCount;
                if (!pool.TryWithdrawToGround(t, count, placeCell, out Thing dropped) || dropped == null)
                {
                    for (int r = 0; r < spawnedThisBatch.Count; r++)
                    {
                        if (spawnedThisBatch[r] != null && spawnedThisBatch[r].Spawned)
                        {
                            pool.TryStoreSpawned(spawnedThisBatch[r]);
                        }
                    }
                    __result = false;
                    return false;
                }
                spawnedThisBatch.Add(dropped);
                job.targetQueueB[i] = dropped;
            }
            return true;
        }
    }
}
