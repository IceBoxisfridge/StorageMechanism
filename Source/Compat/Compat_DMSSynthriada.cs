using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // Zero-hard-dependency compatibility bridge for The Dead Man's Switch - Synthriada (DMSSR.dll):
    // 1. DMS_GeneFarm (Biological Computing Array Tower) gene theft/strip/copy/mutate/rebuild operations
    //    bypass vanilla search/haul APIs and directly scan map.listerThings + destroy stacks in
    //    DMSSR.Gene.GeneOperationCost.Draw / TryPay. This bridge integrates StorageMechanism's D0 ledger
    //    using a temporary external owner for payment and persistent recovery for failed refunds
    //    so failed refunds always remain persisted and auto-retried by FlushRecoveryBatch.
    // 2. DMSSR.Content.CompTickBackpack.FindFuel scans map.listerThings directly for SiliCompound;
    //    hooked into the demand delivery queue on miss.
    internal static class Compat_DMSSynthriada
    {
        private sealed class TempGenePayHolder : IThingHolder
        {
            private readonly ThingOwner<Thing> innerContainer;

            public TempGenePayHolder()
            {
                innerContainer = new ThingOwner<Thing>(this, false, LookMode.Deep) { dontTickContents = true };
            }

            public IThingHolder ParentHolder => null;
            public ThingOwner<Thing> InnerContainer => innerContainer;
            public ThingOwner GetDirectlyHeldThings() => innerContainer;
            public void GetChildHolders(List<IThingHolder> outChildren)
                => ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, innerContainer);
        }

        private struct GroundTake { public Thing Stack; public IntVec3 OriginCell; public int Count; }
        private struct VaultTake { public Thing Stack; public int Count; }
        private struct StagedEntry { public Thing Item; public Thing SourceGroundStack; public bool FromVault; public IntVec3 OriginCell; }

        internal static int TryApply(Harmony harmony)
        {
            if (harmony == null) return 0;
            int count = 0;
            try
            {
                Type costType = AccessTools.TypeByName("DMSSR.Gene.GeneOperationCost");
                if (costType != null)
                {
                    MethodInfo mTryPay = AccessTools.Method(costType, "TryPay",
                        new[] { typeof(Map), typeof(List<ThingDefCountClass>), typeof(string).MakeByRefType() });
                    if (mTryPay != null && mTryPay.ReturnType == typeof(bool))
                    {
                        harmony.Patch(mTryPay, prefix: new HarmonyMethod(typeof(Compat_DMSSynthriada), nameof(GeneOperationCost_TryPay_Prefix)));
                        count++;
                    }
                    MethodInfo mDraw = AccessTools.Method(costType, "Draw",
                        new[] { typeof(Rect), typeof(Map), typeof(List<ThingDefCountClass>) });
                    if (mDraw != null && mDraw.ReturnType == typeof(void))
                    {
                        harmony.Patch(mDraw, prefix: new HarmonyMethod(typeof(Compat_DMSSynthriada), nameof(GeneOperationCost_Draw_Prefix)));
                        count++;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.DMSSRGeneCost", ex); }

            try
            {
                Type tickType = AccessTools.TypeByName("DMSSR.Content.CompTickBackpack");
                MethodInfo mFuel = tickType != null ? AccessTools.Method(tickType, "FindFuel", new[] { typeof(Pawn) }) : null;
                if (mFuel != null && mFuel.ReturnType == typeof(Thing))
                {
                    harmony.Patch(mFuel, postfix: new HarmonyMethod(typeof(Compat_DMSSynthriada), nameof(TickBackpackFindFuel_Postfix)));
                    count++;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.DMSSRTickBackpack", ex); }
            return count;
        }

        private static bool IsGroundStackUsable(Map map, Thing stack)
            => stack != null && !stack.Destroyed && stack.Spawned && stack.Map == map && stack.stackCount > 0 &&
               (stack.Faction == null || stack.Faction == Faction.OfPlayer) &&
               !stack.IsForbidden(Faction.OfPlayer) && !stack.IsBurning() &&
               !map.reservationManager.IsReserved(stack);

        private static long CountGroundAvailable(Map map, ThingDef def)
        {
            if (map == null || def == null) return 0L;
            List<Thing> list = map.listerThings.ThingsOfDef(def);
            long total = 0L;
            for (int i = 0; i < list.Count; i++)
                if (IsGroundStackUsable(map, list[i])) total += list[i].stackCount;
            return total;
        }

        private static long CountVaultAvailable(MapComponent_StoragePool pool, ThingDef def)
            => pool != null && def != null ? pool.PoolDeliverableCount(null, def, int.MaxValue) : 0L;

        private static bool CanUsePoolForGeneCost(Map map, out MapComponent_StoragePool pool)
        {
            pool = map != null ? MapComponent_StoragePool.Get(map) : null;
            return pool != null && pool.AllowsAutoWithdraw &&
                pool.PersistentRecoveryContainer != null &&
                SMStockAccess.Access(pool, map, null) != null;
        }

        private static void AggregateIngredients(
            List<ThingDefCountClass> ingredients,
            out Dictionary<ThingDef, long> totals,
            out List<ThingDef> order)
        {
            totals = new Dictionary<ThingDef, long>();
            order = new List<ThingDef>(ingredients.Count);
            for (int i = 0; i < ingredients.Count; i++)
            {
                ThingDefCountClass ing = ingredients[i];
                if (ing?.thingDef == null || ing.count <= 0) continue;
                if (!totals.TryGetValue(ing.thingDef, out long cur))
                {
                    totals[ing.thingDef] = ing.count;
                    order.Add(ing.thingDef);
                }
                else totals[ing.thingDef] = cur + ing.count;
            }
        }

        private static bool GeneOperationCost_Draw_Prefix(Rect rect, Map map, List<ThingDefCountClass> ingredients)
        {
            if (map == null || ingredients == null || ingredients.Count == 0) return true;
            if (!CanUsePoolForGeneCost(map, out MapComponent_StoragePool pool)) return true;

            try
            {
                AggregateIngredients(ingredients, out Dictionary<ThingDef, long> requiredTotals, out _);
                TextAnchor prevAnchor = Text.Anchor;
                Color prevColor = GUI.color;
                Text.Anchor = TextAnchor.MiddleLeft;
                try
                {
                    string label = "DMS.GeneFarm.Cost.Label".Translate();
                    float labelWidth = Text.CalcSize(label).x + 10f;
                    Widgets.Label(new Rect(rect.x, rect.y, labelWidth, rect.height), label);
                    float x = rect.x + labelWidth;

                    for (int i = 0; i < ingredients.Count; i++)
                    {
                        ThingDefCountClass ing = ingredients[i];
                        if (ing?.thingDef == null) continue;
                        long totalLong = CountGroundAvailable(map, ing.thingDef) + CountVaultAvailable(pool, ing.thingDef);
                        long totalNeed = requiredTotals.TryGetValue(ing.thingDef, out long agg) ? agg : ing.count;
                        int displayHave = totalLong > int.MaxValue ? int.MaxValue : (int)totalLong;

                        string countText = $"×{ing.count}";
                        Rect itemRect = new Rect(x, rect.y, 27f + Text.CalcSize(countText).x, rect.height);
                        Widgets.ThingIcon(new Rect(itemRect.x, itemRect.y + (itemRect.height - 24f) / 2f, 24f, 24f), ing.thingDef);
                        bool affordable = totalNeed <= int.MaxValue && totalLong >= totalNeed;
                        GUI.color = affordable ? prevColor : ColorLibrary.RedReadable;
                        Widgets.Label(new Rect(itemRect.x + 27f, itemRect.y, itemRect.width - 27f, itemRect.height), countText);
                        GUI.color = prevColor;
                        TooltipHandler.TipRegion(itemRect,
                            "DMS.GeneFarm.Cost.Tooltip".Translate(ing.thingDef.LabelCap, ing.count, displayHave));
                        x = itemRect.xMax + 10f;
                    }
                }
                finally
                {
                    GUI.color = prevColor;
                    Text.Anchor = prevAnchor;
                }
                return false;
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.DMSSRGeneDraw", ex); return true; }
        }

        private static bool GeneOperationCost_TryPay_Prefix(
            Map map, List<ThingDefCountClass> ingredients, ref string reason, ref bool __result)
        {
            if (map == null || ingredients == null || ingredients.Count == 0) return true;
            if (!CanUsePoolForGeneCost(map, out MapComponent_StoragePool pool)) return true;

            ThingOwner<Thing> tempStaging = new TempGenePayHolder().InnerContainer;
            bool mutated = false;
            bool committed = false;
            try
            {
                AggregateIngredients(ingredients, out Dictionary<ThingDef, long> merged, out List<ThingDef> order);
                if (order.Count == 0) return true;

                bool needsVault = false;
                var groundPlan = new List<GroundTake>();
                var vaultPlan = new List<VaultTake>();

                for (int i = 0; i < order.Count; i++)
                {
                    ThingDef def = order[i];
                    long needLong = merged[def];
                    if (needLong > int.MaxValue)
                    {
                        long haveLong = CountGroundAvailable(map, def) + CountVaultAvailable(pool, def);
                        reason = "DMS.GeneFarm.Cost.Missing".Translate(
                            def.LabelCap, int.MaxValue, haveLong > int.MaxValue ? int.MaxValue : (int)haveLong);
                        __result = false;
                        return false;
                    }

                    int need = (int)needLong;
                    int remaining = need;
                    List<Thing> groundStacks = map.listerThings.ThingsOfDef(def);
                    for (int g = 0; g < groundStacks.Count && remaining > 0; g++)
                    {
                        Thing s = groundStacks[g];
                        if (!IsGroundStackUsable(map, s)) continue;
                        int take = Math.Min(remaining, s.stackCount);
                        groundPlan.Add(new GroundTake { Stack = s, OriginCell = s.Position, Count = take });
                        remaining -= take;
                    }

                    if (remaining > 0)
                    {
                        needsVault = true;
                        int allowedFromPool = Math.Min(remaining, Math.Max(0, pool.Surplus(def)));
                        List<Thing> poolStacks = pool.GetStacksOfDef(def);
                        if (poolStacks != null && allowedFromPool > 0)
                        {
                            for (int p = 0; p < poolStacks.Count && allowedFromPool > 0; p++)
                            {
                                Thing ps = poolStacks[p];
                                if (!pool.IsStackUsable(ps, null) || SMThingLedgerItemOps.IsUniqueInstance(ps) ||
                                    !ps.questTags.NullOrEmpty()) continue;
                                int avail = pool.AvailableToWithdraw(ps, null);
                                if (avail <= 0) continue;
                                int take = Math.Min(allowedFromPool, avail);
                                vaultPlan.Add(new VaultTake { Stack = ps, Count = take });
                                allowedFromPool -= take;
                                remaining -= take;
                            }
                        }
                    }

                    if (remaining > 0)
                    {
                        reason = "DMS.GeneFarm.Cost.Missing".Translate(def.LabelCap, need, need - remaining);
                        __result = false;
                        return false;
                    }
                }

                if (!needsVault) return true;

                // Stage the entire payment before consuming any ingredients.
                object token = new object();
                var staged = new List<StagedEntry>(vaultPlan.Count + groundPlan.Count);
                try
                {
                    for (int i = 0; i < vaultPlan.Count; i++)
                    {
                        VaultTake vt = vaultPlan[i];
                        if (pool.ReserveOutgoing(token, vt.Stack, vt.Count) != vt.Count)
                        {
                            reason = "DMS.GeneFarm.Cost.Missing".Translate(vt.Stack.def.LabelCap, (int)merged[vt.Stack.def], 0);
                            __result = false;
                            return false;
                        }
                    }

                    mutated = true;
                    for (int i = 0; i < vaultPlan.Count; i++)
                    {
                        VaultTake vt = vaultPlan[i];
                        int taken = pool.TryWithdrawToContainer(token, vt.Stack, vt.Count, tempStaging, out Thing received);
                        if (received != null)
                            staged.Add(new StagedEntry { Item = received, FromVault = true, OriginCell = IntVec3.Invalid });
                        if (taken != vt.Count ||
                            received == null || !tempStaging.Contains(received))
                        {
                            reason = "DMS.GeneFarm.Cost.Missing".Translate(vt.Stack.def.LabelCap, (int)merged[vt.Stack.def], 0);
                            __result = false;
                            return false;
                        }
                    }

                    for (int i = 0; i < groundPlan.Count; i++)
                    {
                        GroundTake gt = groundPlan[i];
                        if (!IsGroundStackUsable(map, gt.Stack) || gt.Stack.stackCount < gt.Count)
                        {
                            reason = "DMS.GeneFarm.Cost.Missing".Translate(gt.Stack.def.LabelCap, (int)merged[gt.Stack.def], 0);
                            __result = false;
                            return false;
                        }
                        Thing split = gt.Stack.SplitOff(gt.Count);
                        if (split != null)
                            staged.Add(new StagedEntry { Item = split, SourceGroundStack = gt.Stack, FromVault = false, OriginCell = gt.OriginCell });
                        if (split == null || split.Destroyed || split.stackCount != gt.Count ||
                            !tempStaging.TryAdd(split, canMergeWithExistingStacks: false))
                        {
                            reason = "DMS.GeneFarm.Cost.Missing".Translate(gt.Stack.def.LabelCap, (int)merged[gt.Stack.def], 0);
                            __result = false;
                            return false;
                        }
                    }

                    committed = true;
                    reason = null;
                    __result = true;
                    DestroyCommittedEntries(pool, map, tempStaging, staged);
                    return false;
                }
                finally
                {
                    try { pool.ReleaseOutgoing(token); }
                    catch (Exception relEx) { Bootstrap.ReportError("CompatDemand.DMSSRGeneRelease", relEx); }
                    try
                    {
                        if (!committed) RefundStagedEntries(pool, map, tempStaging, staged);
                    }
                    finally
                    {
                        pool.RescueAllFromTempOwner(tempStaging, map.Center);
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CompatDemand.DMSSRGenePay", ex);
                if (committed) { reason = null; __result = true; return false; }
                if (mutated) { reason = "DMS.GeneFarm.Cost.Missing".Translate("?", 0, 0); __result = false; return false; }
                return true;
            }
        }

        private static void DestroyCommittedEntries(MapComponent_StoragePool pool, Map map, ThingOwner<Thing> staging, List<StagedEntry> staged)
        {
            for (int i = staged.Count - 1; i >= 0; i--)
            {
                Thing item = staged[i].Item;
                if (item == null) continue;
                pool.MarkPendingBurn(item);
                try { if (!item.Destroyed) item.Destroy(DestroyMode.Vanish); }
                catch (Exception ex) { Bootstrap.ReportError("CompatDemand.DMSSRGeneDestroy", ex); }
                if (!item.Destroyed)
                {
                    // Preserve pending burns for FlushRecoveryBatch, including when Destroy detached the item.
                    pool.RescueOrphan(item, map.Center);
                }
                else
                {
                    pool.ClearPendingBurn(item);
                    try { if (staging.Contains(item)) staging.Remove(item); }
                    catch (Exception ex) { Bootstrap.ReportError("CompatDemand.DMSSRGeneDestroyRem", ex); }
                }
            }
        }

        private static void RefundStagedEntries(
            MapComponent_StoragePool pool, Map map, ThingOwner<Thing> staging, List<StagedEntry> staged)
        {
            for (int i = staged.Count - 1; i >= 0; i--)
            {
                StagedEntry entry = staged[i];
                Thing item = entry.Item;
                try
                {
                    if (item.Destroyed || item.Spawned || item.stackCount <= 0) continue;
                    if (entry.FromVault && staging.Contains(item))
                        pool.TryStoreFromOwner(staging, item, item.stackCount);

                    if (item.Destroyed || item.Spawned || item.stackCount <= 0 ||
                        (item.holdingOwner != null && item.holdingOwner != staging)) continue;

                    if (staging.Contains(item)) staging.Remove(item);
                    Thing orig = entry.SourceGroundStack;
                    if (!entry.FromVault && orig != null && orig != item && orig.Spawned && orig.Map == map &&
                        orig.CanStackWith(item) && orig.TryAbsorbStack(item, respectStackLimit: true)) continue;

                    if (!item.Destroyed && item.stackCount > 0 && item.holdingOwner == null)
                    {
                        IntVec3 cell = entry.OriginCell.IsValid && entry.OriginCell.InBounds(map)
                            ? entry.OriginCell : map.Center;
                        GenPlace.TryPlaceThing(item, cell, map, ThingPlaceMode.Near, pool.LeasePlacement);
                    }
                }
                catch (Exception ex) { Bootstrap.ReportError("CompatDemand.DMSSRGeneRefund", ex); }
                finally
                {
                    if (item.holdingOwner == null && !item.Spawned && !item.Destroyed && item.stackCount > 0)
                        pool.RescueOrphan(item, map.Center);
                }
            }
        }

        private static void TickBackpackFindFuel_Postfix(Thing __result, Pawn pawn)
        {
            if (pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || pawn.Map == null) return;
            try
            {
                var pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled) return;
                if (__result != null) { pool.ResolveDemand(pawn, __result.def); return; }
                ThingDef sili = DefDatabase<ThingDef>.GetNamedSilentFail("SiliCompound");
                if (sili == null || !pool.CanAcceptDemandMaterial(sili) || pool.PoolDeliverableCount(pawn, sili, 1) <= 0)
                    return;
                pool.NoteFixedDemand(pawn, sili, Math.Min(10, sili.stackLimit), minCount: 1);
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatDemand.DMSSRTickFuelPost", ex); }
        }
    }
}
