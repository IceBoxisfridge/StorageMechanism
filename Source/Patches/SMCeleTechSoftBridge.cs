using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // 4. Optional soft-reflection bridge for CeleTech Building_ManagedWorkTable (zero hard DLL dependency!).
    internal static class CeleTechSoftBridge
    {
        private enum StepSource { HubInner, Ground, Vault }

        private struct PlannedStep
        {
            public Thing Thing;
            public int Count;
            public StepSource Source;
        }

        private struct StagedEntry
        {
            public Thing Thing;
            public StepSource Source;
            public IntVec3 OriginCell;
        }

        private static FieldInfo sourceBillField;
        private static FieldInfo innerContainerField;
        private static FieldInfo progressField;

        public static void TryApply(Harmony harmony)
        {
            if (!SMFeatureGate.CeleTech) return;
            Type hubType = GenTypes.GetTypeInAnyAssembly("CeleTech.Base.Building_ManagedWorkTable");
            if (hubType == null)
            {
                return;
            }
            BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            sourceBillField = hubType.GetField("sourceBill", flags);
            innerContainerField = hubType.GetField("innerContainer", flags);
            progressField = hubType.GetField("progress", flags);

            MethodInfo countMethod = hubType.GetMethod("CountAvailableFor", flags);
            MethodInfo enoughMethod = hubType.GetMethod("RecipeHasEnoughIngredients", flags);
            MethodInfo consumeMethod = hubType.GetMethod("TryConsumeGatheredMaterials", flags);

            if (sourceBillField == null || innerContainerField == null || progressField == null || progressField.FieldType != typeof(float)
                || countMethod == null || enoughMethod == null || consumeMethod == null)
            {
                return;
            }

            harmony.Patch(countMethod, postfix: new HarmonyMethod(typeof(CeleTechSoftBridge), nameof(CountAvailablePostfix)));
            harmony.Patch(enoughMethod, postfix: new HarmonyMethod(typeof(CeleTechSoftBridge), nameof(RecipeHasEnoughPostfix)));
            harmony.Patch(consumeMethod, prefix: new HarmonyMethod(typeof(CeleTechSoftBridge), nameof(TryConsumePrefix)));
            Log.Message("[StorageMechanism] CeleTech automation hub bridge enabled.");
        }

        private static bool IsValidIngredient(Thing t, IngredientCount ic, Bill bill)
        {
            if (t == null || ic?.filter == null || !ic.filter.Allows(t))
            {
                return false;
            }
            if (bill != null && !ic.IsFixedIngredient && bill.ingredientFilter != null && !bill.ingredientFilter.Allows(t))
            {
                return false;
            }
            return true;
        }

        private static bool GroundUsable(Building hub, Thing t)
        {
            if (t == null || t.Destroyed || !t.Spawned || t.Map != hub.Map || t.IsForbidden(Faction.OfPlayer))
            {
                return false;
            }
            return hub.Map.reservationManager == null || !hub.Map.reservationManager.IsReservedByAnyoneOf(t, Faction.OfPlayer);
        }

        private static void CountAvailablePostfix(Building __instance, IngredientCount ic, ref float __result)
        {
            if (__instance == null || ic?.filter == null || !__instance.Spawned || __instance.Map == null)
            {
                return;
            }
            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(__instance.Map);
                if (pool == null || !pool.AllowsAutoWithdraw || !pool.HasAnyActiveTerminal)
                {
                    return;
                }
                Bill bill = sourceBillField.GetValue(__instance) as Bill;
                float add = 0f;
                foreach (KeyValuePair<ThingDef, List<Thing>> kv in pool.GetIndexedStacks())
                {
                    if (!ic.filter.Allows(kv.Key))
                    {
                        continue;
                    }
                    List<Thing> list = kv.Value;
                    for (int i = 0; i < list.Count; i++)
                    {
                        Thing s = list[i];
                        if (pool.IsStackUsable(s, null) && IsValidIngredient(s, ic, bill))
                        {
                            add += pool.AvailableToWithdraw(s, null);
                        }
                    }
                }
                __result += add;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CeleTechCount", ex);
            }
        }

        private static bool TryPlanHub(
            Building hub,
            Bill bill,
            MapComponent_StoragePool pool,
            List<PlannedStep> plan,
            out bool usesPool,
            out int groundTakes)
        {
            usesPool = false;
            groundTakes = 0;
            RecipeDef recipe = bill?.recipe;
            if (recipe?.ingredients == null || recipe.ingredients.Count == 0)
            {
                return true;
            }

            Dictionary<Thing, int> planned = new Dictionary<Thing, int>(16);
            ThingOwner inner = innerContainerField.GetValue(hub) as ThingOwner;

            for (int k = 0; k < recipe.ingredients.Count; k++)
            {
                IngredientCount ic = recipe.ingredients[k];
                if (ic?.filter == null)
                {
                    continue;
                }
                int rem = Mathf.CeilToInt(ic.GetBaseCount());
                if (rem <= 0)
                {
                    continue;
                }

                if (inner != null)
                {
                    for (int j = inner.Count - 1; j >= 0 && rem > 0; j--)
                    {
                        Thing t = inner[j];
                        if (t == null || t.Destroyed || !IsValidIngredient(t, ic, bill))
                        {
                            continue;
                        }
                        planned.TryGetValue(t, out int used);
                        int avail = t.stackCount - used;
                        if (avail <= 0)
                        {
                            continue;
                        }
                        int take = Math.Min(avail, rem);
                        planned[t] = used + take;
                        plan?.Add(new PlannedStep { Thing = t, Count = take, Source = StepSource.HubInner });
                        rem -= take;
                    }
                }

                if (rem > 0)
                {
                    List<Thing> haulables = hub.Map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver);
                    for (int i = 0; i < haulables.Count && rem > 0; i++)
                    {
                        Thing g = haulables[i];
                        if (!GroundUsable(hub, g) || !IsValidIngredient(g, ic, bill))
                        {
                            continue;
                        }
                        planned.TryGetValue(g, out int used);
                        int avail = g.stackCount - used;
                        if (avail <= 0)
                        {
                            continue;
                        }
                        int take = Math.Min(avail, rem);
                        planned[g] = used + take;
                        plan?.Add(new PlannedStep { Thing = g, Count = take, Source = StepSource.Ground });
                        groundTakes++;
                        rem -= take;
                    }
                }

                if (rem > 0)
                {
                    foreach (KeyValuePair<ThingDef, List<Thing>> kv in pool.GetIndexedStacks())
                    {
                        if (rem <= 0)
                        {
                            break;
                        }
                        if (!ic.filter.Allows(kv.Key))
                        {
                            continue;
                        }
                        List<Thing> bucket = kv.Value;
                        for (int i = 0; i < bucket.Count && rem > 0; i++)
                        {
                            Thing s = bucket[i];
                            if (!pool.IsStackUsable(s, null) || !IsValidIngredient(s, ic, bill))
                            {
                                continue;
                            }
                            int netAvail = pool.AvailableToWithdraw(s, null);
                            planned.TryGetValue(s, out int used);
                            int avail = netAvail - used;
                            if (avail <= 0)
                            {
                                continue;
                            }
                            int take = Math.Min(avail, rem);
                            planned[s] = used + take;
                            plan?.Add(new PlannedStep { Thing = s, Count = take, Source = StepSource.Vault });
                            usesPool = true;
                            rem -= take;
                        }
                    }
                }

                if (rem > 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static void RecipeHasEnoughPostfix(Building __instance, Bill bill, ref bool __result)
        {
            if (__result || __instance == null || bill == null || !__instance.Spawned || __instance.Map == null)
            {
                return;
            }
            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(__instance.Map);
                if (pool == null || !pool.AllowsAutoWithdraw || !pool.HasAnyActiveTerminal)
                {
                    return;
                }
                __result = TryPlanHub(__instance, bill, pool, null, out _, out _);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CeleTechEnough", ex);
            }
        }

        private static bool TryConsumePrefix(Building __instance)
        {
            if (__instance == null || !__instance.Spawned || __instance.Map == null)
            {
                return true;
            }
            Bill bill = sourceBillField.GetValue(__instance) as Bill;
            if (bill?.recipe?.ingredients == null || bill.recipe.ingredients.Count == 0)
            {
                return true;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(__instance.Map);
            if (pool == null || !pool.AllowsAutoWithdraw || !pool.HasAnyActiveTerminal)
            {
                return true;
            }

            ThingOwner<Thing> staging = null;
            List<StagedEntry> staged = new List<StagedEntry>(16);
            bool committed = false;

            try
            {
                List<PlannedStep> plan = new List<PlannedStep>(16);
                if (!TryPlanHub(__instance, bill, pool, plan, out bool usesPool, out int groundTakes))
                {
                    return false; // Skip original: wait for materials.
                }
                for (int i = 0; i < plan.Count; i++)
                {
                    PlannedStep step = plan[i];
                    if (step.Thing != null && SMThingLedgerItemOps.IsUniqueInstance(step.Thing) && step.Count != step.Thing.stackCount)
                    {
                        return false;
                    }
                }
                if (!usesPool && groundTakes == 0)
                {
                    return true;
                }

                staging = new ThingOwner<Thing>(pool);
                for (int i = 0; i < plan.Count; i++)
                {
                    PlannedStep step = plan[i];
                    if (step.Thing == null || step.Thing.Destroyed || step.Count <= 0)
                    {
                        return false;
                    }
                    if (step.Source == StepSource.Vault)
                    {
                        if (SMThingLedgerItemOps.IsUniqueInstance(step.Thing) && step.Count != step.Thing.stackCount)
                        {
                            return false;
                        }
                        int got = pool.TryWithdrawToContainer(__instance, step.Thing, step.Count, staging, out Thing recv);
                        if (recv != null)
                        {
                            staged.Add(new StagedEntry { Thing = recv, Source = StepSource.Vault, OriginCell = IntVec3.Invalid });
                        }
                        if (got < step.Count)
                        {
                            return false;
                        }
                    }
                    else
                    {
                        if (step.Thing.stackCount < step.Count)
                        {
                            return false;
                        }
                        if (SMThingLedgerItemOps.IsUniqueInstance(step.Thing) && step.Count != step.Thing.stackCount)
                        {
                            return false;
                        }
                        IntVec3 cell = step.Source == StepSource.Ground && step.Thing.Spawned ? step.Thing.Position : IntVec3.Invalid;
                        Thing part = step.Thing.SplitOff(step.Count);
                        if (part == null)
                        {
                            return false;
                        }
                        staged.Add(new StagedEntry { Thing = part, Source = step.Source, OriginCell = cell });
                    }
                }

                committed = true;
                staging.ClearAndDestroyContents(DestroyMode.Vanish);
                for (int i = 0; i < staged.Count; i++)
                {
                    if (staged[i].Thing != null && !staged[i].Thing.Destroyed)
                    {
                        staged[i].Thing.Destroy(DestroyMode.Vanish);
                    }
                }
                progressField.SetValue(__instance, 0.001f);
                return false;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CeleTechConsume", ex);
                return false;
            }
            finally
            {
                if (!committed)
                {
                    IntVec3 hubCell = __instance.def.hasInteractionCell ? __instance.InteractionCell : __instance.Position;
                    ThingOwner inner = null;
                    try { inner = innerContainerField.GetValue(__instance) as ThingOwner; } catch { }

                    for (int i = staged.Count - 1; i >= 0; i--)
                    {
                        try
                        {
                            StagedEntry e = staged[i];
                            if (e.Thing == null || e.Thing.Destroyed)
                            {
                                continue;
                            }
                            if (e.Source == StepSource.Vault && staging != null && staging.Contains(e.Thing))
                            {
                                pool.TryStoreFromOwner(staging, e.Thing, e.Thing.stackCount);
                                if (!e.Thing.Destroyed && staging.Contains(e.Thing))
                                {
                                    pool.RescueOrphan(e.Thing, hubCell);
                                }
                            }
                            else if (e.Source == StepSource.HubInner && inner != null)
                            {
                                if (!inner.TryAdd(e.Thing, true))
                                {
                                    pool.RescueOrphan(e.Thing, hubCell);
                                }
                            }
                            else
                            {
                                IntVec3 c = e.OriginCell.IsValid ? e.OriginCell : hubCell;
                                if (__instance.Map == null
                                    || !SMSafeDropResolver.TryResolveDropCell(__instance.Map, c, e.Thing, out IntVec3 safeCell, out _, requireCurrentMap: false)
                                    || !GenPlace.TryPlaceThing(e.Thing, safeCell, __instance.Map, ThingPlaceMode.Direct, pool.LeasePlacement))
                                {
                                    pool.RescueOrphan(e.Thing, c);
                                }
                            }
                        }
                        catch (Exception ex2)
                        {
                            Bootstrap.ReportError("CeleTechRefund", ex2);
                        }
                    }
                    if (staging != null && staging.Count > 0)
                    {
                        pool.RescueAllFromTempOwner(staging, hubCell);
                    }
                }
            }
        }
    }
}
