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
    internal static partial class SMDoBillPatches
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
            public IntVec3 RootCell = IntVec3.Invalid;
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
                prefix: new HarmonyMethod(typeof(SMDoBillPatches), nameof(WirelessDoBillPreToil)),
                postfix: new HarmonyMethod(typeof(SMDoBillPatches), nameof(WirelessDoBillPreToilPost)));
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
                return bill is Bill_Autonomous ba && ba.State == FormingState.Gathering;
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
                // Vanilla sorts the candidate list between passes.
                if (activeScope.Ground == null) activeScope.Ground = new List<Thing>(availableThings.Count);
                activeScope.Ground.Clear();
                activeScope.Ground.AddRange(availableThings);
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
                bool directSetting = StorageMechanismMod.Settings != null && StorageMechanismMod.Settings.directWorkbenchSupply;
                bool hasDirectChip = SMDirectLinkHelper.HasActiveDirectLinkChip(pawn);
                if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0)
                {
                    return;
                }
                bool directSkipWalk = SMDirectLinkLogic.ShouldSkipTerminalWalkForBill(hasDirectChip, directSetting);
                Danger maxDanger = FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : Danger.Some;
                if (directSkipWalk)
                {
                    if (!hasDirectChip && !pool.HasAnyActiveTerminal) return;
                }
                else if (pool.FindBillTerminal(pawn, billGiver.Position, bill.ingredientSearchRadius, maxDanger) == null)
                {
                    return;
                }

                List<Thing> vaultCandidates = new List<Thing>(32);
                Dictionary<Thing, int> partialCaps = null;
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
                        if (!pool.IsStackUsable(s, pawn)) continue;
                        int avail = pool.AvailableToWithdraw(s, null);
                        if (avail > 0 && AllowsBillIngredient(bill, s))
                        {
                            vaultCandidates.Add(s);
                            if (avail < s.stackCount)
                            {
                                if (partialCaps == null) partialCaps = new Dictionary<Thing, int>(4);
                                partialCaps[s] = avail;
                            }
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
                if (billGiver is Building_WorkTableAutonomous autoTable && autoTable.innerContainer != null)
                {
                    foreach (Thing inner in autoTable.innerContainer)
                    {
                        if (inner != null && !combined.Contains(inner))
                        {
                            combined.Add(inner);
                        }
                    }
                }
                else if (TryGetFortifiedAutonomousContainer(billGiver, out ThingOwner fffContainer))
                {
                    foreach (Thing inner in fffContainer)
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
                IntVec3 root = __state.RootCell.IsValid ? __state.RootCell : billGiver.Position;
                __result = selectIngredientsDel(combined, bill, chosen, root, billGiver is Pawn, missingIngredients);
                if (__result && partialCaps != null && !CheckPartialCaps(chosen, partialCaps, out HashSet<Thing> exceeded))
                {
                    // Vanilla requested more than AvailableToWithdraw from a capped stack (e.g. Silver reserve);
                    // retry once without exceeded stacks so reserved amounts are never violated.
                    combined.RemoveAll(t => exceeded.Contains(t));
                    chosen.Clear();
                    __result = combined.Count > 0 && selectIngredientsDel(combined, bill, chosen, root, billGiver is Pawn, missingIngredients)
                        && CheckPartialCaps(chosen, partialCaps, out _);
                    if (!__result) chosen.Clear();
                }
                if (__result)
                {
                    missingIngredients?.Clear();
                    JobFailReason.Clear();
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("DoBillFallback", ex);
            }
        }

        internal static bool CheckPartialCaps(List<ThingCount> chosen, Dictionary<Thing, int> caps, out HashSet<Thing> exceeded)
        {
            exceeded = null;
            if (chosen == null || caps == null || caps.Count == 0) return true;
            Dictionary<Thing, int> requested = null;
            for (int i = 0; i < chosen.Count; i++)
            {
                Thing t = chosen[i].Thing;
                if (t == null || !caps.ContainsKey(t)) continue;
                if (requested == null) requested = new Dictionary<Thing, int>(4);
                requested.TryGetValue(t, out int prev);
                requested[t] = prev + chosen[i].Count;
            }
            if (requested == null) return true;
            foreach (KeyValuePair<Thing, int> kv in requested)
            {
                if (kv.Value > caps[kv.Key])
                {
                    if (exceeded == null) exceeded = new HashSet<Thing>();
                    exceeded.Add(kv.Key);
                }
            }
            return exceeded == null;
        }

        public static bool IsVaultStoredThing(Thing t)
        {
            return t != null && !t.Spawned && t.holdingOwner?.Owner is Building_SMStorageUnit;
        }

        internal static bool IsFortifiedAutonomousTable(Thing t)
        {
            if (t == null) return false;
            Type tp = t.GetType();
            while (tp != null)
            {
                if (string.Equals(tp.FullName, "Fortified.Building_WorkTableAutonomous", StringComparison.Ordinal))
                    return true;
                tp = tp.BaseType;
            }
            return false;
        }

        private static bool TryGetFortifiedAutonomousContainer(Thing t, out ThingOwner container)
        {
            container = null;
            if (!IsFortifiedAutonomousTable(t)) return false;
            try
            {
                FieldInfo f = AccessTools.Field(t.GetType(), "innerContainer");
                container = f?.GetValue(t) as ThingOwner;
                return container != null && container.Count > 0;
            }
            catch { return false; }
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

            if (bill is Bill_Medical medicalBill && IsVaultStoredThing(medicalBill.xenogerm))
            {
                MapComponent_StoragePool xgPool = MapComponent_StoragePool.Get(pawn?.Map);
                if (xgPool == null || !xgPool.AllowsAutoWithdraw ||
                    !(medicalBill.xenogerm.holdingOwner?.Owner is Building_SMStorageUnit xgUnit) ||
                    !xgUnit.IsActive || xgUnit.Map != pawn.Map ||
                    !xgPool.IsStackUsable(medicalBill.xenogerm, pawn) ||
                    xgPool.AvailableToWithdraw(medicalBill.xenogerm, null) < 1)
                {
                    __result = null;
                    return;
                }
            }

            // Default mode: colonist walks to nearest Terminal to pick up ingredients first!
            // Stage IV SM_DirectLinkChip (or directWorkbenchSupply setting) skips terminal walk and
            // atomically locks & withdraws all bill ingredients at DoBill job start.
            // Fortified.Building_WorkTableAutonomous uses JobDriver_DoAutonomousBill (not JobDriver_DoBill),
            // so always route it through SM_FetchDoBillIngredients to hand off FFF_DoAutonomousBill cleanly.
            bool directSetting = StorageMechanismMod.Settings != null && StorageMechanismMod.Settings.directWorkbenchSupply;
            bool hasDirectChip = SMDirectLinkHelper.HasActiveDirectLinkChip(pawn);
            bool isFortifiedAuto = IsFortifiedAutonomousTable(giver as Thing);
            if (isFortifiedAuto || !SMDirectLinkLogic.ShouldSkipTerminalWalkForBill(hasDirectChip, directSetting))
            {
                if (SMJobDefOf.SM_FetchDoBillIngredients == null)
                {
                    __result = null;
                    return;
                }
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                Thing giverThing = giver as Thing;
                Danger maxDanger = FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : Danger.Some;
                ISMTerminal term = pool != null && pool.AllowsAutoWithdraw && giverThing != null && bill != null
                    ? pool.FindBillTerminal(pawn, giverThing.Position, bill.ingredientSearchRadius, maxDanger) : null;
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
    }
}
