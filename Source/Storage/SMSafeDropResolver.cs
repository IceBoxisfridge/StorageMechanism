using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public static class SMSafeDropResolver
    {
        private const float SearchRadius = 12f;
        private const float VacuumThreshold = 0.05f;
        private static bool vacuumProbed;
        private static bool vacuumProbeFaulted;
        private static MethodInfo vacuumMethod;

        public static bool TryResolveDropCell(Map map, IntVec3 preferredOrigin, Thing sampleItem, out IntVec3 cell, out string failReasonKey, bool requireCurrentMap = true)
            => TryResolveDropCell(map, preferredOrigin, sampleItem, out cell, out failReasonKey, requireCurrentMap, null);

        internal static bool TryResolveDropCell(Map map, IntVec3 preferredOrigin, Thing sampleItem, out IntVec3 cell,
            out string failReasonKey, bool requireCurrentMap, Predicate<IntVec3> allowed)
        {
            cell = IntVec3.Invalid;
            failReasonKey = null;
            if (map == null || (requireCurrentMap && Find.CurrentMap != map))
            {
                failReasonKey = "SM_DumpErrNotCurrentMap";
                return false;
            }
            List<IntVec3> origins = BuildCandidateOrigins(map, preferredOrigin);
            for (int o = 0; o < origins.Count; o++)
            {
                foreach (IntVec3 c in GenRadial.RadialCellsAround(origins[o], SearchRadius, true))
                {
                    if (!IsCellSafe(map, c, sampleItem) || (allowed != null && !allowed(c))) continue;
                    cell = c;
                    return true;
                }
            }
            failReasonKey = "SM_DumpErrNoSafeCell";
            return false;
        }

        private static List<IntVec3> BuildCandidateOrigins(Map map, IntVec3 preferredOrigin)
        {
            List<IntVec3> origins = new List<IntVec3>(3);
            bool validPref = preferredOrigin.IsValid && preferredOrigin.InBounds(map);
            if (validPref) origins.Add(preferredOrigin);
            IntVec3 reference = validPref ? preferredOrigin : map.Center;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null) return origins;

            ISMTerminal nearestTerminal = null;
            int bestTerminalDist = int.MaxValue;
            IReadOnlyList<ISMTerminal> terminals = pool.Terminals;
            for (int i = 0; i < terminals.Count; i++)
            {
                ISMTerminal t = terminals[i];
                if (t == null || !t.IsActive || t.AsBuilding == null) continue;
                int dist = reference.IsValid ? t.AsBuilding.Position.DistanceToSquared(reference) : 0;
                if (dist < bestTerminalDist) { bestTerminalDist = dist; nearestTerminal = t; }
            }
            if (nearestTerminal != null)
            {
                IntVec3 terminalCell = nearestTerminal.DropCell;
                if (terminalCell.IsValid && terminalCell.InBounds(map)) AddUniqueOrigin(origins, terminalCell);
            }

            Building_SMStorageUnit nearestUnit = null;
            int bestUnitDist = int.MaxValue;
            IReadOnlyList<Building_SMStorageUnit> units = pool.Units;
            for (int i = 0; i < units.Count; i++)
            {
                Building_SMStorageUnit u = units[i];
                if (u == null || !u.IsActive) continue;
                int dist = reference.IsValid ? u.Position.DistanceToSquared(reference) : 0;
                if (dist < bestUnitDist) { bestUnitDist = dist; nearestUnit = u; }
            }
            if (nearestUnit != null && nearestUnit.Position.IsValid && nearestUnit.Position.InBounds(map))
            {
                AddUniqueOrigin(origins, nearestUnit.Position);
            }
            return origins;
        }

        private static void AddUniqueOrigin(List<IntVec3> origins, IntVec3 cell)
        {
            for (int i = 0; i < origins.Count; i++)
                if (origins[i] == cell) return;
            origins.Add(cell);
        }

        private static bool IsCellSafe(Map map, IntVec3 c, Thing sampleItem)
        {
            if (!c.InBounds(map) || !c.Standable(map) || c.Fogged(map) || c.Impassable(map)) return false;
            if (c.GetFirstThing(map, ThingDefOf.Fire) != null) return false;
            if (c.GetFirstThing<Building_SMHopper>(map) != null) return false;
            if (IsCellInVacuum(map, c)) return false;
            if (c.GetEdifice(map) != null) return false;
            return HasRoomForItem(map, c, sampleItem);
        }

        private static bool HasRoomForItem(Map map, IntVec3 c, Thing sampleItem)
        {
            List<Thing> things = c.GetThingList(map);
            int itemCount = 0;
            int needed = sampleItem != null ? Math.Min(sampleItem.stackCount, Math.Max(1, sampleItem.def.stackLimit)) : 1;
            if (things != null)
            {
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t == null || t.def == null || t.def.category != ThingCategory.Item) continue;
                    itemCount++;
                    if (sampleItem != null && t.CanStackWith(sampleItem)
                        && (t.def.stackLimit - t.stackCount) >= needed)
                    {
                        return true;
                    }
                }
            }
            int maxItems = c.GetMaxItemsAllowedInCell(map);
            if (maxItems <= 0) maxItems = 1;
            return itemCount < maxItems;
        }

        internal static bool IsCellInVacuum(Map map, IntVec3 c)
        {
            if (!SMFeatureGate.Odyssey) return false;
            EnsureVacuumProbe();
            if (vacuumProbeFaulted)
            {
                return true; // Fail-closed whenever vacuum detection is unreliable.
            }
            if (vacuumMethod != null)
            {
                try
                {
                    object result = vacuumMethod.Invoke(null, new object[] { c, map });
                    if (result is bool b) return b;
                    if (result != null) return Convert.ToSingle(result) > VacuumThreshold;
                    return true; // Fail-closed on unexpected null return.
                }
                catch (Exception ex)
                {
                    Log.WarningOnce("[StorageMechanism] Vacuum probe failed; failing closed for safe drops: " + ex.Message, 8821041);
                    vacuumProbeFaulted = true;
                    vacuumMethod = null;
                    return true;
                }
            }
            if (map != null && map.Biome != null && map.Biome.inVacuum)
            {
                return true;
            }
            return false;
        }

        private static void EnsureVacuumProbe()
        {
            if (vacuumProbed) return;
            vacuumProbed = true;
            try
            {
                Type gridType = typeof(IntVec3).Assembly.GetType("Verse.GridsUtility", false);
                if (gridType != null)
                {
                    vacuumMethod = gridType.GetMethod("GetVacuum", BindingFlags.Public | BindingFlags.Static,
                        null, new[] { typeof(IntVec3), typeof(Map) }, null);
                }
            }
            catch (Exception ex)
            {
                Log.WarningOnce("[StorageMechanism] Failed to reflect GridsUtility.GetVacuum: " + ex.Message, 8821042);
                vacuumProbeFaulted = true;
                vacuumMethod = null;
            }
        }
    }
}
