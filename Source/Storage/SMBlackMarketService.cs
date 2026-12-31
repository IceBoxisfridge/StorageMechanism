using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public static partial class SMBlackMarketEngine
    {
        private static ResearchProjectDef cachedTier2Def;

        private sealed class CatalogEntry
        {
            public readonly string DefName;
            public readonly int MinStock;
            public readonly int MaxStock;
            public readonly float Markup;
            public readonly bool Contraband;

            public CatalogEntry(string defName, int minStock, int maxStock, float markup, bool contraband)
            {
                DefName = defName;
                MinStock = minStock;
                MaxStock = maxStock;
                Markup = markup;
                Contraband = contraband;
            }
        }

        private static readonly CatalogEntry[] CuratedCatalog =
        {
            new CatalogEntry("Plasteel", 45, 140, 1.30f, false),
            new CatalogEntry("Gold", 30, 110, 1.35f, false),
            new CatalogEntry("Uranium", 35, 110, 1.30f, false),
            new CatalogEntry("ComponentSpacer", 4, 14, 1.40f, true),
            new CatalogEntry("ComponentIndustrial", 12, 36, 1.25f, false),
            new CatalogEntry("MedicineUltratech", 4, 14, 1.45f, true),
            new CatalogEntry("Neutroamine", 35, 120, 1.25f, false),
            new CatalogEntry("Luciferium", 6, 20, 1.50f, true),
            new CatalogEntry("GoJuice", 8, 24, 1.35f, true),
            new CatalogEntry("WakeUp", 8, 24, 1.35f, true),
            new CatalogEntry("Yayo", 10, 30, 1.30f, true),
            new CatalogEntry("Penoxycyline", 10, 28, 1.25f, false),
            new CatalogEntry("Apparel_PsychicShockLance", 1, 2, 1.45f, true),
            new CatalogEntry("Apparel_PsychicInsanityLance", 1, 2, 1.45f, true),
            new CatalogEntry("BionicEye", 1, 2, 1.40f, true),
            new CatalogEntry("BionicArm", 1, 2, 1.40f, true),
            new CatalogEntry("ArchotechEye", 1, 1, 1.55f, true),
            new CatalogEntry("ArchotechArm", 1, 1, 1.55f, true),
            new CatalogEntry("Hyperweave", 35, 100, 1.35f, false),
            new CatalogEntry("Synthread", 45, 130, 1.25f, false)
        };

        public static bool IsUnlocked()
        {
            if (cachedTier2Def == null) cachedTier2Def = DefDatabase<ResearchProjectDef>.GetNamedSilentFail("SM_Research_Tier2");
            return cachedTier2Def != null && cachedTier2Def.IsFinished;
        }

        public static int GetLocalHour(Map map)
        {
            if (map == null) return 12;
            return GenLocalDate.HourOfDay(map);
        }

        public static SMBlackMarketAccessCheck CheckAccess(Map map, bool requireActiveSession)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (pool == null)
            {
                return new SMBlackMarketAccessCheck { Allowed = false, Reason = SMBlackMarketDenyReason.NoActiveCore };
            }
            SMBlackMarketState st = pool.BlackMarket;
            st.SyncDecay(now);
            int effectiveSessionExpires = st.IsSessionActiveAt(now) ? st.SessionExpiresTick : 0;
            return SMBlackMarketLogic.EvaluateAccess(
                IsUnlocked(),
                pool.HasActiveCore,
                pool.ReadinessMode == SMReadinessMode.EmergencySilent,
                GetLocalHour(map),
                now,
                st.NextCallAllowedTick,
                effectiveSessionExpires,
                requireActiveSession);
        }

        public static long GetPoolSilverCount(MapComponent_StoragePool pool)
        {
            if (pool == null || ThingDefOf.Silver == null) return 0L;
            List<Thing> stacks = pool.GetStacksOfDef(ThingDefOf.Silver);
            if (stacks == null || stacks.Count == 0) return 0L;
            long total = 0L;
            for (int i = 0; i < stacks.Count; i++)
            {
                Thing s = stacks[i];
                if (s != null && !s.Destroyed && pool.IsStackUsable(s, null))
                {
                    total += pool.AvailableToWithdraw(s, null);
                }
            }
            return total;
        }

        public static void TickAutoSchedule(Map map, MapComponent_StoragePool pool, int now)
        {
            if (map == null || map.Disposed || pool == null) return;
            if (!IsUnlocked() || !pool.HasActiveCore || pool.ReadinessMode == SMReadinessMode.EmergencySilent) return;

            SMBlackMarketState st = pool.BlackMarket;
            st.SyncDecay(now);

            if (!st.ScheduleInitialized)
            {
                int initialDelay = SMBlackMarketLogic.RollCooldownTicks(Rand.Value);
                int baseTick = st.IsSessionActiveAt(now) ? st.SessionExpiresTick : now;
                int targetTick = Math.Max(st.NextCallAllowedTick, baseTick + initialDelay);
                st.ScheduleNextOpen(targetTick);
                return;
            }

            if (st.IsSessionActiveAt(now)) return;
            if (now < st.NextCallAllowedTick) return;

            List<SMBlackMarketOffer> generated = GenerateOffers();
            if (generated.Count == 0)
            {
                st.ScheduleNextOpen(now + SMBlackMarketLogic.TicksPerHour);
                return;
            }

            int nextCooldown = SMBlackMarketLogic.RollCooldownTicks(Rand.Value);
            st.SetNewSession(now, generated, nextCooldown, addCallHeat: false);
            pool.RecordAudit(SMAuditKind.BlackMarketTrade, null, generated.Count, "auto_open");
            int openHours = SMBlackMarketLogic.OpenWindowDurationTicks / SMBlackMarketLogic.TicksPerHour;
            Messages.Message("SM_BlackMarketAutoOpenedToast".Translate(generated.Count, openHours),
                MessageTypeDefOf.PositiveEvent, historical: true);
        }

        public static bool TryOpenSession(Map map, out SMBlackMarketAccessCheck check)
        {
            check = CheckAccess(map, requireActiveSession: false);
            if (!check.Allowed) return false;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            List<SMBlackMarketOffer> generated = GenerateOffers();
            if (generated.Count == 0)
            {
                check = new SMBlackMarketAccessCheck { Allowed = false, Reason = SMBlackMarketDenyReason.InvalidOffer };
                return false;
            }
            int nextCooldown = SMBlackMarketLogic.RollCooldownTicks(Rand.Value);
            pool.BlackMarket.SetNewSession(now, generated, nextCooldown, addCallHeat: true);
            pool.RecordAudit(SMAuditKind.BlackMarketTrade, null, generated.Count, "session_open");
            int openHours = SMBlackMarketLogic.OpenWindowDurationTicks / SMBlackMarketLogic.TicksPerHour;
            Messages.Message("SM_BlackMarketAutoOpenedToast".Translate(generated.Count, openHours),
                MessageTypeDefOf.PositiveEvent, historical: true);
            return true;
        }

        private static List<SMBlackMarketOffer> GenerateOffers()
        {
            List<CatalogEntry> candidates = new List<CatalogEntry>(CuratedCatalog.Length);
            for (int i = 0; i < CuratedCatalog.Length; i++)
            {
                ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(CuratedCatalog[i].DefName);
                if (d != null && d.BaseMarketValue > 0f) candidates.Add(CuratedCatalog[i]);
            }
            List<SMBlackMarketOffer> result = new List<SMBlackMarketOffer>(8);
            int targetCount = Math.Min(8, candidates.Count);
            for (int i = 0; i < targetCount; i++)
            {
                int idx = Rand.Range(i, candidates.Count);
                CatalogEntry picked = candidates[idx];
                candidates[idx] = candidates[i];
                candidates[i] = picked;

                ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(picked.DefName);
                if (def == null) continue;
                ThingDef stuff = def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null;
                float mv = def.BaseMarketValue;
                if (stuff != null) mv += stuff.BaseMarketValue * 0.5f;
                int price = SMBlackMarketLogic.ComputeBuyUnitPrice(mv, picked.Markup);
                int stock = Rand.RangeInclusive(picked.MinStock, picked.MaxStock);
                int qVal = -1;
                if (def.HasComp(typeof(CompQuality)))
                {
                    qVal = (int)(Rand.Value < 0.35f ? QualityCategory.Excellent : QualityCategory.Good);
                }
                result.Add(new SMBlackMarketOffer
                {
                    defName = def.defName,
                    stuffDefName = stuff?.defName,
                    qualityValue = qVal,
                    unitPrice = price,
                    stockRemaining = stock,
                    isContraband = picked.Contraband
                });
            }
            return result;
        }

        public static bool IsEligibleForBlackMarketSale(Thing item)
        {
            if (item == null || item.Destroyed || item.def == null || item.stackCount <= 0) return false;
            if (item.def == ThingDefOf.Silver) return false;

            // Reuse S20 Fail-Closed quest/unique/held-content inspection so quest items,
            // cortical stacks, pawns/corpses, and special trade-tagged relics can never be fenced.
            SMOverloadItemFacts facts = SMOverloadProtection.InspectItem(item, item.stackCount);
            if (facts.HasQuestTags || facts.IsQuestReserved || facts.IsQuestLodger ||
                facts.IsPawnOrCorpse || facts.HasHeldContents || facts.IsNonTradeable ||
                facts.HasSpecialTradeTag)
            {
                return false;
            }
            if (item is ThingWithComps twc && twc.AllComps != null)
            {
                for (int i = 0; i < twc.AllComps.Count; i++)
                {
                    ThingComp c = twc.AllComps[i];
                    if (c == null) continue;
                    if (c is CompBiocodable bio && bio.Biocoded) return false;
                    string tn = c.GetType().Name;
                    if (tn.IndexOf("Bladelink", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tn.IndexOf("Relic", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tn.IndexOf("Quest", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return false;
                    }
                }
            }
            return SMBlackMarketLogic.ComputeSellUnitPrice(facts.MarketValue) > 0;
        }

        private static bool tradeInProgress;

        public static SMBlackMarketTradeResult TryBuyOffer(Map map, SMBlackMarketOffer offer, int quantity)
        {
            SMBlackMarketTradeResult res = default(SMBlackMarketTradeResult);
            if (tradeInProgress) { res.DenyReason = SMBlackMarketDenyReason.InvalidOffer; return res; }
            SMBlackMarketAccessCheck access = CheckAccess(map, requireActiveSession: true);
            if (!access.Allowed) { res.DenyReason = access.Reason; return res; }

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            SMBlackMarketState state = pool.BlackMarket;
            if (offer == null || !state.Offers.Contains(offer) || quantity <= 0 || quantity > offer.stockRemaining)
            {
                res.DenyReason = SMBlackMarketDenyReason.InvalidOffer;
                return res;
            }

            ThingDef itemDef = offer.ResolvedDef;
            if (itemDef == null || offer.unitPrice <= 0)
            {
                res.DenyReason = SMBlackMarketDenyReason.InvalidOffer;
                return res;
            }

            long totalCostLong = (long)offer.unitPrice * quantity;
            if (totalCostLong <= 0L || totalCostLong > int.MaxValue)
            {
                res.DenyReason = SMBlackMarketDenyReason.InvalidOffer;
                return res;
            }
            int totalCost = (int)totalCostLong;

            if (GetPoolSilverCount(pool) < totalCost)
            {
                res.DenyReason = SMBlackMarketDenyReason.InsufficientSilver;
                return res;
            }

            ThingDef resolvedStuff = offer.ResolvedStuff;
            if (itemDef.MadeFromStuff && resolvedStuff == null) resolvedStuff = GenStuff.DefaultStuffFor(itemDef);
            int freedSilverSlots = EstimateFreedSlotsForWithdrawal(pool, ThingDefOf.Silver, totalCost);
            if (!CanFitIncoming(pool, itemDef, resolvedStuff, quantity, freedSilverSlots))
            {
                res.DenyReason = SMBlackMarketDenyReason.InsufficientPoolSpace;
                return res;
            }

            ThingOwner<Thing> silverTemp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            ThingOwner<Thing> goodsTemp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            int deposited = 0;
            bool settled = false;

            tradeInProgress = true;
            try
            {
                int withdrawnSilver = WithdrawDefFromPool(pool, ThingDefOf.Silver, totalCost, silverTemp);
                if (withdrawnSilver < totalCost)
                {
                    res.DenyReason = SMBlackMarketDenyReason.InsufficientSilver;
                    return res;
                }

                int stackLimit = Math.Max(1, itemDef.stackLimit);
                int remainCreate = quantity;
                while (remainCreate > 0)
                {
                    int chunk = Math.Min(remainCreate, stackLimit);
                    Thing made = ThingMaker.MakeThing(itemDef, resolvedStuff);
                    if (made == null) break;
                    made.stackCount = chunk;
                    if (offer.HasQuality)
                    {
                        CompQuality cq = made.TryGetComp<CompQuality>();
                        cq?.SetQuality(offer.Quality, ArtGenerationContext.Outsider);
                    }
                    if (!goodsTemp.TryAdd(made, false))
                    {
                        made.Destroy(DestroyMode.Vanish);
                        break;
                    }
                    remainCreate -= chunk;
                }
                if (remainCreate > 0)
                {
                    res.DenyReason = SMBlackMarketDenyReason.InvalidOffer;
                    return res;
                }

                for (int i = goodsTemp.Count - 1; i >= 0; i--)
                {
                    Thing g = goodsTemp[i];
                    if (g == null || g.Destroyed) continue;
                    int moved = pool.TryStoreFromOwner(goodsTemp, g, g.stackCount);
                    if (moved > 0) deposited += moved;
                }

                if (deposited <= 0)
                {
                    res.DenyReason = SMBlackMarketDenyReason.InsufficientPoolSpace;
                    return res;
                }

                // Settle exact deposited count: consume exact paidSilver, refund any remainder safely.
                SettleBuyCommit(map, pool, state, offer, itemDef, totalCost, deposited, goodsTemp, silverTemp, ref res);
                settled = true;
                return res;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("TryBuyOffer", ex);
                if (!settled && deposited > 0)
                {
                    // Goods were already deposited into the pool before the exception; settle
                    // exact cost & stock so neither goods nor silver are ever duplicated.
                    try
                    {
                        SettleBuyCommit(map, pool, state, offer, itemDef, totalCost, deposited, goodsTemp, silverTemp, ref res);
                        settled = true;
                        return res;
                    }
                    catch (Exception settleEx)
                    {
                        Bootstrap.ReportError("TryBuyOfferRecoverySettle", settleEx);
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
                        if (goodsTemp.Count > 0) goodsTemp.ClearAndDestroyContents(DestroyMode.Vanish);
                        ReturnAllToPoolOrRescue(pool, silverTemp);
                    }
                }
                finally { tradeInProgress = false; }
            }
        }

        private static void SettleBuyCommit(
            Map map,
            MapComponent_StoragePool pool,
            SMBlackMarketState state,
            SMBlackMarketOffer offer,
            ThingDef itemDef,
            int totalCost,
            int deposited,
            ThingOwner<Thing> goodsTemp,
            ThingOwner<Thing> silverTemp,
            ref SMBlackMarketTradeResult res)
        {
            if (goodsTemp.Count > 0) goodsTemp.ClearAndDestroyContents(DestroyMode.Vanish);
            long paidSilver = (long)deposited * offer.unitPrice;
            int consumeAmount = (int)Math.Min(totalCost, Math.Max(0L, paidSilver));
            ConsumeExactSilverFromOwner(silverTemp, consumeAmount);
            if (silverTemp.Count > 0) ReturnAllToPoolOrRescue(pool, silverTemp);

            offer.stockRemaining = Math.Max(0, offer.stockRemaining - deposited);
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            float heatGain = SMBlackMarketLogic.ComputeTradeHeatGain(paidSilver, isBuy: true);
            state.RecordTradeMetrics(paidSilver);
            state.AddHeat(now, heatGain);

            res.Success = true;
            res.DenyReason = SMBlackMarketDenyReason.None;
            res.ItemCountMoved = deposited;
            res.SilverMoved = paidSilver;
            res.HeatAdded = heatGain;
            res.NewHeat = state.Heat;

            RunPostTradeBookkeeping(map, pool, itemDef.defName, deposited, "buy:" + paidSilver + "Ag");
            RunPostTradeTraceIsolated(map, pool, now, ref res);
        }
    }
}
