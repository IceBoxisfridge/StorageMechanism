using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // S27 work-execution & float-menu partial for Building_SMMechModBay.
    public sealed partial class Building_SMMechModBay
    {
        public SMMechModOrder CurrentOrder
        {
            get
            {
                if (pendingOrders == null) return null;
                for (int i = 0; i < pendingOrders.Count; i++)
                {
                    if (pendingOrders[i] != null && pendingOrders[i].IsActiveOrder) return pendingOrders[i];
                }
                return null;
            }
        }

        public bool HasWorkableOrder
        {
            get
            {
                if (!IsActive || !HasDockedMech) return false;
                SMMechModOrder cur = CurrentOrder;
                if (cur == null || cur.targetItem == null || cur.targetItem.Destroyed) return false;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
                if (pool == null || !pool.AllowsAutoWithdraw || !pool.IsStackUsable(cur.targetItem, null)) return false;
                return pool.HasActiveReservation(cur, cur.targetItem, 1) || pool.AvailableToWithdraw(cur.targetItem, cur) >= 1;
            }
        }

        public float CurrentWorkProgress
        {
            get
            {
                SMMechModOrder cur = CurrentOrder;
                if (cur == null || cur.workTotal <= 0f) return 0f;
                return Mathf.Clamp01(cur.workDone / cur.workTotal);
            }
        }

        public bool CanWorkerServiceBay(Pawn worker, bool forced, out string failReasonKey)
        {
            if (worker == null || worker.Destroyed || worker.Dead || worker.Downed || !worker.Spawned || worker.Map != Map)
            {
                failReasonKey = "SM_MechBayFailWorkerUnavailable";
                return false;
            }
            if (worker == dockedMech) { failReasonKey = "SM_MechBayFailWorkerUnavailable"; return false; }
            if (worker.Faction != Faction) { failReasonKey = "SM_MechBayFailWorkerUnavailable"; return false; }
            if (this.IsForbidden(worker)) { failReasonKey = "SM_MechBayFailForbidden"; return false; }
            if (!HasWorkableOrder) { failReasonKey = "SM_MechBayFailNoWorkableOrder"; return false; }
            if (!WorkCell.IsValid || !WorkCell.InBounds(Map)) { failReasonKey = "SM_MechBayFailNoWorkCell"; return false; }
            if (worker.health?.capacities == null || !worker.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
            {
                failReasonKey = "SM_MechBayFailWorkerIncapable";
                return false;
            }
            if (!forced && worker.WorkTagIsDisabled(WorkTags.Crafting))
            {
                failReasonKey = "SM_MechBayFailWorkerIncapable";
                return false;
            }
            failReasonKey = null;
            return true;
        }

        public void PauseInProgressOrder()
        {
            SMMechModOrder cur = CurrentOrder;
            if (cur != null && cur.status == SMMechModOrderStatus.InProgress)
            {
                cur.status = SMMechModOrderStatus.Pending;
            }
        }

        // Advances active order work; validates D0 reservation continuously and executes
        // single-frame atomic swap when workDone >= workTotal.
        public bool AdvanceOrderWork(float workAmount, Pawn worker, out SMMechModSwapResult swapResult)
        {
            swapResult = default(SMMechModSwapResult);
            if (!HasWorkableOrder || workAmount <= 0f) return false;

            SMMechModOrder order = CurrentOrder;
            if (order == null) return false;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null) return false;

            // Continuously enforce active D0 claim before advancing progress.
            if (!pool.HasActiveReservation(order, order.targetItem, 1))
            {
                if (pool.ReserveOutgoing(order, order.targetItem, 1) <= 0)
                {
                    order.status = SMMechModOrderStatus.Cancelled;
                    pool.ReleaseOutgoing(order);
                    pendingOrders.Remove(order);
                    swapResult.Outcome = SMMechModSwapOutcome.PermanentFailure;
                    swapResult.FailReasonKey = "SM_MechBayFailUnavailable";
                    return true;
                }
            }

            order.status = SMMechModOrderStatus.InProgress;
            order.workDone += workAmount;
            if (order.workDone < order.workTotal) return false;

            order.workDone = order.workTotal;
            bool ok = SMMechModSwapEngine.TryExecuteAtomicSwap(this, order, worker, out swapResult);

            if (ok && swapResult.Outcome == SMMechModSwapOutcome.Success)
            {
                order.status = SMMechModOrderStatus.Completed;
                pool.ReleaseOutgoing(order);
                pendingOrders.Remove(order);
                int fallbackCount = swapResult.OldItemsDroppedSafely + swapResult.OldItemsRescued;
                if (fallbackCount > 0)
                {
                    Messages.Message(
                        "SM_MechBaySwapDoneWithFallbackMsg".Translate(
                            dockedMech.LabelShortCap, swapResult.InstalledLabel, swapResult.OldItemsReturnedToPool, fallbackCount),
                        this, MessageTypeDefOf.TaskCompletion, false);
                }
                else
                {
                    Messages.Message(
                        "SM_MechBaySwapDoneMsg".Translate(dockedMech.LabelShortCap, swapResult.InstalledLabel, swapResult.OldItemsReturnedToPool),
                        this, MessageTypeDefOf.TaskCompletion, false);
                }
                return true;
            }

            if (swapResult.Outcome == SMMechModSwapOutcome.TransientFailure)
            {
                order.transientFailures++;
                if (order.transientFailures >= 3)
                {
                    swapResult.Outcome = SMMechModSwapOutcome.PermanentFailure;
                    if (string.IsNullOrEmpty(swapResult.FailReasonKey))
                        swapResult.FailReasonKey = "SM_MechBayFailUnavailable";
                }
                else
                {
                    order.workDone = Mathf.Max(0f, order.workTotal - 60f);
                }
            }

            if (swapResult.Outcome == SMMechModSwapOutcome.PermanentFailure)
            {
                order.status = SMMechModOrderStatus.Cancelled;
                pool.ReleaseOutgoing(order);
                pendingOrders.Remove(order);
                string reasonText = !string.IsNullOrEmpty(swapResult.FailReasonKey) ? swapResult.FailReasonKey.Translate().ToString() : string.Empty;
                Messages.Message("SM_MechBaySwapFailMsg".Translate(order.DisplayLabel, reasonText), this, MessageTypeDefOf.RejectInput, false);
                return true;
            }

            order.status = SMMechModOrderStatus.Pending;
            return false;
        }

        public FloatMenuOption BuildMechFloatOption(Pawn selPawn)
        {
            if (!SMFeatureGate.MechBay || selPawn == null || Faction != Faction.OfPlayer) return null;
            if (dockedMech == selPawn && HasDockedMech)
                return new FloatMenuOption("SM_MechBayFloatUndock".Translate(LabelShort), delegate { UndockMech("float_menu", true); });

            if (!SMMechModSoftBridge.IsMechOrExosuitUnit(selPawn)) return null;
            if (!CanAcceptMech(selPawn, out string failReasonKey, allowDrafted: true))
                return new FloatMenuOption("SM_MechBayFloatEnterDisabled".Translate(LabelShort, failReasonKey.Translate()), null);
            if (!selPawn.CanReach(DockCell, PathEndMode.OnCell, Danger.Deadly))
                return new FloatMenuOption("SM_MechBayFloatEnterDisabled".Translate(LabelShort, "NoPath".Translate()), null);

            return new FloatMenuOption("SM_MechBayFloatEnter".Translate(LabelShort), delegate
            {
                OrderMechToDock(selPawn, forAutoRepair: false);
            });
        }

        internal void OrderMechToDock(Pawn mech, bool forAutoRepair)
        {
            if (mech == null || !mech.Spawned || mech.Dead) return;
            JobDef jobDef = DefDatabase<JobDef>.GetNamedSilentFail("SM_EnterMechModBay");
            if (jobDef == null) return;
            if (mech.drafter != null && mech.Drafted) mech.drafter.Drafted = false;
            Job job = JobMaker.MakeJob(jobDef, this);
            job.count = forAutoRepair ? 1 : 0;
            mech.jobs?.TryTakeOrderedJob(job, JobTag.Misc);
        }

        private void OpenSummonMechMenu()
        {
            if (Map == null) return;
            List<Pawn> pawns = Map.mapPawns?.SpawnedPawnsInFaction(Faction.OfPlayer);
            List<FloatMenuOption> opts = new List<FloatMenuOption>();
            if (pawns != null)
            {
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn p = pawns[i];
                    if (p == null || !SMMechModSoftBridge.IsMechOrExosuitUnit(p)) continue;
                    if (!CanAcceptMech(p, out _, allowDrafted: true)) continue;
                    if (!p.CanReach(DockCell, PathEndMode.OnCell, Danger.Deadly)) continue;
                    bool damaged = SMMechBayAutoRepair.NeedsRepair(p, out float hpPct);
                    string label = damaged
                        ? p.LabelShortCap + " (" + Mathf.RoundToInt(hpPct * 100f) + "%)"
                        : p.LabelShortCap;
                    Pawn target = p;
                    opts.Add(new FloatMenuOption(label, delegate { OrderMechToDock(target, forAutoRepair: false); }));
                }
            }
            if (opts.Count == 0)
            {
                opts.Add(new FloatMenuOption("SM_MechBaySummonNone".Translate(), null));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn selPawn)
        {
            foreach (FloatMenuOption opt in base.GetFloatMenuOptions(selPawn)) yield return opt;
            if (!SMFeatureGate.MechBay || selPawn == null || Faction != Faction.OfPlayer) yield break;

            if (dockedMech == selPawn && HasDockedMech)
            {
                yield return new FloatMenuOption("SM_MechBayFloatUndock".Translate(LabelShort), delegate { UndockMech("float_menu", true); });
                yield break;
            }

            if (SMMechModSoftBridge.IsMechOrExosuitUnit(selPawn))
            {
                FloatMenuOption opt = BuildMechFloatOption(selPawn);
                if (opt != null) yield return opt;
                yield break;
            }

            // Colonist / worker right-click prioritized servicing option.
            if (HasWorkableOrder)
            {
                if (!CanWorkerServiceBay(selPawn, true, out string workFail))
                {
                    yield return new FloatMenuOption("SM_MechBayFloatWorkDisabled".Translate(LabelShort, workFail.Translate()), null);
                    yield break;
                }
                if (!selPawn.CanReach(WorkCell, PathEndMode.OnCell, Danger.Deadly))
                {
                    yield return new FloatMenuOption("SM_MechBayFloatWorkDisabled".Translate(LabelShort, "NoPath".Translate()), null);
                    yield break;
                }
                if (!selPawn.CanReserve(this, 1, -1, null, true))
                {
                    yield return new FloatMenuOption("SM_MechBayFloatWorkDisabled".Translate(LabelShort, "Reserved".Translate()), null);
                    yield break;
                }
                yield return new FloatMenuOption("SM_MechBayFloatWork".Translate(dockedMech.LabelShortCap, CurrentOrder.DisplayLabel), delegate
                {
                    JobDef jobDef = DefDatabase<JobDef>.GetNamedSilentFail("SM_DoMechModWork");
                    if (jobDef == null) return;
                    selPawn.jobs?.TryTakeOrderedJob(JobMaker.MakeJob(jobDef, this), JobTag.Misc);
                });
            }
        }
    }
}
