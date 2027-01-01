using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // Pure, runtime-free snapshot and conservation verifier for gravship launch -> landing.
    public sealed class SMGravshipSnapshot
    {
        public int UnitCount;
        public int PodCount;
        public int StackCount;
        public long ItemCount;
        public int PawnCount;
        public readonly HashSet<int> UnitIds = new HashSet<int>();
        public readonly HashSet<int> PodIds = new HashSet<int>();
        public readonly HashSet<int> CraftTerminalIds = new HashSet<int>();
        public readonly HashSet<int> UniqueThingIds = new HashSet<int>();
        public readonly HashSet<int> PawnIds = new HashSet<int>();
        public readonly Dictionary<string, long> CountsByDef = new Dictionary<string, long>();

        public void AddDefCount(string defName, int count)
        {
            if (string.IsNullOrEmpty(defName) || count <= 0) return;
            CountsByDef.TryGetValue(defName, out long prev);
            CountsByDef[defName] = prev + count;
        }
    }

    public readonly struct SMGravshipConservationResult
    {
        public readonly bool Conserved;
        public readonly int MissingUnits;
        public readonly int MissingPods;
        public readonly int MissingCraftTerminals;
        public readonly int MissingPawns;
        public readonly long ItemDelta;
        public readonly int DefMismatches;
        public readonly int MissingUniqueThings;

        public SMGravshipConservationResult(
            bool conserved,
            int missingUnits,
            int missingPods,
            int missingPawns,
            long itemDelta,
            int defMismatches,
            int missingUniqueThings)
            : this(conserved, missingUnits, missingPods, 0, missingPawns, itemDelta, defMismatches, missingUniqueThings)
        {
        }

        public SMGravshipConservationResult(
            bool conserved,
            int missingUnits,
            int missingPods,
            int missingCraftTerminals,
            int missingPawns,
            long itemDelta,
            int defMismatches,
            int missingUniqueThings)
        {
            Conserved = conserved;
            MissingUnits = missingUnits;
            MissingPods = missingPods;
            MissingCraftTerminals = missingCraftTerminals;
            MissingPawns = missingPawns;
            ItemDelta = itemDelta;
            DefMismatches = defMismatches;
            MissingUniqueThings = missingUniqueThings;
        }
    }

    public static class SMGravshipConservationLogic
    {
        public static SMGravshipConservationResult Verify(SMGravshipSnapshot launched, SMGravshipSnapshot landed)
        {
            if (launched == null || landed == null)
            {
                return new SMGravshipConservationResult(false, 0, 0, 0, 0L, 0, 0);
            }
            int missingUnits = 0;
            foreach (int id in launched.UnitIds)
            {
                if (!landed.UnitIds.Contains(id)) missingUnits++;
            }
            int missingPods = 0;
            foreach (int id in launched.PodIds)
            {
                if (!landed.PodIds.Contains(id)) missingPods++;
            }
            int missingCraftTerminals = 0;
            foreach (int id in launched.CraftTerminalIds)
            {
                if (!landed.CraftTerminalIds.Contains(id)) missingCraftTerminals++;
            }
            int missingPawns = 0;
            foreach (int id in launched.PawnIds)
            {
                if (!landed.PawnIds.Contains(id)) missingPawns++;
            }
            int missingUnique = 0;
            foreach (int id in launched.UniqueThingIds)
            {
                if (!landed.UniqueThingIds.Contains(id)) missingUnique++;
            }
            int defMismatches = 0;
            foreach (KeyValuePair<string, long> kv in launched.CountsByDef)
            {
                landed.CountsByDef.TryGetValue(kv.Key, out long landedCount);
                if (landedCount != kv.Value) defMismatches++;
            }
            foreach (KeyValuePair<string, long> kv in landed.CountsByDef)
            {
                if (!launched.CountsByDef.ContainsKey(kv.Key) && kv.Value != 0L) defMismatches++;
            }
            long itemDelta = landed.ItemCount - launched.ItemCount;
            bool ok = missingUnits == 0 && missingPods == 0 && missingCraftTerminals == 0 && missingPawns == 0
                && missingUnique == 0 && defMismatches == 0 && itemDelta == 0L;
            return new SMGravshipConservationResult(ok, missingUnits, missingPods, missingCraftTerminals, missingPawns, itemDelta, defMismatches, missingUnique);
        }
    }

    // Zero-hard-dependency soft-reflection Harmony bridge for RimWorld 1.7 Odyssey gravship
    // launch (GravshipUtility.GenerateGravship) and landing (GravshipPlacementUtility.PlaceGravshipInMap).
    public static class SMGravshipLifecyclePatch
    {
        // Weak table ensures aborted flights or save/reloads never leak Gravship references.
        private static readonly ConditionalWeakTable<object, SMGravshipSnapshot> InFlightSnapshots =
            new ConditionalWeakTable<object, SMGravshipSnapshot>();
        private static PropertyInfo gravshipThingsProp;
        private static PropertyInfo gravshipPawnsProp;
        private static PropertyInfo engineMapProp;

        public static bool Applied { get; private set; }

        public static void TryApply(Harmony harmony)
        {
            if (!SMFeatureGate.Odyssey || harmony == null || Applied) return;
            MethodInfo genMethod = null;
            MethodInfo placeMethod = null;
            HarmonyMethod genPre = null;
            HarmonyMethod genPost = null;
            bool patchedGen = false;
            try
            {
                Assembly asm = typeof(Map).Assembly;
                Type utilType = asm.GetType("RimWorld.GravshipUtility", false);
                Type placeType = asm.GetType("RimWorld.GravshipPlacementUtility", false);
                Type gravType = asm.GetType("RimWorld.Planet.Gravship", false);
                if (utilType == null || placeType == null || gravType == null)
                {
                    return;
                }

                gravshipThingsProp = gravType.GetProperty("Things", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                gravshipPawnsProp = gravType.GetProperty("Pawns", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                engineMapProp = typeof(Thing).GetProperty("Map", BindingFlags.Public | BindingFlags.Instance);
                if (gravshipThingsProp == null || gravshipPawnsProp == null)
                {
                    Log.WarningOnce("[StorageMechanism] Gravship Things/Pawns properties not found; skipping gravship conservation patch.", 8821701);
                    return;
                }

                genMethod = utilType.GetMethod("GenerateGravship", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                placeMethod = placeType.GetMethod("PlaceGravshipInMap", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (!ValidateGenerateSignature(genMethod, gravType) || !ValidatePlaceSignature(placeMethod, gravType))
                {
                    Log.WarningOnce("[StorageMechanism] Gravship lifecycle method signatures changed; skipping gravship conservation patch.", 8821702);
                    return;
                }

                genPre = new HarmonyMethod(typeof(SMGravshipLifecyclePatch), nameof(GenerateGravship_Prefix));
                genPost = new HarmonyMethod(typeof(SMGravshipLifecyclePatch), nameof(GenerateGravship_Postfix));
                HarmonyMethod placePost = new HarmonyMethod(typeof(SMGravshipLifecyclePatch), nameof(PlaceGravshipInMap_Postfix));

                harmony.Patch(genMethod, prefix: genPre, postfix: genPost);
                patchedGen = true;
                harmony.Patch(placeMethod, postfix: placePost);
                Applied = true;
            }
            catch (Exception ex)
            {
                if (patchedGen && genMethod != null)
                {
                    try
                    {
                        if (genPre != null) harmony.Unpatch(genMethod, genPre.method);
                        if (genPost != null) harmony.Unpatch(genMethod, genPost.method);
                    }
                    catch { }
                }
                Bootstrap.ReportError("SMGravshipLifecyclePatch.TryApply", ex);
            }
        }

        private static bool ValidateGenerateSignature(MethodInfo m, Type gravType)
        {
            if (m == null || !gravType.IsAssignableFrom(m.ReturnType)) return false;
            ParameterInfo[] ps = m.GetParameters();
            return ps.Length == 1 && typeof(Thing).IsAssignableFrom(ps[0].ParameterType);
        }

        private static bool ValidatePlaceSignature(MethodInfo m, Type gravType)
        {
            if (m == null) return false;
            ParameterInfo[] ps = m.GetParameters();
            if (ps.Length < 3) return false;
            return gravType.IsAssignableFrom(ps[0].ParameterType) && ps[2].ParameterType == typeof(Map);
        }

        private static void GenerateGravship_Prefix(object __0, out Dictionary<int, long> __state)
        {
            __state = null;
            try
            {
                Map map = __0 != null ? engineMapProp?.GetValue(__0) as Map : null;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
                if (pool == null) return;
                __state = new Dictionary<int, long>(pool.Units.Count);
                for (int i = 0; i < pool.Units.Count; i++)
                {
                    Building_SMStorageUnit u = pool.Units[i];
                    if (u == null || u.InnerContainer == null) continue;
                    long items = 0L;
                    for (int k = 0; k < u.InnerContainer.Count; k++)
                    {
                        Thing t = u.InnerContainer[k];
                        if (t != null && !t.Destroyed && t.stackCount > 0) items += t.stackCount;
                    }
                    __state[u.thingIDNumber] = items;
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("GravshipGeneratePrefix", ex);
            }
        }

        private static void GenerateGravship_Postfix(object __result, Dictionary<int, long> __state)
        {
            if (__result == null) return;
            try
            {
                SMGravshipSnapshot snap = CaptureFromGravship(__result, __state);
                if (snap.UnitCount > 0 || snap.PodCount > 0 || snap.CraftTerminalIds.Count > 0 || snap.PawnCount > 0)
                {
                    InFlightSnapshots.Remove(__result);
                    InFlightSnapshots.Add(__result, snap);
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("GravshipGeneratePostfix", ex);
            }
        }

        private static void PlaceGravshipInMap_Postfix(object gravship, Map map)
        {
            if (gravship == null || map == null) return;
            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
                if (pool != null)
                {
                    pool.MarkDirty();
                    map.resourceCounter?.UpdateResourceCounts();
                }
                if (!InFlightSnapshots.TryGetValue(gravship, out SMGravshipSnapshot launched))
                {
                    return;
                }
                InFlightSnapshots.Remove(gravship);

                SMGravshipSnapshot landed = CaptureFromMap(map, launched);
                SMGravshipConservationResult result = SMGravshipConservationLogic.Verify(launched, landed);

                if (pool != null)
                {
                    string detail = result.Conserved
                        ? "conserved units=" + launched.UnitCount + " pods=" + launched.PodCount + " craft=" + launched.CraftTerminalIds.Count + " items=" + launched.ItemCount + " pawns=" + launched.PawnCount
                        : "delta units=-" + result.MissingUnits + " pods=-" + result.MissingPods + " craft=-" + result.MissingCraftTerminals + " pawns=-" + result.MissingPawns + " defs=" + result.DefMismatches + " items=" + result.ItemDelta;
                    pool.RecordAudit(SMAuditKind.GravshipTransit, null, (int)Math.Min(int.MaxValue, landed.ItemCount), detail);
                }

                if (!result.Conserved)
                {
                    Log.Warning("[StorageMechanism] Gravship landing conservation warning: missingUnits="
                        + result.MissingUnits + " missingPods=" + result.MissingPods
                        + " missingCraftTerminals=" + result.MissingCraftTerminals
                        + " missingPawns=" + result.MissingPawns + " defMismatches=" + result.DefMismatches
                        + " missingUnique=" + result.MissingUniqueThings + " itemDelta=" + result.ItemDelta);
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("GravshipPlacePostfix", ex);
            }
        }

        private static SMGravshipSnapshot CaptureFromGravship(object gravship, Dictionary<int, long> preLaunchCounts)
        {
            SMGravshipSnapshot snap = new SMGravshipSnapshot();
            if (gravshipThingsProp?.GetValue(gravship) is System.Collections.IEnumerable things)
            {
                foreach (object obj in things)
                {
                    if (obj is Building_SMStorageUnit unit)
                    {
                        long before = 0L;
                        bool hadPre = preLaunchCounts != null && preLaunchCounts.TryGetValue(unit.thingIDNumber, out before);
                        long captured = RecordUnitIntoSnapshot(snap, unit);
                        if (hadPre && captured != before)
                        {
                            Log.Warning("[StorageMechanism] Unit " + unit.LabelCap + " item count changed during GenerateGravship: pre=" + before + " post=" + captured);
                        }
                    }
                    else if (obj is Building_SMBlackboxPod pod)
                    {
                        RecordPodIntoSnapshot(snap, pod);
                    }
                    else if (obj is Building_SMCraftTerminal crafter)
                    {
                        RecordCraftTerminalIntoSnapshot(snap, crafter);
                    }
                }
            }
            if (gravshipPawnsProp?.GetValue(gravship) is System.Collections.IEnumerable pawns)
            {
                foreach (object obj in pawns)
                {
                    if (obj is Pawn p && !p.Destroyed && snap.PawnIds.Add(p.thingIDNumber))
                    {
                        snap.PawnCount++;
                    }
                }
            }
            return snap;
        }

        private static SMGravshipSnapshot CaptureFromMap(Map map, SMGravshipSnapshot launched)
        {
            SMGravshipSnapshot snap = new SMGravshipSnapshot();
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool != null)
            {
                for (int i = 0; i < pool.Units.Count; i++)
                {
                    Building_SMStorageUnit u = pool.Units[i];
                    if (u != null && launched.UnitIds.Contains(u.thingIDNumber))
                    {
                        RecordUnitIntoSnapshot(snap, u);
                    }
                }
            }
            if (map.listerBuildings != null && (launched.PodIds.Count > 0 || launched.CraftTerminalIds.Count > 0))
            {
                List<Building> buildings = map.listerBuildings.allBuildingsColonist;
                for (int i = 0; i < buildings.Count; i++)
                {
                    if (buildings[i] is Building_SMBlackboxPod pod && launched.PodIds.Contains(pod.thingIDNumber))
                    {
                        RecordPodIntoSnapshot(snap, pod);
                    }
                    else if (buildings[i] is Building_SMCraftTerminal crafter && launched.CraftTerminalIds.Contains(crafter.thingIDNumber))
                    {
                        RecordCraftTerminalIntoSnapshot(snap, crafter);
                    }
                }
            }
            if (map.mapPawns != null && launched.PawnIds.Count > 0)
            {
                IReadOnlyList<Pawn> allPawns = map.mapPawns.AllPawns;
                for (int i = 0; i < allPawns.Count; i++)
                {
                    Pawn p = allPawns[i];
                    if (p != null && launched.PawnIds.Contains(p.thingIDNumber) && snap.PawnIds.Add(p.thingIDNumber))
                    {
                        snap.PawnCount++;
                    }
                }
            }
            return snap;
        }

        private static long RecordUnitIntoSnapshot(SMGravshipSnapshot snap, Building_SMStorageUnit unit)
        {
            if (unit == null || !snap.UnitIds.Add(unit.thingIDNumber)) return 0L;
            snap.UnitCount++;
            return RecordContainerIntoSnapshot(snap, unit.InnerContainer);
        }

        private static long RecordPodIntoSnapshot(SMGravshipSnapshot snap, Building_SMBlackboxPod pod)
        {
            if (pod == null || !snap.PodIds.Add(pod.thingIDNumber)) return 0L;
            snap.PodCount++;
            return RecordContainerIntoSnapshot(snap, pod.InnerContainer);
        }

        private static long RecordCraftTerminalIntoSnapshot(SMGravshipSnapshot snap, Building_SMCraftTerminal crafter)
        {
            if (crafter == null || !snap.CraftTerminalIds.Add(crafter.thingIDNumber)) return 0L;
            return RecordContainerIntoSnapshot(snap, crafter.HeldIngredientsForSnapshot)
                 + RecordContainerIntoSnapshot(snap, crafter.PendingProductsForSnapshot);
        }

        private static long RecordContainerIntoSnapshot(SMGravshipSnapshot snap, ThingOwner<Thing> owner)
        {
            if (owner == null) return 0L;
            long count = 0L;
            for (int i = 0; i < owner.Count; i++)
            {
                Thing t = owner[i];
                if (t == null || t.Destroyed || t.stackCount <= 0) continue;
                snap.StackCount++;
                snap.ItemCount += t.stackCount;
                count += t.stackCount;
                snap.AddDefCount(t.def?.defName, t.stackCount);
                if (SMThingLedgerItemOps.IsUniqueInstance(t))
                {
                    snap.UniqueThingIds.Add(t.thingIDNumber);
                }
            }
            return count;
        }
    }
}
