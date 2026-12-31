using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public sealed class SMBlackMarketOffer : IExposable
    {
        public string defName;
        public string stuffDefName;
        public int qualityValue = -1;
        public int unitPrice = 10;
        public int stockRemaining;
        public bool isContraband;

        public ThingDef ResolvedDef => !string.IsNullOrEmpty(defName) ? DefDatabase<ThingDef>.GetNamedSilentFail(defName) : null;
        public ThingDef ResolvedStuff => !string.IsNullOrEmpty(stuffDefName) ? DefDatabase<ThingDef>.GetNamedSilentFail(stuffDefName) : null;
        public bool HasQuality => qualityValue >= 0 && Enum.IsDefined(typeof(QualityCategory), qualityValue);
        public QualityCategory Quality => HasQuality ? (QualityCategory)qualityValue : QualityCategory.Normal;

        public void ExposeData()
        {
            Scribe_Values.Look(ref defName, "defName");
            Scribe_Values.Look(ref stuffDefName, "stuffDefName");
            Scribe_Values.Look(ref qualityValue, "qualityValue", -1);
            Scribe_Values.Look(ref unitPrice, "unitPrice", 10);
            Scribe_Values.Look(ref stockRemaining, "stockRemaining", 0);
            Scribe_Values.Look(ref isContraband, "isContraband", false);
        }
    }

    public sealed class SMBlackMarketState : IExposable
    {
        private float heat;
        private int lastHeatDecayTick = -1;
        private int nextCallAllowedTick;
        private int sessionExpiresTick;
        private bool scheduleInitialized;
        private int lastTracePenaltyTick = -1;
        private int totalTrades;
        private long totalSilverVolume;
        private int totalTracesTriggered;
        private List<SMBlackMarketOffer> offers = new List<SMBlackMarketOffer>(8);

        public float Heat => SMBlackMarketLogic.ClampHeat(heat);
        public int NextCallAllowedTick => nextCallAllowedTick;
        public int SessionExpiresTick => sessionExpiresTick;
        public bool ScheduleInitialized => scheduleInitialized;
        public int LastTracePenaltyTick => lastTracePenaltyTick;
        public int TotalTrades => totalTrades;
        public long TotalSilverVolume => totalSilverVolume;
        public int TotalTracesTriggered => totalTracesTriggered;
        public List<SMBlackMarketOffer> Offers => offers;

        public bool IsSessionActiveAt(int nowTick) => sessionExpiresTick > nowTick && offers != null && offers.Count > 0;
        public int CooldownTicksRemaining(int nowTick) => nextCallAllowedTick > nowTick ? nextCallAllowedTick - nowTick : 0;

        public void SyncDecay(int nowTick)
        {
            if (nowTick < 0) nowTick = 0;
            if (lastHeatDecayTick < 0)
            {
                lastHeatDecayTick = nowTick;
                heat = SMBlackMarketLogic.ClampHeat(heat);
                return;
            }
            if (nowTick > lastHeatDecayTick)
            {
                int elapsed = nowTick - lastHeatDecayTick;
                heat = SMBlackMarketLogic.ComputeDecayedHeat(heat, elapsed);
                lastHeatDecayTick = nowTick;
            }
            else if (nowTick < lastHeatDecayTick)
            {
                lastHeatDecayTick = nowTick;
                if (offers == null || offers.Count == 0)
                {
                    sessionExpiresTick = 0;
                }
                else
                {
                    int maxExpires = nowTick + SMBlackMarketLogic.OpenWindowDurationTicks;
                    if (sessionExpiresTick > maxExpires) sessionExpiresTick = maxExpires;
                }
                int maxNextCall = Math.Max(sessionExpiresTick, nowTick) + SMBlackMarketLogic.MaxCooldownTicks;
                if (nextCallAllowedTick > maxNextCall) nextCallAllowedTick = maxNextCall;
            }
            if (sessionExpiresTick > 0 && (nowTick >= sessionExpiresTick || offers.Count == 0))
            {
                offers.Clear();
                if (nowTick >= sessionExpiresTick) sessionExpiresTick = 0;
            }
        }

        internal void AddHeat(int nowTick, float delta)
        {
            SyncDecay(nowTick);
            heat = SMBlackMarketLogic.AddHeat(heat, delta);
        }

        internal float ApplyScanEvasion(int nowTick)
        {
            SyncDecay(nowTick);
            float before = Heat;
            heat = SMBlackMarketLogic.ClampHeat(before - SMOrbitalScanLogic.EvadeHeatDrop);
            return before - heat;
        }

        internal void ScheduleNextOpen(int nextTick)
        {
            scheduleInitialized = true;
            nextCallAllowedTick = Math.Max(0, nextTick);
        }

        internal void ApplyPostTracePenalty(int nowTick, int cooldownTicks = SMBlackMarketLogic.MinCooldownTicks)
        {
            SyncDecay(nowTick);
            heat = SMBlackMarketLogic.ComputePostTraceHeat(heat);
            lastTracePenaltyTick = nowTick;
            int cd = SMBlackMarketLogic.ClampCooldownTicks(cooldownTicks);
            int lockoutUntil = nowTick + Math.Max(SMBlackMarketLogic.TraceLockoutTicks, cd);
            if (lockoutUntil > nextCallAllowedTick) nextCallAllowedTick = lockoutUntil;
            scheduleInitialized = true;
            sessionExpiresTick = 0;
            offers.Clear();
            totalTracesTriggered++;
        }

        internal void SetNewSession(int nowTick, List<SMBlackMarketOffer> newOffers, int cooldownTicks, bool addCallHeat)
        {
            SyncDecay(nowTick);
            offers.Clear();
            if (newOffers != null) offers.AddRange(newOffers);
            sessionExpiresTick = nowTick + SMBlackMarketLogic.OpenWindowDurationTicks;
            int cd = SMBlackMarketLogic.ClampCooldownTicks(cooldownTicks);
            nextCallAllowedTick = sessionExpiresTick + cd;
            scheduleInitialized = true;
            if (addCallHeat)
                heat = SMBlackMarketLogic.AddHeat(heat, SMBlackMarketLogic.CallBaseHeat);
        }

        internal void RecordTradeMetrics(long silverVolume)
        {
            totalTrades++;
            if (silverVolume > 0L) totalSilverVolume += silverVolume;
        }

        internal void DebugReset(int nowTick)
        {
            heat = 0f;
            lastHeatDecayTick = nowTick;
            nextCallAllowedTick = nowTick;
            sessionExpiresTick = 0;
            offers.Clear();
            scheduleInitialized = true;
            lastTracePenaltyTick = -1;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref heat, "heat", 0f);
            Scribe_Values.Look(ref lastHeatDecayTick, "lastHeatDecayTick", -1);
            Scribe_Values.Look(ref nextCallAllowedTick, "nextCallAllowedTick", 0);
            Scribe_Values.Look(ref sessionExpiresTick, "sessionExpiresTick", 0);
            Scribe_Values.Look(ref scheduleInitialized, "scheduleInitialized", false);
            Scribe_Values.Look(ref lastTracePenaltyTick, "lastTracePenaltyTick", -1);
            Scribe_Values.Look(ref totalTrades, "totalTrades", 0);
            Scribe_Values.Look(ref totalSilverVolume, "totalSilverVolume", 0L);
            Scribe_Values.Look(ref totalTracesTriggered, "totalTracesTriggered", 0);
            Scribe_Collections.Look(ref offers, "offers", LookMode.Deep);
            if (offers == null) offers = new List<SMBlackMarketOffer>(8);
            heat = SMBlackMarketLogic.ClampHeat(heat);
        }
    }

    public sealed partial class MapComponent_StoragePool
    {
        private SMBlackMarketState blackMarketState = new SMBlackMarketState();

        public SMBlackMarketState BlackMarket
        {
            get
            {
                if (blackMarketState == null) blackMarketState = new SMBlackMarketState();
                return blackMarketState;
            }
        }

        internal void ExposeBlackMarketData()
        {
            Scribe_Deep.Look(ref blackMarketState, "blackMarketState");
            if (blackMarketState == null) blackMarketState = new SMBlackMarketState();
        }

        internal void TickBlackMarketHeat(int tick)
        {
            if (blackMarketState != null) blackMarketState.SyncDecay(tick);
            SMBlackMarketEngine.TickAutoSchedule(map, this, tick);
        }

        internal IntVec3 GetBlackMarketFallbackCell()
        {
            return GetFallbackDropCell();
        }
    }
}
