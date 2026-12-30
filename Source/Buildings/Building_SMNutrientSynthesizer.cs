using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace StorageMechanism
{
    /// <summary>
    /// Stage II 1x1 Nutrient Matter Synthesizer (SM_NutrientSynthesizer).
    /// - Draws raw feedstock atomically from MapComponent_StoragePool honoring SMNutritionProfile filters.
    /// - Feeds colonists on demand, powers hard-linked Hediff_SMNutritionChip (Option B),
    ///   and runs background batch / maintain-stock packaging for survival meals & mod rations.
    /// </summary>
    public sealed class Building_SMNutrientSynthesizer : Building
    {
        public const float StandbyPowerWatts = 120f;
        public const float ActivePowerWatts = 420f;
        private const int WorkStepTicks = 15;

        private CompPowerTrader powerComp;
        private CompFlickable flickComp;
        private bool batchEnabled = true;
        private string activeOrderRecipeId;
        private bool activeOrderIsQueued;
        private float workTotal;
        private float workRemaining;
        private string statusKey = "SM_NutSynthStatusIdle";
        private string statusArg = string.Empty;

        public bool IsOperational => Spawned && !Destroyed && Map != null && !Map.Disposed &&
            (flickComp == null || flickComp.SwitchIsOn) && (powerComp == null || powerComp.PowerOn);
        public bool BatchEnabled => batchEnabled;
        public bool IsBatchWorking => IsOperational && batchEnabled && !string.IsNullOrEmpty(activeOrderRecipeId) && workRemaining > 0f;
        public string ActiveOrderRecipeId => activeOrderRecipeId;
        public float Progress01 => workTotal > 0f ? Mathf.Clamp01(1f - workRemaining / workTotal) : 0f;

        public static Building_SMNutrientSynthesizer FindActiveSynthesizer(Map map)
        {
            if (map == null || map.Disposed) return null;
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail("SM_NutrientSynthesizer");
            if (def == null) return null;
            List<Thing> list = map.listerThings?.ThingsOfDef(def);
            if (list == null) return null;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is Building_SMNutrientSynthesizer s && s.Faction == Faction.OfPlayer && s.IsOperational)
                    return s;
            }
            return null;
        }

        public static int CountActiveSynthesizers(Map map)
        {
            if (map == null || map.Disposed) return 0;
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail("SM_NutrientSynthesizer");
            if (def == null) return 0;
            List<Thing> list = map.listerThings?.ThingsOfDef(def);
            if (list == null) return 0;
            int count = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is Building_SMNutrientSynthesizer s && s.Faction == Faction.OfPlayer && s.IsOperational) count++;
            }
            return count;
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            powerComp = GetComp<CompPowerTrader>();
            flickComp = GetComp<CompFlickable>();
            UpdatePowerDraw(false);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref batchEnabled, "smNutBatchEnabled", true);
            Scribe_Values.Look(ref activeOrderRecipeId, "smNutActiveOrderId");
            Scribe_Values.Look(ref activeOrderIsQueued, "smNutActiveOrderQueued", false);
            Scribe_Values.Look(ref workTotal, "smNutWorkTotal", 0f);
            Scribe_Values.Look(ref workRemaining, "smNutWorkRemaining", 0f);
            Scribe_Values.Look(ref statusKey, "smNutStatusKey", "SM_NutSynthStatusIdle");
            Scribe_Values.Look(ref statusArg, "smNutStatusArg", string.Empty);
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Map == null || !this.IsHashIntervalTick(WorkStepTicks)) return;

            if (!IsOperational)
            {
                SetStatus("SM_CraftStatusOffline");
                UpdatePowerDraw(false);
                return;
            }

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null || pool.ActiveUnitCount <= 0) { SetStatus("SM_CraftStatusNoPool"); UpdatePowerDraw(false); return; }
            SMNutritionNoticeTracker.TickFlush(Map, pool);
            SMIceboxFoodPolicyMigration.EnsureIceboxAllowedInExistingPolicies(pool);
            if (!pool.AllowsAutoWithdraw || !pool.AllowsHopperContactAbsorb) { SetStatus("SM_CraftStatusSilent"); UpdatePowerDraw(false); return; }
            if (!batchEnabled) { SetStatus("SM_NutSynthStatusStandby"); UpdatePowerDraw(false); return; }

            SMNutritionProfile profile = pool.Nutrition;
            if (!string.IsNullOrEmpty(activeOrderRecipeId))
            {
                StepBatchOrder(pool, profile);
                return;
            }

            UpdatePowerDraw(false);
            TryPickNextBatchOrder(pool, profile);
        }

        private void TryPickNextBatchOrder(MapComponent_StoragePool pool, SMNutritionProfile profile)
        {
            if (profile?.orders == null || profile.orders.Count == 0)
            {
                SetStatus("SM_NutSynthStatusIdle");
                return;
            }

            // Priority 1: explicit queued batches. Priority 2: maintain-stock targets.
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < profile.orders.Count; i++)
                {
                    SMNutritionOrder order = profile.orders[i];
                    if (order == null || string.IsNullOrEmpty(order.recipeId)) continue;
                    SMNutritionRecipeEntry recipe = SMNutritionRegistry.GetById(order.recipeId);
                    if (recipe == null || recipe.OutputDef == null || !recipe.IsUnlocked) continue;

                    bool want = pass == 0
                        ? order.queuedCount > 0
                        : (order.maintainTarget > 0 && pool.GetTotalCount(recipe.OutputDef) < order.maintainTarget);
                    if (!want) continue;

                    if (pass == 1 && !SMNutritionProfile.CanPoolAcceptRecipeOutput(pool, recipe))
                    {
                        SetStatus("SM_NutSynthStatusPoolBlocked", recipe.DisplayLabel);
                        continue;
                    }

                    if (!HasEnoughFeedstock(pool, profile, recipe.NutritionCost, null))
                    {
                        SetStatus("SM_NutSynthStatusNoFeedstock", recipe.DisplayLabel);
                        continue;
                    }

                    activeOrderRecipeId = recipe.Id;
                    activeOrderIsQueued = pass == 0;
                    workTotal = Math.Max(30f, recipe.WorkTicks);
                    workRemaining = workTotal;
                    SetStatus("SM_NutSynthStatusWorking", recipe.DisplayLabel);
                    UpdatePowerDraw(true);
                    return;
                }
            }

            if (statusKey != "SM_NutSynthStatusNoFeedstock" && statusKey != "SM_NutSynthStatusPoolBlocked")
                SetStatus("SM_NutSynthStatusIdle");
        }

        private void StepBatchOrder(MapComponent_StoragePool pool, SMNutritionProfile profile)
        {
            SMNutritionRecipeEntry recipe = SMNutritionRegistry.GetById(activeOrderRecipeId);
            SMNutritionOrder order = profile.FindOrder(activeOrderRecipeId);
            bool stillNeeded = recipe != null && recipe.OutputDef != null && recipe.IsUnlocked && order != null &&
                (activeOrderIsQueued
                    ? order.queuedCount > 0
                    : (order.maintainTarget > 0 && pool.GetTotalCount(recipe.OutputDef) < order.maintainTarget));

            if (!stillNeeded)
            {
                ClearActiveOrder();
                SetStatus("SM_NutSynthStatusIdle");
                UpdatePowerDraw(false);
                return;
            }
            if (!activeOrderIsQueued && !SMNutritionProfile.CanPoolAcceptRecipeOutput(pool, recipe))
            {
                ClearActiveOrder();
                SetStatus("SM_NutSynthStatusPoolBlocked", recipe.DisplayLabel);
                UpdatePowerDraw(false);
                return;
            }

            UpdatePowerDraw(true);
            SetStatus("SM_NutSynthStatusWorking", recipe.DisplayLabel);
            workRemaining -= WorkStepTicks;
            if (workRemaining > 0f) return;

            bool produced = TrySynthesizeToPoolNow(recipe, out int made, !activeOrderIsQueued, out bool poolBlocked);
            if (produced && made > 0)
            {
                if (activeOrderIsQueued && order.queuedCount > 0) order.queuedCount--;
                bool doneNow = activeOrderIsQueued ? order.queuedCount <= 0 : pool.GetTotalCount(recipe.OutputDef) >= order.maintainTarget;
                SMNutritionNoticeTracker.RecordProduced(Map, pool, recipe.OutputDef, made, doneNow);
            }
            ClearActiveOrder();
            UpdatePowerDraw(false);
            if (!produced) SetStatus(poolBlocked ? "SM_NutSynthStatusPoolBlocked" : "SM_NutSynthStatusNoFeedstock", recipe.DisplayLabel);
        }

        public bool TrySynthesizeToPoolNow(SMNutritionRecipeEntry recipe, out int producedCount)
            => TrySynthesizeToPoolNow(recipe, out producedCount, false, out _);

        public bool TrySynthesizeToPoolNow(SMNutritionRecipeEntry recipe, out int producedCount, bool requirePoolAcceptance, out bool poolBlocked)
        {
            producedCount = 0; poolBlocked = false;
            if (!IsOperational || recipe?.OutputDef == null || !recipe.IsUnlocked) return false;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null || !pool.AllowsAutoWithdraw || !pool.AllowsHopperContactAbsorb) return false;
            if (!TrySynthesizeMealAtomic(pool, pool.Nutrition, recipe, null, requirePoolAcceptance, out Thing meal, out poolBlocked) || meal == null)
                return false;

            IntVec3 drop = InteractionCell.InBounds(Map) ? InteractionCell : Position;
            ThingOwner<Thing> hold = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            try
            {
                producedCount = meal.stackCount;
                if (!hold.TryAdd(meal, false)) { pool.TryRescueOrphan(meal, drop); return true; }
                if (pool.AllowsIntake(meal) && pool.ComputeAcceptableCount(meal) >= meal.stackCount)
                    pool.TryStoreFromOwner(hold, meal, meal.stackCount);
                if (hold.Count > 0)
                    hold.TryDropAll(drop, Map, ThingPlaceMode.Near, (t, _) => pool.GrantReabsorbLease(t, 2400));
            }
            catch (Exception ex) { Bootstrap.ReportError("NutSynthDeliver", ex); }
            finally
            {
                if (meal != null && !meal.Destroyed && !meal.Spawned && meal.holdingOwner == null) pool.TryRescueOrphan(meal, drop);
                if (hold.Count > 0) pool.RescueAllFromTempOwner(hold, drop);
            }
            return true;
        }

        public bool TryDispenseMainMealForPawn(Pawn pawn, out Thing meal)
        {
            meal = null;
            if (!IsOperational || pawn == null || pawn.Dead) return false;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return false;
            SMNutritionRecipeEntry recipe = SMNutritionRegistry.ResolveMainOrDefault(pool.Nutrition.activeMainRecipeId);
            if (recipe == null || recipe.OutputDef == null) return false;
            if (SMDiningRoomFoodHelper.TryWithdrawReadyMainMeal(pool, recipe.OutputDef, pawn, this, out meal))
                return true;
            if (!TrySynthesizeMealAtomic(pool, pool.Nutrition, recipe, pawn, false, out meal, out _)) return false;
            if (meal != null && !meal.Destroyed) SMNutritionNoticeTracker.RecordProduced(Map, pool, recipe.OutputDef, meal.stackCount, false);
            return true;
        }

        public bool CanDispenseMainMealForPawn(Pawn pawn, out SMNutritionRecipeEntry recipe)
        {
            recipe = null;
            if (!IsOperational || pawn == null || pawn.Dead) return false;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return false;
            recipe = SMNutritionRegistry.ResolveMainOrDefault(pool.Nutrition.activeMainRecipeId);
            if (recipe == null || recipe.OutputDef == null || !recipe.OutputDef.IsNutritionGivingIngestible) return false;
            return SMDiningRoomFoodHelper.HasReadyMainMealInPool(pool, recipe.OutputDef, pawn) ||
                   HasEnoughFeedstock(pool, pool.Nutrition, recipe.NutritionCost, pawn);
        }

        public static bool HasEnoughFeedstock(MapComponent_StoragePool pool, SMNutritionProfile profile, float nutritionCost, Pawn consumer)
        {
            if (pool == null || profile == null || nutritionCost <= 0f) return false;
            float needed = nutritionCost - 0.0001f;
            float found = 0f;
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in pool.GetIndexedStacks())
            {
                if (!profile.AllowsIngredient(kv.Key)) continue;
                List<Thing> list = kv.Value;
                for (int i = 0; i < list.Count; i++)
                {
                    Thing s = list[i];
                    if (s == null || s.Destroyed || !pool.IsStackUsable(s, consumer) || RottableUtility.GetRotStage(s) != RotStage.Fresh) continue;
                    if (!SMNutritionProfile.IsFeedstockAllowedForPawn(s, consumer)) continue;
                    int avail = pool.AvailableToWithdraw(s, null);
                    if (avail <= 0) continue;
                    found += avail * s.GetStatValue(StatDefOf.Nutrition);
                    if (found >= needed) return true;
                }
            }
            return false;
        }

        private bool TrySynthesizeMealAtomic(
            MapComponent_StoragePool pool,
            SMNutritionProfile profile,
            SMNutritionRecipeEntry recipe,
            Pawn consumer,
            bool requirePoolAcceptance,
            out Thing producedMeal,
            out bool poolBlocked)
        {
            producedMeal = null; poolBlocked = false;
            if (recipe?.OutputDef == null || float.IsNaN(recipe.NutritionCost) || float.IsInfinity(recipe.NutritionCost) ||
                recipe.NutritionCost <= 0.001f || recipe.OutputCount <= 0 || recipe.OutputCount > Math.Max(1, recipe.OutputDef.stackLimit))
                return false;
            float needed = recipe.NutritionCost - 0.0001f;
            var planned = new List<(Thing stack, int want, float nut)>(8);
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in pool.GetIndexedStacks())
            {
                if (needed <= 0f) break;
                if (!profile.AllowsIngredient(kv.Key)) continue;
                List<Thing> list = kv.Value;
                for (int i = 0; i < list.Count && needed > 0f; i++)
                {
                    Thing s = list[i];
                    if (s == null || s.Destroyed || !pool.IsStackUsable(s, consumer) || RottableUtility.GetRotStage(s) != RotStage.Fresh) continue;
                    if (!SMNutritionProfile.IsFeedstockAllowedForPawn(s, consumer)) continue;
                    int avail = pool.AvailableToWithdraw(s, null);
                    float nut = s.GetStatValue(StatDefOf.Nutrition);
                    if (avail <= 0 || nut <= 0f) continue;
                    int want = Math.Min(avail, Math.Max(1, Mathf.CeilToInt(Mathf.Max(0f, needed) / nut)));
                    if (want <= 0) continue;
                    planned.Add((s, want, nut));
                    needed -= want * nut;
                }
            }
            if (needed > 0f) return false;

            float withdrawNeeded = recipe.NutritionCost - 0.0001f;
            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            List<ThingDef> usedDefs = new List<ThingDef>(4);
            Thing meal = null;
            bool committed = false;
            try
            {
                for (int i = 0; i < planned.Count && withdrawNeeded > 0f; i++)
                {
                    var p = planned[i];
                    if (p.stack == null || p.stack.Destroyed) continue;
                    int moved = pool.TryWithdrawToContainer(this, p.stack, p.want, temp, out _);
                    if (moved > 0) { withdrawNeeded -= moved * p.nut; if (!usedDefs.Contains(p.stack.def)) usedDefs.Add(p.stack.def); }
                }
                if (withdrawNeeded > 0f) return false;

                meal = ThingMaker.MakeThing(recipe.OutputDef);
                if (meal == null) return false;
                meal.stackCount = Math.Min(Math.Max(1, recipe.OutputCount), Math.Max(1, recipe.OutputDef.stackLimit));
                CompIngredients compIng = meal.TryGetComp<CompIngredients>();
                if (compIng != null) for (int i = 0; i < usedDefs.Count; i++) compIng.RegisterIngredient(usedDefs[i]);

                if (consumer != null)
                {
                    FoodPolicy cp = consumer.foodRestriction?.CurrentFoodPolicy;
                    if ((cp != null && !cp.Allows(meal)) || !FoodUtility.WillEat(consumer, meal, consumer, true, false))
                    { meal.Destroy(DestroyMode.Vanish); meal = null; return false; }
                }
                if (requirePoolAcceptance && (!pool.AllowsIntake(meal) || pool.ComputeAcceptableCount(meal) < meal.stackCount))
                { meal.Destroy(DestroyMode.Vanish); meal = null; poolBlocked = true; return false; }

                producedMeal = meal;
                committed = true;
                try { temp.ClearAndDestroyContents(DestroyMode.Vanish); }
                catch (Exception ex) { Bootstrap.ReportError("NutSynthCleanup", ex); }
                try { ThingDefOf.NutrientPasteDispenser?.building?.soundDispense?.PlayOneShot(new TargetInfo(Position, Map)); }
                catch { }
                return true;
            }
            catch (Exception ex)
            {
                if (!committed && meal != null && !meal.Destroyed) meal.Destroy(DestroyMode.Vanish);
                Bootstrap.ReportError("NutSynthAtomic", ex);
                return false;
            }
            finally
            {
                if (!committed && temp.Count > 0)
                {
                    try
                    {
                        for (int i = temp.Count - 1; i >= 0; i--)
                        {
                            Thing r = temp[i];
                            if (r != null && !r.Destroyed) pool.TryStoreFromOwner(temp, r, r.stackCount);
                        }
                    }
                    catch (Exception ex) { Bootstrap.ReportError("NutSynthRollback", ex); }
                    finally
                    {
                        if (temp.Count > 0) pool.RescueAllFromTempOwner(temp, Position);
                    }
                }
            }
        }

        private void ClearActiveOrder() { activeOrderRecipeId = null; activeOrderIsQueued = false; workTotal = 0f; workRemaining = 0f; }

        private void UpdatePowerDraw(bool working) { if (powerComp != null) powerComp.PowerOutput = working ? -ActivePowerWatts : -StandbyPowerWatts; }

        private void SetStatus(string key, string arg = "") { statusKey = key; statusArg = arg ?? string.Empty; }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            base.DrawAt(drawLoc, flip);
            if (IsBatchWorking && workTotal > 0f)
            {
                GenDraw.DrawFillableBar(new GenDraw.FillableBarRequest
                {
                    center = drawLoc + Vector3.up * 0.1f + new Vector3(0f, 0f, 0.38f),
                    size = new Vector2(0.68f, 0.11f),
                    fillPercent = Progress01,
                    filledMat = SMBarMaterials.NutFilled,
                    unfilledMat = SMBarMaterials.NutUnfilled,
                    margin = 0.04f,
                    rotation = Rot4.North
                });
            }
        }

        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn selPawn)
        {
            foreach (FloatMenuOption opt in base.GetFloatMenuOptions(selPawn)) yield return opt;
            if (selPawn == null || !selPawn.IsColonistPlayerControlled || !IsOperational || SMJobDefOf.SM_TakeSynthesizedMeal == null)
                yield break;
            if (!CanDispenseMainMealForPawn(selPawn, out SMNutritionRecipeEntry recipe)) yield break;
            if (!selPawn.CanReach(InteractionCell, PathEndMode.OnCell, Danger.Deadly)) yield break;

            yield return new FloatMenuOption("SM_NutSynthFloatEat".Translate(recipe.DisplayLabel), () =>
            {
                Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeSynthesizedMeal, this);
                selPawn.jobs?.TryTakeOrderedJob(job, JobTag.Misc);
            });
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos()) yield return g;
            if (Faction != Faction.OfPlayer) yield break;

            yield return new Command_Toggle
            {
                defaultLabel = "SM_NutSynthBatchToggleLabel".Translate(),
                defaultDesc = "SM_NutSynthBatchToggleDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_NutrientSynthesizer", false) ?? BaseContent.BadTex,
                isActive = () => batchEnabled,
                toggleAction = () =>
                {
                    batchEnabled = !batchEnabled;
                    if (!batchEnabled) UpdatePowerDraw(false);
                }
            };

            if (Map != null)
            {
                yield return new Command_Action
                {
                    defaultLabel = "SM_NutSynthOpenPanelLabel".Translate(),
                    defaultDesc = "SM_NutSynthOpenPanelDesc".Translate(),
                    icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_NutrientSynthesizer", false) ?? BaseContent.BadTex,
                    action = () => Dialog_SMControlHub.Open(Map, InteractionCell.InBounds(Map) ? InteractionCell : Position, SMHubSection.Nutrition)
                };
            }
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!string.IsNullOrEmpty(baseStr)) sb.AppendLine(baseStr);

            MapComponent_StoragePool pool = Map != null ? MapComponent_StoragePool.Get(Map) : null;
            SMNutritionRecipeEntry mainRec = pool != null
                ? SMNutritionRegistry.ResolveMainOrDefault(pool.Nutrition.activeMainRecipeId)
                : null;
            sb.AppendLine("SM_NutSynthInspectMain".Translate(mainRec != null ? mainRec.DisplayLabel : "-"));
            sb.AppendLine("SM_NutSynthInspectChipLink".Translate((IsOperational ? "SM_NutSynthChipOnline" : "SM_InspectOffline").Translate()));
            if (IsBatchWorking)
            {
                int pct = Mathf.Clamp(Mathf.RoundToInt(Progress01 * 100f), 0, 100);
                sb.Append("SM_CraftInspectProgress".Translate(statusArg, pct));
            }
            else
            {
                string st = string.IsNullOrEmpty(statusArg) ? statusKey.Translate().ToString() : statusKey.Translate(statusArg).ToString();
                sb.Append(st);
            }
            return sb.ToString().TrimEnd();
        }
    }
}
