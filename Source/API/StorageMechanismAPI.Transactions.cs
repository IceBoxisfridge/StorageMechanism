using System;
using System.Collections.Generic;
using Verse;

namespace StorageMechanism
{
    public static partial class StorageMechanismAPI
    {
        // ==================== D0 Atomic Deposit ====================

        public static SMDepositResult TryDepositSpawned(Map map, Thing item, int maxCount = int.MaxValue)
        {
            if (item == null || item.Destroyed || !item.Spawned || item.stackCount <= 0 || maxCount <= 0 || item is Pawn || item is Corpse)
            {
                return new SMDepositResult { RequestedCount = Math.Max(0, maxCount), FailReason = "InvalidArgs" };
            }
            if (map == null || map.Disposed || item.Map != map)
            {
                return new SMDepositResult { RequestedCount = Math.Min(item.stackCount, maxCount), FailReason = "InvalidMap" };
            }
            MapComponent_StoragePool pool = GetValidPool(map);
            if (pool == null || pool.AcceptingUnitCount <= 0)
            {
                return new SMDepositResult { RequestedCount = Math.Min(item.stackCount, maxCount), FailReason = "NoPool" };
            }
            int want = Math.Min(item.stackCount, maxCount);
            int stored = pool.TryStoreSpawnedCount(item, want);
            return new SMDepositResult
            {
                RequestedCount = want,
                StoredCount = stored,
                FailReason = stored > 0 ? null : "PoolFullOrRejected"
            };
        }

        public static SMDepositResult TryDepositFromContainer(Map map, ThingOwner source, Thing item, int count)
        {
            if (source == null || item == null || item.Destroyed || item.stackCount <= 0 || count <= 0 || !source.Contains(item) || item is Pawn || item is Corpse)
            {
                return new SMDepositResult { RequestedCount = Math.Max(0, count), FailReason = "InvalidArgs" };
            }
            if (map == null || map.Disposed)
            {
                return new SMDepositResult { RequestedCount = Math.Min(item.stackCount, count), FailReason = "InvalidMap" };
            }
            // Fail-Closed cross-map check: container must belong to the same map (use TryCrossMapTransfer for cross-map moves).
            Map sourceMap = source.Owner != null ? ThingOwnerUtility.GetRootMap(source.Owner) : null;
            if (sourceMap != map)
            {
                return new SMDepositResult { RequestedCount = Math.Min(item.stackCount, count), FailReason = "CrossMapDenied" };
            }
            MapComponent_StoragePool pool = GetValidPool(map);
            if (pool == null || pool.AcceptingUnitCount <= 0)
            {
                return new SMDepositResult { RequestedCount = Math.Min(item.stackCount, count), FailReason = "NoPool" };
            }
            int want = Math.Min(item.stackCount, count);
            int stored = pool.TryStoreFromOwner(source, item, want);
            return new SMDepositResult
            {
                RequestedCount = want,
                StoredCount = stored,
                FailReason = stored > 0 ? null : "PoolFullOrRejected"
            };
        }

        // ==================== D0 Reservations ====================

        public static bool TryReserve(
            Map map,
            Thing stack,
            int requestedCount,
            out SMReservationHandle handle,
            Pawn forPawn = null,
            bool respectReadiness = true)
        {
            handle = default(SMReservationHandle);
            if (stack == null || stack.Destroyed || requestedCount <= 0) return false;
            MapComponent_StoragePool pool = GetValidPool(map);
            if (pool == null) return false;
            if (respectReadiness && !pool.AllowsAutoWithdraw) return false;
            if (!pool.IsStackUsable(stack, forPawn)) return false;

            object token = new object();
            int granted = pool.ReserveOutgoing(token, stack, requestedCount);
            if (granted <= 0) return false;

            handle = new SMReservationHandle
            {
                Token = token,
                Map = map,
                Stack = stack,
                Count = granted
            };
            return true;
        }

        public static bool IsReservationActive(SMReservationHandle handle, int minCount = 1)
        {
            if (!handle.IsValid || minCount <= 0) return false;
            MapComponent_StoragePool pool = GetValidPool(handle.Map);
            return pool != null && pool.HasActiveReservation(handle.Token, handle.Stack, minCount);
        }

        public static void ReleaseReservation(SMReservationHandle handle)
        {
            if (handle.Token == null || handle.Map == null || handle.Map.Disposed) return;
            MapComponent_StoragePool pool = GetValidPool(handle.Map);
            pool?.ReleaseOutgoing(handle.Token);
        }

        // ==================== D0 Atomic Withdraw ====================

