using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace StorageMechanism
{
    public struct SMDefUsableSummary
    {
        public long TotalAvail;
        public Thing LargestStack;
        public int LargestAvail;
    }

    // Multi-tier O(1) hot-path acceleration layer for MapComponent_StoragePool:
    // - Tier 0: O(1) Map -> Pool lookup (replaces linear O(components) scan in map.GetComponent)
    // - Tier 1: O(1) per-tick Pinned / Locked / Silver-keep hash snapshot (zero closure alloc)
    // - Tier 2: O(1) per-(Revision, ReservationRevision) usable ThingDef stack summaries
    // - Tier 3: O(1) per-tick FindNearestTerminal & GenConstruct.CanGetResources caches
    public sealed partial class MapComponent_StoragePool
    {
        private static Map cachedLastMap;
        private static MapComponent_StoragePool cachedLastPool;
        private static readonly Dictionary<int, MapComponent_StoragePool> poolByMapId =
            new Dictionary<int, MapComponent_StoragePool>(8);

        internal static void ClearStaticPoolCaches()
        {
            cachedLastMap = null;
            cachedLastPool = null;
            poolByMapId.Clear();
        }

        internal static MapComponent_StoragePool GetFast(Map map)
        {
            if (map == null) return null;
            if (ReferenceEquals(cachedLastMap, map))
            {
                return cachedLastPool;
            }
            int id = map.uniqueID;
            if (poolByMapId.TryGetValue(id, out MapComponent_StoragePool existing) &&
                existing != null && ReferenceEquals(existing.map, map))
            {
                cachedLastMap = map;
                cachedLastPool = existing;
                return existing;
            }
            MapComponent_StoragePool resolved = map.GetComponent<MapComponent_StoragePool>();
            if (resolved != null)
            {
                poolByMapId[id] = resolved;
                cachedLastMap = map;
                cachedLastPool = resolved;
            }
            return resolved;
        }

        private void RegisterInStaticCache()
        {
            if (map == null) return;
            poolByMapId[map.uniqueID] = this;
            cachedLastMap = map;
            cachedLastPool = this;
        }

        internal static int? TestTickOverride { get; set; }

        private static bool TryGetGameTick(out int tick)
        {
            TickManager tm = Current.Game?.tickManager;
            if (tm != null)
            {
                tick = tm.TicksGame;
                return true;
            }
            if (TestTickOverride.HasValue)
            {
                tick = TestTickOverride.Value;
                return true;
            }
            tick = 0;
            return false;
        }

        // Tier 1: O(1) ops snapshot (refreshed at most once per tick or on Revision change).
        private int opsSyncTick = int.MinValue;
        private long opsSyncRevision = -1;
        private int opsSyncRuleCount = -1;
        private int opsSyncPinCount = -1;
        private readonly HashSet<int> fastPinIds = new HashSet<int>();
        private readonly HashSet<string> fastLockedDefs = new HashSet<string>();
        private int fastSilverKeep;
        private bool fastOpsHasLocksOrPins;

        private void EnsureOpsSnapshot()
        {
            if (ops == null)
            {
                fastOpsHasLocksOrPins = false;
                fastSilverKeep = 0;
                return;
            }
            int rCount = ops.rules != null ? ops.rules.Count : 0;
            int pCount = ops.pins != null ? ops.pins.Count : 0;
            if (rCount == 0 && pCount == 0)
            {
                fastOpsHasLocksOrPins = false;
                fastSilverKeep = 0;
                opsSyncRuleCount = 0;
                opsSyncPinCount = 0;
                return;
            }
            bool hasTick = TryGetGameTick(out int tick);
            if (hasTick && tick == opsSyncTick && Revision == opsSyncRevision &&
                rCount == opsSyncRuleCount && pCount == opsSyncPinCount)
            {
                return;
            }
            fastPinIds.Clear();
            fastLockedDefs.Clear();
            fastSilverKeep = 0;
            if (pCount > 0)
            {
                List<int> pins = ops.pins;
                for (int i = 0; i < pCount; i++) fastPinIds.Add(pins[i]);
            }
            if (rCount > 0)
            {
                List<SMDirective> rules = ops.rules;
                for (int i = 0; i < rCount; i++)
                {
                    SMDirective d = rules[i];
                    if (d == null || string.IsNullOrEmpty(d.item)) continue;
                    if (d.locked) fastLockedDefs.Add(d.item);
                    if (d.item == "Silver") fastSilverKeep = d.keep;
                }
            }
            fastOpsHasLocksOrPins = fastPinIds.Count > 0 || fastLockedDefs.Count > 0;
            opsSyncTick = hasTick ? tick : int.MinValue;
            opsSyncRevision = Revision;
            opsSyncRuleCount = rCount;
            opsSyncPinCount = pCount;
        }

        internal bool IsPinnedFast(Thing t)
        {
            if (t == null || ops == null) return false;
            EnsureOpsSnapshot();
            if (!fastOpsHasLocksOrPins) return false;
            if (fastPinIds.Count > 0 && fastPinIds.Contains(t.thingIDNumber)) return true;
            if (fastLockedDefs.Count > 0 && t.def != null && fastLockedDefs.Contains(t.def.defName)) return true;
            return false;
        }

        internal int GetSilverKeepFast()
        {
            if (ops == null || ops.rules == null || ops.rules.Count == 0) return 0;
            EnsureOpsSnapshot();
            return fastSilverKeep;
        }

        // Per-tick lord restriction probe (99.9% of ticks have zero ritual/extraForbidden lords).
        private int lordScanTick = int.MinValue;
        private bool mapHasRestrictedLords;

        internal bool MapHasRestrictedLordsNow()
        {
            bool hasTick = TryGetGameTick(out int tick);
            if (hasTick && tick == lordScanTick) return mapHasRestrictedLords;
            lordScanTick = hasTick ? tick : int.MinValue;
            mapHasRestrictedLords = false;
            List<Lord> lords = map?.lordManager?.lords;
            if (lords != null)
            {
                for (int i = 0; i < lords.Count; i++)
                {
                    Lord l = lords[i];
                    if (l == null) continue;
                    if ((l.extraForbiddenThings != null && l.extraForbiddenThings.Count > 0) ||
                        l.CurLordToil is LordToil_Ritual)
                    {
                        mapHasRestrictedLords = true;
                        break;
                    }
                }
            }
            return mapHasRestrictedLords;
        }

        internal bool HasRegisteredHoppers => hoppers.Count > 0;
        internal bool HasRegisteredTerminals => terminals.Count > 0;

        // Fast withdrawal availability when IsStackUsable(stack, pawn) has ALREADY validated the stack & unit.
        internal int AvailableToWithdrawPrechecked(Thing stack)
        {
            reservedTotals.TryGetValue(stack, out int totalRes);
            int remaining = stack.stackCount - totalRes;
            if (remaining <= 0) return 0;
            return Spendable(stack, remaining);
        }

        // Tier 2: O(1) per-(Revision, ReservationRevision, tick) usable ThingDef stack summary cache.
        private long summaryRev = -1;
        private long summaryClaimRev = -1;
        private int summaryTick = int.MinValue;
        private readonly Dictionary<ThingDef, SMDefUsableSummary> usableSummaryCache =
            new Dictionary<ThingDef, SMDefUsableSummary>(64);

        internal SMDefUsableSummary GetUsableDefSummary(ThingDef def, Pawn pawn)
        {
            if (def == null) return default;
            bool pawnNeutral = pawn == null || !MapHasRestrictedLordsNow();
            int tick = 0;
            bool useCache = pawnNeutral && TryGetGameTick(out tick);
            if (useCache)
            {
                if (summaryRev != Revision || summaryClaimRev != ReservationRevision || summaryTick != tick)
                {
                    usableSummaryCache.Clear();
                    summaryRev = Revision;
                    summaryClaimRev = ReservationRevision;
                    summaryTick = tick;
                }
                else if (usableSummaryCache.TryGetValue(def, out SMDefUsableSummary hit))
                {
                    return hit;
                }
            }

            SMDefUsableSummary result = default;
            List<Thing> list = GetStacksOfDef(def);
            if (list != null && list.Count > 0)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    Thing s = list[i];
                    if (!IsStackUsable(s, pawnNeutral ? null : pawn)) continue;
                    int avail = AvailableToWithdrawPrechecked(s);
                    if (avail <= 0) continue;
                    result.TotalAvail += avail;
                    if (avail > result.LargestAvail)
                    {
                        result.LargestAvail = avail;
                        result.LargestStack = s;
                    }
                }
            }
            if (useCache)
            {
                usableSummaryCache[def] = result;
            }
            return result;
        }

        // O(1) reverse map from map.listerThings.listsByDef List<Thing> -> ThingDef
        // so GenClosest.ClosestThing_Global_Reachable misses can identify the queried ThingDef.
        private static readonly Func<object, Dictionary<ThingDef, List<Thing>>> listerListsByDefGetter =
            SMFastReflect.CompileFieldGetter<Dictionary<ThingDef, List<Thing>>>(
                AccessTools.Field(typeof(ListerThings), "listsByDef"));
        private static readonly List<Thing> listerEmptyList =
            AccessTools.Field(typeof(ListerThings), "EmptyList")?.GetValue(null) as List<Thing>;

        private Dictionary<List<Thing>, ThingDef> listerReverseMap;
        private int listerReverseSyncedCount = -1;

        internal bool TryResolveListerListToDef(List<Thing> list, out ThingDef def)
        {
            def = null;
            if (list == null || ReferenceEquals(list, listerEmptyList) || map?.listerThings == null) return false;
            if (list.Count > 0)
            {
                Thing first = list[0];
                if (first?.def != null && ReferenceEquals(map.listerThings.ThingsOfDef(first.def), list))
                {
                    def = first.def;
                    return true;
                }
                return false;
            }
            if (listerListsByDefGetter == null) return false;
            Dictionary<ThingDef, List<Thing>> byDef = listerListsByDefGetter(map.listerThings);
            if (byDef == null || byDef.Count == 0) return false;
            if (listerReverseMap == null) listerReverseMap = new Dictionary<List<Thing>, ThingDef>(byDef.Count);
            if (listerReverseMap.TryGetValue(list, out def) && def != null &&
                byDef.TryGetValue(def, out List<Thing> live) && ReferenceEquals(live, list))
            {
                return true;
            }
            def = null;
            if (listerReverseSyncedCount != byDef.Count || listerReverseMap.ContainsKey(list))
            {
                listerReverseMap.Clear();
                foreach (KeyValuePair<ThingDef, List<Thing>> kv in byDef)
                {
                    if (kv.Key != null && kv.Value != null && !ReferenceEquals(kv.Value, listerEmptyList))
                    {
                        listerReverseMap[kv.Value] = kv.Key;
                    }
                }
                listerReverseSyncedCount = byDef.Count;
                return listerReverseMap.TryGetValue(list, out def) && def != null;
            }
            return false;
        }

        // Tier 3A: O(1) per-tick FindNearestTerminal cache.
        private readonly struct TerminalQueryKey : IEquatable<TerminalQueryKey>
        {
            public readonly int PawnId;
            public readonly int OriginHash;
            public readonly byte MaxDanger;

            public TerminalQueryKey(int pawnId, IntVec3 origin, Danger maxDanger)
            {
                PawnId = pawnId;
                OriginHash = (origin.x << 16) ^ (origin.z & 0xFFFF);
                MaxDanger = (byte)maxDanger;
            }

            public bool Equals(TerminalQueryKey other)
                => PawnId == other.PawnId && OriginHash == other.OriginHash && MaxDanger == other.MaxDanger;

            public override bool Equals(object obj) => obj is TerminalQueryKey other && Equals(other);

            public override int GetHashCode() => ((PawnId * 397) ^ OriginHash) * 31 + MaxDanger;
        }

        private int termCacheTick = int.MinValue;
        private long termCacheRev = -1;
        private readonly Dictionary<TerminalQueryKey, ISMTerminal> terminalQueryCache =
            new Dictionary<TerminalQueryKey, ISMTerminal>(32);

        internal bool TryGetCachedNearestTerminal(Pawn pawn, IntVec3 origin, Danger maxDanger, out ISMTerminal terminal)
        {
            if (!TryGetGameTick(out int tick))
            {
                terminal = null;
                return false;
            }
            if (tick != termCacheTick || Revision != termCacheRev)
            {
                terminalQueryCache.Clear();
                termCacheTick = tick;
                termCacheRev = Revision;
                terminal = null;
                return false;
            }
            return terminalQueryCache.TryGetValue(new TerminalQueryKey(pawn.thingIDNumber, origin, maxDanger), out terminal);
        }

        internal void StoreCachedNearestTerminal(Pawn pawn, IntVec3 origin, Danger maxDanger, ISMTerminal terminal)
        {
            if (TryGetGameTick(out _) && terminalQueryCache.Count < 512)
            {
                terminalQueryCache[new TerminalQueryKey(pawn.thingIDNumber, origin, maxDanger)] = terminal;
            }
        }

        // Tier 3B: O(1) per-tick GenConstruct.CanGetResources cache.
        private readonly struct ConstructCacheKey : IEquatable<ConstructCacheKey>
        {
            public readonly int PawnId;
            public readonly int ThingId;
            public readonly bool Forced;

            public ConstructCacheKey(int pawnId, int thingId, bool forced)
            {
                PawnId = pawnId;
                ThingId = thingId;
                Forced = forced;
            }

            public bool Equals(ConstructCacheKey other)
                => PawnId == other.PawnId && ThingId == other.ThingId && Forced == other.Forced;

            public override bool Equals(object obj) => obj is ConstructCacheKey other && Equals(other);

            public override int GetHashCode() => (((PawnId * 397) ^ ThingId) * 2) + (Forced ? 1 : 0);
        }

        private int constructCacheTick = int.MinValue;
        private long constructCacheRev = -1;
        private long constructCacheClaimRev = -1;
        private readonly Dictionary<ConstructCacheKey, bool> constructResultCache =
            new Dictionary<ConstructCacheKey, bool>(64);

        internal bool TryGetCachedConstructResult(Pawn pawn, Thing thing, bool forced, out bool result)
        {
            if (!TryGetGameTick(out int tick))
            {
                result = false;
                return false;
            }
            if (tick != constructCacheTick || Revision != constructCacheRev || ReservationRevision != constructCacheClaimRev)
            {
                constructResultCache.Clear();
                constructCacheTick = tick;
                constructCacheRev = Revision;
                constructCacheClaimRev = ReservationRevision;
                result = false;
                return false;
            }
            return constructResultCache.TryGetValue(new ConstructCacheKey(pawn.thingIDNumber, thing.thingIDNumber, forced), out result);
        }

        internal void StoreCachedConstructResult(Pawn pawn, Thing thing, bool forced, bool result)
        {
            if (TryGetGameTick(out _) && constructResultCache.Count < 1024)
            {
                constructResultCache[new ConstructCacheKey(pawn.thingIDNumber, thing.thingIDNumber, forced)] = result;
            }
        }
    }

    [HarmonyPatch(typeof(Game), nameof(Game.ClearCaches))]
    internal static class Patch_SMClearHotCaches
    {
        private static void Postfix()
        {
            MapComponent_StoragePool.ClearStaticPoolCaches();
        }
    }
}
