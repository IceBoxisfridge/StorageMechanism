using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public static partial class SMBlackMarketEngine
    {
        public static SMBlackMarketTradeResult TrySellStack(Map map, Thing stack, int quantity)
        {
            SMBlackMarketTradeResult res = default(SMBlackMarketTradeResult);
            if (tradeInProgress) { res.DenyReason = SMBlackMarketDenyReason.InvalidOffer; return res; }
            SMBlackMarketAccessCheck access = CheckAccess(map, requireActiveSession: true);
            if (!access.Allowed) { res.DenyReason = access.Reason; return res; }

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            SMBlackMarketState state = pool.BlackMarket;
            if (stack == null || stack.Destroyed || quantity <= 0 || !IsEligibleForBlackMarketSale(stack) || !pool.IsStackUsable(stack, null))
            {
                res.DenyReason = SMBlackMarketDenyReason.InvalidOffer;
                return res;
            }

            int avail = pool.AvailableToWithdraw(stack, null);
            if (avail < quantity)
            {
                res.DenyReason = SMBlackMarketDenyReason.InsufficientItemStock;
                return res;
            }

            int unitPrice = SMBlackMarketLogic.ComputeSellUnitPrice(stack.MarketValue);
            long payoutLong = (long)unitPrice * quantity;
            if (unitPrice <= 0 || payoutLong <= 0L || payoutLong > int.MaxValue)
            {
                res.DenyReason = SMBlackMarketDenyReason.InvalidOffer;
                return res;
            }
            int payout = (int)payoutLong;

            int silverStackLimit = ThingDefOf.Silver != null ? Math.Max(1, ThingDefOf.Silver.stackLimit) : 500;
            int freedSlots = quantity >= stack.stackCount ? 1 : 0;
            if (!CanFitIncoming(pool, ThingDefOf.Silver, null, payout, freedSlots))
            {
                res.DenyReason = SMBlackMarketDenyReason.InsufficientPoolSpace;
                return res;
            }

            string soldDefName = stack.def.defName;
            ThingOwner<Thing> sellTemp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            ThingOwner<Thing> silverTemp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            int withdrawn = 0;
            int depositedSilver = 0;
            bool settled = false;

            tradeInProgress = true;
            try
            {
                withdrawn = pool.TryWithdrawToContainer(pool, stack, quantity, sellTemp, out _);
                if (withdrawn < quantity)
                {
                    res.DenyReason = SMBlackMarketDenyReason.InsufficientItemStock;
                    return res;
                }

                int remainSilver = payout;
                while (remainSilver > 0)
                {
                    int chunk = Math.Min(remainSilver, silverStackLimit);
                    Thing ag = ThingMaker.MakeThing(ThingDefOf.Silver);
                    if (ag == null) break;
                    ag.stackCount = chunk;
                    if (!silverTemp.TryAdd(ag, false))
                    {
                        ag.Destroy(DestroyMode.Vanish);
                        break;
                    }
                    remainSilver -= chunk;
                }
                if (remainSilver > 0)
                {
                    res.DenyReason = SMBlackMarketDenyReason.InvalidOffer;
                    return res;
                }

                for (int i = silverTemp.Count - 1; i >= 0; i--)
                {
                    Thing ag = silverTemp[i];
                    if (ag == null || ag.Destroyed) continue;
                    int moved = pool.TryStoreFromOwner(silverTemp, ag, ag.stackCount);
                    if (moved > 0) depositedSilver += moved;
                }

                if (depositedSilver <= 0)
                {
                    res.DenyReason = SMBlackMarketDenyReason.InsufficientPoolSpace;
                    return res;
                }

                SettleSellCommit(map, pool, state, soldDefName, withdrawn, payout, sellTemp, silverTemp, ref res);
                settled = true;
                return res;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("TrySellStack", ex);
                if (!settled && depositedSilver > 0)
                {
                    // Silver was already deposited into the pool; finish consuming merchandise
                    // and rescuing any remaining silver payout so free silver is never generated.
                    try
                    {
                        SettleSellCommit(map, pool, state, soldDefName, withdrawn, payout, sellTemp, silverTemp, ref res);
                        settled = true;
                        return res;
                    }
                    catch (Exception settleEx)
                    {
                        Bootstrap.ReportError("TrySellStackRecoverySettle", settleEx);
                    }
                }
                res.DenyReason = SMBlackMarketDenyReason.InvalidOffer;
                return res;
            }
            finally
            {
                try
                {
                    if (!settled)
                    {
                        if (silverTemp.Count > 0) silverTemp.ClearAndDestroyContents(DestroyMode.Vanish);
                        ReturnAllToPoolOrRescue(pool, sellTemp);
                    }
                }
                finally { tradeInProgress = false; }
            }
        }

        private static void SettleSellCommit(
            Map map,
            MapComponent_StoragePool pool,
            SMBlackMarketState state,
            string soldDefName,
            int withdrawn,
            int payout,
            ThingOwner<Thing> sellTemp,
            ThingOwner<Thing> silverTemp,
            ref SMBlackMarketTradeResult res)
        {
            if (silverTemp.Count > 0) ReturnAllToPoolOrRescue(pool, silverTemp);
            sellTemp.ClearAndDestroyContents(DestroyMode.Vanish);

            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            float heatGain = SMBlackMarketLogic.ComputeTradeHeatGain(payout, isBuy: false);
            state.RecordTradeMetrics(payout);
            state.AddHeat(now, heatGain);

            res.Success = true;
            res.DenyReason = SMBlackMarketDenyReason.None;
            res.ItemCountMoved = withdrawn;
            res.SilverMoved = payout;
            res.HeatAdded = heatGain;
            res.NewHeat = state.Heat;

            RunPostTradeBookkeeping(map, pool, soldDefName, withdrawn, "sell:" + payout + "Ag");
            RunPostTradeTraceIsolated(map, pool, now, ref res);
        }

        private static void RunPostTradeBookkeeping(Map map, MapComponent_StoragePool pool, string defName, int count, string detail)
        {
            try
            {
                pool.MarkDirty();
                pool.RecordAudit(SMAuditKind.BlackMarketTrade, defName, count, detail);
                map.resourceCounter?.UpdateResourceCounts();
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("BlackMarketPostBookkeeping", ex);
            }
        }

        private static void RunPostTradeTraceIsolated(Map map, MapComponent_StoragePool pool, int nowTick, ref SMBlackMarketTradeResult res)
        {
            try
            {
                EvaluateAndApplyTrace(map, pool, nowTick, ref res);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("BlackMarketTraceEvaluation", ex);
            }
        }

        private static void EvaluateAndApplyTrace(Map map, MapComponent_StoragePool pool, int nowTick, ref SMBlackMarketTradeResult res)
        {
            SMBlackMarketState state = pool.BlackMarket;
            float preHeat = state.Heat;
            if (!SMBlackMarketLogic.ShouldTriggerTrace(preHeat, nowTick, state.LastTracePenaltyTick, Rand.Value))
            {
                return;
            }

            bool raidSpawned = false;
            try
            {
                IncidentDef raidDef = IncidentDefOf.RaidEnemy;
                if (raidDef != null && raidDef.Worker != null && map != null)
                {
                    IncidentParms parms = StorytellerUtility.DefaultParmsNow(IncidentCategoryDefOf.ThreatBig, map);
                    if (parms != null)
                    {
                        parms.target = map;
                        parms.points = Math.Max(35f, parms.points * SMBlackMarketLogic.ComputeTraceRaidScale(preHeat));
                        parms.forced = true;
                        raidSpawned = raidDef.Worker.TryExecute(parms);
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("BlackMarketTraceRaid", ex);
                raidSpawned = false;
            }

            state.ApplyPostTracePenalty(nowTick, SMBlackMarketLogic.RollCooldownTicks(Rand.Value));
            res.TraceTriggered = true;
            res.RaidSpawned = raidSpawned;
            res.NewHeat = state.Heat;

            pool.RecordAudit(SMAuditKind.BlackMarketTrace, null, (int)Math.Round(preHeat), raidSpawned ? "raid_triggered" : "signal_lockout");
            if (Find.LetterStack != null)
            {
                string title = "SM_BlackMarketTraceTitle".Translate();
                string body = (raidSpawned ? "SM_BlackMarketTraceBodyRaid" : "SM_BlackMarketTraceBodyLockout")
                    .Translate(Math.Round(preHeat).ToString("0"));
                Find.LetterStack.ReceiveLetter(title, body, raidSpawned ? LetterDefOf.ThreatBig : LetterDefOf.NegativeEvent);
            }
        }

        private static bool CanFitIncoming(MapComponent_StoragePool pool, ThingDef def, ThingDef stuff, int quantity, int freedSlots)
        {
            if (pool == null || def == null || quantity <= 0) return false;
            int stackLimit = Math.Max(1, def.stackLimit);
            long mergeCapacity = 0L;
            if (stackLimit > 1)
            {
                List<Thing> existing = pool.GetStacksOfDef(def);
                if (existing != null)
                {
                    for (int i = 0; i < existing.Count; i++)
                    {
                        Thing s = existing[i];
                        if (s == null || s.Destroyed || s.Stuff != stuff || !pool.IsStackUsable(s, null)) continue;
                        if (s.stackCount < stackLimit) mergeCapacity += (stackLimit - s.stackCount);
                    }
                }
            }
            if (mergeCapacity >= quantity) return true;
            if (pool.HasInfiniteCapacity) return true;
            int remaining = (int)(quantity - mergeCapacity);
            int neededSlots = SMBlackMarketLogic.ComputeRequiredSlots(remaining, stackLimit);
            pool.GetTotalSlotStats(out long usedSlots, out long maxSlots);
            long freeSlots = SMCapacityMath.SafeAdd(Math.Max(0L, maxSlots - usedSlots), Math.Max(0, freedSlots));
            return freeSlots >= neededSlots;
        }

        private static int EstimateFreedSlotsForWithdrawal(MapComponent_StoragePool pool, ThingDef def, int withdrawAmount)
        {
            if (pool == null || def == null || withdrawAmount <= 0) return 0;
            List<Thing> stacks = pool.GetStacksOfDef(def);
            if (stacks == null || stacks.Count == 0) return 0;
            int rem = withdrawAmount;
            int freed = 0;
            for (int i = 0; i < stacks.Count && rem > 0; i++)
            {
                Thing s = stacks[i];
                if (s == null || s.Destroyed || !pool.IsStackUsable(s, null)) continue;
                int avail = pool.AvailableToWithdraw(s, pool);
                if (avail <= 0) continue;
                int take = Math.Min(rem, avail);
                if (take >= s.stackCount) freed++;
                rem -= take;
            }
            return freed;
        }

        private static int WithdrawDefFromPool(MapComponent_StoragePool pool, ThingDef targetDef, int needed, ThingOwner<Thing> dest)
        {
            List<Thing> stacks = pool.GetStacksOfDef(targetDef);
            if (stacks == null || stacks.Count == 0) return 0;
            List<Thing> snap = new List<Thing>(stacks);
            int taken = 0;
            for (int i = 0; i < snap.Count && taken < needed; i++)
            {
                Thing s = snap[i];
                if (s == null || s.Destroyed || !pool.IsStackUsable(s, null)) continue;
                int want = Math.Min(needed - taken, pool.AvailableToWithdraw(s, pool));
                if (want <= 0) continue;
                int moved = pool.TryWithdrawToContainer(pool, s, want, dest, out _);
                if (moved > 0) taken += moved;
            }
            return taken;
        }

        private static void ConsumeExactSilverFromOwner(ThingOwner<Thing> silverTemp, int amountToConsume)
        {
            int rem = amountToConsume;
            for (int i = silverTemp.Count - 1; i >= 0 && rem > 0; i--)
            {
                Thing s = silverTemp[i];
                if (s == null || s.Destroyed) continue;
                if (s.stackCount <= rem)
                {
                    rem -= s.stackCount;
                    silverTemp.Remove(s);
                    s.Destroy(DestroyMode.Vanish);
                }
                else
                {
                    Thing spent = s.SplitOff(rem);
                    if (spent != null) spent.Destroy(DestroyMode.Vanish);
                    rem = 0;
                }
            }
        }

        private static void ReturnAllToPoolOrRescue(MapComponent_StoragePool pool, ThingOwner<Thing> temp)
        {
            if (temp == null || temp.Count == 0) return;
            for (int i = temp.Count - 1; i >= 0; i--)
            {
                Thing t = temp[i];
                if (t == null || t.Destroyed) continue;
                pool.TryStoreFromOwner(temp, t, t.stackCount);
            }
            if (temp.Count > 0)
            {
                IntVec3 fallback = pool.GetBlackMarketFallbackCell();
                for (int i = temp.Count - 1; i >= 0; i--)
                {
                    Thing t = temp[i];
                    if (t == null || t.Destroyed) continue;
                    if (!pool.TryRescueOrphan(t, fallback) && pool.RecoveryContainer != null && !ReferenceEquals(t.holdingOwner, pool.RecoveryContainer))
                    {
                        // Guaranteed persistent fallback: retain in RecoveryContainer rather than stranding in unsaved temp.
                        t.holdingOwner?.Remove(t);
                        pool.RecoveryContainer.TryAdd(t, false);
                    }
                }
            }
        }
    }
}
