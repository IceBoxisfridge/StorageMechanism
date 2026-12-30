using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    /// <summary>
    /// XML-extensible nutrition recipe Def for Building_SMNutrientSynthesizer.
    /// Third-party mods can register new meals or packaged military rations via pure XML.
    /// </summary>
    public class SMNutritionRecipeDef : Def
    {
        public ThingDef outputThingDef;
        public int outputCount = 1;
        public float nutritionCost = 0.50f;
        public int workTicks = 240;
        public bool isPackagedRation = false;
        public ResearchProjectDef requiredResearch;
        public int priority = 50;
        public string sourceModLabel;
    }

    public sealed class SMNutritionRecipeEntry
    {
        public string Id;
        public string Label;
        public string Description;
        public ThingDef OutputDef;
        public int OutputCount;
        public float NutritionCost;
        public int WorkTicks;
        public bool IsPackagedRation;
        public ResearchProjectDef RequiredResearch;
        public int Priority;
        public string SourceMod;
        public bool IsExternalApi;

        public string DisplayLabel => !string.IsNullOrEmpty(Label) ? Label : (OutputDef != null ? OutputDef.LabelCap.ToString() : Id);
        public bool IsUnlocked => RequiredResearch == null || RequiredResearch.IsFinished;
    }

    public static class SMNutritionRegistry
    {
        private static readonly Dictionary<string, SMNutritionRecipeEntry> ExternalRecipes =
            new Dictionary<string, SMNutritionRecipeEntry>(StringComparer.Ordinal);
        private static readonly List<SMNutritionRecipeEntry> CachedAll = new List<SMNutritionRecipeEntry>();
        private static bool cacheDirty = true;

        public static bool RegisterExternal(
            string id,
            ThingDef outputDef,
            float nutritionCost,
            int outputCount = 1,
            int workTicks = 240,
            bool isPackagedRation = false,
            ResearchProjectDef requiredResearch = null,
            int priority = 50,
            string label = null,
            string description = null,
            string sourceMod = null)
        {
            if (string.IsNullOrWhiteSpace(id) || outputDef == null) return false;
            if (float.IsNaN(nutritionCost) || float.IsInfinity(nutritionCost) || nutritionCost <= 0.001f) return false;
            int maxStack = Math.Max(1, outputDef.stackLimit);
            if (outputCount <= 0 || outputCount > maxStack) return false;
            string cleanId = id.Trim();
            ExternalRecipes[cleanId] = new SMNutritionRecipeEntry
            {
                Id = cleanId,
                Label = string.IsNullOrWhiteSpace(label) ? outputDef.LabelCap.ToString() : label.Trim(),
                Description = description ?? outputDef.description ?? string.Empty,
                OutputDef = outputDef,
                OutputCount = Math.Max(1, outputCount),
                NutritionCost = Math.Max(0.05f, nutritionCost),
                WorkTicks = Math.Max(30, workTicks),
                IsPackagedRation = isPackagedRation,
                RequiredResearch = requiredResearch,
                Priority = priority,
                SourceMod = string.IsNullOrWhiteSpace(sourceMod) ? "API" : sourceMod.Trim(),
                IsExternalApi = true
            };
            cacheDirty = true;
            return true;
        }

        public static bool UnregisterExternal(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            bool removed = ExternalRecipes.Remove(id.Trim());
            if (removed) cacheDirty = true;
            return removed;
        }

        public static void MarkDirty() => cacheDirty = true;

        public static IReadOnlyList<SMNutritionRecipeEntry> GetAll()
        {
            if (!cacheDirty && CachedAll.Count > 0) return CachedAll;
            CachedAll.Clear();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            List<SMNutritionRecipeDef> xmlDefs = DefDatabase<SMNutritionRecipeDef>.AllDefsListForReading;
            if (xmlDefs != null)
            {
                for (int i = 0; i < xmlDefs.Count; i++)
                {
                    SMNutritionRecipeDef d = xmlDefs[i];
                    if (d == null || string.IsNullOrEmpty(d.defName) || d.outputThingDef == null ||
                        float.IsNaN(d.nutritionCost) || float.IsInfinity(d.nutritionCost) || d.nutritionCost <= 0.001f)
                        continue;
                    int maxStack = Math.Max(1, d.outputThingDef.stackLimit);
                    if (d.outputCount <= 0 || d.outputCount > maxStack) continue;
                    if (!seen.Add(d.defName)) continue;
                    string src = !string.IsNullOrEmpty(d.sourceModLabel)
                        ? d.sourceModLabel
                        : (d.modContentPack != null ? d.modContentPack.Name : "Core");
                    CachedAll.Add(new SMNutritionRecipeEntry
                    {
                        Id = d.defName,
                        Label = d.label ?? d.outputThingDef.LabelCap.ToString(),
                        Description = d.description ?? d.outputThingDef.description ?? string.Empty,
                        OutputDef = d.outputThingDef,
                        OutputCount = Math.Max(1, d.outputCount),
                        NutritionCost = Math.Max(0.05f, d.nutritionCost),
                        WorkTicks = Math.Max(30, d.workTicks),
                        IsPackagedRation = d.isPackagedRation,
                        RequiredResearch = d.requiredResearch,
                        Priority = d.priority,
                        SourceMod = src,
                        IsExternalApi = false
                    });
                }
            }

            foreach (KeyValuePair<string, SMNutritionRecipeEntry> kv in ExternalRecipes)
            {
                if (kv.Value?.OutputDef == null) continue;
                if (seen.Contains(kv.Key)) continue;
                seen.Add(kv.Key);
                CachedAll.Add(kv.Value);
            }

            CachedAll.Sort((a, b) =>
            {
                int cmp = b.Priority.CompareTo(a.Priority);
                return cmp != 0 ? cmp : string.Compare(a.Id, b.Id, StringComparison.Ordinal);
            });
            cacheDirty = false;
            return CachedAll;
        }

        public static SMNutritionRecipeEntry GetById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            IReadOnlyList<SMNutritionRecipeEntry> all = GetAll();
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Id == id) return all[i];
            }
            return null;
        }

        public static SMNutritionRecipeEntry ResolveMainOrDefault(string id)
        {
            SMNutritionRecipeEntry chosen = GetById(id);
            if (chosen != null && chosen.OutputDef != null && chosen.OutputDef.IsNutritionGivingIngestible && chosen.IsUnlocked)
                return chosen;
            SMNutritionRecipeEntry icebox = GetById("SM_NutRec_IceboxPaste");
            if (icebox != null && icebox.OutputDef != null && icebox.OutputDef.IsNutritionGivingIngestible && icebox.IsUnlocked)
                return icebox;
            IReadOnlyList<SMNutritionRecipeEntry> all = GetAll();
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].OutputDef != null && all[i].OutputDef.IsNutritionGivingIngestible && all[i].IsUnlocked)
                    return all[i];
            }
            return null;
        }
    }

    public enum SMNutritionPresetKind
    {
        IceboxDaily = 0,
        HighMorale = 1,
        ExpeditionRations = 2
    }

    public sealed class SMNutritionOrder : IExposable
    {
        public string recipeId;
        public int queuedCount;
        public int maintainTarget;

        public void ExposeData()
        {
            Scribe_Values.Look(ref recipeId, "recipeId");
            Scribe_Values.Look(ref queuedCount, "queuedCount", 0);
            Scribe_Values.Look(ref maintainTarget, "maintainTarget", 0);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                queuedCount = Math.Max(0, Math.Min(9999, queuedCount));
                maintainTarget = Math.Max(0, Math.Min(9999, maintainTarget));
            }
        }
    }

    public sealed class SMNutritionProfile : IExposable
    {
        public const string DefaultMainRecipeId = "SM_NutRec_IceboxPaste";

        public string activeMainRecipeId = DefaultMainRecipeId;
        public bool allowHumanMeat = false;
        public bool allowInsectMeat = false;
        public bool allowPlants = true;
        public bool allowMeat = true;
        public bool allowAnimalProducts = true;
        public bool showProductionNotice = true;
        public bool iceboxPolicyMigrated = false;
        public HashSet<string> forbiddenIngredientDefs = new HashSet<string>(StringComparer.Ordinal);
        public List<SMNutritionOrder> orders = new List<SMNutritionOrder>();

        public void ExposeData()
        {
            Scribe_Values.Look(ref activeMainRecipeId, "activeMainRecipeId", DefaultMainRecipeId);
            Scribe_Values.Look(ref allowHumanMeat, "allowHumanMeat", false);
            Scribe_Values.Look(ref allowInsectMeat, "allowInsectMeat", false);
            Scribe_Values.Look(ref allowPlants, "allowPlants", true);
            Scribe_Values.Look(ref allowMeat, "allowMeat", true);
            Scribe_Values.Look(ref allowAnimalProducts, "allowAnimalProducts", true);
            Scribe_Values.Look(ref showProductionNotice, "showProductionNotice", true);
            Scribe_Values.Look(ref iceboxPolicyMigrated, "iceboxPolicyMigrated", false);
            Scribe_Collections.Look(ref forbiddenIngredientDefs, "forbiddenIngredientDefs", LookMode.Value);
            Scribe_Collections.Look(ref orders, "orders", LookMode.Deep);
            forbiddenIngredientDefs ??= new HashSet<string>(StringComparer.Ordinal);
            orders ??= new List<SMNutritionOrder>();
            if (string.IsNullOrEmpty(activeMainRecipeId)) activeMainRecipeId = DefaultMainRecipeId;
        }

        public bool IsIngredientForbiddenByDef(string defName)
            => !string.IsNullOrEmpty(defName) && forbiddenIngredientDefs != null && forbiddenIngredientDefs.Contains(defName);

        public void SetIngredientAllowed(string defName, bool allowed)
        {
            if (string.IsNullOrEmpty(defName)) return;
            forbiddenIngredientDefs ??= new HashSet<string>(StringComparer.Ordinal);
            if (allowed) forbiddenIngredientDefs.Remove(defName);
            else forbiddenIngredientDefs.Add(defName);
        }

        public static bool IsRawFeedstockDef(ThingDef def)
        {
            if (def == null || def.IsDrug || def.ingestible == null) return false;
            FoodTypeFlags ft = def.ingestible.foodType;
            if ((ft & (FoodTypeFlags.Meal | FoodTypeFlags.Processed | FoodTypeFlags.Kibble | FoodTypeFlags.Liquor)) != 0)
                return false;
            if (!Building_NutrientPasteDispenser.IsAcceptableFeedstock(def)) return false;
            IReadOnlyList<SMNutritionRecipeEntry> all = SMNutritionRegistry.GetAll();
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i]?.OutputDef == def) return false;
            }
            return true;
        }

        public bool AllowsIngredient(ThingDef def)
        {
            if (!IsRawFeedstockDef(def)) return false;
            if (IsIngredientForbiddenByDef(def.defName)) return false;

            MeatSourceCategory meatCat = FoodUtility.GetMeatSourceCategory(def);
            if (meatCat == MeatSourceCategory.Humanlike && !allowHumanMeat) return false;
            if (meatCat == MeatSourceCategory.Insect && !allowInsectMeat) return false;

            FoodTypeFlags ft = def.ingestible != null ? def.ingestible.foodType : FoodTypeFlags.None;
            bool isMeat = (ft & FoodTypeFlags.Meat) != 0;
            bool isPlant = (ft & (FoodTypeFlags.VegetableOrFruit | FoodTypeFlags.Seed | FoodTypeFlags.Plant | FoodTypeFlags.Fungus)) != 0;
            bool isAnimalProd = (ft & FoodTypeFlags.AnimalProduct) != 0;

            if (isMeat && !allowMeat) return false;
            if (isPlant && !allowPlants) return false;
            if (isAnimalProd && !allowAnimalProducts) return false;
            return true;
        }

        // Calculates target unit count for (colonists x days x 1.8 nutrition/day x safetyMargin), rounded to batch multiples.
        public static int ComputeRationTargetForExpedition(float singleItemNutrition, int batchOutputCount, int colonists, int days, float safetyFactor = 1.15f)
        {
            if (singleItemNutrition <= 0.001f || colonists <= 0 || days <= 0) return 0;
            int batch = Math.Max(1, batchOutputCount);
            float totalNutrition = colonists * days * 1.8f * Math.Max(1f, safetyFactor);
            int rawUnits = (int)Math.Ceiling(totalNutrition / singleItemNutrition);
            int batches = Math.Max(1, (rawUnits + batch - 1) / batch);
            return Math.Min(9999, batches * batch);
        }

        public int ClearAllMaintainTargets()
        {
            int cleared = 0;
            if (orders == null) return 0;
            for (int i = 0; i < orders.Count; i++)
            {
                if (orders[i] != null && orders[i].maintainTarget > 0)
                {
                    orders[i].maintainTarget = 0;
                    cleared++;
                }
            }
            return cleared;
        }

        public int ApplyPreset(SMNutritionPresetKind preset)
        {
            int clearedMaintain = 0;
            switch (preset)
            {
                case SMNutritionPresetKind.HighMorale:
                    activeMainRecipeId = SMNutritionRegistry.GetById("SM_NutRec_LavishMeal")?.IsUnlocked == true
                        ? "SM_NutRec_LavishMeal"
                        : "SM_NutRec_FineMeal";
                    allowHumanMeat = false;
                    allowInsectMeat = false;
                    allowPlants = true;
                    allowMeat = true;
                    allowAnimalProducts = true;
                    clearedMaintain = ClearAllMaintainTargets();
                    break;
                case SMNutritionPresetKind.ExpeditionRations:
                    activeMainRecipeId = DefaultMainRecipeId;
                    allowHumanMeat = false;
                    allowInsectMeat = false;
                    allowPlants = true;
                    allowMeat = true;
                    allowAnimalProducts = true;
                    clearedMaintain = ClearAllMaintainTargets();
                    SMNutritionRecipeEntry rationRec = SMNutritionRegistry.GetById("SM_NutRec_SurvivalPack")?.IsUnlocked == true
                        ? SMNutritionRegistry.GetById("SM_NutRec_SurvivalPack")
                        : SMNutritionRegistry.GetById("SM_NutRec_Pemmican");
                    if (rationRec?.OutputDef != null)
                    {
                        float singleNut = rationRec.OutputDef.GetStatValueAbstract(StatDefOf.Nutrition);
                        int targetUnits = ComputeRationTargetForExpedition(singleNut > 0f ? singleNut : 0.9f, rationRec.OutputCount, 5, 4, 1.15f);
                        SetMaintainTarget(rationRec.Id, targetUnits);
                    }
                    break;
                default:
                    activeMainRecipeId = DefaultMainRecipeId;
                    allowHumanMeat = false;
                    allowInsectMeat = false;
                    allowPlants = true;
                    allowMeat = true;
                    allowAnimalProducts = true;
                    clearedMaintain = ClearAllMaintainTargets();
                    break;
            }
            return clearedMaintain;
        }

        public SMNutritionOrder FindOrder(string recipeId)
        {
            if (string.IsNullOrEmpty(recipeId) || orders == null) return null;
            for (int i = 0; i < orders.Count; i++)
            {
                if (orders[i] != null && orders[i].recipeId == recipeId) return orders[i];
            }
            return null;
        }

        public SMNutritionOrder GetOrCreateOrder(string recipeId)
        {
            SMNutritionOrder existing = FindOrder(recipeId);
            if (existing != null) return existing;
            orders ??= new List<SMNutritionOrder>();
            var created = new SMNutritionOrder { recipeId = recipeId };
            orders.Add(created);
            return created;
        }

        public void AddBatchOrder(string recipeId, int delta)
        {
            if (string.IsNullOrEmpty(recipeId) || delta <= 0) return;
            SMNutritionOrder o = GetOrCreateOrder(recipeId);
            o.queuedCount = (int)Math.Min(9999L, (long)o.queuedCount + delta);
        }

        public void SetMaintainTarget(string recipeId, int target)
        {
            if (string.IsNullOrEmpty(recipeId)) return;
            SMNutritionOrder o = GetOrCreateOrder(recipeId);
            o.maintainTarget = Math.Max(0, Math.Min(9999, target));
        }

        public void ClearQueued(string recipeId)
        {
            SMNutritionOrder o = FindOrder(recipeId);
            if (o != null) o.queuedCount = 0;
        }

        public static bool IsFeedstockAllowedForPawn(Thing stack, Pawn consumer)
        {
            if (consumer == null || stack == null || !SMFeatureGate.Ideology || consumer.Ideo == null) return true;
            try
            {
                if (FoodUtility.IsHumanlikeCorpseOrHumanlikeMeatOrIngredient(stack) &&
                    !new HistoryEvent(HistoryEventDefOf.AteHumanMeat, consumer.Named(HistoryEventArgsNames.Doer)).DoerWillingToDo())
                    return false;
                FoodKind kind = FoodUtility.GetFoodKind(stack);
                if (kind == FoodKind.Meat &&
                    !new HistoryEvent(HistoryEventDefOf.AteMeat, consumer.Named(HistoryEventArgsNames.Doer)).DoerWillingToDo())
                    return false;
                if (kind == FoodKind.NonMeat &&
                    !new HistoryEvent(HistoryEventDefOf.AteNonMeat, consumer.Named(HistoryEventArgsNames.Doer)).DoerWillingToDo())
                    return false;
                HistoryEventDef insectEv = DefDatabase<HistoryEventDef>.GetNamedSilentFail("AteInsectMeatDirect");
                if (insectEv != null && FoodUtility.GetMeatSourceCategory(stack.def) == MeatSourceCategory.Insect &&
                    !new HistoryEvent(insectEv, consumer.Named(HistoryEventArgsNames.Doer)).DoerWillingToDo())
                    return false;
            }
            catch { return false; }
            return true;
        }

        public static bool CanPoolAcceptRecipeOutput(MapComponent_StoragePool pool, SMNutritionRecipeEntry recipe)
        {
            if (pool == null || recipe?.OutputDef == null) return false;
            if (!pool.AllowsHopperContactAbsorb || pool.ActiveUnitCount <= 0) return false;
            if (pool.IntakeFilter != null && !pool.IntakeFilter.Allows(recipe.OutputDef)) return false;
            if (pool.HasInfiniteCapacity) return true;
            pool.GetTotalSlotStats(out long used, out long total);
            if (used < total) return true;
            List<Thing> stacks = pool.GetStacksOfDef(recipe.OutputDef);
            int limit = Math.Max(1, recipe.OutputDef.stackLimit);
            int need = Math.Max(1, recipe.OutputCount);
            if (stacks != null)
            {
                int spare = 0;
                for (int i = 0; i < stacks.Count; i++)
                {
                    Thing s = stacks[i];
                    if (s != null && !s.Destroyed && s.stackCount < limit)
                    {
                        spare += limit - s.stackCount;
                        if (spare >= need) return true;
                    }
                }
            }
            return false;
        }
    }
}
