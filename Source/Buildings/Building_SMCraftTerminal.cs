using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed partial class Building_SMCraftTerminal : Building, IThingHolder
    {
        private sealed class PlannedTake
        {
            public Thing Stack;
            public int Count;
            public bool IsStuffCandidate;
        }

        private CompPowerTrader powerComp;
        private CompFlickable flickComp;
        private ThingOwner<Thing> heldIngredients;
        private ThingOwner<Thing> pendingProducts;
        private bool pendingDropOnFloor;
        private bool pendingDeliveryCommitted;
        private bool pendingCleanupAfterCommit;
        private bool relocatingAcrossMaps;
        private bool autoCraftEnabled = true;
        private string activeBillUid;
        private RecipeDef activeRecipe;
        private ThingDef dominantStuffDef;
        private int expectedIngredientUnits;
        private float workTotal;
        private float workRemaining;
        private string statusKey = "SM_CraftStatusIdle";
        private string statusArg = string.Empty;
        private int scanCooldown;
        private bool needsPostLoadValidation;
        private bool externalMachineActive;

        public bool AutoCraftEnabled => autoCraftEnabled;
        public bool IsPowered => (flickComp == null || flickComp.SwitchIsOn) && (powerComp == null || powerComp.PowerOn);
        public bool IsActivelyWorking => IsPowered && autoCraftEnabled && (externalMachineActive || (activeRecipe != null && workRemaining > 0f && statusKey == "SM_CraftStatusWorking"));

        public Building_SMCraftTerminal()
        {
            heldIngredients = new ThingOwner<Thing>(this, false, LookMode.Deep);
            pendingProducts = new ThingOwner<Thing>(this, false, LookMode.Deep);
        }

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, heldIngredients);
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, pendingProducts);
        }

        public ThingOwner GetDirectlyHeldThings() => heldIngredients;
        internal ThingOwner<Thing> HeldIngredientsForSnapshot => heldIngredients;
        internal ThingOwner<Thing> PendingProductsForSnapshot => pendingProducts;

        private int GetCombinedEffectiveSkill(MapComponent_StoragePool pool, out Building_SMCraftServer server)
        {
            server = Map != null ? SMCraftServerLogic.FindPrimaryServer(Map) : null;
            int baseSkill = SMCraftTerminalLogic.GetEffectiveSkill(pool != null ? pool.Tech : 3);
            int bonus = server != null ? SMCraftServerLogic.GetSkillBonus(server.ServerLevel, server.ThermalFactor) : 0;
            return SMCraftTerminalLogic.ClampBillEffectiveSkill(baseSkill + bonus);
        }

        private float GetCombinedSpeedFactor(MapComponent_StoragePool pool, out Building_SMCraftServer server)
        {
            server = Map != null ? SMCraftServerLogic.FindPrimaryServer(Map) : null;
            float baseSpeed = SMCraftTerminalLogic.GetWorkSpeedFactor(pool != null ? pool.Tech : 3);
            float bonus = server != null ? SMCraftServerLogic.GetSpeedBonus(server.ServerLevel, server.ThermalFactor) : 0f;
            return baseSpeed * (1f + bonus);
        }

        private QualityCategory GetMaxProducibleQuality(Building_SMCraftServer server)
            => server != null
                ? SMCraftServerLogic.GetMaxQualityForServer(server.ServerLevel, server.ThermalFactor)
                : QualityCategory.Excellent;

        private bool IsBenchReservedByColonist(Building_WorkTable bench)
            => Map?.reservationManager != null && bench != null &&
               Map.reservationManager.IsReservedByAnyoneOf(bench, Faction.OfPlayer);

        internal bool IsClaimingSpecificBench(Building_WorkTable bench)
        {
            if (!IsPowered || !autoCraftEnabled || !Spawned || Map == null || bench == null) return false;
            if (!ReferenceEquals(SMCraftTerminalLogic.FindLinkedWorkbench(Map, Position), bench)) return false;
            if (!SMCraftTerminalLogic.IsPrimaryTerminalForBench(Map, bench, this)) return false;
            // Release bench when unpowered/unfueled/broken or already reserved by a colonist (so refuel & forced jobs work).
            if (!IsBenchOperational(bench) || IsBenchReservedByColonist(bench)) return false;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null || pool.ActiveUnitCount <= 0 || !pool.AllowsAutoWithdraw || !pool.AllowsHopperContactAbsorb)
                return false;
            if (pendingDeliveryCommitted && pendingProducts.Count > 0) return true;
            if (activeRecipe != null)
            {
                Bill_Production curBill = FindBillByUid(bench, activeBillUid);
                int curSkill = GetCombinedEffectiveSkill(pool, out Building_SMCraftServer curSrv);
                return curBill != null && !curBill.deleted && !curBill.suspended && curBill.recipe == activeRecipe &&
                       curBill.ShouldDoNow() &&
                       SMCraftTerminalLogic.IsBillSupported(curBill, curSkill, GetMaxProducibleQuality(curSrv), out _, bench);
            }
            if (heldIngredients.Count > 0) return false;
            if (statusKey == "SM_CraftStatusWorking") return true;
            if (statusKey == "SM_CraftStatusMissingMats" || statusKey == "SM_CraftSkipUnsupported" ||
                statusKey == "SM_CraftSkipSkill" || statusKey == "SM_CraftStatusNoBills")
                return false;
            int skill = GetCombinedEffectiveSkill(pool, out Building_SMCraftServer srv);
            return HasAnySupportedBill(bench, skill, GetMaxProducibleQuality(srv));
        }

        private static bool HasAnySupportedBill(Building_WorkTable bench, int skill, QualityCategory maxQuality)
        {
            if (bench?.BillStack == null) return false;
            for (int i = 0; i < bench.BillStack.Count; i++)
            {
                if (bench.BillStack[i] is Bill_Production bp && bp.ShouldDoNow() &&
                    SMCraftTerminalLogic.IsBillSupported(bp, skill, maxQuality, out _, bench))
                    return true;
            }
            return false;
        }

        public override void PreSwapMap() { relocatingAcrossMaps = true; base.PreSwapMap(); }
        public override void PostSwapMap() { base.PostSwapMap(); relocatingAcrossMaps = false; needsPostLoadValidation = true; }
        public override void Destroy(DestroyMode mode = DestroyMode.Vanish) { RescueAllContentsOnExit(Map, Position); base.Destroy(mode); }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            relocatingAcrossMaps = false;
            base.SpawnSetup(map, respawningAfterLoad);
            powerComp = GetComp<CompPowerTrader>();
            flickComp = GetComp<CompFlickable>();
            if (!respawningAfterLoad)
            {
                Thing target = (Thing)SMCraftTerminalLogic.FindLinkedWorkbench(map, Position) ?? Compat_MinesAndRimefeller.FindLinkedRimefellerMachine(map, Position);
                if (target != null) Rotation = SMCraftTerminalLogic.PreferredFacingToward(Position, target.Position);
            }
            UpdatePowerDraw(false);
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            if (!relocatingAcrossMaps && !Building_SMStorageUnit.IsGeneratingGravship()) RescueAllContentsOnExit(Map, Position);
            base.DeSpawn(mode);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref autoCraftEnabled, "smAutoCraftEnabled", true);
            Scribe_Deep.Look(ref heldIngredients, "smHeldIngredients", this);
            Scribe_Deep.Look(ref pendingProducts, "smPendingProducts", this);
            Scribe_Values.Look(ref pendingDropOnFloor, "smPendingDropOnFloor", false);
            Scribe_Values.Look(ref pendingDeliveryCommitted, "smPendingDeliveryCommitted", false);
            Scribe_Values.Look(ref pendingCleanupAfterCommit, "smPendingCleanupAfterCommit", false);
            Scribe_Values.Look(ref activeBillUid, "smActiveBillUid");
            Scribe_Defs.Look(ref activeRecipe, "smActiveRecipe");
            Scribe_Defs.Look(ref dominantStuffDef, "smDominantStuffDef");
            Scribe_Values.Look(ref expectedIngredientUnits, "smExpectedIngredientUnits", 0);
            Scribe_Values.Look(ref workTotal, "smWorkTotal", 0f);
            Scribe_Values.Look(ref workRemaining, "smWorkRemaining", 0f);
            Scribe_Values.Look(ref statusKey, "smStatusKey", "SM_CraftStatusIdle");
            Scribe_Values.Look(ref statusArg, "smStatusArg", string.Empty);
            heldIngredients ??= new ThingOwner<Thing>(this, false, LookMode.Deep);
            pendingProducts ??= new ThingOwner<Thing>(this, false, LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) needsPostLoadValidation = true;
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Map == null) return;
            if (!this.IsHashIntervalTick(SMCraftTerminalLogic.WorkStepTicks)) return;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (needsPostLoadValidation)
            {
                needsPostLoadValidation = false;
                ValidateLoadedState(pool);
            }
            if (pendingCleanupAfterCommit)
            {
                TryCleanupCommittedIngredients();
            }
            if (pendingProducts.Count > 0)
            {
                if (pendingDeliveryCommitted)
                {
                    DeliverPendingProducts(pool, pendingDropOnFloor);
                    if (pendingProducts.Count > 0) { UpdatePowerDraw(false); return; }
                    pendingDeliveryCommitted = false;
                }
                else
                {
                    // Uncommitted products from an interrupted commit must be discarded, never delivered for free.
                    pendingProducts.ClearAndDestroyContents(DestroyMode.Vanish);
                    RefundHeldIngredients(Map, Position);
                    UpdatePowerDraw(false);
                    return;
                }
            }
            if (activeRecipe == null && heldIngredients.Count > 0 && !pendingCleanupAfterCommit)
            {
                RefundHeldIngredients(Map, Position);
                UpdatePowerDraw(false);
                return;
            }

            if (!IsPowered)
            {
                SetStatus("SM_CraftStatusOffline");
                UpdatePowerDraw(false);
                return;
            }
            if (!autoCraftEnabled)
            {
                SetStatus("SM_CraftStatusPaused");
                UpdatePowerDraw(false);
                return;
            }

            if (pool == null || pool.ActiveUnitCount <= 0)
            {
                SetStatus("SM_CraftStatusNoPool");
                UpdatePowerDraw(false);
                return;
            }
            if (!pool.AllowsAutoWithdraw || !pool.AllowsHopperContactAbsorb)
            {
                SetStatus("SM_CraftStatusSilent");
                UpdatePowerDraw(false);
                return;
            }

            externalMachineActive = false;
            Building_WorkTable bench = SMCraftTerminalLogic.FindLinkedWorkbench(Map, Position);
            if (bench == null)
            {
                if (activeRecipe != null || heldIngredients.Count > 0) RefundHeldIngredients(Map, Position);
                Building rf = Compat_MinesAndRimefeller.FindLinkedRimefellerMachine(Map, Position);
                if (rf != null && Compat_MinesAndRimefeller.StepLinkedRimefellerMachine(this, pool, rf, GetCombinedSpeedFactor(pool, out _), out bool rfWork, out string rfKey, out string rfArg))
                {
                    externalMachineActive = rfWork;
                    UpdatePowerDraw(rfWork);
                    SetStatus(rfKey, rfArg);
                    if (rfWork) GenTemperature.PushHeat(Position, Map, SMCraftTerminalLogic.ActiveHeatPerSecond * (SMCraftTerminalLogic.WorkStepTicks / 60f));
                    return;
                }
                SetStatus("SM_CraftStatusNoBench");
                UpdatePowerDraw(false);
                return;
            }
            if (!IsBenchOperational(bench))
            {
                SetStatus("SM_CraftStatusBenchOffline", bench.LabelShortCap);
                UpdatePowerDraw(false);
                return;
            }
            if (!SMCraftTerminalLogic.IsPrimaryTerminalForBench(Map, bench, this))
            {
                if (activeRecipe != null || heldIngredients.Count > 0) RefundHeldIngredients(Map, Position);
                SetStatus("SM_CraftStatusIdle");
                UpdatePowerDraw(false);
                return;
            }
            if (IsBenchReservedByColonist(bench))
            {
                SetStatus("SM_CraftStatusPaused");
                UpdatePowerDraw(false);
                return;
            }

            if (activeRecipe != null)
            {
                StepActiveWork(pool, bench);
                return;
            }

            UpdatePowerDraw(false);
            scanCooldown -= SMCraftTerminalLogic.WorkStepTicks;
            if (scanCooldown > 0) return;
            scanCooldown = SMCraftTerminalLogic.IdleScanIntervalTicks;
            TryStartNextBill(pool, bench);
        }

        private void StepActiveWork(MapComponent_StoragePool pool, Building_WorkTable bench)
        {
            Bill_Production bill = FindBillByUid(bench, activeBillUid);
            if (bill == null || bill.deleted || bill.recipe != activeRecipe)
            {
                RefundHeldIngredients(Map, Position);
                SetStatus("SM_CraftStatusIdle");
                UpdatePowerDraw(false);
                return;
            }
            if (bill.suspended)
            {
                SetStatus("SM_CraftStatusBillPaused", activeRecipe.LabelCap);
                UpdatePowerDraw(false);
                return;
            }
            if (!bill.ShouldDoNow())
            {
                RefundHeldIngredients(Map, Position);
                SetStatus("SM_CraftStatusIdle");
                UpdatePowerDraw(false);
                return;
            }
            int curSkill = GetCombinedEffectiveSkill(pool, out Building_SMCraftServer curServer);
            if (!SMCraftTerminalLogic.IsBillSupported(bill, curSkill, GetMaxProducibleQuality(curServer), out string skipKey, bench))
            {
                if (skipKey == "SM_CraftSkipSkill")
                {
                    SetStatus(skipKey, activeRecipe.LabelCap);
                    UpdatePowerDraw(false);
                    return;
                }
                RefundHeldIngredients(Map, Position);
                SetStatus(skipKey ?? "SM_CraftStatusIdle", activeRecipe?.LabelCap ?? string.Empty);
                UpdatePowerDraw(false);
                return;
            }

            UpdatePowerDraw(true);
            SetStatus("SM_CraftStatusWorking", activeRecipe.LabelCap);

            float benchFactor = 1f;
            if (StatDefOf.WorkTableWorkSpeedFactor != null)
            {
                try { benchFactor = Mathf.Clamp(bench.GetStatValue(StatDefOf.WorkTableWorkSpeedFactor), 0.25f, 3f); }
                catch { benchFactor = 1f; }
            }
            float stepWork = GetCombinedSpeedFactor(pool, out _) * benchFactor * SMCraftTerminalLogic.WorkStepTicks;
            workRemaining -= stepWork;

            CompRefuelable refuel = bench.GetComp<CompRefuelable>();
            if (refuel != null && refuel.Props != null && refuel.Props.consumeFuelOnlyWhenUsed && refuel.Props.fuelConsumptionRate > 0f)
            {
                refuel.ConsumeFuel(refuel.Props.fuelConsumptionRate / 60000f * SMCraftTerminalLogic.WorkStepTicks);
            }

            GenTemperature.PushHeat(Position, Map, SMCraftTerminalLogic.ActiveHeatPerSecond * (SMCraftTerminalLogic.WorkStepTicks / 60f));
            if (this.IsHashIntervalTick(60)) FleckMaker.ThrowLightningGlow(DrawPos, Map, 0.35f);
            if (workRemaining <= 0f) CompleteCurrentWork(pool, bench, bill);
        }

        private void ClearActiveState()
        {
            activeBillUid = null; activeRecipe = null; dominantStuffDef = null;
            expectedIngredientUnits = 0; workTotal = 0f; workRemaining = 0f;
        }

        private static bool IsBenchOperational(Building_WorkTable bench)
        {
            if (bench == null || bench.Destroyed || !bench.Spawned) return false;
            CompPowerTrader p = bench.GetComp<CompPowerTrader>();
            if (p != null && !p.PowerOn) return false;
            CompRefuelable r = bench.GetComp<CompRefuelable>();
            if (r != null && !r.HasFuel) return false;
            CompBreakdownable b = bench.GetComp<CompBreakdownable>();
            if (b != null && b.BrokenDown) return false;
            return true;
        }

        private static Bill_Production FindBillByUid(Building_WorkTable bench, string uid)
        {
            if (bench?.BillStack == null || string.IsNullOrEmpty(uid)) return null;
            for (int i = 0; i < bench.BillStack.Count; i++)
            {
                if (bench.BillStack[i] is Bill_Production bp && bp.GetUniqueLoadID() == uid) return bp;
            }
            return null;
        }

        private void UpdatePowerDraw(bool working)
        {
            if (powerComp == null) return;
            powerComp.PowerOutput = working ? -SMCraftTerminalLogic.ActivePowerWatts : -SMCraftTerminalLogic.StandbyPowerWatts;
        }

        private void SetStatus(string key, string arg = "")
        {
            statusKey = key;
            statusArg = arg ?? string.Empty;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            base.DrawAt(drawLoc, flip);
            if (IsActivelyWorking && workTotal > 0f)
            {
                GenDraw.DrawFillableBar(new GenDraw.FillableBarRequest
                {
                    center = drawLoc + Vector3.up * 0.1f + new Vector3(0f, 0f, 0.38f),
                    size = new Vector2(0.68f, 0.11f),
                    fillPercent = Mathf.Clamp01(1f - workRemaining / workTotal),
                    filledMat = SMBarMaterials.CraftFilled,
                    unfilledMat = SMBarMaterials.CraftUnfilled,
                    margin = 0.04f,
                    rotation = Rot4.North
                });
            }
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos()) yield return g;
            if (Faction != Faction.OfPlayer) yield break;

            yield return new Command_Toggle
            {
                defaultLabel = "SM_CraftToggleLabel".Translate(),
                defaultDesc = "SM_CraftToggleDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_CraftTerminal", false) ?? BaseContent.BadTex,
                isActive = () => autoCraftEnabled,
                toggleAction = () =>
                {
                    autoCraftEnabled = !autoCraftEnabled;
                    if (!autoCraftEnabled) UpdatePowerDraw(false);
                }
            };
            if (activeRecipe != null || heldIngredients.Count > 0)
            {
                yield return new Command_Action
                {
                    defaultLabel = "SM_CraftCancelLabel".Translate(),
                    defaultDesc = "SM_CraftCancelDesc".Translate(),
                    icon = TexCommand.ClearPrioritizedWork,
                    action = () =>
                    {
                        Building_WorkTable linkedBench = Map != null ? SMCraftTerminalLogic.FindLinkedWorkbench(Map, Position) : null;
                        Bill_Production activeBill = linkedBench != null ? FindBillByUid(linkedBench, activeBillUid) : null;
                        if (activeBill != null) activeBill.suspended = true;
                        else autoCraftEnabled = false;
                        RefundHeldIngredients(Map, Position, out int storedUnits, out int droppedUnits);
                        SetStatus("SM_CraftStatusIdle");
                        UpdatePowerDraw(false);
                        string msg = droppedUnits > 0
                            ? "SM_CraftCancelledDroppedMsg".Translate(storedUnits, droppedUnits).ToString()
                            : "SM_CraftCancelledMsg".Translate().ToString();
                        Messages.Message(msg, MessageTypeDefOf.NeutralEvent, false);
                    }
                };
            }
            if (Map != null) yield return Building_SMTerminal.CreateOpenVaultGizmo(Map, Position);
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!string.IsNullOrEmpty(baseStr)) sb.AppendLine(baseStr);

            MapComponent_StoragePool pool = Map != null ? MapComponent_StoragePool.Get(Map) : null;
            int skill = GetCombinedEffectiveSkill(pool, out Building_SMCraftServer server);
            int pct = Mathf.RoundToInt(GetCombinedSpeedFactor(pool, out _) * 100f);
            Thing linked = Map != null ? ((Thing)SMCraftTerminalLogic.FindLinkedWorkbench(Map, Position) ?? Compat_MinesAndRimefeller.FindLinkedRimefellerMachine(Map, Position)) : null;
            QualityCategory maxQ = server != null
                ? SMCraftServerLogic.GetMaxQualityForServer(server.ServerLevel, server.ThermalFactor)
                : QualityCategory.Excellent;

            sb.AppendLine("SM_CraftInspectSpecsV2".Translate(skill, pct, maxQ.GetLabel().CapitalizeFirst(), linked != null ? linked.LabelShortCap : "SM_CraftNoBenchShort".Translate()));
            if (server != null)
            {
                sb.AppendLine("SM_CraftInspectLinkedServer".Translate(server.DisplayServerName));
            }
            string st = string.IsNullOrEmpty(statusArg) ? statusKey.Translate().ToString() : statusKey.Translate(statusArg).ToString();
            if (activeRecipe != null && workTotal > 0f)
            {
                int prog = Mathf.Clamp(Mathf.RoundToInt((1f - workRemaining / workTotal) * 100f), 0, 100);
                sb.Append("SM_CraftInspectProgress".Translate(activeRecipe.LabelCap, prog));
                if (statusKey != "SM_CraftStatusWorking") { sb.AppendLine(); sb.Append(st); }
            }
            else
            {
                sb.Append(st);
            }
            return sb.ToString().TrimEnd();
        }
    }
}