        public static SMWithdrawalResult TryWithdrawStackToContainer(
            SMReservationHandle handle,
            int count,
            ThingOwner destination,
            bool respectReadiness = true)
        {
            if (!handle.IsValid || count <= 0 || destination == null)
            {
                return new SMWithdrawalResult { RequestedCount = Math.Max(0, count), FailReason = "InvalidArgs" };
            }
            MapComponent_StoragePool pool = GetValidPool(handle.Map);
            if (pool == null)
            {
                return new SMWithdrawalResult { RequestedCount = count, FailReason = "NoPool" };
            }
            if (respectReadiness && !pool.AllowsAutoWithdraw)
            {
                return new SMWithdrawalResult { RequestedCount = count, FailReason = "ReadinessBlocked" };
            }
            Map destMap = ThingOwnerUtility.GetRootMap(destination.Owner);
            if (destMap != null && destMap != handle.Map)
            {
                return new SMWithdrawalResult { RequestedCount = count, FailReason = "CrossMapDestination" };
            }
            // Fail-Closed reservation check: reject expired or already-released handles and never exceed active claim.
            int activeReserved = pool.GetReservedCount(handle.Token, handle.Stack);
            if (activeReserved <= 0)
            {
                return new SMWithdrawalResult { RequestedCount = count, FailReason = "ReservationExpiredOrReleased" };
            }
            if (!pool.IsStackUsable(handle.Stack, null))
            {
                return new SMWithdrawalResult { RequestedCount = count, FailReason = "StackUnavailable" };
            }
            int want = Math.Min(count, Math.Min(handle.Count, activeReserved));
            int moved = pool.TryWithdrawToContainer(handle.Token, handle.Stack, want, destination, out Thing recv);
            return new SMWithdrawalResult
            {
                RequestedCount = want,
                WithdrawnCount = moved,
                DeliveredThing = recv,
                FailReason = moved > 0 ? null : "WithdrawFailed"
            };
        }

        public static SMWithdrawalResult TryWithdrawToContainer(
            Map map,
            ThingDef def,
            int requestedCount,
            ThingOwner destination,
            Predicate<Thing> filter = null,
            Pawn forPawn = null,
            bool respectReadiness = true)
        {
            if (def == null || requestedCount <= 0 || destination == null)
            {
                return new SMWithdrawalResult { RequestedCount = Math.Max(0, requestedCount), FailReason = "InvalidArgs" };
            }
            MapComponent_StoragePool pool = GetValidPool(map);
            if (pool == null)
            {
                return new SMWithdrawalResult { RequestedCount = requestedCount, FailReason = "NoPool" };
            }
            if (respectReadiness && !pool.AllowsAutoWithdraw)
            {
                return new SMWithdrawalResult { RequestedCount = requestedCount, FailReason = "ReadinessBlocked" };
            }
            Map destMap = ThingOwnerUtility.GetRootMap(destination.Owner);
            if (destMap != null && destMap != map)
            {
                return new SMWithdrawalResult { RequestedCount = requestedCount, FailReason = "CrossMapDestination" };
            }

            List<Thing> candidates = new List<Thing>(4);
            if (CollectMatchingStacks(map, def, candidates, filter, forPawn, requireAvailable: true) == 0)
            {
                return new SMWithdrawalResult { RequestedCount = requestedCount, FailReason = "NotEnoughStock" };
            }

            int remaining = requestedCount;
            int totalMoved = 0;
            Thing lastDelivered = null;
            object owner = new object();

            for (int i = 0; i < candidates.Count && remaining > 0; i++)
            {
                Thing s = candidates[i];
                if (s == null || s.Destroyed) continue;
                int avail = pool.AvailableToWithdraw(s, owner);
                int want = Math.Min(remaining, avail);
                if (want <= 0) continue;

                int moved = pool.TryWithdrawToContainer(owner, s, want, destination, out Thing recv);
                if (moved > 0)
                {
                    totalMoved += moved;
                    remaining -= moved;
                    lastDelivered = recv;
                }
            }

            return new SMWithdrawalResult
            {
                RequestedCount = requestedCount,
                WithdrawnCount = totalMoved,
                DeliveredThing = lastDelivered,
                FailReason = totalMoved > 0 ? null : "DestinationRejected"
            };
        }

        public static SMWithdrawalResult TryWithdrawToSafeGround(
            Map map,
            ThingDef def,
            int requestedCount,
            IntVec3 preferredCell,
            int leaseTicks = 1800,
            Predicate<Thing> filter = null,
            Pawn forPawn = null,
            bool respectReadiness = true,
            bool requireCurrentMap = false)
        {
            if (def == null || requestedCount <= 0 || leaseTicks < 0 || map == null || map.Disposed || !preferredCell.IsValid || !preferredCell.InBounds(map))
            {
                return new SMWithdrawalResult { RequestedCount = Math.Max(0, requestedCount), FailReason = "InvalidArgs" };
            }
            MapComponent_StoragePool pool = GetValidPool(map);
            if (pool == null)
            {
                return new SMWithdrawalResult { RequestedCount = requestedCount, FailReason = "NoPool" };
            }
            if (respectReadiness && !pool.AllowsAutoWithdraw)
            {
                return new SMWithdrawalResult { RequestedCount = requestedCount, FailReason = "ReadinessBlocked" };
            }

            List<Thing> candidates = new List<Thing>(4);
            if (CollectMatchingStacks(map, def, candidates, filter, forPawn, requireAvailable: true) == 0)
            {
                return new SMWithdrawalResult { RequestedCount = requestedCount, FailReason = "NotEnoughStock" };
            }

            int remaining = requestedCount;
            int totalDropped = 0;
            string lastFail = null;

            for (int i = 0; i < candidates.Count && remaining > 0; i++)
            {
                Thing s = candidates[i];
                if (s == null || s.Destroyed) continue;
                int got = pool.TryDumpToSafeGround(s, remaining, preferredCell, out string failKey, leaseTicks, requireCurrentMap);
                if (got > 0)
                {
                    totalDropped += got;
                    remaining -= got;
                }
                else if (lastFail == null && !string.IsNullOrEmpty(failKey))
                {
                    lastFail = failKey;
                }
            }

            return new SMWithdrawalResult
            {
                RequestedCount = requestedCount,
                WithdrawnCount = totalDropped,
                FailReason = totalDropped > 0 ? null : (lastFail ?? "NoSafeCell")
            };
        }
    }
}
