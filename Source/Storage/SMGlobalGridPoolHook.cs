using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // Per-map Tier IV cross-map grid state & verified orphan rescue hooked into MapComponent_StoragePool.
    public sealed partial class MapComponent_StoragePool
    {
        private bool globalGridMapEnabled = true;

        public bool GlobalGridMapEnabled => globalGridMapEnabled;

        public void SetGlobalGridMapEnabled(bool enabled)
        {
            if (globalGridMapEnabled == enabled) return;
            globalGridMapEnabled = enabled;
            MarkDirty();
            WorldComponent_SMGlobalGrid.Get()?.BumpGridRevision();
        }

        public bool HasActiveTier4HubCore
        {
            get
            {
                for (int i = 0; i < units.Count; i++)
                {
                    Building_SMStorageUnit u = units[i];
                    if (u != null && u.IsActive && u.IsCore && u.Tier >= SMGlobalGridLogic.HubCoreRequiredTier)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        public bool HasActiveShipboardCore
        {
            get
            {
                for (int i = 0; i < units.Count; i++)
                {
                    Building_SMStorageUnit u = units[i];
                    if (u != null && u.IsActive && u.IsCore && u.IsShipboard)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        public SMGridNodeFacts BuildGridNodeFacts()
        {
            bool loaded = map != null && !map.Disposed && Find.Maps != null && Find.Maps.Contains(map);
            GetTotalSlotStats(out long used, out long total);
            return new SMGridNodeFacts
            {
                MapId = map != null ? map.uniqueID : -1,
                MapLoaded = loaded,
                MapLinkEnabled = globalGridMapEnabled,
                HasActiveHubCore = HasActiveTier4HubCore,
                HasActiveShipCore = HasActiveShipboardCore,
                IsEmergencySilent = readinessMode == SMReadinessMode.EmergencySilent,
                HasAcceptingUnits = AcceptingUnitCount > 0,
                UsedSlots = used,
                TotalSlots = total,
                ActiveUnitCount = ActiveUnitCount
            };
        }

        // Verified ownership-preserving orphan rescue: preserves previous holdingOwner if
        // both recoveryContainer and safe map drop fail, returning true only when confirmed.
        public bool TryRescueOrphan(Thing item, IntVec3 preferredCell)
        {
            if (item == null || item.Spawned || item.Destroyed || item.stackCount <= 0) return false;
            ThingOwner prevOwner = item.holdingOwner;
            if (prevOwner != null && ReferenceEquals(prevOwner, recoveryContainer)) return true;

            if (preferredCell.IsValid) lastEvacuateCell = preferredCell;
            prevOwner?.Remove(item);

            if (recoveryContainer != null && recoveryContainer.TryAdd(item, false) && ReferenceEquals(item.holdingOwner, recoveryContainer))
            {
                return true;
            }

            IntVec3 cell = preferredCell.IsValid && map != null && preferredCell.InBounds(map)
                ? preferredCell
                : GetFallbackDropCell();
            if (map != null && SMSafeDropResolver.TryResolveDropCell(map, cell, item, out IntVec3 safeCell, out _, requireCurrentMap: false) &&
                GenPlace.TryPlaceThing(item, safeCell, map, ThingPlaceMode.Direct, LeasePlacement))
            {
                return true;
            }

            if (prevOwner != null && !ReferenceEquals(item.holdingOwner, prevOwner))
            {
                bool reattached = prevOwner.TryAdd(item, false) && ReferenceEquals(item.holdingOwner, prevOwner);
                if (!reattached)
                {
                    Log.Error("[StorageMechanism] TryRescueOrphan could not reattach item to previous owner: " + item);
                }
            }
            return false;
        }

        // Cross-map deposit entry that routes EVERY failure/remainder fallback back to sourcePool
        // and reports confirmed destination deposit count separately from source-side rescue count.
        internal int TryStoreFromCrossMapTransit(ThingOwner source, Thing item, int count, MapComponent_StoragePool sourcePool, IntVec3 sourceFallback, out int rescuedOnSource)
        {
            rescuedOnSource = 0;
            if (source == null || item == null || item.Destroyed || count <= 0 || !source.Contains(item) || item is Pawn || item is Corpse)
            {
                return 0;
            }
            int want = Math.Min(count, item.stackCount);
            List<Building_SMStorageUnit> active = CollectActiveUnits();
            if (want <= 0 || active.Count == 0 || !CanAcceptAnyOf(item)) return 0;

            int localRescued = 0;
            Action<Thing> sourceRescue = delegate(Thing orphan)
            {
                if (orphan == null || orphan.Destroyed || orphan.stackCount <= 0) return;
                int qty = orphan.stackCount;
                if (sourcePool != null && sourcePool.TryRescueOrphan(orphan, sourceFallback))
                {
                    localRescued += qty;
                }
                else if (TryRescueOrphan(orphan, GetFallbackDropCell()))
                {
                    localRescued += qty;
                }
            };

            Thing taken = source.Take(item, want);
            if (taken == null) return 0;

            bool stagedOk = false;
            try
            {
                stagedOk = txStaging != null && txStaging.TryAdd(taken, false);
            }
            catch (Exception ex)
            {
                Log.Error("[StorageMechanism] Cross-map staging failed: " + ex);
                stagedOk = false;
            }
            if (!stagedOk)
            {
                bool restored = false;
                try
                {
                    if (!taken.Destroyed && taken.stackCount > 0 && !ReferenceEquals(taken.holdingOwner, source))
                    {
                        taken.holdingOwner?.Remove(taken);
                        restored = source.TryAdd(taken, true) && ReferenceEquals(taken.holdingOwner, source);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("[StorageMechanism] Cross-map restore to transit failed: " + ex);
                }
                if (!restored && !taken.Destroyed && taken.stackCount > 0 && !taken.Spawned)
                {
                    sourceRescue(taken);
                }
                rescuedOnSource = localRescued;
                return 0;
            }
            int stored = ExecuteStagedDeposit(taken, active, "crossmap", IntVec3.Invalid, source, sourceRescue);
            rescuedOnSource = localRescued;
            return stored;
        }

        internal void ExposeGlobalGridData()
        {
            Scribe_Values.Look(ref globalGridMapEnabled, "globalGridMapEnabled", true);
        }
    }
}
