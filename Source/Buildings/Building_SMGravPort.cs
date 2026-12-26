using System.Text;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Stage III shipboard airtight bulkhead port: acts simultaneously as a mini shipboard
    // storage core (+512 slots, isCore=true so gravships in space never lock out without a
    // 2x2 master core) and a touch-accessible withdrawal terminal for nearby crew.
    public sealed class Building_SMGravPort : Building_SMStorageUnit
    {
        public override SMTerminalKind TerminalKind =>
            def?.GetModExtension<SMTerminalExtension>()?.terminalKind ?? SMTerminalKind.BulkheadPort;

        public override PathEndMode AccessPathMode =>
            SMTerminalRoutingLogic.ResolvePathEndMode(TerminalKind, def != null && def.hasInteractionCell);

        public override IntVec3 AccessCell => DropCell;

        protected override IntVec3 VaultDropCell => DropCell.IsValid ? DropCell : Position;

        public override bool IsAccessUsable
        {
            get
            {
                if (!Spawned || Map == null)
                {
                    return false;
                }
                bool hasInter = def != null && def.hasInteractionCell;
                bool interOk = hasInter && InteractionCell.InBounds(Map) && InteractionCell.Standable(Map);
                bool posOk = Position.InBounds(Map) && Position.Standable(Map);
                bool hasPressurizedAdj = DropCell.IsValid;
                return SMTerminalRoutingLogic.IsAccessUsable(TerminalKind, hasInter, interOk, posOk, hasPressurizedAdj);
            }
        }

        public override IntVec3 DropCell
        {
            get
            {
                if (!Spawned || Map == null)
                {
                    return IntVec3.Invalid;
                }
                int len = GenAdj.CardinalDirections.Length;
                bool[] standable = new bool[len];
                bool[] inVacuum = new bool[len];
                for (int i = 0; i < len; i++)
                {
                    IntVec3 c = Position + GenAdj.CardinalDirections[i];
                    if (c.InBounds(Map) && c.Standable(Map))
                    {
                        standable[i] = true;
                        inVacuum[i] = SMSafeDropResolver.IsCellInVacuum(Map, c);
                    }
                }
                int chosen = SMTerminalRoutingLogic.SelectBulkheadDropIndex(standable, inVacuum);
                return chosen >= 0 ? Position + GenAdj.CardinalDirections[chosen] : IntVec3.Invalid;
            }
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!string.IsNullOrEmpty(baseStr))
            {
                sb.AppendLine(baseStr);
            }
            sb.Append("SM_InspectGravPortRole".Translate());
            if (IsActive && !IsAccessUsable)
            {
                sb.AppendLine();
                sb.Append("SM_InspectTerminalBlocked".Translate());
            }
            return sb.ToString().TrimEnd();
        }
    }
}
