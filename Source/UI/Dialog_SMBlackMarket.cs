using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // S33 Nighttime Black Market Radio UI:
    // Displays night window status, pool Silver balance, persistent trace heat gauge & risk %,
    // broadcast call cooldown, and D0 atomic Buy Contraband / Sell Surplus tabs.
    public sealed class Dialog_SMBlackMarket : SMScrollableWindow
    {
        private readonly Map map;
        private int activeTab; // 0 = Buy, 1 = Sell
        private string searchText = string.Empty;
        private Vector2 buyScroll;
        private Vector2 sellScroll;

        private readonly List<Thing> sellCandidates = new List<Thing>(32);
        private long cachedPoolRev = -1;
        private string cachedSearch;

        private static readonly Color BgPanel = new Color(0.08f, 0.10f, 0.12f, 0.92f);
        private static readonly Color BorderCol = new Color(0.28f, 0.34f, 0.40f, 0.90f);
        private static readonly Color RowAlt = new Color(1f, 1f, 1f, 0.04f);
        private static readonly Color ColCold = new Color(0.32f, 0.80f, 0.48f);
        private static readonly Color ColElevated = new Color(0.95f, 0.78f, 0.24f);
        private static readonly Color ColHigh = new Color(0.95f, 0.50f, 0.20f);
        private static readonly Color ColCritical = new Color(0.95f, 0.28f, 0.28f);
        private static readonly Color ColMuted = new Color(0.65f, 0.68f, 0.72f);

        public override Vector2 InitialSize => new Vector2(840f, 620f);

        public Dialog_SMBlackMarket(Map map)
        {
            this.map = map;
            doCloseX = true;
            doCloseButton = true;
            draggable = true;
            resizeable = true;
            absorbInputAroundWindow = false;
        }

        public static Command_Action CreateOpenBlackMarketGizmo(Map map)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            float heat = 0f;
            if (pool != null)
            {
                pool.BlackMarket.SyncDecay(now);
                heat = pool.BlackMarket.Heat;
            }
            string desc = heat >= 1f
                ? "SM_BlackMarketGizmoDescHeat".Translate(Mathf.RoundToInt(heat), SMBlackMarketLogic.GetHeatTierKey(SMBlackMarketLogic.GetHeatTier(heat)).Translate())
                : "SM_BlackMarketGizmoDesc".Translate();
            return new Command_Action
            {
                defaultLabel = "SM_BlackMarketGizmoLabel".Translate(),
                defaultDesc = desc,
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_Terminal", false) ?? BaseContent.BadTex,
                action = delegate
                {
                    if (map != null) Find.WindowStack.Add(new Dialog_SMBlackMarket(map));
                }
            };
        }

        protected override void DrawContents(Rect inRect)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (map == null || map.Disposed || (Find.CurrentMap != null && map != Find.CurrentMap) || pool == null)
            {
                Close();
                return;
            }

            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            SMBlackMarketEngine.TickAutoSchedule(map, pool, now);
            SMBlackMarketState state = pool.BlackMarket;
            state.SyncDecay(now);

            float y = inRect.y;

            // Header bar: Title + Random Schedule Window Status
            Text.Font = GameFont.Medium;
            string title = "SM_BlackMarketTitle".Translate();
            if (Find.Maps != null && Find.Maps.Count > 1 && map.Parent != null) title += " · " + map.Parent.LabelCap;
            Widgets.Label(new Rect(inRect.x, y, 400f, 32f), title);
            Text.Font = GameFont.Small;

            bool isOpen = state.IsSessionActiveAt(now);
            long silver = SMBlackMarketEngine.GetPoolSilverCount(pool);

            GUI.color = isOpen ? ColCold : ColElevated;
            Text.Anchor = TextAnchor.MiddleRight;
            string timeLabel;
            if (isOpen)
            {
                timeLabel = "SM_BlackMarketWindowOpen".Translate(FormatHours(state.SessionExpiresTick - now));
            }
            else if (state.CooldownTicksRemaining(now) > 0)
            {
                timeLabel = "SM_BlackMarketWindowCooldown".Translate(FormatWaitDuration(state.CooldownTicksRemaining(now)));
            }
            else
            {
                timeLabel = FormatDenyReason(SMBlackMarketEngine.CheckAccess(map, requireActiveSession: false));
            }
            Widgets.Label(new Rect(inRect.x + 360f, y, inRect.width - 392f, 28f), timeLabel);
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = Color.white;
            y += 34f;

            // Status & Heat panel
            Rect statusRect = new Rect(inRect.x, y, inRect.width, 74f);
            DrawPanel(statusRect);
            DrawHeatAndCallPanel(statusRect.ContractedBy(8f), pool, state, now, silver);
            y += 82f;

            // Tab buttons + search bar
            Rect tabBuyRect = new Rect(inRect.x, y, 160f, 28f);
            Rect tabSellRect = new Rect(inRect.x + 168f, y, 160f, 28f);
            if (DrawTabButton(tabBuyRect, "SM_BlackMarketTabBuy".Translate(), activeTab == 0)) activeTab = 0;
            if (DrawTabButton(tabSellRect, "SM_BlackMarketTabSell".Translate(), activeTab == 1)) activeTab = 1;

            Rect searchRect = new Rect(inRect.xMax - 240f, y, 240f, 28f);
            string previous = searchText;
            searchText = SMDialogControls.Search(searchRect, searchText, ref buyScroll);
            if (previous != searchText) sellScroll = Vector2.zero;
            y += 34f;

            // Main content area
            float contentHeight = inRect.yMax - y - 42f;
            Rect contentRect = new Rect(inRect.x, y, inRect.width, Math.Max(120f, contentHeight));
            DrawPanel(contentRect);

            if (activeTab == 0)
            {
                DrawBuyTab(contentRect.ContractedBy(8f), pool, state, now, silver);
            }
            else
            {
                DrawSellTab(contentRect.ContractedBy(8f), pool, state, now);
            }
        }

        private void DrawHeatAndCallPanel(Rect rect, MapComponent_StoragePool pool, SMBlackMarketState state, int now, long silver)
        {
            float leftW = rect.width - 230f;
            float heat = state.Heat;
            SMBlackMarketHeatTier tier = SMBlackMarketLogic.GetHeatTier(heat);
            int tracePct = Mathf.RoundToInt(SMBlackMarketLogic.ComputeTraceChance(heat) * 100f);

            Widgets.Label(new Rect(rect.x, rect.y, leftW, 22f),
                "SM_BlackMarketSilverAndHeat".Translate(
                    SMFormat.Exact(silver),
                    Mathf.RoundToInt(heat),
                    SMBlackMarketLogic.GetHeatTierKey(tier).Translate(),
                    tracePct));

            Rect barRect = new Rect(rect.x, rect.y + 26f, leftW - 12f, 16f);
            Widgets.DrawBoxSolid(barRect, new Color(0.14f, 0.16f, 0.19f, 1f));
            float fillPct = Mathf.Clamp01(heat / SMBlackMarketLogic.MaxHeat);
            if (fillPct > 0f)
            {
                Widgets.DrawBoxSolid(new Rect(barRect.x, barRect.y, barRect.width * fillPct, barRect.height), GetHeatColor(tier));
            }
            Widgets.DrawBox(barRect);

            GUI.color = ColMuted;
            Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(rect.x, rect.y + 44f, leftW, 18f),
                "SM_BlackMarketHeatHint".Translate(Mathf.RoundToInt(SMBlackMarketLogic.HeatDecayPerDay), state.TotalTrades, state.TotalTracesTriggered));
            Text.Font = GameFont.Small;
            GUI.color = Color.white;

            // Right side: Call / Tune button + cooldown/session status
            Rect btnRect = new Rect(rect.xMax - 216f, rect.y + 2f, 216f, 32f);
            SMBlackMarketAccessCheck callCheck = SMBlackMarketEngine.CheckAccess(map, requireActiveSession: false);
            bool prevEnabled = GUI.enabled;
            GUI.enabled = callCheck.Allowed;
            try
            {
                if (Widgets.ButtonText(btnRect, "SM_BlackMarketCallBtn".Translate()))
                {
                    if (!SMBlackMarketEngine.TryOpenSession(map, out SMBlackMarketAccessCheck openCheck))
                    {
                        Messages.Message(FormatDenyReason(openCheck), MessageTypeDefOf.RejectInput, false);
                    }
                }
            }
            finally
            {
                GUI.enabled = prevEnabled;
            }

            Text.Font = GameFont.Tiny;
            GUI.color = callCheck.Allowed ? ColCold : ColMuted;
            string subStatus;
            if (state.IsSessionActiveAt(now))
            {
                subStatus = "SM_BlackMarketSessionRemain".Translate(FormatHours(state.SessionExpiresTick - now));
            }
            else if (state.CooldownTicksRemaining(now) > 0)
            {
                subStatus = "SM_BlackMarketCooldownRemainDays".Translate(FormatWaitDuration(state.CooldownTicksRemaining(now)));
            }
            else
            {
                subStatus = FormatDenyReason(callCheck);
            }
            Widgets.Label(new Rect(rect.xMax - 216f, rect.y + 38f, 216f, 22f), subStatus);
            Text.Font = GameFont.Small;
            GUI.color = Color.white;
        }

        private void DrawBuyTab(Rect rect, MapComponent_StoragePool pool, SMBlackMarketState state, int now, long silver)
        {
            SMBlackMarketAccessCheck sessionCheck = SMBlackMarketEngine.CheckAccess(map, requireActiveSession: true);
            if (!sessionCheck.Allowed)
            {
                DrawCenteredNotice(rect, FormatDenyReason(sessionCheck));
                return;
            }

            List<SMBlackMarketOffer> filtered = new List<SMBlackMarketOffer>(state.Offers.Count);
            string q = (searchText ?? string.Empty).Trim();
            for (int i = 0; i < state.Offers.Count; i++)
            {
                SMBlackMarketOffer o = state.Offers[i];
                if (o == null || o.stockRemaining <= 0) continue;
                ThingDef d = o.ResolvedDef;
                if (d == null) continue;
                if (!string.IsNullOrEmpty(q) &&
                    d.label.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    d.defName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                filtered.Add(o);
            }

            if (filtered.Count == 0)
            {
                DrawCenteredNotice(rect, (string.IsNullOrWhiteSpace(searchText) ? "SM_BlackMarketNoOffers" : "SM_NoMatches").Translate());
                return;
            }

            const float rowH = 38f;
            Rect viewRect = new Rect(0f, 0f, rect.width - 16f, filtered.Count * rowH);
            Widgets.BeginScrollView(rect, ref buyScroll, viewRect);
            for (int i = 0; i < filtered.Count; i++)
            {
                SMBlackMarketOffer offer = filtered[i];
                ThingDef def = offer.ResolvedDef;
                Rect row = new Rect(0f, i * rowH, viewRect.width, rowH);
                if (i % 2 == 1) Widgets.DrawBoxSolid(row, RowAlt);

                Widgets.ThingIcon(new Rect(row.x + 4f, row.y + 4f, 30f, 30f), def, offer.ResolvedStuff);

                string label = def.LabelCap.ToString();
                if (offer.HasQuality) label += " (" + offer.Quality.GetLabel() + ")";
                if (offer.isContraband) label += " [" + "SM_BlackMarketContrabandTag".Translate() + "]";
                SMDialogControls.Label(new Rect(row.x + 40f, row.y + 8f, 260f, 24f), label);

                SMDialogControls.Label(new Rect(row.x + 306f, row.y + 8f, 110f, 24f), "SM_BlackMarketPriceCol".Translate(SMFormat.Exact(offer.unitPrice)));
                SMDialogControls.Label(new Rect(row.x + 420f, row.y + 8f, 95f, 24f), "SM_BlackMarketStockCol".Translate(offer.stockRemaining));

                int maxBuy = SMBlackMarketLogic.ComputeMaxAffordable(silver, offer.unitPrice, offer.stockRemaining);
                int reserve = pool.Ops?.Get("Silver")?.keep ?? 0;
                float btnX = row.xMax - 222f;
                DrawBuyButton(new Rect(btnX, row.y + 5f, 64f, 28f), "×1", offer, 1, maxBuy >= 1, silver, reserve);
                DrawBuyButton(new Rect(btnX + 70f, row.y + 5f, 64f, 28f), "×5", offer, 5, maxBuy >= 5, silver, reserve);
                DrawBuyButton(new Rect(btnX + 140f, row.y + 5f, 78f, 28f), "SM_BlackMarketMaxBtn".Translate(), offer, maxBuy, maxBuy >= 1, silver, reserve);
            }
            Widgets.EndScrollView();
        }

        private void DrawBuyButton(Rect rect, string label, SMBlackMarketOffer offer, int qty, bool enabled, long spendableSilver, int silverReserve)
        {
            if (qty > 0 && offer != null)
            {
                long totalCost = (long)offer.unitPrice * qty;
                long after = SMBlackMarketLogic.ComputePostPurchaseSilver(spendableSilver, offer.unitPrice, qty);
                string tip = "SM_BlackMarketBuyPreview".Translate(
                    SMFormat.Exact(totalCost), SMFormat.Exact(spendableSilver), SMFormat.Exact(after)).ToString();
                if (silverReserve > 0)
                    tip += "\n" + "SM_BlackMarketReserveProtected".Translate(SMFormat.Exact(silverReserve));
                TooltipHandler.TipRegion(rect, tip);
            }
            bool prev = GUI.enabled;
            GUI.enabled = enabled && qty > 0;
            try
            {
                if (Widgets.ButtonText(rect, label))
                {
                    SMBlackMarketTradeResult r = SMBlackMarketEngine.TryBuyOffer(map, offer, qty);
                    ReportTradeResult(r, isBuy: true, offer.ResolvedDef?.LabelCap.ToString() ?? offer.defName);
                }
            }
            finally
            {
                GUI.enabled = prev;
            }
        }

        private void DrawSellTab(Rect rect, MapComponent_StoragePool pool, SMBlackMarketState state, int now)
        {
            SMBlackMarketAccessCheck sessionCheck = SMBlackMarketEngine.CheckAccess(map, requireActiveSession: true);
            if (!sessionCheck.Allowed)
            {
                DrawCenteredNotice(rect, FormatDenyReason(sessionCheck));
                return;
            }

            RefreshSellCandidatesIfNeeded(pool);
            if (sellCandidates.Count == 0)
            {
                DrawCenteredNotice(rect, (string.IsNullOrWhiteSpace(searchText) ? "SM_BlackMarketNoSellable" : "SM_NoMatches").Translate());
                return;
            }

            const float rowH = 38f;
            Rect viewRect = new Rect(0f, 0f, rect.width - 16f, sellCandidates.Count * rowH);
            Widgets.BeginScrollView(rect, ref sellScroll, viewRect);
            for (int i = 0; i < sellCandidates.Count; i++)
            {
                Thing item = sellCandidates[i];
                if (item == null || item.Destroyed) continue;
                int avail = pool.AvailableToWithdraw(item, null);
                if (avail <= 0) continue;
                int unitSell = SMBlackMarketLogic.ComputeSellUnitPrice(item.MarketValue);

                Rect row = new Rect(0f, i * rowH, viewRect.width, rowH);
                if (i % 2 == 1) Widgets.DrawBoxSolid(row, RowAlt);

                Widgets.ThingIcon(new Rect(row.x + 4f, row.y + 4f, 30f, 30f), item);
                SMDialogControls.Label(new Rect(row.x + 40f, row.y + 8f, 260f, 24f), item.LabelCapNoCount);
                SMDialogControls.Label(new Rect(row.x + 306f, row.y + 8f, 110f, 24f), "SM_BlackMarketPriceCol".Translate(SMFormat.Exact(unitSell)));
                SMDialogControls.Label(new Rect(row.x + 420f, row.y + 8f, 95f, 24f), "SM_BlackMarketStockCol".Translate(avail));

                float btnX = row.xMax - 222f;
                DrawSellButton(new Rect(btnX, row.y + 5f, 64f, 28f), "×1", item, 1, avail >= 1);
                DrawSellButton(new Rect(btnX + 70f, row.y + 5f, 64f, 28f), "×5", item, 5, avail >= 5);
                DrawSellButton(new Rect(btnX + 140f, row.y + 5f, 78f, 28f), "SM_BlackMarketAllBtn".Translate(), item, avail, avail >= 1);
            }
            Widgets.EndScrollView();
        }

        private void DrawSellButton(Rect rect, string label, Thing item, int qty, bool enabled)
        {
            bool prev = GUI.enabled;
            GUI.enabled = enabled && qty > 0;
            try
            {
                if (Widgets.ButtonText(rect, label))
                {
                    string itemLabel = item.LabelCapNoCount;
                    SMBlackMarketTradeResult r = SMBlackMarketEngine.TrySellStack(map, item, qty);
                    cachedPoolRev = -1;
                    ReportTradeResult(r, isBuy: false, itemLabel);
                }
            }
            finally
            {
                GUI.enabled = prev;
            }
        }

        private long cachedReservations = -1;

        private void RefreshSellCandidatesIfNeeded(MapComponent_StoragePool pool)
        {
            string q = (searchText ?? string.Empty).Trim();
            if (cachedPoolRev == pool.Revision && cachedReservations == pool.ReservationRevision && string.Equals(cachedSearch, q, StringComparison.Ordinal)) return;
            cachedReservations = pool.ReservationRevision;
            cachedPoolRev = pool.Revision;
            cachedSearch = q;
            sellCandidates.Clear();

            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
            if (indexed == null) return;
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                List<Thing> list = kv.Value;
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    Thing t = list[i];
                    if (t == null || t.Destroyed || !pool.IsStackUsable(t, null)) continue;
                    if (pool.AvailableToWithdraw(t, null) <= 0) continue;
                    if (!SMBlackMarketEngine.IsEligibleForBlackMarketSale(t)) continue;
                    if (!string.IsNullOrEmpty(q) &&
                        t.LabelNoCount.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                        t.def.defName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }
                    sellCandidates.Add(t);
                }
            }
            sellCandidates.Sort((a, b) => (b.MarketValue * b.stackCount).CompareTo(a.MarketValue * a.stackCount));
        }

        private void ReportTradeResult(SMBlackMarketTradeResult r, bool isBuy, string itemLabel)
        {
            if (r.Success)
            {
                string key = isBuy ? "SM_BlackMarketBuyOkMsg" : "SM_BlackMarketSellOkMsg";
                Messages.Message(key.Translate(itemLabel, r.ItemCountMoved, SMFormat.Exact(r.SilverMoved), Mathf.RoundToInt(r.HeatAdded), Mathf.RoundToInt(r.NewHeat)),
                    MessageTypeDefOf.PositiveEvent, false);
            }
            else
            {
                Messages.Message(FormatDenyReason(new SMBlackMarketAccessCheck { Reason = r.DenyReason }), MessageTypeDefOf.RejectInput, false);
            }
        }

        private static string FormatHours(int ticks)
        {
            if (ticks <= 0) return "0.0";
            float hrs = ticks / (float)SMBlackMarketLogic.TicksPerHour;
            return hrs < 0.1f ? "<0.1" : hrs.ToString("0.0");
        }

        private static string FormatWaitDuration(int ticks)
        {
            if (ticks <= 0) return "0";
            if (ticks >= SMBlackMarketLogic.TicksPerDay)
            {
                float days = ticks / (float)SMBlackMarketLogic.TicksPerDay;
                return "SM_BlackMarketDaysUnit".Translate(days.ToString("0.0")).ToString();
            }
            return "SM_BlackMarketHoursUnit".Translate(FormatHours(ticks)).ToString();
        }

        private static string FormatDenyReason(SMBlackMarketAccessCheck c)
        {
            switch (c.Reason)
            {
                case SMBlackMarketDenyReason.NotResearched: return "SM_BlackMarketDenyResearch".Translate();
                case SMBlackMarketDenyReason.NoActiveCore: return "SM_BlackMarketDenyNoCore".Translate();
                case SMBlackMarketDenyReason.EmergencySilent: return "SM_BlackMarketDenySilent".Translate();
                case SMBlackMarketDenyReason.DaytimeClosed: return "SM_BlackMarketDenyDaytime".Translate(c.HoursUntilOpen);
                case SMBlackMarketDenyReason.OnCooldown: return "SM_BlackMarketDenyCooldownDays".Translate(FormatWaitDuration(c.WaitTicks));
                case SMBlackMarketDenyReason.NoActiveSession: return "SM_BlackMarketDenyNoSession".Translate();
                case SMBlackMarketDenyReason.InsufficientSilver: return "SM_BlackMarketDenySilver".Translate();
                case SMBlackMarketDenyReason.InsufficientPoolSpace: return "SM_BlackMarketDenySpace".Translate();
                case SMBlackMarketDenyReason.InsufficientItemStock: return "SM_BlackMarketDenyStock".Translate();
                default: return "SM_BlackMarketDenyGeneric".Translate();
            }
        }

        private static void DrawPanel(Rect rect)
        {
            Widgets.DrawBoxSolid(rect, BgPanel);
            GUI.color = BorderCol;
            Widgets.DrawBox(rect);
            GUI.color = Color.white;
        }

        private static bool DrawTabButton(Rect rect, string label, bool selected)
        {
            return SMDialogControls.Choice(rect, label, selected);
        }

        private static void DrawCenteredNotice(Rect rect, string msg)
        {
            GUI.color = ColMuted;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(rect, msg);
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = Color.white;
        }

        private static Color GetHeatColor(SMBlackMarketHeatTier tier)
        {
            switch (tier)
            {
                case SMBlackMarketHeatTier.Elevated: return ColElevated;
                case SMBlackMarketHeatTier.High: return ColHigh;
                case SMBlackMarketHeatTier.Critical: return ColCritical;
                default: return ColCold;
            }
        }
    }
}
