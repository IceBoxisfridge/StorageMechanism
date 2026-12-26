using System;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // Cryogenic spatial-stasis cooling: active Storage Mechanism cores absorb ambient thermal
    // energy to keep folded void storage permanently frozen, chilling the core room below zero.
    public static class SMCryoCoolingLogic
    {
        public static float TargetCryoTempC(int tier, bool isShipboard)
        {
            if (isShipboard) return -6f;
            switch (tier)
            {
                case 1: return -4f;
                case 2: return -10f;
                case 3: return -16f;
                case 4: return -22f;
                case 5: return -28f;
                default: return tier >= 6 ? -35f : -4f;
            }
        }

        // Returns positive cooling energy magnitude to subtract via GenTemperature.PushHeat(pos, map, -energy).
        public static float ComputeCoolingEnergy(int tier, bool isShipboard, float roomTempC, int usedSlots)
        {
            if (float.IsNaN(roomTempC) || float.IsInfinity(roomTempC)) return 0f;
            float target = TargetCryoTempC(tier, isShipboard);
            float delta = roomTempC - target;
            if (delta <= 0.25f) return 0f;
            float tierPower = isShipboard ? 4f : (6f + Math.Max(1, Math.Min(6, tier)) * 5.5f);
            float loadBonus = usedSlots > 0 ? Math.Min(10f, usedSlots / 500f) : 0f;
            float scaled = (tierPower + loadBonus) * Mathf.Clamp01(delta / 12f);
            return Math.Max(0.5f, Math.Min(45f, scaled));
        }

        public static void TickUnitCooling(Building_SMStorageUnit unit)
        {
            if (StorageMechanismMod.Settings != null && !StorageMechanismMod.Settings.enableCoreCryoCooling) return;
            if (unit == null || !unit.IsCore || !unit.IsActive || !unit.Spawned || unit.Map == null) return;
            IntVec3 pos = unit.Position;
            if (!pos.InBounds(unit.Map)) return;
            Room room = pos.GetRoom(unit.Map);
            if (room == null || room.UsesOutdoorTemperature) return;
            float cooling = ComputeCoolingEnergy(unit.Tier, unit.IsShipboard, room.Temperature, unit.UsedSlots);
            if (cooling > 0f)
            {
                GenTemperature.PushHeat(pos, unit.Map, -cooling);
            }
        }
    }
}
