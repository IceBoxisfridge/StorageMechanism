using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Stage II 2x2 Mech Modification Bay (1,000 HP, 120W, SM_Research_Tier2).
    // S26 scope: friendly mechanoid right-click docking + direct selection of void-pool
    // equipment/modules into a D0-reserved pending work queue (zero ground drop, zero duplication).
    // Foundation for S27 atomic completion-frame swap and S28 DMS Fortified / Exosuit soft bridge.
    public sealed partial class Building_SMMechModBay : Building
    {
        private const int CurrentSchemaVersion = 1;
        private const float IdlePowerWatts = 120f;
        private const float RepairPowerWatts = 360f;

        private int schemaVersion = CurrentSchemaVersion;
        private CompPowerTrader powerComp;
        private CompFlickable flickComp;
        private Pawn dockedMech;
        private List<SMMechModOrder> pendingOrders = new List<SMMechModOrder>(4);
        private int nextOrderId = 1;
        private bool needsPostLoadReservationRestore;
        private bool autoRepairEnabled = true;
        private bool dockedForAutoRepair;
        private bool isRepairingNow;
        private int autoRepairStallSteps;
        private float lastRepairHealthPct = 1f;

        public bool IsPowered => (powerComp == null || powerComp.PowerOn) && (flickComp == null || flickComp.SwitchIsOn);
        public bool IsActive => SMFeatureGate.MechBay && Spawned && !Destroyed && Faction == Faction.OfPlayer && IsPowered && !FireUtility.IsBurning(this);
        public bool AutoRepairEnabled => autoRepairEnabled;
        public bool IsRepairingNow => isRepairingNow && HasDockedMech;
        public Pawn DockedMech => dockedMech;
        public bool HasDockedMech => dockedMech != null && IsDockedMechValidNow(dockedMech);
        public bool IsLockedForDeconstructOrMinify => SMMechModBayGuardLogic.ShouldBlockUninstallOrDeconstruct(true, HasDockedMech, PendingOrderCount);
        public IReadOnlyList<SMMechModOrder> PendingOrders => pendingOrders;
        public int PendingOrderCount => pendingOrders != null ? pendingOrders.Count : 0;
        public IntVec3 DockCell => Position;
        public IntVec3 WorkCell => InteractionCell;

        // Shared real-time dock validity check (map, footprint, faction, drafted/downed/mental, bay active).
        public bool IsDockedMechValidNow(Pawn mech)
        {
            if (mech == null || !IsActive) return false;
            bool onSameMap = mech.Spawned && mech.Map == Map;
            bool onFootprint = onSameMap && this.OccupiedRect().Contains(mech.Position);
            if (!SMMechModSoftBridge.IsMechOrExosuitUnit(mech)) return false;
            return !SMMechModBayRules.ShouldAutoUndock(
                IsActive, true, onSameMap, mech.Dead || mech.Destroyed, mech.Downed,
                mech.Drafted, mech.Faction == Faction.OfPlayer, mech.InMentalState, onFootprint);
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            powerComp = GetComp<CompPowerTrader>();
            flickComp = GetComp<CompFlickable>();
            if (pendingOrders == null) pendingOrders = new List<SMMechModOrder>(4);
            // Post-load reservation restoration is intentionally deferred to the first Tick()
            // so all storage units and power nets on the map finish SpawnSetup and registration first.
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            UndockMech("despawn", true);
            base.DeSpawn(mode);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref schemaVersion, "schemaVersion", CurrentSchemaVersion);
            Scribe_References.Look(ref dockedMech, "dockedMech");
            Scribe_Collections.Look(ref pendingOrders, "pendingOrders", LookMode.Deep);
            Scribe_Values.Look(ref nextOrderId, "nextOrderId", 1);
            Scribe_Values.Look(ref autoRepairEnabled, "smAutoRepairEnabled", true);
            Scribe_Values.Look(ref dockedForAutoRepair, "smDockedForAutoRepair", false);

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                schemaVersion = CurrentSchemaVersion;
                if (pendingOrders == null) pendingOrders = new List<SMMechModOrder>(4);
                if (nextOrderId < 1) nextOrderId = 1;
                for (int i = 0; i < pendingOrders.Count; i++)
                {
                    if (pendingOrders[i] != null && pendingOrders[i].orderId >= nextOrderId)
                        nextOrderId = pendingOrders[i].orderId + 1;
                }
                needsPostLoadReservationRestore = pendingOrders.Count > 0 || dockedMech != null;
            }
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Map == null) return;
            if (needsPostLoadReservationRestore) { needsPostLoadReservationRestore = false; RestoreReservationsAfterLoad(); }
            if (this.IsHashIntervalTick(15)) TickBayRepair();
            if (this.IsHashIntervalTick(SMMechModBayRules.DockMaintenanceIntervalTicks)) MaintainDockAndReservations();
            if (this.IsHashIntervalTick(60) && autoRepairEnabled && IsActive && !HasDockedMech) SMMechBayAutoRepair.TryDispatchAutoRepair(this);
        }

        private void TickBayRepair()
        {
            if (!IsActive || !HasDockedMech)
            {
                isRepairingNow = false;
                if (powerComp != null) powerComp.PowerOutput = -IdlePowerWatts;
                return;
            }
            bool worked = SMMechBayAutoRepair.StepRepair(this, dockedMech, out lastRepairHealthPct);
            isRepairingNow = worked;
            if (worked) autoRepairStallSteps = 0;
            if (powerComp != null) powerComp.PowerOutput = -(worked ? RepairPowerWatts : IdlePowerWatts);

            if (dockedForAutoRepair && !worked && PendingOrderCount == 0)
            {
                if (!SMMechBayAutoRepair.NeedsRepair(dockedMech, out _)) UndockMech("auto_repair_done", true);
                else if (++autoRepairStallSteps >= 3) { SMMechBayAutoRepair.MarkRepairStalled(dockedMech); UndockMech("auto_repair_stalled", true); }
            }
        }

        public bool HasPendingRemovalDesignation()
        {
            if (Map == null || Map.designationManager == null) return false;
            return Map.designationManager.DesignationOn(this, DesignationDefOf.Deconstruct) != null
                || Map.designationManager.DesignationOn(this, DesignationDefOf.Uninstall) != null;
        }

        public bool CanAcceptMech(Pawn mech, out string failReasonKey, bool allowDrafted = false)
        {
            if (!IsActive) { failReasonKey = "SM_MechBayFailOffline"; return false; }
            if (this.IsForbidden(Faction.OfPlayer)) { failReasonKey = "SM_MechBayFailForbidden"; return false; }
            if (HasPendingRemovalDesignation()) { failReasonKey = "SM_MechBayFailMarkedForRemoval"; return false; }
            if (!SMMechModBayRules.IsEligibleMech(mech, out failReasonKey)) return false;
            if (!allowDrafted && mech.Drafted) { failReasonKey = "SM_MechBayFailMechIncapacitated"; return false; }
            if (HasDockedMech && dockedMech != mech) { failReasonKey = "SM_MechBayFailOccupied"; return false; }
            failReasonKey = null;
            return true;
        }

        public bool TryDockMech(Pawn mech, bool forAutoRepair = false)
        {
            if (!CanAcceptMech(mech, out _)) return false;
            if (!IsDockedMechValidNow(mech)) return false;
            if (dockedMech == mech)
            {
                if (!forAutoRepair) dockedForAutoRepair = false;
                return true;
            }

            // Clear any leftover orders/reservations from a previous dead/despawned mech before binding.
            if (dockedMech != null || PendingOrderCount > 0)
            {
                ClearAllOrdersAndReleaseReservations();
            }
            dockedMech = mech;
            dockedForAutoRepair = forAutoRepair;
            autoRepairStallSteps = 0;
            MapComponent_StoragePool.Get(Map)?.RecordAudit(SMAuditKind.MechModBay, mech.def?.defName, 1, "dock:" + mech.LabelShort);
            return true;
        }

        // endMechJob=false is used by JobDriver.AddFinishAction to prevent nested EndCurrentJob re-entrancy.
        public void UndockMech(string reason = null, bool endMechJob = true)
        {
            Pawn prev = dockedMech;
            dockedMech = null;
            dockedForAutoRepair = false;
            isRepairingNow = false;
            autoRepairStallSteps = 0;
            if (powerComp != null) powerComp.PowerOutput = -IdlePowerWatts;
            ClearAllOrdersAndReleaseReservations();

            if (endMechJob && prev != null && !prev.Destroyed && prev.Spawned && prev.jobs != null)
            {
                JobDef enterDef = DefDatabase<JobDef>.GetNamedSilentFail("SM_EnterMechModBay");
                if (enterDef != null && prev.CurJobDef == enterDef && prev.CurJob != null && prev.CurJob.targetA.Thing == this)
                {
                    prev.jobs.EndCurrentJob(JobCondition.InterruptForced, false);
                }
            }
            if (prev != null && Map != null)
            {
                MapComponent_StoragePool.Get(Map)?.RecordAudit(SMAuditKind.MechModBay, prev.def?.defName, 0, "undock:" + (reason ?? "manual"));
            }
        }

        public bool IsItemAlreadyQueued(Thing item)
        {
            if (item == null || pendingOrders == null) return false;
            for (int i = 0; i < pendingOrders.Count; i++)
            {
                SMMechModOrder ord = pendingOrders[i];
                if (ord != null && ord.IsActiveOrder && ReferenceEquals(ord.targetItem, item)) return true;
            }
            return false;
        }

        public bool TryQueueOrder(Thing poolStack, out string failReasonKey)
        {
            if (!SMMechModBayRules.ClassifyPoolItem(poolStack, out SMMechModSlotKind classified))
            {
                failReasonKey = "SM_MechBayFailInvalidItem";
                return false;
            }
            return TryQueueOrder(poolStack, classified, out failReasonKey);
        }

        public bool TryQueueOrder(Thing poolStack, SMMechModSlotKind slotKind, out string failReasonKey)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null) { failReasonKey = "SM_MechBayFailNoPool"; return false; }
            if (!SMMechModBayRules.ClassifyPoolItem(poolStack, out SMMechModSlotKind classified) || slotKind != classified)
            {
                failReasonKey = "SM_MechBayFailInvalidItem";
                return false;
            }
            if (!pool.IsStackUsable(poolStack, null)) { failReasonKey = "SM_MechBayFailUnavailable"; return false; }

            int avail = pool.AvailableToWithdraw(poolStack, null);
            bool alreadyQueued = IsItemAlreadyQueued(poolStack);
            if (!SMMechModBayRules.CanQueueOrder(IsActive, HasDockedMech, pool.AllowsAutoWithdraw, PendingOrderCount, avail, alreadyQueued, out failReasonKey))
            {
                return false;
            }
            if (!SMMechModSwapEngine.CanInstallForPreview(dockedMech, poolStack, classified, out failReasonKey))
            {
                return false;
            }

            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            SMMechModOrder order = new SMMechModOrder
            {
                orderId = nextOrderId++,
                slotKind = classified,
                targetItem = poolStack,
                itemDefName = poolStack.def?.defName,
                itemLabelSnapshot = poolStack.LabelCapNoCount,
                reservedAtTick = now,
                lastRenewTick = now,
                status = SMMechModOrderStatus.Pending,
                workDone = 0f,
                workTotal = SMMechModBayRules.DefaultOrderWorkTicks
            };

            // Bind D0 reservation directly to this order object so multiple orders never collide.
            if (pool.ReserveOutgoing(order, poolStack, 1) <= 0)
            {
                failReasonKey = "SM_MechBayFailUnavailable";
                return false;
            }

            pendingOrders.Add(order);
            pool.RecordAudit(SMAuditKind.MechModBay, order.itemDefName, 1, "queue:#" + order.orderId);
            failReasonKey = null;
            return true;
        }

        public bool CancelOrder(int orderId)
        {
            if (pendingOrders == null) return false;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            for (int i = pendingOrders.Count - 1; i >= 0; i--)
            {
                SMMechModOrder ord = pendingOrders[i];
                if (ord != null && ord.orderId == orderId)
                {
                    ord.status = SMMechModOrderStatus.Cancelled;
                    pool?.ReleaseOutgoing(ord);
                    pendingOrders.RemoveAt(i);
                    pool?.RecordAudit(SMAuditKind.MechModBay, ord.itemDefName, 0, "cancel:#" + ord.orderId);
                    return true;
                }
            }
            return false;
        }

        public int ClearAllOrdersAndReleaseReservations()
        {
            if (pendingOrders == null || pendingOrders.Count == 0) return 0;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            int cleared = pendingOrders.Count;
            for (int i = pendingOrders.Count - 1; i >= 0; i--)
            {
                SMMechModOrder ord = pendingOrders[i];
                if (ord != null)
                {
                    ord.status = SMMechModOrderStatus.Cancelled;
                    pool?.ReleaseOutgoing(ord);
                }
            }
            pendingOrders.Clear();
            return cleared;
        }

        private void RestoreReservationsAfterLoad()
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (dockedMech != null && !IsDockedMechValidNow(dockedMech))
            {
                UndockMech("postload_invalid", true);
                return;
            }
            if (pool == null || !HasDockedMech || !IsActive || !pool.AllowsAutoWithdraw)
            {
                ClearAllOrdersAndReleaseReservations();
                return;
            }
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            for (int i = pendingOrders.Count - 1; i >= 0; i--)
            {
                SMMechModOrder ord = pendingOrders[i];
                if (ord == null || !ord.IsActiveOrder || ord.targetItem == null || !pool.IsStackUsable(ord.targetItem, null))
                {
                    pendingOrders.RemoveAt(i);
                    continue;
                }
                if (pool.ReserveOutgoing(ord, ord.targetItem, 1) <= 0)
                {
                    pendingOrders.RemoveAt(i);
                    continue;
                }
                ord.lastRenewTick = now;
            }
        }

        private void MaintainDockAndReservations()
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (dockedMech != null)
            {
                if (!IsDockedMechValidNow(dockedMech))
                {
                    UndockMech("auto_safety", true);
                    return;
                }
            }
            else if (pendingOrders.Count > 0)
            {
                ClearAllOrdersAndReleaseReservations();
                return;
            }

            if (pendingOrders.Count == 0) return;
            if (pool == null || !pool.AllowsAutoWithdraw)
            {
                ClearAllOrdersAndReleaseReservations();
                return;
            }

            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            for (int i = pendingOrders.Count - 1; i >= 0; i--)
            {
                SMMechModOrder ord = pendingOrders[i];
                if (ord == null || !ord.IsActiveOrder || ord.targetItem == null || ord.targetItem.Destroyed || !pool.IsStackUsable(ord.targetItem, null))
                {
                    if (ord != null) pool.ReleaseOutgoing(ord);
                    pendingOrders.RemoveAt(i);
                    continue;
                }

                // Verify the D0 claim is still actively held; if cleared externally (e.g., readiness toggle),
                // attempt atomic re-acquisition or cancel the order immediately.
                bool hasClaim = pool.HasActiveReservation(ord, ord.targetItem, 1);
                if (!hasClaim || SMMechModBayRules.NeedsReservationRenewal(ord.lastRenewTick, now))
                {
                    if (pool.ReserveOutgoing(ord, ord.targetItem, 1) <= 0)
                    {
                        pool.ReleaseOutgoing(ord);
                        pendingOrders.RemoveAt(i);
                    }
                    else
                    {
                        ord.lastRenewTick = now;
                    }
                }
            }
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos()) yield return g;
            if (!SMFeatureGate.MechBay || Faction != Faction.OfPlayer) yield break;

            Texture2D icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_MechModBay", false) ?? BaseContent.BadTex;

            yield return new Command_Action
            {
                defaultLabel = "SM_MechBayOpenSelectorLabel".Translate(),
                defaultDesc = "SM_MechBayOpenSelectorDesc".Translate(),
                icon = icon,
                action = delegate { Find.WindowStack.Add(new Dialog_SMMechModSelector(this)); }
            };

            yield return new Command_Toggle
            {
                defaultLabel = "SM_MechBayAutoRepairLabel".Translate(),
                defaultDesc = "SM_MechBayAutoRepairDesc".Translate(),
                icon = TexCommand.ForbidOff,
                isActive = () => autoRepairEnabled,
                toggleAction = () => { autoRepairEnabled = !autoRepairEnabled; }
            };

            if (!HasDockedMech && IsActive)
            {
                yield return new Command_Action
                {
                    defaultLabel = "SM_MechBaySummonLabel".Translate(),
                    defaultDesc = "SM_MechBaySummonDesc".Translate(),
                    icon = icon,
                    action = OpenSummonMechMenu
                };
            }

            if (HasDockedMech)
            {
                yield return new Command_Action
                {
                    defaultLabel = "SM_MechBayUndockLabel".Translate(),
                    defaultDesc = "SM_MechBayUndockDesc".Translate(dockedMech.LabelShortCap),
                    icon = TexCommand.CannotShoot,
                    action = delegate { UndockMech("gizmo", true); }
                };
            }

            if (PendingOrderCount > 0)
            {
                yield return new Command_Action
                {
                    defaultLabel = "SM_MechBayClearQueueLabel".Translate(PendingOrderCount),
                    defaultDesc = "SM_MechBayClearQueueDesc".Translate(),
                    icon = TexCommand.ClearPrioritizedWork,
                    action = delegate { ClearAllOrdersAndReleaseReservations(); }
                };
            }
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!string.IsNullOrEmpty(baseStr)) sb.AppendLine(baseStr);

            if (!IsActive)
            {
                sb.Append("SM_MechBayInspectOffline".Translate());
            }
            else if (HasDockedMech)
            {
                sb.AppendLine("SM_MechBayInspectDocked".Translate(dockedMech.LabelShortCap));
                if (isRepairingNow)
                {
                    sb.AppendLine("SM_MechBayInspectRepairing".Translate(Mathf.RoundToInt(lastRepairHealthPct * 100f)));
                }
                if (PendingOrderCount > 0)
                {
                    sb.Append("SM_MechBayInspectQueue".Translate(PendingOrderCount, SMMechModBayRules.MaxQueuedOrders, pendingOrders[0].DisplayLabel));
                    if (CurrentWorkProgress > 0f)
                    {
                        sb.AppendLine();
                        sb.Append("SM_MechBayInspectProgress".Translate(Mathf.RoundToInt(CurrentWorkProgress * 100f)));
                    }
                }
                else
                    sb.Append("SM_MechBayInspectQueueEmpty".Translate());
            }
            else
            {
                sb.Append("SM_MechBayInspectIdle".Translate());
            }
            if (SMMechModSoftBridge.Capabilities.AnyExternalBridge)
            {
                sb.AppendLine();
                sb.Append("SM_MechBayBridgeActive".Translate(SMMechModSoftBridge.Capabilities.BuildSummary()));
            }

            return sb.ToString().TrimEnd();
        }
    }
}
