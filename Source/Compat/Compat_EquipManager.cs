using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // Zero-hard-dependency soft-reflection bridge for [DR] Dream's Equip Manager (3829947059).
    // Exposes StorageMechanism vault apparel/weapons/equipment to EquipManager's storage catalog
    // and executes D0 atomic withdrawal with GrantReabsorbLease + full rollback on failure.
    // Leaves Magic Storage items completely untouched when both mods are installed.
    internal static class Compat_EquipManager
    {
        private static ConstructorInfo entryCtor;

        internal static void TryApply(Harmony harmony)
        {
            if (harmony == null) return;
            try
            {
                Type compatType = AccessTools.TypeByName("EquipManager.MagicStorageCompatibility");
                Type entryType = AccessTools.TypeByName("EquipManager.EquipmentEntry");
                if (compatType == null || entryType == null) return;

                entryCtor = AccessTools.Constructor(entryType, new[] { typeof(Thing), typeof(Pawn), typeof(Thing) });
                MethodInfo activeGetter = AccessTools.PropertyGetter(compatType, "Active");
                MethodInfo isStoredMethod = AccessTools.Method(compatType, "IsStored", new[] { typeof(Thing) });
                Type entryListType = typeof(List<>).MakeGenericType(entryType);
                MethodInfo appendMethod = AccessTools.Method(compatType, "Append",
                    new[] { typeof(Map), entryListType, typeof(HashSet<Thing>) });
                MethodInfo withdrawMethod = AccessTools.Method(compatType, "Withdraw",
                    new[] { typeof(Thing), typeof(Map), typeof(Func<Thing, Thing, string>), typeof(int) });

                if (entryCtor == null || activeGetter == null || isStoredMethod == null ||
                    appendMethod == null || withdrawMethod == null)
                {
                    return;
                }

                harmony.Patch(activeGetter, postfix: new HarmonyMethod(typeof(Compat_EquipManager), nameof(Active_Postfix)));
                harmony.Patch(isStoredMethod, postfix: new HarmonyMethod(typeof(Compat_EquipManager), nameof(IsStored_Postfix)));
                harmony.Patch(appendMethod, postfix: new HarmonyMethod(typeof(Compat_EquipManager), nameof(Append_Postfix)));
                harmony.Patch(withdrawMethod, prefix: new HarmonyMethod(typeof(Compat_EquipManager), nameof(Withdraw_Prefix)));
                Log.Message("[StorageMechanism] Dream's Equip Manager soft bridge enabled.");
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CompatEquipManager.Init", ex);
            }
        }

        private static bool IsVaultEquipItem(Thing item, out MapComponent_StoragePool pool, out Building_SMStorageUnit unit)
        {
            pool = null;
            unit = null;
            if (item == null || item.Destroyed || item.Spawned || item.stackCount <= 0) return false;
            unit = item.holdingOwner?.Owner as Building_SMStorageUnit;
            if (unit == null || !unit.IsActive || unit.Map == null || unit.Position.Fogged(unit.Map)) return false;
            pool = MapComponent_StoragePool.Get(unit.Map);
            return pool != null && pool.AllowsAutoWithdraw && pool.IsStackUsable(item, null) &&
                pool.AvailableToWithdraw(item, null) > 0;
        }

        private static Building_SMStorageUnit FindAnchorBuilding(MapComponent_StoragePool pool, Map map, Building_SMStorageUnit fallbackUnit)
        {
            if (pool != null)
            {
                IReadOnlyList<Building_SMStorageUnit> units = pool.Units;
                for (int i = 0; i < units.Count; i++)
                {
                    Building_SMStorageUnit u = units[i];
                    if (u != null && u.IsActive && u.IsCore && u.Spawned && u.Map == map &&
                        !u.Position.Fogged(map) && !u.IsForbidden(Faction.OfPlayer))
                    {
                        return u;
                    }
                }
            }
            return fallbackUnit;
        }

        private static void Active_Postfix(ref bool __result)
        {
            if (__result) return;
            try
            {
                List<Map> maps = Find.Maps;
                if (maps == null) return;
                for (int i = 0; i < maps.Count; i++)
                {
                    MapComponent_StoragePool pool = MapComponent_StoragePool.Get(maps[i]);
                    if (pool != null && pool.AllowsAutoWithdraw && pool.ActiveUnitCount > 0)
                    {
                        __result = true;
                        return;
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatEquipManager.Active", ex); }
        }

        private static void IsStored_Postfix(Thing item, ref bool __result)
        {
            if (__result) return;
            try
            {
                if (IsVaultEquipItem(item, out _, out _))
                {
                    __result = true;
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatEquipManager.IsStored", ex); }
        }

        private static void Append_Postfix(Map map, object items, HashSet<Thing> seen)
        {
            if (map == null || !(items is IList list) || seen == null) return;
            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
                if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return;

                Building_SMStorageUnit primaryAnchor = FindAnchorBuilding(pool, map, null);
                IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
                if (indexed == null || indexed.Count == 0) return;

                foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
                {
                    ThingDef def = kv.Key;
                    if (def == null || def.category != ThingCategory.Item || !def.EverHaulable) continue;
                    List<Thing> bucket = kv.Value;
                    if (bucket == null) continue;
                    for (int i = 0; i < bucket.Count; i++)
                    {
                        Thing s = bucket[i];
                        if (!IsVaultEquipItem(s, out _, out Building_SMStorageUnit unit) || unit.Map != map) continue;
                        if (!seen.Add(s)) continue;
                        Building_SMStorageUnit anchor = primaryAnchor ?? unit;
                        object entry = entryCtor.Invoke(new object[] { s, null, anchor });
                        if (entry != null) list.Add(entry);
                    }
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompatEquipManager.Append", ex); }
        }

        private static bool Withdraw_Prefix(Thing item, Map map, Func<Thing, Thing, string> receive, int count, ref string __result)
        {
            if (item == null || item.Spawned || !(item.holdingOwner?.Owner is Building_SMStorageUnit unit))
            {
                return true; // Not a StorageMechanism vault item; let Magic Storage handle it.
            }

            try
            {
                if (map == null || unit.Map != map || !unit.IsActive || unit.Position.Fogged(map) ||
                    unit.IsForbidden(Faction.OfPlayer))
                {
                    __result = "StorageMechanism unit unavailable.";
                    return false;
                }
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
                if (pool == null || !pool.AllowsAutoWithdraw)
                {
                    __result = "StorageMechanism auto-withdraw disabled.";
                    return false;
                }
                if (count < 1 || !pool.IsStackUsable(item, null))
                {
                    __result = "StorageMechanism item unavailable.";
                    return false;
                }
                int avail = pool.AvailableToWithdraw(item, null);
                if (avail < count)
                {
                    __result = "StorageMechanism stock short (" + avail + "/" + count + ").";
                    return false;
                }
                if (receive == null)
                {
                    __result = "StorageMechanism receiver missing.";
                    return false;
                }

                Building_SMStorageUnit anchor = FindAnchorBuilding(pool, map, unit);
                object token = new object();
                ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
                Thing actual = null;
                bool succeeded = false;
                try
                {
                    if (pool.ReserveOutgoing(token, item, count) < count)
                    {
                        __result = "StorageMechanism reservation failed.";
                        return false;
                    }
                    int got = pool.TryWithdrawToContainer(token, item, count, temp, out actual);
                    if (got < count || actual == null || actual.Destroyed)
                    {
                        __result = "StorageMechanism withdraw failed.";
                        return false;
                    }

                    string refusal = receive(actual, anchor);
                    if (refusal == null)
                    {
                        if (!actual.Destroyed && actual.Spawned)
                        {
                            pool.GrantReabsorbLease(actual, 2400);
                        }
                        succeeded = true;
                        __result = null;
                        return false;
                    }
                    __result = refusal;
                    return false;
                }
                finally
                {
                    try
                    {
                        if (!succeeded && actual != null && !actual.Destroyed && actual.stackCount > 0)
                        {
                            ReturnFailedWithdraw(pool, temp, actual, anchor != null ? anchor.Position : map.Center);
                        }
                        else if (temp.Count > 0)
                        {
                            pool.RescueAllFromTempOwner(temp, anchor != null ? anchor.Position : map.Center);
                        }
                    }
                    finally
                    {
                        pool.ReleaseOutgoing(token);
                    }
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CompatEquipManager.Withdraw", ex);
                __result = "StorageMechanism error: " + ex.GetBaseException().Message;
                return false;
            }
        }

        private static void ReturnFailedWithdraw(MapComponent_StoragePool pool, ThingOwner<Thing> temp, Thing actual, IntVec3 fallback)
        {
            if (temp.Contains(actual))
            {
                pool.TryStoreFromOwner(temp, actual, actual.stackCount);
                if (!actual.Destroyed && temp.Contains(actual))
                {
                    pool.RescueOrphan(actual, fallback);
                }
                return;
            }
            if (actual.Spawned && actual.Map == pool.map)
            {
                pool.TryStoreSpawned(actual);
                if (!actual.Destroyed && actual.Spawned)
                {
                    pool.GrantReabsorbLease(actual, 2400);
                }
                return;
            }
            if (!actual.Spawned && actual.holdingOwner == null)
            {
                pool.RescueOrphan(actual, fallback);
            }
        }
    }
}
