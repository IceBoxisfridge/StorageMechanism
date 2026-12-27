using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    /// <summary>
    /// Public Nutrition Synthesizer & Icebox Buff extension API for third-party mods.
    /// Mods can register custom meals, military rations/MREs, or extra blind-box buffs
    /// either via XML (SMNutritionRecipeDef) or via these C# entry points.
    /// </summary>
    public static partial class StorageMechanismAPI
    {
        public static bool RegisterNutritionRecipe(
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
            return SMNutritionRegistry.RegisterExternal(
                id, outputDef, nutritionCost, outputCount, workTicks,
                isPackagedRation, requiredResearch, priority, label, description, sourceMod);
        }

        public static bool UnregisterNutritionRecipe(string id)
            => SMNutritionRegistry.UnregisterExternal(id);

        public static IReadOnlyList<SMNutritionRecipeEntry> GetRegisteredNutritionRecipes()
            => SMNutritionRegistry.GetAll();

        public static bool RegisterIceboxBuff(string hediffDefName)
            => SMIceboxBuffRegistry.RegisterExtraBuff(hediffDefName);

        public static bool HasActiveNutrientSynthesizer(Map map)
            => Building_SMNutrientSynthesizer.FindActiveSynthesizer(map) != null;

        public static int GetActiveNutrientSynthesizerCount(Map map)
            => Building_SMNutrientSynthesizer.CountActiveSynthesizers(map);

        public static bool TryQueuePackagedRation(Map map, string recipeId, int batches)
        {
            if (batches <= 0 || string.IsNullOrWhiteSpace(recipeId)) return false;
            MapComponent_StoragePool pool = GetValidPool(map);
            if (pool == null) return false;
            SMNutritionRecipeEntry entry = SMNutritionRegistry.GetById(recipeId.Trim());
            if (entry == null || entry.OutputDef == null || !entry.IsUnlocked) return false;
            pool.Nutrition.AddBatchOrder(entry.Id, batches);
            return true;
        }

        public static bool TrySynthesizeFood(Map map, string recipeId, int batches, out int totalProduced)
        {
            totalProduced = 0;
            if (batches <= 0 || string.IsNullOrWhiteSpace(recipeId)) return false;
            MapComponent_StoragePool pool = GetValidPool(map);
            if (pool == null || !pool.AllowsAutoWithdraw || !pool.AllowsHopperContactAbsorb) return false;
            Building_SMNutrientSynthesizer synth = Building_SMNutrientSynthesizer.FindActiveSynthesizer(map);
            if (synth == null) return false;
            SMNutritionRecipeEntry entry = SMNutritionRegistry.GetById(recipeId.Trim());
            if (entry == null || entry.OutputDef == null || !entry.IsUnlocked) return false;

            int capped = Math.Min(batches, 100);
            for (int i = 0; i < capped; i++)
            {
                if (!synth.TrySynthesizeToPoolNow(entry, out int made) || made <= 0) break;
                totalProduced += made;
            }
            return totalProduced > 0;
        }
    }
}
