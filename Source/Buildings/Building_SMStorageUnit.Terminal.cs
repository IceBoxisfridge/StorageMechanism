using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Stage I-VI storage cores act as built-in touch-accessible withdrawal terminals
    // so early-game colonies can auto-withdraw immediately after building SM_ProtoCore.
    public partial class Building_SMStorageUnit : ISMTerminal
    {
        public Building AsBuilding => this;

        public virtual SMTerminalKind TerminalKind =>
            def?.GetModExtension<SMTerminalExtension>()?.terminalKind ?? SMTerminalKind.Standing;

        public virtual PathEndMode AccessPathMode =>
            SMTerminalRoutingLogic.ResolvePathEndMode(TerminalKind, def != null && def.hasInteractionCell);

        public virtual IntVec3 AccessCell => DropCell.IsValid ? DropCell : Position;

        public virtual bool IsAccessUsable => Spawned && Map != null && DropCell.IsValid;

        public virtual IntVec3 DropCell
        {
            get
            {
                if (!Spawned || Map == null) return IntVec3.Invalid;
                IntVec3 fallback = IntVec3.Invalid;
                foreach (IntVec3 c in GenAdj.CellsAdjacent8Way(this))
                {
                    if (!c.InBounds(Map) || !c.Standable(Map)) continue;
                    if (!SMSafeDropResolver.IsCellInVacuum(Map, c)) return c;
                    if (!fallback.IsValid) fallback = c;
                }
                return SMFeatureGate.Odyssey ? IntVec3.Invalid : fallback;
            }
        }
    }
}
