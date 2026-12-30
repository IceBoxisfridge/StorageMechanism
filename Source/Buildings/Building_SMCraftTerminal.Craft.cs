using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed partial class Building_SMCraftTerminal
    {
        private void ValidateLoadedState(MapComponent_StoragePool pool)
        {
            if (pendingCleanupAfterCommit) TryCleanupCommittedIngredients();
            if (activeRecipe == null)
            {
                if (heldIngredients.Count > 0 && !pendingCleanupAfterCommit) RefundHeldIngredients(Map, Position);
                return;
            }
            bool requiresIngredients = activeRecipe.ingredients != null && activeRecipe.ingredients.Count > 0;
            int actualUnits = 0;
            for (int i = 0; i < heldIngredients.Count; i++)
            {
                Thing t = heldIngredients[i];
                if (t != null && !t.Destroyed && t.stackCount > 0) actualUnits += t.stackCount;
            }
            if ((requiresIngredients && actualUnits == 0) || (expectedIngredientUnits > 0 && actualUnits < expectedIngredientUnits))
            {
                RefundHeldIngredients(Map, Position);
                SetStatus("SM_CraftStatusIdle");
            }
        }

        private void TryStartNextBill(MapComponent_StoragePool pool, Building_WorkTable bench)
        {
            // Never start a new bill while residual ingredients, pending cleanup, or undelivered products remain.
            if (heldIngredients.Count > 0 || pendingProducts.Count > 0 || pendingCleanupAfterCommit) return;
            if (bench.BillStack == null || bench.BillStack.Count == 0)
            {
                SetStatus("SM_CraftStatusNoBills");
                return;
            }

            int skill = GetCombinedEffectiveSkill(pool, out Building_SMCraftServer srv);
            QualityCategory maxQuality = GetMaxProducibleQuality(srv);
            string fallbackReason = "SM_CraftStatusNoBills";
            string fallbackArg = string.Empty;

            for (int i = 0; i < bench.BillStack.Count; i++)
            {
                if (!(bench.BillStack[i] is Bill_Production bp) || bp.deleted || bp.suspended || !bp.ShouldDoNow())
                    continue;
                if (!SMCraftTerminalLogic.IsBillSupported(bp, skill, maxQuality, out string rejectKey, bench))
                {
                    if (fallbackReason == "SM_CraftStatusNoBills")
                    {
                        fallbackReason = rejectKey;
                        fallbackArg = bp.recipe?.LabelCap ?? string.Empty;
                    }
                    continue;
                }
                if (TryPlanAndCommitIngredients(pool, bp, out ThingDef domStuff, out int committedUnits))
                {
                    activeBillUid = bp.GetUniqueLoadID();
                    activeRecipe = bp.recipe;
                    dominantStuffDef = domStuff;
                    expectedIngredientUnits = committedUnits;
                    workTotal = Math.Max(60f, bp.recipe.WorkAmountForStuff(domStuff));
                    workRemaining = workTotal;
                    SetStatus("SM_CraftStatusWorking", activeRecipe.LabelCap);
                    UpdatePowerDraw(true);
                    return;
                }
                fallbackReason = "SM_CraftStatusMissingMats";
                fallbackArg = bp.recipe.LabelCap;
            }

            SetStatus(fallbackReason, fallbackArg);
        }

        private bool TryPlanAndCommitIngredients(MapComponent_StoragePool pool, Bill_Production bill, out ThingDef domStuff, out int committedUnits)
        {
            domStuff = null;
            committedUnits = 0;
            if (heldIngredients.Count > 0) return false;
            List<IngredientCount> required = bill.recipe.ingredients;
            if (required == null || required.Count == 0) return true;

            var planned = new List<PlannedTake>(8);
            var allocated = new Dictionary<Thing, int>(8);
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();

            for (int i = 0; i < required.Count; i++)
            {
                IngredientCount ing = required[i];
                if (ing == null || ing.GetBaseCount() <= 0f) continue;
                bool isStuffSlot = bill.recipe.productHasIngredientStuff && i == 0;
                if (!PlanSingleIngredientSlot(pool, indexed, bill, ing, isStuffSlot, allocated, planned))
                    return false;
            }

            ThingDef bestStuff = null;
            int bestStuffCount = -1;
            int totalMoved = 0;
            bool ok = true;
            try
            {
                for (int i = 0; i < planned.Count; i++)
                {
                    PlannedTake p = planned[i];
                    int moved = pool.TryWithdrawToContainer(this, p.Stack, p.Count, heldIngredients, out _);
                    if (moved < p.Count) { ok = false; break; }
                    totalMoved += moved;
                    if (p.IsStuffCandidate && p.Stack.def != null && p.Stack.def.IsStuff && moved > bestStuffCount)
                    {
                        bestStuffCount = moved;
                        bestStuff = p.Stack.def;
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CraftTerminalWithdraw", ex);
                ok = false;
            }

            if (!ok)
            {
                RefundHeldIngredients(Map, Position);
                return false;
            }
            domStuff = bestStuff;
            committedUnits = totalMoved;
            return true;
        }

        private static bool PlanSingleIngredientSlot(
            MapComponent_StoragePool pool,
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed,
            Bill_Production bill,
            IngredientCount ing,
            bool isStuffSlot,
            Dictionary<Thing, int> allocated,
            List<PlannedTake> planned)
        {
            bool allowMix = bill.recipe.allowMixingIngredients && !isStuffSlot && !ing.IsFixedIngredient;
            if (!allowMix)
            {
                foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
                {
                    ThingDef def = kv.Key;
                    if (def == null || !IsDefEligibleForIngredient(bill, ing, def)) continue;
                    int needed = ing.CountRequiredOfFor(def, bill.recipe, bill);
                    if (needed <= 0) continue;
                    int startIdx = planned.Count;
                    int left = needed;
                    List<Thing> bucket = kv.Value;
                    for (int k = 0; k < bucket.Count && left > 0; k++)
                    {
                        Thing s = bucket[k];
                        int avail = RemainingAvailable(pool, bill, ing, s, allocated);
                        if (avail <= 0) continue;
                        int take = Math.Min(avail, left);
                        planned.Add(new PlannedTake { Stack = s, Count = take, IsStuffCandidate = isStuffSlot });
                        allocated[s] = (allocated.TryGetValue(s, out int prev) ? prev : 0) + take;
                        left -= take;
                    }
                    if (left <= 0) return true;
                    RollbackPlanned(planned, startIdx, allocated);
                }
                return false;
            }

            float remainingValue = ing.GetBaseCount();
            int mixStart = planned.Count;
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                if (remainingValue <= 0.0001f) break;
                ThingDef def = kv.Key;
                if (def == null || !IsDefEligibleForIngredient(bill, ing, def)) continue;
                float valPerUnit = bill.recipe.IngredientValueGetter.ValuePerUnitOf(def);
                if (valPerUnit <= 0f) continue;
                List<Thing> bucket = kv.Value;
                for (int k = 0; k < bucket.Count && remainingValue > 0.0001f; k++)
                {
                    Thing s = bucket[k];
                    int avail = RemainingAvailable(pool, bill, ing, s, allocated);
                    if (avail <= 0) continue;
                    int take = SMCraftTerminalLogic.ComputeMixedTakeCount(remainingValue, valPerUnit, avail);
                    if (take <= 0) continue;
                    planned.Add(new PlannedTake { Stack = s, Count = take, IsStuffCandidate = false });
                    allocated[s] = (allocated.TryGetValue(s, out int prev) ? prev : 0) + take;
                    remainingValue -= take * valPerUnit;
                }
            }
            if (remainingValue <= 0.0001f) return true;
            RollbackPlanned(planned, mixStart, allocated);
            return false;
        }

        private static bool IsDefEligibleForIngredient(Bill_Production bill, IngredientCount ing, ThingDef def)
            => SMCraftTerminalLogic.IsIngredientDefAllowed(
                ing.filter.Allows(def),
                ing.IsFixedIngredient,
                bill.ingredientFilter.Allows(def),
                bill.recipe.fixedIngredientFilter == null || bill.recipe.fixedIngredientFilter.Allows(def));

        private static int RemainingAvailable(MapComponent_StoragePool pool, Bill_Production bill, IngredientCount ing, Thing s, Dictionary<Thing, int> allocated)
        {
            if (s == null || s.Destroyed || s.stackCount <= 0 || s is Corpse) return 0;
            if (bill.recipe.interruptIfIngredientIsRotting && RottableUtility.GetRotStage(s) != RotStage.Fresh) return 0;
            if (!pool.IsStackUsable(s, null) || !ing.filter.Allows(s) || !bill.IsFixedOrAllowedIngredient(s)) return 0;
            if (!ing.IsFixedIngredient && !bill.ingredientFilter.Allows(s)) return 0;
            int avail = pool.AvailableToWithdraw(s, null);
            int used = allocated.TryGetValue(s, out int u) ? u : 0;
            return Math.Max(0, avail - used);
        }

        private static void RollbackPlanned(List<PlannedTake> planned, int startIdx, Dictionary<Thing, int> allocated)
        {
            for (int i = planned.Count - 1; i >= startIdx; i--)
            {
                PlannedTake p = planned[i];
                if (allocated.TryGetValue(p.Stack, out int cur))
                {
                    int next = cur - p.Count;
                    if (next <= 0) allocated.Remove(p.Stack); else allocated[p.Stack] = next;
                }
                planned.RemoveAt(i);
            }
        }

        private void CompleteCurrentWork(MapComponent_StoragePool pool, Building_WorkTable bench, Bill_Production bill)
        {
            int skill = GetCombinedEffectiveSkill(pool, out Building_SMCraftServer server);
            QualityCategory maxQuality = GetMaxProducibleQuality(server);
            if (!bill.ShouldDoNow() || !SMCraftTerminalLogic.IsBillSupported(bill, skill, maxQuality, out _, bench))
            {
                RefundHeldIngredients(Map, Position);
                SetStatus("SM_CraftStatusIdle");
                UpdatePowerDraw(false);
                return;
            }

            var usedDefs = new List<ThingDef>(4);
            for (int i = 0; i < heldIngredients.Count; i++)
            {
                ThingDef d = heldIngredients[i]?.def;
                if (d != null && !usedDefs.Contains(d)) usedDefs.Add(d);
            }

            // Build all products into the persisted pendingProducts container BEFORE consuming ingredients.
            try
            {
                for (int i = 0; i < activeRecipe.products.Count; i++)
                {
                    ThingDefCountClass prod = activeRecipe.products[i];
                    if (prod?.thingDef == null || prod.count <= 0) continue;
                    ThingDef stuff = ResolveValidStuff(prod.thingDef, dominantStuffDef);
                    int left = prod.count;
                    int limit = Math.Max(1, prod.thingDef.stackLimit);
                    while (left > 0)
                    {
                        int stackCount = Math.Min(left, limit);
                        Thing item = ThingMaker.MakeThing(prod.thingDef, stuff);
                        item.stackCount = stackCount;
                        CompQuality qc = item.TryGetComp<CompQuality>();
                        if (qc != null)
                        {
                            QualityCategory q = server != null
                                ? SMCraftServerLogic.RollQualityWithServer(skill, server.ServerLevel, server.ThermalFactor, Rand.Value)
                                : SMCraftTerminalLogic.RollQuality(skill, Rand.Value);
                            qc.SetQuality(q, ArtGenerationContext.Colony);
                        }
                        CompIngredients ci = item.TryGetComp<CompIngredients>();
                        if (ci != null)
                        {
                            for (int k = 0; k < usedDefs.Count; k++) ci.RegisterIngredient(usedDefs[k]);
                        }
                        if (item.def.Minifiable)
                        {
                            item = item.MakeMinified();
                        }
                        if (!pendingProducts.TryAdd(item, false))
                        {
                            item.Destroy(DestroyMode.Vanish);
                            throw new InvalidOperationException("Failed to track auto-crafted product " + prod.thingDef.defName);
                        }
                        left -= stackCount;
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CraftTerminalComplete", ex);
                pendingProducts.ClearAndDestroyContents(DestroyMode.Vanish);
                RefundHeldIngredients(Map, Position);
                return;
            }

            // Single atomic commit point: products are persisted in pendingProducts BEFORE destroying ingredients.
            // Once committed, products are never discarded and committed ingredients are never refunded;
            // any partial cleanup exception is isolated and retried via pendingCleanupAfterCommit.
            bool dropOnFloor = bill.GetStoreMode() == BillStoreModeDefOf.DropOnFloor;
            List<Thing> usedSnapshot = new List<Thing>(heldIngredients.InnerListForReading);
            pendingDropOnFloor = dropOnFloor;
            pendingDeliveryCommitted = true;
            pendingCleanupAfterCommit = heldIngredients.Count > 0;
            ClearActiveState();
            UpdatePowerDraw(false);
            scanCooldown = 0;

            try
            {
                if (bill is Bill_Autonomous) { if (bill.repeatMode == BillRepeatModeDefOf.RepeatCount && --bill.repeatCount <= 0) bill.billStack?.Delete(bill); }
                else bill.Notify_IterationCompleted(null, usedSnapshot);
            }
            catch (Exception ex) { Bootstrap.ReportError("CraftTerminalNotifyBill", ex); }

            TryCleanupCommittedIngredients();
            DeliverPendingProducts(pool, dropOnFloor);
            if (pendingProducts.Count == 0) pendingDeliveryCommitted = false;
        }

        private void TryCleanupCommittedIngredients()
        {
            if (heldIngredients == null || heldIngredients.Count == 0) { pendingCleanupAfterCommit = false; return; }
            for (int i = heldIngredients.Count - 1; i >= 0; i--)
            {
                Thing ing = heldIngredients[i];
                if (ing == null || ing.Destroyed) continue;
                try { heldIngredients.Remove(ing); ing.Destroy(DestroyMode.Vanish); }
                catch (Exception ex) { Bootstrap.ReportError("CraftTerminalIngredientCleanup", ex); }
            }
            pendingCleanupAfterCommit = heldIngredients.Count > 0;
        }

        internal void EnqueueExternalProducts(MapComponent_StoragePool pool, ThingDef prodDef, int totalCount)
        {
            if (prodDef == null || totalCount <= 0) return;
            int limit = Math.Max(1, prodDef.stackLimit);
            int left = totalCount;
            while (left > 0)
            {
                int n = Math.Min(left, limit);
                Thing item = ThingMaker.MakeThing(prodDef);
                item.stackCount = n;
                if (!pendingProducts.TryAdd(item, false))
                {
                    if (pool != null) pool.TryRescueOrphan(item, Position);
                    else GenPlace.TryPlaceThing(item, Position, Map, ThingPlaceMode.Near);
                }
                left -= n;
            }
            if (pendingProducts.Count > 0)
            {
                pendingDropOnFloor = false;
                pendingDeliveryCommitted = true;
                DeliverPendingProducts(pool, false);
                if (pendingProducts.Count == 0) pendingDeliveryCommitted = false;
            }
        }

        private void DeliverPendingProducts(MapComponent_StoragePool pool, bool dropOnFloor)
        {
            if (pendingProducts == null || pendingProducts.Count == 0 || Map == null) return;
            bool anyDropped = false;
            try
            {
                List<Thing> snapshot = new List<Thing>(pendingProducts.InnerListForReading);
                for (int i = 0; i < snapshot.Count; i++)
                {
                    Thing item = snapshot[i];
                    if (item == null || item.Destroyed || !pendingProducts.Contains(item)) continue;
                    if (!dropOnFloor && pool != null && pool.ActiveUnitCount > 0 && pool.AllowsHopperContactAbsorb &&
                        pool.AllowsIntake(item) && pool.ComputeAcceptableCount(item) >= item.stackCount)
                    {
                        // TryStoreFromOwner already records the D0 Deposit audit event.
                        pool.TryStoreFromOwner(pendingProducts, item, item.stackCount);
                    }
                    if (!item.Destroyed && pendingProducts.Contains(item))
                    {
                        if (pendingProducts.TryDrop(item, Position, Map, ThingPlaceMode.Near, out _,
                            (placed, _) => pool?.GrantReabsorbLease(placed, 2400)))
                        {
                            anyDropped = true;
                        }
                        else if (pool != null)
                        {
                            pool.TryRescueOrphan(item, Position);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CraftTerminalDeliver", ex);
            }
            finally
            {
                if (anyDropped)
                {
                    try { Map?.resourceCounter?.UpdateResourceCounts(); }
                    catch (Exception ex) { Bootstrap.ReportError("CraftTerminalRecount", ex); }
                }
            }
        }

        private static ThingDef ResolveValidStuff(ThingDef productDef, ThingDef candidate)
        {
            if (productDef == null || !productDef.MadeFromStuff) return null;
            if (candidate != null && candidate.IsStuff && productDef.stuffCategories != null && candidate.stuffProps?.categories != null)
            {
                for (int i = 0; i < productDef.stuffCategories.Count; i++)
                {
                    if (candidate.stuffProps.categories.Contains(productDef.stuffCategories[i])) return candidate;
                }
            }
            return GenStuff.DefaultStuffFor(productDef);
        }

        public bool RefundHeldIngredients(Map targetMap, IntVec3 dropPos)
            => RefundHeldIngredients(targetMap, dropPos, out _, out _);

        public bool RefundHeldIngredients(Map targetMap, IntVec3 dropPos, out int storedUnits, out int droppedUnits)
        {
            storedUnits = 0;
            droppedUnits = 0;
            MapComponent_StoragePool pool = targetMap != null ? MapComponent_StoragePool.Get(targetMap) : null;
            if (heldIngredients != null && heldIngredients.Count > 0)
            {
                for (int i = heldIngredients.Count - 1; i >= 0; i--)
                {
                    Thing item = heldIngredients[i];
                    if (item == null || item.Destroyed) continue;
                    if (pool != null && pool.ActiveUnitCount > 0 && pool.AllowsHopperContactAbsorb)
                        storedUnits += pool.TryStoreFromOwner(heldIngredients, item, item.stackCount);
                }
                if (heldIngredients.Count > 0 && targetMap != null)
                {
                    int droppedCount = 0;
                    heldIngredients.TryDropAll(dropPos, targetMap, ThingPlaceMode.Near, (t, _) =>
                    {
                        if (t != null) droppedCount += t.stackCount;
                        pool?.GrantReabsorbLease(t, 2400);
                    });
                    droppedUnits += droppedCount;
                }
                for (int i = heldIngredients.Count - 1; i >= 0; i--)
                {
                    Thing item = heldIngredients[i];
                    if (item != null && !item.Destroyed && pool != null)
                    {
                        droppedUnits += item.stackCount;
                        pool.TryRescueOrphan(item, dropPos);
                    }
                }
            }
            ClearActiveState();
            return heldIngredients == null || heldIngredients.Count == 0;
        }

        private void RescueAllContentsOnExit(Map targetMap, IntVec3 dropPos)
        {
            if (pendingCleanupAfterCommit) TryCleanupCommittedIngredients();
            else RefundHeldIngredients(targetMap, dropPos);
            MapComponent_StoragePool pool = targetMap != null ? MapComponent_StoragePool.Get(targetMap) : null;
            if (pendingProducts != null && pendingProducts.Count > 0)
            {
                if (!pendingDeliveryCommitted)
                {
                    pendingProducts.ClearAndDestroyContents(DestroyMode.Vanish);
                    return;
                }
                if (targetMap != null)
                {
                    pendingProducts.TryDropAll(dropPos, targetMap, ThingPlaceMode.Near,
                        (t, _) => pool?.GrantReabsorbLease(t, 2400));
                }
                for (int i = pendingProducts.Count - 1; i >= 0; i--)
                {
                    Thing item = pendingProducts[i];
                    if (item != null && !item.Destroyed && pool != null)
                        pool.TryRescueOrphan(item, dropPos);
                }
                if (pendingProducts.Count == 0) pendingDeliveryCommitted = false;
            }
        }
    }
}
