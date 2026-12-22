using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed class SMMilestoneProgressState : IExposable
    {
        private long totalThroughput;
        private long peakSlotCapacity;
        private int chipInterventions;
        private int mechSwaps;
        private int crossMapTransfers;
        private int blackMarketTrades;
        private int unlockedMask;

        private SMVisualThemeId activeTheme = SMVisualThemeId.DefaultCyan;
        private bool useCustomLedColor;
        private float customLedR = 0.28f;
        private float customLedG = 0.92f;
        private float customLedB = 0.84f;

        public int UnlockedMask => unlockedMask;
        public SMVisualThemeId ActiveTheme => !SMFeatureGate.MechBay && activeTheme == SMVisualThemeId.ForgeCrimson ? SMVisualThemeId.DefaultCyan : activeTheme;
        public bool UseCustomLedColor => useCustomLedColor;
        public Color CustomLedColor => new Color(
            SMMilestoneLogic.ClampChannel(customLedR),
            SMMilestoneLogic.ClampChannel(customLedG),
            SMMilestoneLogic.ClampChannel(customLedB),
            1f);

        public SMMilestoneStats GetStats()
        {
            return new SMMilestoneStats
            {
                TotalThroughput = totalThroughput,
                PeakSlotCapacity = peakSlotCapacity,
                ChipInterventions = chipInterventions,
                MechSwaps = mechSwaps,
                CrossMapTransfers = crossMapTransfers,
                BlackMarketTrades = blackMarketTrades
            };
        }

        public int RecordAuditSignal(SMAuditKind kind, int count, long currentMapMaxSlots, string detail = null)
        {
            int safeCount = count > 0 ? count : 1;
            if (currentMapMaxSlots > peakSlotCapacity) peakSlotCapacity = currentMapMaxSlots;

            switch (kind)
            {
                case SMAuditKind.Deposit:
                case SMAuditKind.Withdraw:
                case SMAuditKind.AmmoSupply:
                case SMAuditKind.PodAutoLoad:
                case SMAuditKind.CaravanInstantLoad:
                case SMAuditKind.SupplyCrateResupply:
                case SMAuditKind.Migration:
                    totalThroughput = SMMilestoneLogic.SaturatingAdd(totalThroughput, safeCount);
                    break;
                case SMAuditKind.ChipDose:
                case SMAuditKind.ChipCombatAid:
                case SMAuditKind.ChipPreventive:
                case SMAuditKind.ChipNutrition:
                case SMAuditKind.ChipDirectLink:
                    if (chipInterventions < int.MaxValue) chipInterventions++;
                    totalThroughput = SMMilestoneLogic.SaturatingAdd(totalThroughput, safeCount);
                    break;
                case SMAuditKind.MechModBay:
                    if (SMFeatureGate.MechBay && detail != null && detail.StartsWith("swap:", StringComparison.Ordinal))
                    {
                        if (mechSwaps < int.MaxValue) mechSwaps++;
                    }
                    break;
                case SMAuditKind.CrossMapTransfer:
                    if (detail != null && detail.StartsWith("in<-", StringComparison.Ordinal))
                    {
                        if (crossMapTransfers < int.MaxValue) crossMapTransfers++;
                        totalThroughput = SMMilestoneLogic.SaturatingAdd(totalThroughput, safeCount);
                    }
                    break;
                case SMAuditKind.BlackMarketTrade:
                    if (detail != null && (detail.StartsWith("buy:", StringComparison.Ordinal) || detail.StartsWith("sell:", StringComparison.Ordinal)))
                    {
                        if (blackMarketTrades < int.MaxValue) blackMarketTrades++;
                        totalThroughput = SMMilestoneLogic.SaturatingAdd(totalThroughput, safeCount);
                    }
                    break;
            }

            return EvaluateUnlocks();
        }

        public int RecordPeakCapacity(long maxSlots)
        {
            if (maxSlots > peakSlotCapacity)
            {
                peakSlotCapacity = maxSlots;
                return EvaluateUnlocks();
            }
            return 0;
        }

        public int EvaluateUnlocks()
        {
            unlockedMask = SMMilestoneLogic.EvaluateUnlockedMask(unlockedMask, GetStats(), out int newlyUnlocked);
            return newlyUnlocked;
        }

        public bool TrySetTheme(SMVisualThemeId themeId)
        {
            if (!SMFeatureGate.MechBay && themeId == SMVisualThemeId.ForgeCrimson) return false;
            if (!SMMilestoneLogic.IsThemeUnlocked(themeId, unlockedMask)) return false;
            activeTheme = themeId;
            return true;
        }

        public void SetCustomLedColor(Color c)
        {
            useCustomLedColor = true;
            customLedR = SMMilestoneLogic.ClampChannel(c.r);
            customLedG = SMMilestoneLogic.ClampChannel(c.g);
            customLedB = SMMilestoneLogic.ClampChannel(c.b);
        }

        public void ClearCustomLedColor()
        {
            useCustomLedColor = false;
        }

        public void DebugUnlockAll()
        {
            unlockedMask = (1 << SMMilestoneLogic.MilestoneCount) - 1;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref totalThroughput, "totalThroughput", 0L);
            Scribe_Values.Look(ref peakSlotCapacity, "peakSlotCapacity", 0L);
            Scribe_Values.Look(ref chipInterventions, "chipInterventions", 0);
            Scribe_Values.Look(ref mechSwaps, "mechSwaps", 0);
            Scribe_Values.Look(ref crossMapTransfers, "crossMapTransfers", 0);
            Scribe_Values.Look(ref blackMarketTrades, "blackMarketTrades", 0);
            Scribe_Values.Look(ref unlockedMask, "unlockedMask", 0);
            Scribe_Values.Look(ref activeTheme, "activeTheme", SMVisualThemeId.DefaultCyan);
            Scribe_Values.Look(ref useCustomLedColor, "useCustomLedColor", false);
            Scribe_Values.Look(ref customLedR, "customLedR", 0.28f);
            Scribe_Values.Look(ref customLedG, "customLedG", 0.92f);
            Scribe_Values.Look(ref customLedB, "customLedB", 0.84f);

            activeTheme = SMMilestoneLogic.ClampTheme((int)activeTheme);
            if (!SMMilestoneLogic.IsThemeUnlocked(activeTheme, unlockedMask))
            {
                activeTheme = SMVisualThemeId.DefaultCyan;
            }
            customLedR = SMMilestoneLogic.ClampChannel(customLedR);
            customLedG = SMMilestoneLogic.ClampChannel(customLedG);
            customLedB = SMMilestoneLogic.ClampChannel(customLedB);
        }
    }

    public sealed partial class WorldComponent_SMGlobalGrid
    {
        private SMMilestoneProgressState milestoneState = new SMMilestoneProgressState();

        public SMMilestoneProgressState Milestones
        {
            get
            {
                if (milestoneState == null) milestoneState = new SMMilestoneProgressState();
                return milestoneState;
            }
        }

        internal void ExposeMilestoneData()
        {
            Scribe_Deep.Look(ref milestoneState, "milestoneState");
            if (milestoneState == null) milestoneState = new SMMilestoneProgressState();
        }
    }

    public static class SMVisualThemeService
    {
        public static SMMilestoneProgressState GetState()
        {
            return WorldComponent_SMGlobalGrid.Get()?.Milestones;
        }

        public static void NotifyAuditProgress(Map map, SMAuditKind kind, int count, string detail)
        {
            try
            {
                SMMilestoneProgressState st = GetState();
                if (st == null) return;
                long maxSlots = 0L;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
                if (pool != null) pool.GetTotalSlotStats(out _, out maxSlots);
                int newly = st.RecordAuditSignal(kind, count, maxSlots, detail);
                if (newly != 0) NotifyNewUnlocks(newly);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("NotifyAuditProgress", ex);
            }
        }

        public static void SyncMapPeakCapacity(Map map)
        {
            try
            {
                SMMilestoneProgressState st = GetState();
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
                if (st == null || pool == null) return;
                pool.GetTotalSlotStats(out _, out long maxSlots);
                int newly = st.RecordPeakCapacity(maxSlots);
                if (newly != 0) NotifyNewUnlocks(newly);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("SyncMapPeakCapacity", ex);
            }
        }

        private static void NotifyNewUnlocks(int newlyMask)
        {
            for (int i = 0; i < SMMilestoneLogic.MilestoneCount; i++)
            {
                if ((newlyMask & (1 << i)) == 0) continue;
                SMMilestoneDefInfo info = SMMilestoneLogic.GetMilestoneInfo((SMMilestoneId)i);
                SMVisualThemeSpec theme = SMMilestoneLogic.GetThemeSpec(info.RewardTheme);
                Messages.Message(
                    "SM_MilestoneUnlockedMsg".Translate(info.TitleKey.Translate(), theme.LabelKey.Translate()),
                    MessageTypeDefOf.PositiveEvent,
                    false);
            }
        }

        public static Color ResolveActiveLedColor(Color fallback)
        {
            SMMilestoneProgressState st = GetState();
            if (st == null) return fallback;
            if (st.UseCustomLedColor) return st.CustomLedColor;
            if (st.ActiveTheme == SMVisualThemeId.DefaultCyan) return fallback;
            SMVisualThemeSpec spec = SMMilestoneLogic.GetThemeSpec(st.ActiveTheme);
            return new Color(spec.LedR, spec.LedG, spec.LedB, 1f);
        }

        public static Color ResolveBuildingTint(Thing building, Color baseColor)
        {
            if (building == null || building.Faction != Faction.OfPlayer) return baseColor;
            SMMilestoneProgressState st = GetState();
            if (st == null || st.ActiveTheme == SMVisualThemeId.DefaultCyan) return baseColor;
            SMVisualThemeSpec spec = SMMilestoneLogic.GetThemeSpec(st.ActiveTheme);
            return new Color(baseColor.r * spec.TintR, baseColor.g * spec.TintG, baseColor.b * spec.TintB, baseColor.a);
        }

        public static int RefreshAllLoadedMapsVisuals()
        {
            int refreshed = 0;
            List<Map> maps = Find.Maps;
            if (maps == null) return 0;
            for (int m = 0; m < maps.Count; m++)
            {
                Map map = maps[m];
                if (map == null || map.Disposed || map.mapDrawer == null) continue;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
                if (pool == null) continue;
                IReadOnlyList<Building_SMStorageUnit> units = pool.Units;
                for (int i = 0; i < units.Count; i++)
                {
                    Building_SMStorageUnit u = units[i];
                    if (u != null && u.Spawned && !u.Destroyed)
                    {
                        u.Notify_ColorChanged();
                        map.mapDrawer.MapMeshDirty(u.Position, MapMeshFlagDefOf.Things);
                        refreshed++;
                    }
                }
                IReadOnlyList<ISMTerminal> terms = pool.Terminals;
                for (int i = 0; i < terms.Count; i++)
                {
                    Building b = terms[i]?.AsBuilding;
                    if (b != null && b.Spawned && !b.Destroyed)
                    {
                        b.Notify_ColorChanged();
                        map.mapDrawer.MapMeshDirty(b.Position, MapMeshFlagDefOf.Things);
                        refreshed++;
                    }
                }
            }
            return refreshed;
        }
    }
}
