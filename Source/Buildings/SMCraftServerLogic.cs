using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public readonly struct SMServerUpgradeCost
    {
        public readonly int Plasteel;
        public readonly int Gold;
        public readonly int ComponentSpacer;
        public readonly string RequiredResearchDefName;

        public SMServerUpgradeCost(int plasteel, int gold, int spacer, string researchDefName)
        {
            Plasteel = plasteel;
            Gold = gold;
            ComponentSpacer = spacer;
            RequiredResearchDefName = researchDefName;
        }
    }

    public static class SMCraftServerLogic
    {
        public const int MinLevel = 1;
        public const int MaxLevel = 4;
        public const int MaxNameCodePoints = 32;
        public const float ThermalWarnTempC = 45f;
        public const float ThermalFloorTempC = 70f;
        public const float ThermalTripTempC = 75f;
        public const float ThermalRecoverTempC = 60f;

        public static int ClampLevel(int level) => Math.Max(MinLevel, Math.Min(MaxLevel, level));

        // Strips XML-illegal control/non-character values and truncates on valid UTF-16 codepoint boundaries.
        public static string SanitizeServerName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string trimmed = raw.Trim();
            StringBuilder sb = new StringBuilder(Math.Min(trimmed.Length, MaxNameCodePoints * 2));
            int codePoints = 0;
            for (int i = 0; i < trimmed.Length && codePoints < MaxNameCodePoints; i++)
            {
                char c = trimmed[i];
                if (c < 0x20 || c == 0x7F || c == 0xFFFE || c == 0xFFFF) continue;
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 < trimmed.Length && char.IsLowSurrogate(trimmed[i + 1]))
                    {
                        sb.Append(c);
                        sb.Append(trimmed[i + 1]);
                        i++;
                        codePoints++;
                    }
                    continue;
                }
                if (char.IsLowSurrogate(c)) continue;
                sb.Append(c);
                codePoints++;
            }
            return sb.ToString().Trim();
        }

        public static SMServerUpgradeCost GetUpgradeCost(int nextLevel)
        {
            switch (nextLevel)
            {
                case 2: return new SMServerUpgradeCost(140, 60, 6, "SM_Research_Tier4");
                case 3: return new SMServerUpgradeCost(220, 100, 10, "SM_Research_Tier5");
                case 4: return new SMServerUpgradeCost(350, 160, 16, "SM_Research_Tier6");
                default: return new SMServerUpgradeCost(0, 0, 0, null);
            }
        }

        public static float GetBasePowerWatts(int level)
        {
            switch (ClampLevel(level))
            {
                case 2: return 1200f;
                case 3: return 2200f;
                case 4: return 3600f;
                default: return 600f;
            }
        }

        public static float ComputePowerWatts(int level, int onlineTerminals, int activeTerminals)
        {
            int lv = ClampLevel(level);
            int online = Math.Max(0, onlineTerminals);
            int active = Math.Max(0, Math.Min(online, activeTerminals));
            int standby = online - active;
            float perActive = 220f * (1f + 0.25f * (lv - 1));
            return GetBasePowerWatts(lv) + standby * 40f + active * perActive;
        }

        // Heat scales with server tier and concurrent active terminals (cluster penalty above 4 active),
        // tuned so a matching-tier cryogenic storage core in the same room can counterbalance normal loads.
        public static float ComputeHeatPerSecond(int level, int activeTerminals)
        {
            int lv = ClampLevel(level);
            int active = Math.Max(0, activeTerminals);
            float baseHeat = 3.5f * lv;
            float perActive = 5.5f * (1f + 0.30f * (lv - 1));
            float loadHeat = active * perActive;
            if (active > 4) loadHeat *= 1.25f;
            return baseHeat + loadHeat;
        }

        // Hysteresis thermal protection: trips >= 75C, recovers <= 60C; throttles linearly 45C..70C down to 50%.
        public static bool UpdateThermalShutdown(bool currentlyTripped, float roomTempC)
        {
            if (float.IsNaN(roomTempC)) return false;
            if (currentlyTripped) return roomTempC > ThermalRecoverTempC;
            return roomTempC >= ThermalTripTempC;
        }

        public static float ComputeThermalFactor(bool thermalShutdown, float roomTempC)
        {
            if (thermalShutdown) return 0f;
            if (float.IsNaN(roomTempC) || roomTempC <= ThermalWarnTempC) return 1f;
            float t = Mathf.Clamp01((roomTempC - ThermalWarnTempC) / (ThermalFloorTempC - ThermalWarnTempC));
            return 1f - 0.50f * t;
        }

        public static float GetMaxSpeedBonus(int level)
        {
            switch (ClampLevel(level))
            {
                case 2: return 0.45f;
                case 3: return 0.75f;
                case 4: return 1.10f;
                default: return 0.20f;
            }
        }

        public static float GetSpeedBonus(int level, float thermalFactor)
            => GetMaxSpeedBonus(level) * Mathf.Clamp01(thermalFactor);

        public static int GetSkillBonus(int level, float thermalFactor)
        {
            int maxBonus = ClampLevel(level) * 2;
            return Mathf.RoundToInt(maxBonus * Mathf.Clamp01(thermalFactor));
        }

        public static QualityCategory GetMaxQualityForServer(int level, float thermalFactor)
        {
            if (thermalFactor <= 0.01f) return QualityCategory.Excellent;
            return ClampLevel(level) >= 2 ? QualityCategory.Legendary : QualityCategory.Masterwork;
        }

        public static void GetQualityWeights(int level, float thermalFactor, out float legendary, out float masterwork, out float excellent, out float good)
        {
            float tf = Mathf.Clamp01(thermalFactor);
            if (tf <= 0.01f)
            {
                legendary = 0f; masterwork = 0f; excellent = 0.15f; good = 0.40f;
                return;
            }
            switch (ClampLevel(level))
            {
                case 4:
                    legendary = 0.10f * tf;
                    masterwork = 0.32f * tf;
                    excellent = 0.38f;
                    good = 0.16f;
                    break;
                case 3:
                    legendary = 0.045f * tf;
                    masterwork = 0.22f * tf;
                    excellent = 0.38f;
                    good = 0.26f;
                    break;
                case 2:
                    legendary = 0.015f * tf;
                    masterwork = 0.12f * tf;
                    excellent = 0.34f;
                    good = 0.35f;
                    break;
                default:
                    legendary = 0f;
                    masterwork = 0.04f * tf;
                    excellent = 0.24f;
                    good = 0.40f;
                    break;
            }
        }

        public static QualityCategory RollQualityWithServer(int effectiveSkill, int serverLevel, float thermalFactor, float roll01)
        {
            if (serverLevel < MinLevel || thermalFactor <= 0.01f)
                return SMCraftTerminalLogic.RollQuality(effectiveSkill, roll01);

            float r = Mathf.Clamp01(roll01);
            GetQualityWeights(serverLevel, thermalFactor, out float leg, out float mw, out float exc, out float good);
            // Guarantee a connected server is strictly monotonic over the standalone terminal's Excellent+ probability.
            SMCraftTerminalLogic.GetBaseQualityChances(effectiveSkill, out float baseExc, out float baseGood);
            float highTotal = leg + mw;
            if (highTotal + exc < baseExc) exc = Math.Max(0f, baseExc - highTotal);
            if (highTotal + exc + good < baseExc + baseGood) good = Math.Max(0f, Math.Min(1f - highTotal - exc, baseExc + baseGood - highTotal - exc));

            if (r < leg) return QualityCategory.Legendary;
            if (r < highTotal) return QualityCategory.Masterwork;
            if (r < highTotal + exc) return QualityCategory.Excellent;
            if (r < highTotal + exc + good) return QualityCategory.Good;
            return QualityCategory.Normal;
        }

        public static Building_SMCraftServer FindPrimaryServer(Map map)
        {
            if (map == null || map.Disposed) return null;
            ThingDef srvDef = DefDatabase<ThingDef>.GetNamedSilentFail("SM_CraftServer");
            if (srvDef == null) return null;
            List<Thing> list = map.listerThings?.ThingsOfDef(srvDef);
            if (list == null || list.Count == 0) return null;

            Building_SMCraftServer best = null;
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is Building_SMCraftServer s) || !s.Spawned || s.Faction != Faction.OfPlayer) continue;
                if (!s.IsProvidingCompute) continue;
                if (best == null || s.ServerLevel > best.ServerLevel ||
                    (s.ServerLevel == best.ServerLevel && s.thingIDNumber < best.thingIDNumber))
                {
                    best = s;
                }
            }
            return best;
        }

        public static void CountMapCraftTerminals(Map map, out int online, out int active)
        {
            online = 0;
            active = 0;
            if (map == null || map.Disposed) return;
            ThingDef termDef = DefDatabase<ThingDef>.GetNamedSilentFail("SM_CraftTerminal");
            if (termDef == null) return;
            List<Thing> list = map.listerThings?.ThingsOfDef(termDef);
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is Building_SMCraftTerminal t && t.Spawned && t.Faction == Faction.OfPlayer && t.IsPowered && t.AutoCraftEnabled)
                {
                    online++;
                    if (t.IsActivelyWorking) active++;
                }
            }
        }
    }
}
