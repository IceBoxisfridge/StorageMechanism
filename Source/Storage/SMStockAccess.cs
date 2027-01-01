using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Queries never expose an unspawned stack as a map target or change its owner.
    internal static class SMStockAccess
    {
        internal static int TransferCount(int missing, int available, int surplus, int stackLimit)
            => Math.Max(0, Math.Min(Math.Min(missing, available), Math.Min(surplus, stackLimit)));

        internal static ISMTerminal Access(MapComponent_StoragePool pool, Map map, Pawn pawn)
        {
            if (pool == null || map == null || map.Disposed || !pool.AllowsAutoWithdraw) return null;
            if (pawn != null)
                return pawn.Faction == Faction.OfPlayer ? pool.FindNearestTerminal(pawn, null, Danger.None) : null;

            foreach (var t in pool.Terminals)
            {
                var b = t?.AsBuilding;
                if (b != null && b.Spawned && b.Map == map && t.IsActive && t.IsAccessUsable &&
                    t.AccessCell.IsValid && !b.IsForbidden(Faction.OfPlayer) && !b.Position.Fogged(map)) return t;
            }
            return null;
        }

        private static IEnumerable<Thing> Matching(MapComponent_StoragePool pool, Pawn pawn,
            ThingFilter filter, ThingDef def)
        {
            if (def != null)
            {
                var bucket = pool.GetStacksOfDef(def);
                if (bucket == null) yield break;
                foreach (var item in bucket)
                    if (pool.IsStackUsable(item, pawn) && (filter == null || filter.Allows(item)) &&
                        !SMThingLedgerItemOps.IsUniqueInstance(item)) yield return item;
            }
            else if (filter != null)
            {
                foreach (var allowed in filter.AllowedThingDefs)
                    if (allowed != null)
                        foreach (var item in Matching(pool, pawn, filter, allowed)) yield return item;
            }
        }

        internal static bool Find(Map map, Pawn pawn, ThingFilter filter, ThingDef def,
            out Thing stack, out ISMTerminal terminal, out int available)
        {
            stack = null;
            available = 0;
            var pool = MapComponent_StoragePool.Get(map);
            terminal = Access(pool, map, pawn);
            if (terminal == null) return false;
            foreach (var item in Matching(pool, pawn, filter, def))
            {
                int free = pool.AvailableToWithdraw(item);
                if (free <= 0) continue;
                stack = item;
                available = free;
                return true;
            }
            return false;
        }

        internal static int Count(Map map, Pawn pawn, ThingFilter filter, ThingDef def, int limit)
        {
            var pool = MapComponent_StoragePool.Get(map);
            if (limit <= 0 || Access(pool, map, pawn) == null) return 0;
            int count = 0;
            foreach (var item in Matching(pool, pawn, filter, def))
            {
                count += Math.Min(limit - count, pool.AvailableToWithdraw(item));
                if (count == limit) break;
            }
            return count;
        }

        internal static bool PlaceClaim(MapComponent_StoragePool pool, object owner, Thing stack, int count,
            IntVec3 cell, out Thing dropped)
        {
            dropped = null;
            if (!pool.HasActiveReservation(owner, stack, count) || pool.AvailableToWithdraw(stack, owner) < count ||
                !pool.TryWithdrawToGround(stack, count, cell, out dropped, owner, ThingPlaceMode.Direct)) return false;
            if (dropped != null) pool.GrantReabsorbLease(dropped, 15000);
            return true;
        }

        internal static bool Deliver(MapComponent_StoragePool pool, Thing stack, int count,
            IntVec3 cell, out Thing dropped)
        {
            dropped = null;
            if (count <= 0 || pool == null || stack == null || !pool.IsStackUsable(stack, null)) return false;
            object token = new object();
            try
            {
                if (pool.ReserveOutgoing(token, stack, count) != count) return false;
                return PlaceClaim(pool, token, stack, count, cell, out dropped);
            }
            finally { pool.ReleaseOutgoing(token); }
        }
    }
}
