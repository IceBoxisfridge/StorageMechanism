using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed class JobDriver_SMGatherOffering : JobDriver_SMTerminalBase
    {
        private int CurrentNeed()
        {
            int needed = SMRitualSupply.Missing(pawn, out var ritual, out var filter);
            if (needed <= 0 || ritual.assignments.Target.Cell != job.targetB.Cell ||
                TargetStack == null || TargetStack.Destroyed || !filter.Allows(TargetStack)) return 0;
            return Math.Min(needed, job.count);
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            int need = CurrentNeed();
            if (need <= 0) return false;
            job.count = need;
            return TryReserveVaultStack();
        }

        internal void RestoreReservation(MapComponent_StoragePool pool)
        {
            // Loading resumes the travel toil without running pre-toil reservations.
            if (ended || withdrawn || CurToilIndex != 0 || pawn?.Spawned != true ||
                job == null || pawn.CurJob != job || MapComponent_StoragePool.Get(pawn.Map) != pool ||
                pool.HasActiveReservation(this, TargetStack)) return;

            ISMTerminal terminal = Terminal;
            if (terminal?.AsBuilding?.Map != pawn.Map || !terminal.IsAccessUsable ||
                terminal.AsBuilding.IsForbidden(pawn)) return;
            TryMakePreToilReservations(false);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            EnsureFinishAction();
            this.FailOnDestroyedOrNull(TargetIndex.A);
            yield return GotoTerminalToil();

            Toil take = ToilMaker.MakeToil("TakeRitualOffering");
            take.initAction = delegate
            {
                int need = CurrentNeed();
                var pool = MapComponent_StoragePool.Get(pawn.Map);
                if (need <= 0 || pool == null || !pool.IsStackUsable(TargetStack, pawn))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                // Recheck the claim in case it expired or could not be restored.
                if (!pool.HasActiveReservation(this, TargetStack, need))
                {
                    job.count = need;
                    if (!TryReserveVaultStack())
                    {
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                }
                if (!TryWithdrawAtTerminal(pawn.inventory.innerContainer, need, out _))
                    EndJobWith(JobCondition.Incompletable);
            };
            take.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return take;
        }
    }
}
