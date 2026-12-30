using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    /// <summary>
    /// Frozen stable public API facade (v1.0.0) for external mods integrating with
    /// The Storage Mechanism. All entry points perform Fail-Closed parameter validation
    /// and route mutations through the D0 two-phase atomic ledger.
    /// </summary>
    public static partial class StorageMechanismAPI
    {
        public const int ApiVersionMajor = SMStorageApiLogic.ApiVersionMajor;
        public const int ApiVersionMinor = SMStorageApiLogic.ApiVersionMinor;
        public const int ApiVersionPatch = SMStorageApiLogic.ApiVersionPatch;
        public const string ApiVersionString = SMStorageApiLogic.ApiVersionString;

        public static Version ApiVersion => new Version(ApiVersionMajor, ApiVersionMinor, ApiVersionPatch);

        [ThreadStatic]
        private static bool isDispatchingAudit;

        /// <summary>
        /// Fired after an audit entry is recorded on a map's storage pool (always after
        /// the D0 transaction scope closes). Subscribers are invoked inside an isolated
        /// try/catch and guarded against reentrant dispatch.
        /// </summary>
        public static event Action<Map, SMAuditEntry> OnPoolAuditRecorded;

        public static bool IsCompatible(int requiredMajor, int minMinor = 0)
        {
            return SMStorageApiLogic.IsCompatible(requiredMajor, minMinor);
        }

        // ==================== Pool & Capacity Queries ====================

        public static bool HasActivePool(Map map)
        {
            MapComponent_StoragePool pool = GetValidPool(map);
            return pool != null && pool.ActiveUnitCount > 0;
        }

        public static SMReadinessMode GetReadinessMode(Map map)
        {
            MapComponent_StoragePool pool = GetValidPool(map);
            return pool != null ? pool.ReadinessMode : SMReadinessMode.EmergencySilent;
        }

        public static bool AllowsAutoWithdraw(Map map)
        {
            MapComponent_StoragePool pool = GetValidPool(map);
            return pool != null && pool.AllowsAutoWithdraw;
        }

        public static SMPoolCapacitySnapshot GetCapacity(Map map)
        {
            MapComponent_StoragePool pool = GetValidPool(map);
            if (pool == null)
            {
                return new SMPoolCapacitySnapshot
                {
                    Valid = false,
                    ReadinessMode = SMReadinessMode.EmergencySilent
                };
            }
            pool.GetTotalSlotStats(out long used, out long total);
            return new SMPoolCapacitySnapshot
            {
                Valid = true,
                IsInfiniteCapacity = pool.HasInfiniteCapacity,
                UsedSlots = used,
                TotalSlots = total,
                ActiveUnits = pool.ActiveUnitCount,
                ActiveCores = pool.ActiveCoreCount,
                ActiveTerminals = pool.ActiveTerminalCount,
                ReadinessMode = pool.ReadinessMode
            };
        }

        // ==================== Inventory Queries ====================

        public static long GetTotalCount(Map map, ThingDef def)
        {
            if (def == null) return 0L;
            MapComponent_StoragePool pool = GetValidPool(map);
            return pool != null ? pool.GetTotalCount(def) : 0L;
        }

        public static long GetAvailableCount(Map map, ThingDef def, Predicate<Thing> filter = null, Pawn forPawn = null)
        {
            return QueryItem(map, def, filter, forPawn).AvailableCount;
        }

        public static SMItemCountSnapshot QueryItem(Map map, ThingDef def, Predicate<Thing> filter = null, Pawn forPawn = null)
        {
            if (def == null) return default(SMItemCountSnapshot);
            MapComponent_StoragePool pool = GetValidPool(map);
            if (pool == null) return default(SMItemCountSnapshot);

            SMItemCountSnapshot snap = new SMItemCountSnapshot { Valid = true };
            List<Thing> stacks = pool.GetStacksOfDef(def);
            if (stacks == null || stacks.Count == 0) return snap;
            // Snapshot before invoking any external filter predicate so reentrant mutations cannot break enumeration.
            List<Thing> snapshot = filter != null ? new List<Thing>(stacks) : stacks;

            for (int i = 0; i < snapshot.Count; i++)
            {
                Thing s = snapshot[i];
                if (s == null || s.Destroyed || s.stackCount <= 0) continue;
                if (filter != null)
                {
                    if (!SafePredicate(filter, s)) continue;
                    // Re-validate stack state after external callback in case it mutated the pool.
                    if (s.Destroyed || s.stackCount <= 0 || !(s.holdingOwner?.Owner is Building_SMStorageUnit u) || !u.IsActive || u.Map != map) continue;
                }

                snap.TotalCount = SMCapacityMath.SafeAdd(snap.TotalCount, s.stackCount);
                if (pool.IsStackUsable(s, forPawn))
                {
                    int avail = pool.AvailableToWithdraw(s, null);
                    if (avail > 0)
                    {
                        snap.AvailableCount = SMCapacityMath.SafeAdd(snap.AvailableCount, avail);
                        snap.MatchingStacks++;
                    }
                }
            }
            return snap;
        }

        public static int GetAcceptableCount(Map map, Thing item)
        {
            if (item == null || item.Destroyed || item.stackCount <= 0 || item is Pawn || item is Corpse) return 0;
            MapComponent_StoragePool pool = GetValidPool(map);
            return pool != null ? pool.ComputeAcceptableCount(item) : 0;
        }

        public static bool CanAcceptAny(Map map, Thing item)
        {
            return GetAcceptableCount(map, item) > 0;
        }

        public static int CollectMatchingStacks(
            Map map,
            ThingDef def,
            List<Thing> outStacks,
            Predicate<Thing> filter = null,
            Pawn forPawn = null,
            bool requireAvailable = true)
        {
            if (outStacks == null) return 0;
            outStacks.Clear();
            if (def == null) return 0;
            MapComponent_StoragePool pool = GetValidPool(map);
            if (pool == null) return 0;

            List<Thing> stacks = pool.GetStacksOfDef(def);
            if (stacks == null || stacks.Count == 0) return 0;
            List<Thing> snapshot = filter != null ? new List<Thing>(stacks) : stacks;

            for (int i = 0; i < snapshot.Count; i++)
            {
                Thing s = snapshot[i];
                if (s == null || s.Destroyed || s.stackCount <= 0) continue;
                if (requireAvailable && !pool.IsStackUsable(s, forPawn)) continue;
                if (requireAvailable && pool.AvailableToWithdraw(s, null) <= 0) continue;
                if (filter != null)
                {
                    if (!SafePredicate(filter, s)) continue;
                    if (s.Destroyed || s.stackCount <= 0 || !(s.holdingOwner?.Owner is Building_SMStorageUnit u) || !u.IsActive || u.Map != map) continue;
                    if (requireAvailable && (!pool.IsStackUsable(s, forPawn) || pool.AvailableToWithdraw(s, null) <= 0)) continue;
                }
                outStacks.Add(s);
            }
            return outStacks.Count;
        }

        // ==================== Cross-Map Grid & Audit Queries ====================

        public static bool IsCrossMapGridLinked(Map map, out SMGridOfflineReason offlineReason)
        {
            offlineReason = SMGridOfflineReason.MapUnloaded;
            if (map == null || map.Disposed) return false;
            WorldComponent_SMGlobalGrid grid = WorldComponent_SMGlobalGrid.Get();
            if (grid == null)
            {
                offlineReason = SMGridOfflineReason.NoActiveHubCore;
                return false;
            }
            offlineReason = grid.GetMapLinkStatus(map);
            return offlineReason == SMGridOfflineReason.None;
        }

        public static SMGridTransferResult TryCrossMapTransfer(Map sourceMap, Map destMap, Thing stack, int requestedCount)
        {
            WorldComponent_SMGlobalGrid grid = WorldComponent_SMGlobalGrid.Get();
            if (grid == null)
            {
                return new SMGridTransferResult
                {
                    RequestedCount = Math.Max(0, requestedCount),
                    Status = SMGridTransferStatus.GridOffline,
                    OfflineReason = SMGridOfflineReason.NoActiveHubCore
                };
            }
            return grid.TryTransferStack(sourceMap, destMap, stack, requestedCount);
        }

        public static SMGridTransferResult TryCrossMapPullDef(Map destMap, ThingDef def, int requestedCount, Map specificSourceMap = null)
        {
            WorldComponent_SMGlobalGrid grid = WorldComponent_SMGlobalGrid.Get();
            if (grid == null)
            {
                return new SMGridTransferResult
                {
                    RequestedCount = Math.Max(0, requestedCount),
                    Status = SMGridTransferStatus.GridOffline,
                    OfflineReason = SMGridOfflineReason.NoActiveHubCore
                };
            }
            return grid.TryPullDefToMap(destMap, def, requestedCount, specificSourceMap);
        }

        public static int GetRecentAuditEntries(
            Map map,
            List<SMAuditEntry> outEntries,
            int maxCount = 50,
            SMAuditKind? kindFilter = null)
        {
            if (outEntries == null) return 0;
            outEntries.Clear();
            int limit = SMStorageApiLogic.ClampAuditQueryCount(maxCount);
            if (limit <= 0) return 0;

            MapComponent_StoragePool pool = GetValidPool(map);
            IReadOnlyList<SMAuditEntry> src = pool?.AuditLog?.Entries;
            if (src == null || src.Count == 0) return 0;

            for (int i = src.Count - 1; i >= 0 && outEntries.Count < limit; i--)
            {
                SMAuditEntry e = src[i];
                if (e == null) continue;
                if (kindFilter.HasValue && e.kind != kindFilter.Value) continue;
                // Return a defensive copy so external callers cannot mutate internal audit history.
                outEntries.Add(new SMAuditEntry
                {
                    tick = e.tick,
                    kind = e.kind,
                    itemDefName = e.itemDefName,
                    count = e.count,
                    detail = e.detail
                });
            }
            return outEntries.Count;
        }

        // ==================== Internal Helpers ====================

        internal static void NotifyAuditRecorded(Map map, int tick, SMAuditKind kind, string defName, int count, string detail)
        {
            if (isDispatchingAudit) return;
            Action<Map, SMAuditEntry> handlers = OnPoolAuditRecorded;
            if (handlers == null) return;

            isDispatchingAudit = true;
            try
            {
                Delegate[] list = handlers.GetInvocationList();
                for (int i = 0; i < list.Length; i++)
                {
                    try
                    {
                        SMAuditEntry copy = new SMAuditEntry
                        {
                            tick = tick,
                            kind = kind,
                            itemDefName = defName,
                            count = count,
                            detail = detail
                        };
                        ((Action<Map, SMAuditEntry>)list[i])(map, copy);
                    }
                    catch (Exception ex)
                    {
                        ReportApiError("API.OnPoolAuditRecorded", ex);
                    }
                }
            }
            finally
            {
                isDispatchingAudit = false;
            }
        }

        private static MapComponent_StoragePool GetValidPool(Map map)
        {
            if (map == null || map.Disposed) return null;
            return MapComponent_StoragePool.Get(map);
        }

        private static bool SafePredicate(Predicate<Thing> predicate, Thing item)
        {
            try
            {
                return predicate(item);
            }
            catch (Exception ex)
            {
                ReportApiError("API.FilterPredicate", ex);
                return false; // Fail-Closed
            }
        }

        private static void ReportApiError(string context, Exception ex)
        {
            if (ex == null) return;
            try
            {
                int key = (context + ":" + ex.GetType().FullName + ":" + ex.Message).GetHashCode() ^ 0x534D4150;
                Log.ErrorOnce("[StorageMechanism] " + context + ": " + ex, key);
            }
            catch
            {
                // Ignore logging backend failure in headless/shutdown contexts.
            }
        }
    }

    /// <summary>
    /// Public Nutrition Synthesizer & Icebox Buff extension API for third-party mods.
    /// Mods can register custom meals, military rations/MREs, or extra blind-box buffs
    /// either via XML (SMNutritionRecipeDef) or via these C# entry points.
    /// </summary>
    public static partial class StorageMechanismAPI
    {
        public static bool RegisterNutritionRecipe(
            string id,
            ThingDef outputDef,
            float nutritionCost,
            int outputCount = 1,
            int workTicks = 240,
            bool isPackagedRation = false,
            ResearchProjectDef requiredResearch = null,
            int priority = 50,
            string label = null,
            string description = null,
            string sourceMod = null)
        {
            return SMNutritionRegistry.RegisterExternal(
                id, outputDef, nutritionCost, outputCount, workTicks,
                isPackagedRation, requiredResearch, priority, label, description, sourceMod);
        }

        public static bool UnregisterNutritionRecipe(string id)
            => SMNutritionRegistry.UnregisterExternal(id);

        public static IReadOnlyList<SMNutritionRecipeEntry> GetRegisteredNutritionRecipes()
            => SMNutritionRegistry.GetAll();

        public static bool RegisterIceboxBuff(string hediffDefName)
            => SMIceboxBuffRegistry.RegisterExtraBuff(hediffDefName);

        public static bool HasActiveNutrientSynthesizer(Map map)
            => Building_SMNutrientSynthesizer.FindActiveSynthesizer(map) != null;

        public static int GetActiveNutrientSynthesizerCount(Map map)
            => Building_SMNutrientSynthesizer.CountActiveSynthesizers(map);

        public static bool TryQueuePackagedRation(Map map, string recipeId, int batches)
        {
            if (batches <= 0 || string.IsNullOrWhiteSpace(recipeId)) return false;
            MapComponent_StoragePool pool = GetValidPool(map);
            if (pool == null) return false;
            SMNutritionRecipeEntry entry = SMNutritionRegistry.GetById(recipeId.Trim());
            if (entry == null || entry.OutputDef == null || !entry.IsUnlocked) return false;
            pool.Nutrition.AddBatchOrder(entry.Id, batches);
            return true;
        }

        public static bool TrySynthesizeFood(Map map, string recipeId, int batches, out int totalProduced)
        {
            totalProduced = 0;
            if (batches <= 0 || string.IsNullOrWhiteSpace(recipeId)) return false;
            MapComponent_StoragePool pool = GetValidPool(map);
            if (pool == null || !pool.AllowsAutoWithdraw || !pool.AllowsHopperContactAbsorb) return false;
            Building_SMNutrientSynthesizer synth = Building_SMNutrientSynthesizer.FindActiveSynthesizer(map);
            if (synth == null) return false;
            SMNutritionRecipeEntry entry = SMNutritionRegistry.GetById(recipeId.Trim());
            if (entry == null || entry.OutputDef == null || !entry.IsUnlocked) return false;

            int capped = Math.Min(batches, 100);
            for (int i = 0; i < capped; i++)
            {
                if (!synth.TrySynthesizeToPoolNow(entry, out int made) || made <= 0) break;
                totalProduced += made;
            }
            return totalProduced > 0;
        }
    }
}
