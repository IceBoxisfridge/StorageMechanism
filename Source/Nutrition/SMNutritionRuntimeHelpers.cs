using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    /// <summary>
    /// Pure, headless-testable food priority rules shared by Patch_GetFoodFromSynthesizer
    /// and Patch_FoodFromVault so colonists reliably choose SM_IceboxNutrientPaste over raw or lesser meals.
    /// </summary>
    public static class SMNutritionFoodChoiceLogic
    {
        public const float IceboxVaultScoreBonus = 40f;

        public static float ScoreVaultFoodBonus(ThingDef def, ThingDef iceboxDef)
        {
            if (def != null && iceboxDef != null && def == iceboxDef) return IceboxVaultScoreBonus;
            return 0f;
        }

        public static bool ShouldPreferSynthesizer(ThingDef existingDef, ThingDef synthOutputDef, ThingDef iceboxDef)
        {
            if (synthOutputDef?.ingestible == null) return false;
            if (existingDef == null) return true;
            if (existingDef == synthOutputDef) return false;

            FoodPreferability curPref = existingDef.ingestible != null
                ? existingDef.ingestible.preferability
                : FoodPreferability.Undefined;
            FoodPreferability synthPref = synthOutputDef.ingestible.preferability;

            if (curPref < synthPref) return true;
            if (iceboxDef != null && synthOutputDef == iceboxDef && curPref <= FoodPreferability.MealFine)
            {
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Dining-room preference & ready-meal pool withdrawal helpers for Building_SMNutrientSynthesizer
    /// and Patch_FoodFromVault so colonists naturally walk into the dining room to grab meals and sit at tables.
    /// </summary>
    internal static class SMDiningRoomFoodHelper
    {
        public static bool IsInDiningRoom(Map map, IntVec3 cell)
        {
            if (map == null || !cell.InBounds(map)) return false;
            Room room = cell.GetRoom(map);
            if (room == null || room.PsychologicallyOutdoors) return false;
            if (string.Equals(room.Role?.defName, "DiningRoom", StringComparison.Ordinal)) return true;
            List<Thing> contained = room.ContainedAndAdjacentThings;
            if (contained != null)
            {
                for (int i = 0; i < contained.Count; i++)
                {
                    ThingDef d = contained[i]?.def;
                    if (d != null && d.surfaceType == SurfaceType.Eat) return true;
                }
            }
            return false;
        }

        public static bool HasReadyMainMealInPool(MapComponent_StoragePool pool, ThingDef mealDef, Pawn consumer)
        {
            return FindReadyMainMealStack(pool, mealDef, consumer) != null;
        }

        public static Thing FindReadyMainMealStack(MapComponent_StoragePool pool, ThingDef mealDef, Pawn consumer)
        {
            if (pool == null || mealDef == null || !pool.AllowsAutoWithdraw) return null;
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
            if (indexed == null || !indexed.TryGetValue(mealDef, out List<Thing> bucket) || bucket == null) return null;
            FoodPolicy policy = consumer?.foodRestriction?.CurrentFoodPolicy;
            for (int i = 0; i < bucket.Count; i++)
            {
                Thing s = bucket[i];
                if (s == null || s.Destroyed || !s.IngestibleNow || !pool.IsStackUsable(s, consumer)) continue;
                if (RottableUtility.GetRotStage(s) != RotStage.Fresh) continue;
                if (pool.AvailableToWithdraw(s, null) <= 0) continue;
                if (policy != null && !policy.Allows(s)) continue;
                if (consumer != null && !FoodUtility.WillEat(consumer, s, consumer, true, false)) continue;
                return s;
            }
            return null;
        }

        public static bool TryWithdrawReadyMainMeal(MapComponent_StoragePool pool, ThingDef mealDef, Pawn consumer, object ownerToken, out Thing meal)
        {
            meal = null;
            Thing stack = FindReadyMainMealStack(pool, mealDef, consumer);
            if (stack == null) return false;
            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            try
            {
                int moved = pool.TryWithdrawToContainer(ownerToken, stack, 1, temp, out Thing recv);
                if (moved <= 0 || recv == null || recv.Destroyed) return false;
                temp.Remove(recv);
                meal = recv;
                return true;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("TryWithdrawReadyMainMeal", ex);
                return false;
            }
            finally
            {
                if (temp.Count > 0 && consumer?.Map != null)
                    pool.RescueAllFromTempOwner(temp, consumer.Position);
            }
        }

        public static ISMTerminal PreferDiningRoomTerminal(MapComponent_StoragePool pool, Pawn pawn, ISMTerminal fallback)
        {
            if (pool == null || pawn == null || pawn.Map == null) return fallback;
            if (fallback?.AsBuilding != null && IsInDiningRoom(pawn.Map, fallback.AsBuilding.Position)) return fallback;

            IReadOnlyList<ISMTerminal> terms = pool.Terminals;
            if (terms == null || terms.Count == 0) return fallback;
            Danger maxDanger = pawn.NormalMaxDanger();
            ISMTerminal best = null;
            int bestDistSq = int.MaxValue;
            for (int i = 0; i < terms.Count; i++)
            {
                ISMTerminal t = terms[i];
                Building b = t?.AsBuilding;
                if (b == null || !t.IsActive || !t.IsAccessUsable || b.IsForbidden(pawn)) continue;
                if (!IsInDiningRoom(pawn.Map, b.Position)) continue;
                if (!MapComponent_StoragePool.CanReachTerminal(pawn, t, maxDanger))
                    continue;
                int dist = (b.Position - pawn.Position).LengthHorizontalSquared;
                if (dist < bestDistSq) { bestDistSq = dist; best = t; }
            }
            return best ?? fallback;
        }
    }

    /// <summary>
    /// Lightweight per-pool top-left notification aggregator for Building_SMNutrientSynthesizer.
    /// State is bound to the live MapComponent_StoragePool instance via ConditionalWeakTable so
    /// unloading a map or loading another save never leaks stale notifications.
    /// </summary>
    internal static class SMNutritionNoticeTracker
    {
        public const int FlushIntervalTicks = 450; // ~7.5 seconds at 1x speed

        private sealed class PoolNoticeState
        {
            public readonly Dictionary<ThingDef, int> Pending = new Dictionary<ThingDef, int>();
            public int FirstPendingTick = -1;
        }

        private static readonly ConditionalWeakTable<MapComponent_StoragePool, PoolNoticeState> States =
            new ConditionalWeakTable<MapComponent_StoragePool, PoolNoticeState>();

        public static void RecordProduced(Map map, MapComponent_StoragePool pool, ThingDef def, int count, bool flushNow)
        {
            if (map == null || map.Disposed || pool?.Nutrition == null || def == null || count <= 0) return;
            if (!pool.Nutrition.showProductionNotice) return;

            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            PoolNoticeState st = States.GetOrCreateValue(pool);
            st.Pending[def] = st.Pending.TryGetValue(def, out int cur) ? cur + count : count;
            if (st.FirstPendingTick < 0) st.FirstPendingTick = now;

            if (flushNow) Flush(map, pool, st);
        }

        public static void TickFlush(Map map, MapComponent_StoragePool pool)
        {
            if (map == null || map.Disposed || pool?.Nutrition == null) return;
            if (!States.TryGetValue(pool, out PoolNoticeState st) || st.Pending.Count == 0) return;

            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (!pool.Nutrition.showProductionNotice)
            {
                st.Pending.Clear();
                st.FirstPendingTick = -1;
                return;
            }
            if (st.FirstPendingTick < 0 || now < st.FirstPendingTick || now - st.FirstPendingTick >= FlushIntervalTicks)
            {
                Flush(map, pool, st);
            }
        }

        private static void Flush(Map map, MapComponent_StoragePool pool, PoolNoticeState st)
        {
            if (st.Pending.Count == 0) return;
            try
            {
                if (map == Find.CurrentMap)
                {
                    foreach (KeyValuePair<ThingDef, int> kv in st.Pending)
                    {
                        if (kv.Key == null || kv.Value <= 0) continue;
                        long stock = pool.GetTotalCount(kv.Key);
                        string msg = "SM_NutSynthProducedNotice".Translate(
                            kv.Key.LabelCap,
                            kv.Value,
                            SMFormat.Exact(stock)).ToString();
                        Messages.Message(msg, MessageTypeDefOf.SilentInput, false);
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("SMNutritionNoticeTracker.Flush", ex);
            }
            finally
            {
                st.Pending.Clear();
                st.FirstPendingTick = -1;
            }
        }
    }

    /// <summary>
    /// One-time game-wide migration for pre-v1.9 saves: ensures SM_IceboxNutrientPaste is enabled
    /// in existing FoodPolicies that already permit MealFine (e.g. Lavish / Fine). Stored on
    /// GameComponent (SMReleaseNotice) and marked only after all policies are updated cleanly.
    /// </summary>
    internal static class SMIceboxFoodPolicyMigration
    {
        public static void EnsureIceboxAllowedInExistingPolicies(MapComponent_StoragePool pool)
        {
            SMReleaseNotice gc = Current.Game?.GetComponent<SMReleaseNotice>();
            if (gc == null || gc.iceboxPolicyMigrated) return;

            // Honor saves that already recorded the legacy per-map flag so manual unchecks are preserved.
            if (pool?.Nutrition != null && pool.Nutrition.iceboxPolicyMigrated)
            {
                gc.iceboxPolicyMigrated = true;
                return;
            }

            try
            {
                ThingDef iceboxDef = DefDatabase<ThingDef>.GetNamedSilentFail("SM_IceboxNutrientPaste");
                List<FoodPolicy> policies = Current.Game?.foodRestrictionDatabase?.AllFoodRestrictions;
                if (iceboxDef == null || policies == null) return;

                string lavishLoc = "FoodRestrictionLavish".CanTranslate() ? "FoodRestrictionLavish".Translate().ToString() : "Lavish";
                string fineLoc = "FoodRestrictionFine".CanTranslate() ? "FoodRestrictionFine".Translate().ToString() : "Fine";
                for (int i = 0; i < policies.Count; i++)
                {
                    FoodPolicy policy = policies[i];
                    if (policy?.filter == null) continue;
                    // Only migrate RimWorld's built-in starting policies (id 1=Lavish, id 2=Fine) with matching built-in name
                    // so custom or renamed player policies (even if set as default) are never altered.
                    bool matchesBuiltinName =
                        string.Equals(policy.label, lavishLoc, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(policy.label, fineLoc, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(policy.label, "Lavish", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(policy.label, "Fine", StringComparison.OrdinalIgnoreCase);
                    bool isDefaultPolicy = policy.id >= 1 && policy.id <= 2 && matchesBuiltinName;
                    if (isDefaultPolicy && policy.filter.Allows(ThingDefOf.MealFine) && !policy.filter.Allows(iceboxDef))
                    {
                        policy.filter.SetAllow(iceboxDef, true);
                    }
                }

                gc.iceboxPolicyMigrated = true;
                if (pool?.Nutrition != null) pool.Nutrition.iceboxPolicyMigrated = true;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("SMIceboxFoodPolicyMigration", ex);
            }
        }
    }
}
