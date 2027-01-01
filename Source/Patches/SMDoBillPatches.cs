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
                bool directSkipWalk = !IsFortifiedAutonomousTable(billGiver)
                    && SMDirectLinkLogic.ShouldSkipTerminalWalkForBill(hasDirectChip, directSetting);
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
                    // first redistribute shortfall across other matching stacks respecting partial caps,
                    // then fall back to retrying without exceeded stacks if mixed defs are needed.
                    if (!TryRedistributeCappedChosen(chosen, combined, partialCaps, bill))
                    {
                        combined.RemoveAll(t => exceeded.Contains(t));
                        chosen.Clear();
                        __result = combined.Count > 0 && selectIngredientsDel(combined, bill, chosen, root, billGiver is Pawn, missingIngredients)
                            && (CheckPartialCaps(chosen, partialCaps, out _) || TryRedistributeCappedChosen(chosen, combined, partialCaps, bill));
                        if (!__result) chosen.Clear();
                    }
                }
                if (__result)
                {
                    missingIngredients?.Clear();
                    JobFailReason.Clear();
                }
            }
            catch (Exception ex)
            {
                chosen?.Clear();
                __result = false;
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

        internal static bool TryRedistributeCappedChosen(
            List<ThingCount> chosen, List<Thing> combined, Dictionary<Thing, int> caps, Bill bill)
        {
            if (chosen == null || combined == null || caps == null || caps.Count == 0) return false;
            var used = new Dictionary<Thing, int>(chosen.Count + 4);
            var rebuilt = new List<ThingCount>(chosen.Count + 4);
            for (int i = 0; i < chosen.Count; i++)
            {
                Thing t = chosen[i].Thing;
                int want = chosen[i].Count;
                if (t == null || want <= 0) continue;
                int cap = caps.TryGetValue(t, out int c) ? c : t.stackCount;
                used.TryGetValue(t, out int prev);
                int keep = Math.Min(want, Math.Max(0, cap - prev));
                if (keep > 0)
                {
                    rebuilt.Add(new ThingCount(t, keep));
                    used[t] = prev + keep;
                }
                int shortfall = want - keep;
                if (shortfall <= 0) continue;
                for (int j = 0; j < combined.Count && shortfall > 0; j++)
                {
                    Thing alt = combined[j];
                    if (alt == null || alt.Destroyed || alt.def != t.def || alt.Stuff != t.Stuff) continue;
                    if (bill != null && !AllowsBillIngredient(bill, alt)) continue;
                    int altCap = caps.TryGetValue(alt, out int ac) ? ac : alt.stackCount;
                    used.TryGetValue(alt, out int altPrev);
                    int altFree = Math.Max(0, altCap - altPrev);
                    if (altFree <= 0) continue;
                    int take = Math.Min(shortfall, altFree);
                    rebuilt.Add(new ThingCount(alt, take));
                    used[alt] = altPrev + take;
                    shortfall -= take;
                }
                if (shortfall > 0) return false;
            }
            // Coalesce duplicate Thing references before committing so ReserveOutgoing never overwrites an earlier slice.
            var merged = new List<ThingCount>(rebuilt.Count);
            var indexByThing = new Dictionary<Thing, int>(rebuilt.Count);
            for (int i = 0; i < rebuilt.Count; i++)
            {
                Thing t = rebuilt[i].Thing;
                int cnt = rebuilt[i].Count;
                if (t == null || cnt <= 0) continue;
                if (indexByThing.TryGetValue(t, out int idx))
                    merged[idx] = new ThingCount(t, merged[idx].Count + cnt);
                else
                {
                    indexByThing[t] = merged.Count;
                    merged.Add(new ThingCount(t, cnt));
                }
            }
            if (!CheckPartialCaps(merged, caps, out _)) return false;
            chosen.Clear();
            chosen.AddRange(merged);
            return true;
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
