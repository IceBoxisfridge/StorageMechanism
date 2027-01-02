using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed partial class MapComponent_StoragePool
    {
        private static bool RequiresTerminalCell(PathEndMode mode, SMTerminalKind kind)
        {
            return mode == PathEndMode.OnCell || mode == PathEndMode.InteractionCell ||
                kind == SMTerminalKind.BulkheadPort || kind == SMTerminalKind.FloorAnchor;
        }

        internal static bool IsTerminalCellAllowed(PathEndMode mode, SMTerminalKind kind, bool validInBounds, bool forbidden)
        {
            return !RequiresTerminalCell(mode, kind) || (validInBounds && !forbidden);
        }

        internal bool IsTerminalAccessAllowed(Pawn pawn, ISMTerminal terminal)
        {
            if (pawn == null || pawn.Map != map || terminal?.AsBuilding == null || !terminal.IsActive ||
                !terminal.IsAccessUsable || terminal.AsBuilding.IsForbidden(pawn))
            {
                return false;
            }

            PathEndMode mode = terminal.AccessPathMode;
            SMTerminalKind kind = terminal.TerminalKind;
            if (!RequiresTerminalCell(mode, kind)) return true;

            IntVec3 cell = terminal.AccessCell;
            bool validInBounds = cell.IsValid && cell.InBounds(map);
            return IsTerminalCellAllowed(mode, kind, validInBounds, validInBounds && cell.IsForbidden(pawn));
        }

        internal static bool CanReachTerminal(Pawn pawn, ISMTerminal terminal, Danger maxDanger)
        {
            // InteractionCell needs a Thing target. Only bulkhead ports use an explicit cell.
            return terminal.TerminalKind == SMTerminalKind.BulkheadPort
                ? terminal.AccessCell.IsValid && pawn.CanReach(terminal.AccessCell, PathEndMode.OnCell, maxDanger)
                : pawn.CanReach(terminal.AsBuilding, terminal.AccessPathMode, maxDanger);
        }

        public ISMTerminal FindNearestTerminal(Pawn pawn, IntVec3? fromCell = null, Danger maxDanger = Danger.Some)
            => FindTerminal(pawn, fromCell, float.PositiveInfinity, maxDanger);

        internal ISMTerminal FindBillTerminal(Pawn pawn, IntVec3 giver, float radius, Danger maxDanger = Danger.Some)
            => FindTerminal(pawn, giver, radius, maxDanger);

        private ISMTerminal FindTerminal(Pawn pawn, IntVec3? fromCell, float radius, Danger maxDanger = Danger.Some)
        {
            if (pawn == null || !pawn.Spawned || pawn.Map != map || terminals.Count == 0)
            {
                return null;
            }
            IntVec3 origin = fromCell ?? pawn.Position;
            bool unbounded = float.IsPositiveInfinity(radius);
            if (unbounded && TryGetCachedNearestTerminal(pawn, origin, maxDanger, out ISMTerminal cached))
            {
                if (cached == null || IsTerminalAccessAllowed(pawn, cached))
                {
                    return cached;
                }
            }

            ISMTerminal best = null;
            int bestDist = int.MaxValue;

            for (int i = 0; i < terminals.Count; i++)
            {
                ISMTerminal t = terminals[i];
                if (!IsTerminalAccessAllowed(pawn, t))
                {
                    continue;
                }
                IntVec3 access = t.AccessCell;
                int dist = (access.IsValid ? access : t.AsBuilding.Position).DistanceToSquared(origin);
                if (dist >= bestDist || (!unbounded && !(dist <= radius * radius)))
                {
                    continue;
                }
                if (!CanReachTerminal(pawn, t, maxDanger))
                {
                    continue;
                }
                bestDist = dist;
                best = t;
            }
            if (unbounded)
            {
                StoreCachedNearestTerminal(pawn, origin, maxDanger, best);
            }
            return best;
        }
    }
}
