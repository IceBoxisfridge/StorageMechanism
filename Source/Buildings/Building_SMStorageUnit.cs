using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public partial class Building_SMStorageUnit : Building, IThingHolder
    {
        private const int CurrentSchemaVersion = 1;

        private static bool gravshipFieldProbed;
        private static FieldInfo generatingGravshipField;

        private int schemaVersion = CurrentSchemaVersion;
        private ThingOwner<Thing> innerContainer;
        private CompPowerTrader powerComp;
        private CompFlickable flickComp;
        private static int activeRelocatingUnitCount;
        internal static bool HasRelocatingUnits => activeRelocatingUnitCount > 0;
        private bool relocatingAcrossMaps;
        private bool emShieldCoated;
        private int empOfflineUntilTick;
        private int supercapTicks = SMResilienceLogic.SupercapMaxTicks;
        private int overloadThrottleUntilTick;
        private int lastEmpResistMoteTick = -600;
        private bool? lastActive;
        private SMUnitExtension cachedUnitExt;
        private bool unitExtLoaded;

        private SMUnitExtension UnitExt => unitExtLoaded ? cachedUnitExt : LoadUnitExt();
        private SMUnitExtension LoadUnitExt() { unitExtLoaded = true; return cachedUnitExt = def?.GetModExtension<SMUnitExtension>(); }

        public override Color DrawColor => SMVisualThemeService.ResolveBuildingTint(this, base.DrawColor);
        public ThingOwner<Thing> InnerContainer => innerContainer;

        // Set while an in-place upgrade swaps this building for its target def so the shared
        // pool does not evacuate the unit's contents during the atomic replacement.
        internal bool SuppressEvacuateOnDespawn { get; set; }

        public int BaseSlotCapacity => UnitExt?.slotCapacity ?? 64;

        public int Tier => UnitExt?.tier ?? 1;

        public bool IsInfiniteCapacity => UnitExt?.isInfiniteCapacity ?? false;

        public int SlotCapacity => IsInfiniteCapacity
            ? int.MaxValue
            : SMCapacityMath.ComputeUnitSlots(BaseSlotCapacity, StorageMechanismMod.Settings != null ? StorageMechanismMod.Settings.slotMultiplier : SMCapacityMath.DefaultMultiplier);

        public bool IsCore => UnitExt?.isCore ?? false;

        public bool IsShipboard => UnitExt?.isShipboard ?? false;

        public int UsedSlots => innerContainer != null ? innerContainer.Count : 0;

        public bool EmShieldCoated => emShieldCoated;

        public bool IsEmpImmune => SMResilienceLogic.IsEmpImmune(Tier, emShieldCoated);

        public bool IsEmpOffline => SMResilienceLogic.IsEmpOfflineAt(empOfflineUntilTick, CurrentTick(), Tier, emShieldCoated);

        public int EmpOfflineSecondsRemaining => IsEmpOffline ? Math.Max(1, (empOfflineUntilTick - CurrentTick() + 59) / 60) : 0;

        public bool HasSupercapacitor => SMResilienceLogic.HasSupercapacitor(IsCore, Tier, IsShipboard);

        public int SupercapTicks => HasSupercapacitor ? SMResilienceLogic.ClampSupercapTicks(supercapTicks) : 0;

        public int SupercapPercent => HasSupercapacitor ? SMResilienceLogic.SupercapPercent(supercapTicks) : 0;

        public float SupercapHoursRemaining => HasSupercapacitor ? SMResilienceLogic.SupercapHoursRemaining(supercapTicks) : 0f;

        public bool IsOverloadThrottled => overloadThrottleUntilTick > CurrentTick();

        public int OverloadThrottleSecondsRemaining => IsOverloadThrottled ? Math.Max(1, (overloadThrottleUntilTick - CurrentTick() + 59) / 60) : 0;

        public bool IsRunningOnSupercapacitor =>
            HasSupercapacitor && Spawned && !Destroyed && Faction == Faction.OfPlayer &&
            (flickComp == null || flickComp.SwitchIsOn) &&
            (powerComp == null || powerComp.PowerNet != null) &&
            !IsEmpOffline && !FireUtility.IsBurning(this) &&
            SupercapTicks > 0 && SMResilienceLogic.IsSolarFlareActive(Map);

        internal PowerNet PowerNet => powerComp?.PowerNet;

        private bool IsPoweredByEmergencyBus => SMResilienceLogic.IsPoweredByEmergencyBus(this, powerComp);

        public bool IsPowered => (powerComp == null || powerComp.PowerOn || IsRunningOnSupercapacitor || IsPoweredByEmergencyBus) && (flickComp == null || flickComp.SwitchIsOn);

        public bool IsActive => Spawned && !Destroyed && Faction == Faction.OfPlayer && IsPowered && !IsEmpOffline && !FireUtility.IsBurning(this);

        private static int CurrentTick() => Find.TickManager != null ? Find.TickManager.TicksGame : 0;

        protected virtual IntVec3 VaultDropCell => DropCell.IsValid ? DropCell : Position;

        public Building_SMStorageUnit()
        {
            innerContainer = new ThingOwner<Thing>(this, false, LookMode.Deep)
            {
                dontTickContents = true
            };
        }

        public ThingOwner GetDirectlyHeldThings()
        {
            return innerContainer;
        }

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
            if (AllComps == null)
            {
                return;
            }
            for (int i = 0; i < AllComps.Count; i++)
            {
                ThingComp comp = AllComps[i];
                if (comp is IThingHolder holder)
                {
                    outChildren.Add(holder);
                }
            }
        }

        public override void PreSwapMap() { if (!relocatingAcrossMaps) { relocatingAcrossMaps = true; activeRelocatingUnitCount++; } base.PreSwapMap(); }
        public override void PostSwapMap() { base.PostSwapMap(); if (relocatingAcrossMaps) { relocatingAcrossMaps = false; if (activeRelocatingUnitCount > 0) activeRelocatingUnitCount--; } }
        internal static bool IsGeneratingGravship()
        {
            if (!SMFeatureGate.Odyssey) return false;
            if (!gravshipFieldProbed)
            {
                gravshipFieldProbed = true;
                try
                {
                    Type util = typeof(Map).Assembly.GetType("RimWorld.GravshipUtility", false);
                    generatingGravshipField = util?.GetField("generatingGravship", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (generatingGravshipField != null && generatingGravshipField.FieldType != typeof(bool))
                    {
                        generatingGravshipField = null;
                        Log.WarningOnce("[StorageMechanism] GravshipUtility.generatingGravship field not found or non-bool; relying on PreSwapMap/PostSwapMap.", 8821703);
                    }
                }
                catch { generatingGravshipField = null; }
            }
            if (generatingGravshipField == null) return false;
            try { return generatingGravshipField.GetValue(null) is bool b && b; }
            catch { return false; }
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            if (relocatingAcrossMaps) { relocatingAcrossMaps = false; if (activeRelocatingUnitCount > 0) activeRelocatingUnitCount--; }
            base.SpawnSetup(map, respawningAfterLoad);
            powerComp = GetComp<CompPowerTrader>();
            flickComp = GetComp<CompFlickable>();
            if (innerContainer != null)
            {
                innerContainer.dontTickContents = true;
            }
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            pool?.RegisterUnit(this);
            if (IsCore) pool?.RegisterTerminal(this);
            if (!respawningAfterLoad && IsCore && Faction == Faction.OfPlayer && pool != null && !pool.OnboardingShown) { pool.MarkOnboardingShown(); Find.LetterStack.ReceiveLetter("SM_OnboardingTitle".Translate(), "SM_OnboardingBody".Translate(), LetterDefOf.PositiveEvent, this); }
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            Map prevMap = Map;
            IntVec3 prevPos = Position;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(prevMap);
            if (pool != null)
            {
                bool preserveForTransfer = SuppressEvacuateOnDespawn || relocatingAcrossMaps || IsGeneratingGravship();
                if (preserveForTransfer)
                {
                    pool.ReleaseClaimsForUnit(this);
                }
                if (IsCore) pool.UnregisterTerminal(this);
                pool.UnregisterUnit(this);
                if (!preserveForTransfer)
                {
                    if (mode == DestroyMode.KillFinalize || mode == DestroyMode.FailConstruction) pool.FreezeUnitToCryo(this, prevPos); else pool.EvacuateUnit(this, prevPos);
                }
            }
            base.DeSpawn(mode);
        }

        protected override void ReceiveCompSignal(string signal)
        {
            base.ReceiveCompSignal(signal);
            if (Spawned && Map != null &&
                (signal == "PowerTurnedOn" || signal == "PowerTurnedOff" || signal == "FlickedOn" || signal == "FlickedOff"))
            {
                MapComponent_StoragePool.Get(Map)?.MarkDirty();
                Map.resourceCounter?.UpdateResourceCounts();
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref schemaVersion, "schemaVersion", CurrentSchemaVersion);
            Scribe_Deep.Look(ref innerContainer, "innerContainer", this);
            Scribe_Values.Look(ref emShieldCoated, "emShieldCoated", false);
            Scribe_Values.Look(ref empOfflineUntilTick, "empOfflineUntilTick", 0);
            Scribe_Values.Look(ref supercapTicks, "supercapTicks", SMResilienceLogic.SupercapMaxTicks);
            Scribe_Values.Look(ref overloadThrottleUntilTick, "overloadThrottleUntilTick", 0);
            if (innerContainer == null)
            {
                innerContainer = new ThingOwner<Thing>(this);
            }
            innerContainer.dontTickContents = true;
            supercapTicks = SMResilienceLogic.ClampSupercapTicks(supercapTicks);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                schemaVersion = CurrentSchemaVersion;
            }
        }

        public override void PostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            base.PostApplyDamage(dinfo, totalDamageDealt);
            if (!Spawned || Destroyed || Faction != Faction.OfPlayer) return;
            if (dinfo.Def != null && (dinfo.Def == DamageDefOf.EMP || dinfo.Def.defName == "EMP"))
            {
                ApplyEmpDisruption(dinfo.Amount);
            }
        }

        public bool ApplyEmpDisruption(float damageAmount)
        {
            if (!Spawned || Destroyed) return false;
            int now = CurrentTick();
            if (IsEmpImmune)
            {
                if (Map != null && now - lastEmpResistMoteTick >= 120)
                {
                    lastEmpResistMoteTick = now;
                    MoteMaker.ThrowText(DrawPos, Map, "SM_EmpResistedMote".Translate(), new Color(0.45f, 0.92f, 1f), 2.2f);
                }
                return false;
            }
            int dur = SMResilienceLogic.ComputeEmpOfflineTicks(damageAmount);
            empOfflineUntilTick = SMResilienceLogic.MergeEmpOfflineUntil(empOfflineUntilTick, now, dur);
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool != null)
            {
                pool.ReleaseClaimsForUnit(this);
                pool.MarkDirty();
                pool.RecordAudit(SMAuditKind.EmpOffline, def?.defName, dur, LabelCap);
            }
            Map?.resourceCounter?.UpdateResourceCounts();
            Messages.Message("SM_EmpOfflineMsg".Translate(LabelCap, Math.Max(1, dur / 60)), this, MessageTypeDefOf.NegativeEvent, false);
            return true;
        }

        public void ApplyOverloadThrottle(int durationTicks)
        {
            if (durationTicks <= 0) return;
            overloadThrottleUntilTick = SMResilienceLogic.MergeEmpOfflineUntil(overloadThrottleUntilTick, CurrentTick(), durationTicks);
        }

        internal void InheritResilienceFrom(Building_SMStorageUnit oldUnit)
        {
            if (oldUnit == null) return;
            emShieldCoated = oldUnit.emShieldCoated;
            empOfflineUntilTick = IsEmpImmune ? 0 : oldUnit.empOfflineUntilTick;
            overloadThrottleUntilTick = oldUnit.overloadThrottleUntilTick;
            if (HasSupercapacitor)
            {
                supercapTicks = oldUnit.HasSupercapacitor ? oldUnit.SupercapTicks : SMResilienceLogic.SupercapMaxTicks;
            }
        }

        internal bool TickResilience(int nowTick, int deltaTicks, bool solarFlareActive)
        {
            bool changed = false;
            if (empOfflineUntilTick > 0 && (IsEmpImmune || nowTick >= empOfflineUntilTick))
            {
                empOfflineUntilTick = 0;
                changed = true;
            }
            if (overloadThrottleUntilTick > 0 && nowTick >= overloadThrottleUntilTick)
            {
                overloadThrottleUntilTick = 0;
            }
            if (HasSupercapacitor)
            {
                int prev = supercapTicks;
                bool gridPowered = powerComp == null || powerComp.PowerOn;
                bool switchOn = flickComp == null || flickComp.SwitchIsOn;
                bool hasNet = powerComp == null || powerComp.PowerNet != null;
                supercapTicks = SMResilienceLogic.StepSupercapacitor(
                    supercapTicks, deltaTicks, true, solarFlareActive, gridPowered,
                    switchOn, hasNet, IsEmpOffline, FireUtility.IsBurning(this), out _);
                if (prev > 0 && supercapTicks == 0)
                {
                    MapComponent_StoragePool.Get(Map)?.ReleaseClaimsForUnit(this);
                    changed = true;
                }
            }
            // Fire, ownership changes and backup power do not always send a power signal.
            bool active = IsActive;
            changed |= lastActive != active;
            lastActive = active;
            return changed;
        }

        public bool TryApplyEmShieldCoating()
        {
            if (!Spawned || Destroyed || Map == null || IsEmpImmune) return false;
            if (!SMResilienceLogic.IsEmShieldResearched()) return false;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null) return false;

            ThingDef plasteel = ThingDefOf.Plasteel;
            ThingDef comp = ThingDefOf.ComponentIndustrial;
            int needPlasteel = SMResilienceLogic.EmShieldPlasteelCost;
            int needComp = SMResilienceLogic.EmShieldComponentCost;
            if (pool.GetTotalCount(plasteel) < needPlasteel || pool.GetTotalCount(comp) < needComp)
            {
                Messages.Message("SM_EmShieldNeedMaterials".Translate(needPlasteel, needComp), this, MessageTypeDefOf.RejectInput, false);
                return false;
            }

            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            bool committed = false;
            try
            {
                int gotPlasteel = WithdrawExactFromPool(pool, plasteel, needPlasteel, temp);
                int gotComp = gotPlasteel >= needPlasteel ? WithdrawExactFromPool(pool, comp, needComp, temp) : 0;
                if (gotPlasteel < needPlasteel || gotComp < needComp)
                {
                    Messages.Message("SM_EmShieldNeedMaterials".Translate(needPlasteel, needComp), this, MessageTypeDefOf.RejectInput, false);
                    return false;
                }

                temp.ClearAndDestroyContents(DestroyMode.Vanish);
                emShieldCoated = true;
                empOfflineUntilTick = 0;
                committed = true;
                pool.MarkDirty();
                pool.RecordAudit(SMAuditKind.EmShieldCoated, def?.defName, 1, LabelCap);
                Map.resourceCounter?.UpdateResourceCounts();
                Messages.Message("SM_EmShieldAppliedMsg".Translate(LabelCap), this, MessageTypeDefOf.PositiveEvent, false);
                return true;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("TryApplyEmShieldCoating", ex);
                return false;
            }
            finally
            {
                if (!committed && temp.Count > 0)
                {
                    for (int i = temp.Count - 1; i >= 0; i--)
                    {
                        Thing r = temp[i];
                        if (r != null && !r.Destroyed) pool.TryStoreFromOwner(temp, r, r.stackCount);
                    }
                    if (temp.Count > 0) pool.RescueAllFromTempOwner(temp, Position);
                }
            }
        }

        private int WithdrawExactFromPool(MapComponent_StoragePool pool, ThingDef targetDef, int needed, ThingOwner<Thing> dest)
        {
            List<Thing> stacks = pool.GetStacksOfDef(targetDef);
            if (stacks == null || stacks.Count == 0) return 0;
            List<Thing> snap = new List<Thing>(stacks);
            int taken = 0;
            for (int i = 0; i < snap.Count && taken < needed; i++)
            {
                Thing s = snap[i];
                if (s == null || s.Destroyed || !pool.IsStackUsable(s, null)) continue;
                int want = Math.Min(needed - taken, pool.AvailableToWithdraw(s, this));
                if (want <= 0) continue;
                int moved = pool.TryWithdrawToContainer(this, s, want, dest, out _);
                if (moved > 0) taken += moved;
            }
            return taken;
        }

        private Command_Action CreateEmShieldGizmo()
        {
            Command_Action cmd = new Command_Action
            {
                defaultLabel = "SM_ApplyEmShieldLabel".Translate(),
                defaultDesc = "SM_ApplyEmShieldDesc".Translate(SMResilienceLogic.EmShieldPlasteelCost, SMResilienceLogic.EmShieldComponentCost),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_PhaseMatrix", false) ?? BaseContent.BadTex,
                action = delegate { TryApplyEmShieldCoating(); }
            };
            if (!SMResilienceLogic.IsEmShieldResearched())
            {
                cmd.Disable("SM_EmShieldNeedTier3".Translate());
            }
            return cmd;
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos()) yield return g;
            if (Faction == Faction.OfPlayer)
            {
                yield return Building_SMTerminal.CreateOpenVaultGizmo(Map, VaultDropCell);
                if (IsCore && Map != null)
                {
                    yield return Dialog_SMControlHub.CreateOpenHubGizmo(Map, VaultDropCell);
                    yield return Dialog_SMStorageFilter.CreateFilterGizmo(Map);
                    yield return Designator_SMVoidSweep.CreateQuickSweepGizmo(Map);
                    yield return SMReadinessUI.CreateReadinessGizmo(Map);
                    yield return MapComponent_StoragePool.Get(Map).TerminalDemandGizmo();
                }
                if (IsCore && Map != null && SMVoidVaultMigrator.HasMigratableItems(Map))
                    yield return SMVoidVaultMigrator.CreateMigrateGizmo(Map);
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
                if (Map != null && pool != null && pool.HasCryoItems) yield return SMCryoVault.CreateThawGizmo(Map);
                if (Map != null && Tier < SMResilienceLogic.EmShieldInherentTier && !emShieldCoated) yield return CreateEmShieldGizmo();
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
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool != null && pool.ReadinessMode != SMReadinessMode.Normal) sb.AppendLine("SM_InspectReadinessBanner".Translate(SMReadinessLogic.GetLabelKey(pool.ReadinessMode).Translate()));
            if (pool != null && pool.HasCryoItems) sb.AppendLine("SM_CryoInspectBanner".Translate(pool.CryoVault.FrozenStackCount, SMFormat.Exact(pool.CryoVault.FrozenItemCount)));
            if (pool != null)
            {
                pool.GetTotalSlotStats(out long usedTotal, out long maxTotal);
                sb.Append("SM_InspectSlots".Translate(
                    SMFormat.Exact(UsedSlots),
                    SMFormat.Capacity(SlotCapacity, IsInfiniteCapacity),
                    SMFormat.Exact(usedTotal),
                    SMFormat.Capacity(maxTotal, pool.HasInfiniteCapacity)));
            }
            if (IsEmpOffline)
            {
                sb.AppendLine();
                sb.Append("SM_InspectEmpOffline".Translate(EmpOfflineSecondsRemaining));
            }
            else if (!IsActive)
            {
                sb.AppendLine();
                sb.Append("SM_InspectOffline".Translate());
            }
            if (IsEmpImmune)
            {
                sb.AppendLine();
                sb.Append((Tier >= SMResilienceLogic.EmShieldInherentTier ? "SM_InspectEmShieldInherent" : "SM_InspectEmShieldCoated").Translate());
            }
            if (HasSupercapacitor)
            {
                sb.AppendLine();
                string hrs = SupercapHoursRemaining.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                if (IsRunningOnSupercapacitor)
                    sb.Append("SM_SupercapInspectActive".Translate(SupercapPercent, hrs));
                else if (SupercapTicks <= 0 && SMResilienceLogic.IsSolarFlareActive(Map))
                    sb.Append("SM_SupercapInspectDepleted".Translate());
                else
                    sb.Append("SM_SupercapInspectStandby".Translate(SupercapPercent, hrs));
            }
            if (IsOverloadThrottled)
            {
                sb.AppendLine();
                sb.Append("SM_InspectOverloadThrottle".Translate(OverloadThrottleSecondsRemaining));
            }
            if (IsCore && IsActive && (StorageMechanismMod.Settings == null || StorageMechanismMod.Settings.enableCoreCryoCooling))
            {
                sb.AppendLine();
                sb.Append("SM_InspectCryoCooling".Translate(Mathf.RoundToInt(SMCryoCoolingLogic.TargetCryoTempC(Tier, IsShipboard))));
            }
            if (IsCore && pool != null && pool.IsOrbitalScanActive)
            {
                sb.AppendLine();
                sb.Append("SM_InspectOrbitalScan".Translate(pool.OrbitalScanHoursRemaining.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)));
            }
            if (IsCore && pool != null && pool.BlackMarket.Heat >= 1f)
            {
                float bmHeat = pool.BlackMarket.Heat;
                sb.AppendLine();
                sb.Append("SM_BlackMarketInspectHeat".Translate(Mathf.RoundToInt(bmHeat), SMBlackMarketLogic.GetHeatTierKey(SMBlackMarketLogic.GetHeatTier(bmHeat)).Translate()));
            }
            return sb.ToString().TrimEnd();
        }
    }
}
