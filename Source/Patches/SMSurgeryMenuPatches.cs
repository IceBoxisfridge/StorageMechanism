using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    internal static class SMSurgeryMenuHelper
    {
        public static bool CanPoolSupplyOperations(Map map, out MapComponent_StoragePool pool)
        {
            pool = MapComponent_StoragePool.Get(map);
            if (pool == null || pool.ActiveUnitCount <= 0 || !pool.AllowsAutoWithdraw) return false;
            if (pool.HasAnyActiveTerminal) return true;
            List<Pawn> colonists = map?.mapPawns?.FreeColonistsSpawned;
            if (colonists != null)
            {
                for (int i = 0; i < colonists.Count; i++)
                {
                    if (SMDirectLinkHelper.HasActiveDirectLinkChip(colonists[i])) return true;
                }
            }
            return false;
        }

        private static float SafeBaseMarketValue(ThingDef d)
        {
            if (d == null) return float.MaxValue;
            try
            {
                if (StatDefOf.MarketValue == null)
                {
                    if (d.statBases != null)
                    {
                        for (int i = 0; i < d.statBases.Count; i++)
                        {
                            StatModifier sm = d.statBases[i];
                            if (sm?.stat?.defName == "MarketValue") return sm.value;
                        }
                    }
                    return 0f;
                }
                return d.BaseMarketValue;
            }
            catch { return float.MaxValue; }
        }

        public static ThingDef GetRepresentativeMissingDef(RecipeDef recipe, IngredientCount ic)
        {
            if (recipe == null || ic?.filter == null) return null;
            if (ic.IsFixedIngredient)
            {
                foreach (ThingDef d in ic.filter.AllowedThingDefs) return d;
                return null;
            }
            ThingDef best = null;
            float bestVal = float.MaxValue;
            foreach (ThingDef d in ic.filter.AllowedThingDefs)
            {
                if (d == null) continue;
                if (recipe.fixedIngredientFilter != null && !recipe.fixedIngredientFilter.Allows(d)) continue;
                float mv = SafeBaseMarketValue(d);
                if (best == null || mv < bestVal)
                {
                    best = d;
                    bestVal = mv;
                }
            }
            return best;
        }

        private static bool TryReserveFromBucket(
            RecipeDef recipe,
            IngredientCount ic,
            Pawn billDoer,
            MapComponent_StoragePool pool,
            List<Thing> bucket,
            Dictionary<Thing, int> usedCounts,
            ref int remainingNeeded,
            List<KeyValuePair<Thing, int>> tentative)
        {
            if (bucket == null || bucket.Count == 0 || remainingNeeded <= 0) return remainingNeeded <= 0;
            for (int i = 0; i < bucket.Count && remainingNeeded > 0; i++)
            {
                Thing s = bucket[i];
                if (s == null || s.Destroyed || s.stackCount <= 0 || s is Corpse) continue;
                if (recipe.interruptIfIngredientIsRotting && RottableUtility.GetRotStage(s) != RotStage.Fresh) continue;
                if (!pool.IsStackUsable(s, billDoer)) continue;
                int avail = pool.AvailableToWithdraw(s, null);
                int alreadyUsed = usedCounts != null && usedCounts.TryGetValue(s, out int u) ? u : 0;
                int free = avail - alreadyUsed;
                if (free <= 0) continue;
                if (!ic.filter.Allows(s)) continue;
                if (!ic.IsFixedIngredient && recipe.fixedIngredientFilter != null && !recipe.fixedIngredientFilter.Allows(s)) continue;
                int take = Math.Min(remainingNeeded, free);
                if (tentative != null) tentative.Add(new KeyValuePair<Thing, int>(s, take));
                remainingNeeded -= take;
            }
            return remainingNeeded <= 0;
        }

        public static bool HasPoolMatchForSlot(
            RecipeDef recipe,
            IngredientCount ic,
            Pawn billDoer,
            MapComponent_StoragePool pool,
            Dictionary<Thing, int> usedCounts = null)
        {
            if (recipe == null || ic?.filter == null || pool == null) return false;
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
            if (indexed == null || indexed.Count == 0) return false;
            int remaining = Math.Max(1, (int)Math.Ceiling(ic.GetBaseCount()));
            List<KeyValuePair<Thing, int>> tentative = usedCounts != null ? new List<KeyValuePair<Thing, int>>(2) : null;

            // Fast O(allowedDefs) lookup when filter is smaller than the vault (true for all implants, drugs, and medicine).
            if (ic.IsFixedIngredient || ic.filter.AllowedDefCount <= indexed.Count)
            {
                foreach (ThingDef def in ic.filter.AllowedThingDefs)
                {
                    if (def == null) continue;
                    if (!ic.IsFixedIngredient && recipe.fixedIngredientFilter != null && !recipe.fixedIngredientFilter.Allows(def)) continue;
                    if (indexed.TryGetValue(def, out List<Thing> bucket) &&
                        TryReserveFromBucket(recipe, ic, billDoer, pool, bucket, usedCounts, ref remaining, tentative))
                    {
                        CommitTentative(usedCounts, tentative);
                        return true;
                    }
                }
                return false;
            }

            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                ThingDef def = kv.Key;
                if (def == null || !ic.filter.Allows(def)) continue;
                if (!ic.IsFixedIngredient && recipe.fixedIngredientFilter != null && !recipe.fixedIngredientFilter.Allows(def)) continue;
                if (TryReserveFromBucket(recipe, ic, billDoer, pool, kv.Value, usedCounts, ref remaining, tentative))
                {
                    CommitTentative(usedCounts, tentative);
                    return true;
                }
            }
            return false;
        }

        private static void CommitTentative(Dictionary<Thing, int> usedCounts, List<KeyValuePair<Thing, int>> tentative)
        {
            if (usedCounts == null || tentative == null) return;
            for (int i = 0; i < tentative.Count; i++)
            {
                Thing s = tentative[i].Key;
                usedCounts.TryGetValue(s, out int prev);
                usedCounts[s] = prev + tentative[i].Value;
            }
        }

        public static bool HasUsableMedicineInPool(MapComponent_StoragePool pool, RecipeDef recipe, MedicalCareCategory medCare)
        {
            if (pool == null || recipe?.ingredients == null || medCare <= MedicalCareCategory.NoMeds) return false;
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
            if (indexed == null || indexed.Count == 0) return false;
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                ThingDef def = kv.Key;
                if (def == null || !def.IsMedicine || !medCare.AllowsMedicine(def)) continue;
                List<Thing> bucket = kv.Value;
                if (bucket == null) continue;
                for (int i = 0; i < bucket.Count; i++)
                {
                    Thing s = bucket[i];
                    if (s == null || s.Destroyed || s.stackCount <= 0 || s is Corpse) continue;
                    if (recipe.interruptIfIngredientIsRotting && RottableUtility.GetRotStage(s) != RotStage.Fresh) continue;
                    if (!pool.IsStackUsable(s, null) || pool.AvailableToWithdraw(s, null) <= 0) continue;
                    for (int j = 0; j < recipe.ingredients.Count; j++)
                    {
                        IngredientCount ic = recipe.ingredients[j];
                        if (ic?.filter == null || !ic.filter.Allows(s)) continue;
                        if (!ic.IsFixedIngredient && recipe.fixedIngredientFilter != null && !recipe.fixedIngredientFilter.Allows(s)) continue;
                        return true;
                    }
                }
            }
            return false;
        }

        public static int CountAvailablePoolHemogen(Map map)
        {
            if (map == null || ThingDefOf.HemogenPack == null) return 0;
            if (!CanPoolSupplyOperations(map, out MapComponent_StoragePool pool)) return 0;
            List<Thing> stacks = pool.GetStacksOfDef(ThingDefOf.HemogenPack);
            if (stacks == null || stacks.Count == 0) return 0;
            int total = 0;
            for (int i = 0; i < stacks.Count; i++)
            {
                Thing s = stacks[i];
                if (s == null || s.Destroyed || s.stackCount <= 0 || !pool.IsStackUsable(s, null)) continue;
                int avail = pool.AvailableToWithdraw(s, null);
                if (avail > 0) total = SMCapacityMath.ClampToInt((long)total + avail);
            }
            return total;
        }

        public static int AddPoolHemogenCount(int groundCount, Thing patient)
        {
            if (groundCount > 0 || patient?.MapHeld == null || ThingDefOf.HemogenPack == null) return groundCount;
            try
            {
                return CountAvailablePoolHemogen(patient.MapHeld) > 0 ? 1 : groundCount;
            }
            catch (Exception ex) { Bootstrap.ReportError("AddPoolHemogenCount", ex); }
            return groundCount;
        }
    }

    // Isolated manual Harmony registration so surgery-menu hooks never abort core DoBill patching.
    internal static class SMSurgeryMenuPatches
    {
        public static void TryApply(Harmony harmony)
        {
            if (harmony == null) return;
            try
            {
                MethodInfo mMissing = AccessTools.Method(typeof(RecipeDef), nameof(RecipeDef.PotentiallyMissingIngredients),
                    new[] { typeof(Pawn), typeof(Map) });
                if (mMissing != null)
                {
                    harmony.Patch(mMissing,
                        postfix: new HarmonyMethod(typeof(SMSurgeryMenuPatches), nameof(PotentiallyMissingPostfix)));
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("Patch.PotentiallyMissingIngredients", ex); }

            try
            {
                MethodInfo mMedRestrict = AccessTools.Method(typeof(HealthCardUtility), "CanDoRecipeWithMedicineRestriction",
                    new[] { typeof(IBillGiver), typeof(RecipeDef) });
                if (mMedRestrict != null)
                {
                    harmony.Patch(mMedRestrict,
                        postfix: new HarmonyMethod(typeof(SMSurgeryMenuPatches), nameof(CanDoRecipeWithMedicineRestrictionPostfix)));
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("Patch.CanDoRecipeWithMedicineRestriction", ex); }

            if (SMFeatureGate.Biotech)
            {
                try
                {
                    MethodInfo mBase = AccessTools.Method(typeof(Recipe_Surgery), nameof(Recipe_Surgery.AvailableOnNow),
                        new[] { typeof(Thing), typeof(BodyPartRecord) });
                    MethodInfo mStub = AccessTools.Method(typeof(SMSurgeryMenuPatches), nameof(BaseSurgeryAvailableOnNow));
                    MethodInfo mBlood = AccessTools.Method(typeof(Recipe_BloodTransfusion), nameof(Recipe_BloodTransfusion.AvailableOnNow),
                        new[] { typeof(Thing), typeof(BodyPartRecord) });
                    if (mBase != null && mStub != null && mBlood != null)
                    {
                        harmony.CreateReversePatcher(mBase, new HarmonyMethod(mStub)).Patch();
                        BaseSurgeryReversePatched = true;
                        harmony.Patch(mBlood,
                            postfix: new HarmonyMethod(typeof(SMSurgeryMenuPatches), nameof(BloodTransfusionPostfix)));
                    }
                    MethodInfo mBloodCount = AccessTools.Method(typeof(Recipe_BloodTransfusion), nameof(Recipe_BloodTransfusion.GetIngredientCount),
                        new[] { typeof(IngredientCount), typeof(Bill) });
                    if (mBloodCount != null)
                    {
                        harmony.Patch(mBloodCount,
                            postfix: new HarmonyMethod(typeof(SMSurgeryMenuPatches), nameof(BloodTransfusionIngredientCountPostfix)));
                    }
                }
                catch (Exception ex) { Bootstrap.ReportError("Patch.BloodTransfusionAvailableOnNow", ex); }
            }
        }

        private static void PotentiallyMissingPostfix(RecipeDef __instance, Pawn billDoer, Map map, ref IEnumerable<ThingDef> __result)
        {
            if (__result == null || __instance?.ingredients == null || __instance.ingredients.Count == 0 || map == null) return;
            if (!SMSurgeryMenuHelper.CanPoolSupplyOperations(map, out MapComponent_StoragePool pool)) return;
            __result = FilterMissing(__instance, billDoer, pool, __result);
        }

        private static IEnumerable<ThingDef> FilterMissing(
            RecipeDef recipe,
            Pawn billDoer,
            MapComponent_StoragePool pool,
            IEnumerable<ThingDef> original)
        {
            Dictionary<ThingDef, List<IngredientCount>> slotsByRep = null;
            Dictionary<Thing, int> usedCounts = null;
            Dictionary<ThingDef, int> slotCursors = null;

            foreach (ThingDef missingDef in original)
            {
                bool satisfied = false;
                try
                {
                    if (missingDef != null)
                    {
                        if (slotsByRep == null)
                        {
                            slotsByRep = new Dictionary<ThingDef, List<IngredientCount>>(recipe.ingredients.Count);
                            for (int i = 0; i < recipe.ingredients.Count; i++)
                            {
                                IngredientCount ic = recipe.ingredients[i];
                                ThingDef rep = SMSurgeryMenuHelper.GetRepresentativeMissingDef(recipe, ic);
                                if (rep == null) continue;
                                if (!slotsByRep.TryGetValue(rep, out List<IngredientCount> list))
                                {
                                    list = new List<IngredientCount>(1);
                                    slotsByRep[rep] = list;
                                }
                                list.Add(ic);
                            }
                            usedCounts = new Dictionary<Thing, int>(4);
                            slotCursors = new Dictionary<ThingDef, int>(4);
                        }
                        if (slotsByRep.TryGetValue(missingDef, out List<IngredientCount> matchingSlots) && matchingSlots.Count > 0)
                        {
                            // Vanilla yields one missing def per unsatisfied slot in ingredient order.
                            slotCursors.TryGetValue(missingDef, out int cursor);
                            slotCursors[missingDef] = cursor + 1;
                            IngredientCount slot = matchingSlots.Count == 1
                                ? matchingSlots[0]
                                : matchingSlots[Math.Min(cursor, matchingSlots.Count - 1)];
                            satisfied = SMSurgeryMenuHelper.HasPoolMatchForSlot(recipe, slot, billDoer, pool, usedCounts);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Bootstrap.ReportError("RecipePotentiallyMissingIngredients", ex);
                }
                if (!satisfied) yield return missingDef;
            }
        }

        private static void CanDoRecipeWithMedicineRestrictionPostfix(IBillGiver giver, RecipeDef recipe, ref bool __result)
        {
            if (__result || recipe?.ingredients == null || !(giver is Pawn pawn) || pawn.playerSettings == null || pawn.MapHeld == null)
                return;
            try
            {
                if (!SMSurgeryMenuHelper.CanPoolSupplyOperations(pawn.MapHeld, out MapComponent_StoragePool pool)) return;
                MedicalCareCategory medCare = WorkGiver_DoBill.GetMedicalCareCategory(pawn);
                if (SMSurgeryMenuHelper.HasUsableMedicineInPool(pool, recipe, medCare)) __result = true;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CanDoRecipeWithMedicineRestriction", ex);
            }
        }

        internal static bool BaseSurgeryReversePatched { get; private set; }

        internal static bool BaseSurgeryAvailableOnNow(Recipe_Surgery instance, Thing thing, BodyPartRecord part) => false;

        private static void BloodTransfusionPostfix(Recipe_BloodTransfusion __instance, Thing thing, BodyPartRecord part, ref bool __result)
        {
            if (__result || thing?.MapHeld == null || ThingDefOf.HemogenPack == null) return;
            try
            {
                if (thing.MapHeld.listerThings.ThingsOfDef(ThingDefOf.HemogenPack).Count > 0) return;
                if (SMSurgeryMenuHelper.AddPoolHemogenCount(0, thing) <= 0) return;
                if (thing is Pawn pawn && pawn.health?.hediffSet != null && !pawn.health.hediffSet.HasHediff(HediffDefOf.BloodLoss)) return;
                __result = BaseSurgeryAvailableOnNow(__instance, thing, part);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("BloodTransfusionAvailableFromPool", ex);
            }
        }

        private static void BloodTransfusionIngredientCountPostfix(IngredientCount ing, Bill bill, ref float __result)
        {
            try
            {
                if (ThingDefOf.HemogenPack == null || ing?.filter == null || !ing.filter.Allows(ThingDefOf.HemogenPack)) return;
                if (!(bill is Bill_Medical bm) || !(bm.GiverPawn is Pawn patient) || patient.MapHeld == null) return;
                Hediff bloodLoss = patient.health?.hediffSet?.GetFirstHediffOfDef(HediffDefOf.BloodLoss);
                if (bloodLoss == null || bloodLoss.Severity <= 0f) return;
                int maxNeeded = Math.Max(1, (int)Math.Ceiling(bloodLoss.Severity / 0.35f));
                if (__result >= maxNeeded) return;
                int poolPacks = SMSurgeryMenuHelper.CountAvailablePoolHemogen(patient.MapHeld);
                if (poolPacks <= 0) return;
                int combined = SMCapacityMath.ClampToInt((long)Math.Round(__result) + poolPacks);
                __result = Math.Min(maxNeeded, combined);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("BloodTransfusionIngredientCount", ex);
            }
        }
    }
}
