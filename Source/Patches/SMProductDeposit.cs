using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    [HarmonyPatch]
    internal static class Patch_DirectWorkbenchProductDeposit
    {
        // The recipe's init action owns the product list. Find it without depending on
        // the compiler's display class number or local variable slots.
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (Type nested in typeof(Toils_Recipe).GetNestedTypes(BindingFlags.NonPublic))
            {
                foreach (MethodInfo method in AccessTools.GetDeclaredMethods(nested))
                {
                    if (method.Name.StartsWith("<FinishRecipeAndStartStoringProduct>", StringComparison.Ordinal))
                        yield return method;
                }
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo notify = AccessTools.Method(typeof(QuestManager), nameof(QuestManager.Notify_ThingsProduced),
                new[] { typeof(Pawn), typeof(List<Thing>) });
            var replacement = AccessTools.Method(typeof(Patch_DirectWorkbenchProductDeposit), nameof(NotifyAndDeposit));
            return notify == null ? instructions : instructions.MethodReplacer(notify, replacement);
        }

        private static void NotifyAndDeposit(QuestManager quests, Pawn actor, List<Thing> products)
        {
            quests.Notify_ThingsProduced(actor, products);
            try
            {
                if (actor?.Spawned != true || actor.CurJob?.bill?.GetStoreMode() != BillStoreModeDefOf.BestStockpile) return;
                if (StorageMechanismMod.Settings?.directProductDeposit != true && !SMDirectLinkHelper.HasActiveDirectLinkChip(actor)) return;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(actor.Map);
                if (pool == null || !pool.AllowsHopperContactAbsorb || pool.ActiveUnitCount <= 0) return;

                // Keep the original order. Vanilla handles the first remaining product
                // and drops any others, even when no stockpile is available.
                var pending = new ThingOwner<Thing>(pool, false, LookMode.Deep);
                for (int i = 0; i < products.Count;)
                {
                    Thing product = products[i];
                    if (product == null || product.Destroyed || product.Spawned || product.holdingOwner != null ||
                        product.def.category != ThingCategory.Item || product.stackCount <= 0 ||
                        !pool.AllowsIntake(product) || pool.ComputeAcceptableCount(product) < product.stackCount)
                    {
                        i++;
                        continue;
                    }

                    try
                    {
                        if (pending.TryAdd(product, false))
                            pool.TryStoreFromOwner(pending, product, product.stackCount);
                    }
                    finally
                    {
                        // A rejected stack or partial remainder returns to the vanilla list.
                        // Never hand vanilla a product already held by a core or recovery container.
                        if (pending.Contains(product)) pending.Remove(product);
                        if (product.Destroyed || product.stackCount <= 0 || product.Spawned || product.holdingOwner != null)
                            products.RemoveAt(i);
                        else
                            i++;
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("DirectWorkbenchProductDeposit", ex);
            }
        }
    }
}
