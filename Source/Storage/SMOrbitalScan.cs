using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public static class SMOrbitalScanLogic
    {
        public const float MinHeatToTrigger = 45f;
        public const int ScanDurationTicks = 6250; // 2.5 game hours
        public const float EvadeHeatDrop = 25f;
        public const float DetectedHeatAdd = 15f;
        public const int DetectedFineSilver = 250;

        public static bool CanTriggerScan(bool hasActiveCore, float heat, bool scanAlreadyActive)
            => hasActiveCore && !scanAlreadyActive && !float.IsNaN(heat) && heat >= MinHeatToTrigger;

        public static bool IsEvaded(SMReadinessMode mode)
            => mode == SMReadinessMode.EmergencySilent;
    }

    public sealed class IncidentWorker_SMOrbitalScan : IncidentWorker
    {
        protected override bool CanFireNowSub(IncidentParms parms)
        {
            if (!base.CanFireNowSub(parms)) return false;
            if (!(parms.target is Map map)) return false;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null) return false;
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            pool.BlackMarket.SyncDecay(now);
            return SMOrbitalScanLogic.CanTriggerScan(pool.HasActiveCore, pool.BlackMarket.Heat, pool.IsOrbitalScanActive);
        }

        protected override bool TryExecuteWorker(IncidentParms parms)
        {
            if (!(parms.target is Map map)) return false;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null || !pool.HasActiveCore || pool.IsOrbitalScanActive) return false;
            return pool.StartOrbitalScan();
        }
    }

    public sealed partial class MapComponent_StoragePool
    {
        private bool orbitalScanActive;
        private int orbitalScanResolveTick;

        public bool IsOrbitalScanActive => orbitalScanActive && orbitalScanResolveTick > 0;
        public float OrbitalScanHoursRemaining => IsOrbitalScanActive
            ? Math.Max(0f, (orbitalScanResolveTick - NowTick()) / 2500f) : 0f;

        internal void ExposeOrbitalScanData()
        {
            Scribe_Values.Look(ref orbitalScanActive, "smOrbitalScanActive", false);
            Scribe_Values.Look(ref orbitalScanResolveTick, "smOrbitalScanResolveTick", 0);
        }

        public bool StartOrbitalScan()
        {
            if (!HasActiveCore || orbitalScanActive) return false;
            int now = NowTick();
            orbitalScanActive = true;
            orbitalScanResolveTick = now + SMOrbitalScanLogic.ScanDurationTicks;
            Building_SMStorageUnit core = units.Find(u => u != null && u.IsActive && u.IsCore);
            Find.LetterStack?.ReceiveLetter(
                "SM_ScanWarnTitle".Translate(),
                "SM_ScanWarnBody".Translate((SMOrbitalScanLogic.ScanDurationTicks / 2500f).ToString("0.0")),
                LetterDefOf.ThreatSmall,
                core);
            return true;
        }

        internal void TickOrbitalScan(int nowTick)
        {
            if (!orbitalScanActive || nowTick < orbitalScanResolveTick) return;
            orbitalScanActive = false;
            orbitalScanResolveTick = 0;

            Building_SMStorageUnit core = units.Find(u => u != null && u.IsActive && u.IsCore);
            BlackMarket.SyncDecay(nowTick);
            if (SMOrbitalScanLogic.IsEvaded(readinessMode))
            {
                float nextHeat = Math.Max(0f, BlackMarket.Heat - SMOrbitalScanLogic.EvadeHeatDrop);
                BlackMarket.AddHeat(nowTick, nextHeat - BlackMarket.Heat);
                Find.LetterStack?.ReceiveLetter(
                    "SM_ScanEvadedTitle".Translate(),
                    "SM_ScanEvadedBody".Translate(Mathf.RoundToInt(SMOrbitalScanLogic.EvadeHeatDrop), Mathf.RoundToInt(BlackMarket.Heat)),
                    LetterDefOf.PositiveEvent,
                    core);
                return;
            }

            // Detected while broadcasting: deduct spendable fine (respecting Silver reserve) or add trace heat.
            int paid = TryCollectScanFine(SMOrbitalScanLogic.DetectedFineSilver);
            BlackMarket.AddHeat(nowTick, SMOrbitalScanLogic.DetectedHeatAdd);
            Find.LetterStack?.ReceiveLetter(
                "SM_ScanDetectedTitle".Translate(),
                "SM_ScanDetectedBody".Translate(SMFormat.Exact(paid), Mathf.RoundToInt(BlackMarket.Heat)),
                LetterDefOf.ThreatSmall,
                core);
        }

        private int TryCollectScanFine(int amount)
        {
            if (amount <= 0 || ThingDefOf.Silver == null || !AllowsAutoWithdraw) return 0;
            List<Thing> stacks = GetStacksOfDef(ThingDefOf.Silver);
            if (stacks == null || stacks.Count == 0) return 0;
            ThingOwner<Thing> temp = new ThingOwner<Thing>(this, false, LookMode.Deep);
            int collected = 0;
            try
            {
                foreach (Thing s in new List<Thing>(stacks))
                {
                    if (collected >= amount) break;
                    if (s == null || s.Destroyed || !IsStackUsable(s, null)) continue;
                    int want = Math.Min(amount - collected, AvailableToWithdraw(s, null));
                    if (want <= 0) continue;
                    int got = TryWithdrawToContainer("orbital_scan_fine", s, want, temp, out _);
                    if (got > 0) collected += got;
                }
                temp.ClearAndDestroyContents(DestroyMode.Vanish);
                return collected;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("TryCollectScanFine", ex);
                if (temp.Count > 0) RescueAllFromTempOwner(temp, GetFallbackDropCell());
                return 0;
            }
        }
    }
}
