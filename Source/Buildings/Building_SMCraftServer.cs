using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed class Building_SMCraftServer : Building
    {
        private CompPowerTrader powerComp;
        private CompFlickable flickComp;
        private int serverLevel = SMCraftServerLogic.MinLevel;
        private string customName = string.Empty;
        private bool thermalShutdown;
        private int cachedOnlineTerminals;
        private int cachedActiveTerminals;
        private float cachedThermalFactor = 1f;
        private float cachedPowerWatts = 600f;
        private float cachedHeatPerSec = 3.5f;

        public int ServerLevel => SMCraftServerLogic.ClampLevel(serverLevel);
        public string CustomName => customName;
        public bool IsPowered => (flickComp == null || flickComp.SwitchIsOn) && (powerComp == null || powerComp.PowerOn);
        public bool IsThermalShutdown => thermalShutdown;
        public float ThermalFactor => cachedThermalFactor;
        public bool IsProvidingCompute => IsPowered && !thermalShutdown && cachedThermalFactor > 0.01f;

        public string DisplayServerName
        {
            get
            {
                string baseName = string.IsNullOrWhiteSpace(customName)
                    ? "SM_CraftServerDefaultName".Translate().ToString()
                    : customName;
                return baseName + " (Lv." + ServerLevel + ")";
            }
        }

        public override string LabelNoCount => string.IsNullOrWhiteSpace(customName)
            ? base.LabelNoCount + " Lv." + ServerLevel
            : customName + " (Lv." + ServerLevel + ")";

        public void SetCustomName(string name)
        {
            customName = SMCraftServerLogic.SanitizeServerName(name);
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            powerComp = GetComp<CompPowerTrader>();
            flickComp = GetComp<CompFlickable>();
            serverLevel = SMCraftServerLogic.ClampLevel(serverLevel);
            customName = SMCraftServerLogic.SanitizeServerName(customName);
            // On load, preserve serialized thermalShutdown until Map.FinalizeInit() restores room temperatures.
            if (!respawningAfterLoad)
            {
                RefreshLoadAndThermal(0);
            }
            else
            {
                cachedThermalFactor = thermalShutdown ? 0f : 1f;
                cachedPowerWatts = SMCraftServerLogic.GetBasePowerWatts(ServerLevel);
                if (powerComp != null) powerComp.PowerOutput = -cachedPowerWatts;
            }
        }

        public override void PostMapInit()
        {
            base.PostMapInit();
            if (Spawned && Map != null && !Map.Disposed) RefreshLoadAndThermal(0);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref serverLevel, "smServerLevel", SMCraftServerLogic.MinLevel);
            Scribe_Values.Look(ref customName, "smServerCustomName", string.Empty);
            Scribe_Values.Look(ref thermalShutdown, "smServerThermalShutdown", false);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                serverLevel = SMCraftServerLogic.ClampLevel(serverLevel);
                customName = SMCraftServerLogic.SanitizeServerName(customName);
            }
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Map == null || Map.Disposed) return;
            if (!this.IsHashIntervalTick(30)) return;
            RefreshLoadAndThermal(30);
        }

        private void RefreshLoadAndThermal(int elapsedTicks)
        {
            if (Map == null || Map.Disposed) return;
            float roomTemp = Position.GetTemperature(Map);
            thermalShutdown = SMCraftServerLogic.UpdateThermalShutdown(thermalShutdown, roomTemp);
            cachedThermalFactor = SMCraftServerLogic.ComputeThermalFactor(thermalShutdown, roomTemp);

            if (!IsPowered)
            {
                cachedOnlineTerminals = 0;
                cachedActiveTerminals = 0;
                cachedHeatPerSec = 0f;
                cachedPowerWatts = SMCraftServerLogic.GetBasePowerWatts(ServerLevel);
                if (powerComp != null) powerComp.PowerOutput = -cachedPowerWatts;
                return;
            }

            bool isPrimary = ReferenceEquals(SMCraftServerLogic.FindPrimaryServer(Map), this);
            if (isPrimary && !thermalShutdown)
            {
                SMCraftServerLogic.CountMapCraftTerminals(Map, out cachedOnlineTerminals, out cachedActiveTerminals);
                cachedPowerWatts = SMCraftServerLogic.ComputePowerWatts(ServerLevel, cachedOnlineTerminals, cachedActiveTerminals);
                cachedHeatPerSec = SMCraftServerLogic.ComputeHeatPerSecond(ServerLevel, cachedActiveTerminals);
            }
            else
            {
                cachedOnlineTerminals = 0;
                cachedActiveTerminals = 0;
                cachedPowerWatts = SMCraftServerLogic.GetBasePowerWatts(ServerLevel) * 0.25f;
                cachedHeatPerSec = thermalShutdown ? 0f : 1.5f;
            }

            if (powerComp != null) powerComp.PowerOutput = -cachedPowerWatts;
            if (elapsedTicks > 0 && cachedHeatPerSec > 0f)
            {
                GenTemperature.PushHeat(Position, Map, cachedHeatPerSec * (elapsedTicks / 60f));
            }
        }

        public override void DrawExtraSelectionOverlays()
        {
            base.DrawExtraSelectionOverlays();
            if (!Spawned || Map == null || Map.Disposed || !IsProvidingCompute) return;
            if (!ReferenceEquals(SMCraftServerLogic.FindPrimaryServer(Map), this)) return;
            ThingDef termDef = DefDatabase<ThingDef>.GetNamedSilentFail("SM_CraftTerminal");
            if (termDef == null) return;
            List<Thing> list = Map.listerThings?.ThingsOfDef(termDef);
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is Building_SMCraftTerminal t && t.Spawned && t.Faction == Faction.OfPlayer && t.IsPowered && t.AutoCraftEnabled)
                {
                    GenDraw.DrawLineBetween(this.TrueCenter(), t.TrueCenter(), t.IsActivelyWorking ? SimpleColor.Cyan : SimpleColor.White);
                }
            }
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos()) yield return g;
            if (Faction != Faction.OfPlayer) yield break;

            yield return new Command_Action
            {
                defaultLabel = "SM_CraftServerRenameLabel".Translate(),
                defaultDesc = "SM_CraftServerRenameDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("UI/Buttons/Rename", false) ?? BaseContent.BadTex,
                action = () => Find.WindowStack.Add(new Dialog_SMRenameCraftServer(this))
            };

            if (ServerLevel < SMCraftServerLogic.MaxLevel)
            {
                int nextLv = ServerLevel + 1;
                SMServerUpgradeCost cost = SMCraftServerLogic.GetUpgradeCost(nextLv);
                ResearchProjectDef reqRes = !string.IsNullOrEmpty(cost.RequiredResearchDefName)
                    ? DefDatabase<ResearchProjectDef>.GetNamedSilentFail(cost.RequiredResearchDefName)
                    : null;
                bool researchDone = string.IsNullOrEmpty(cost.RequiredResearchDefName) || (reqRes != null && reqRes.IsFinished);
                string costText = "SM_CraftServerCostFmt".Translate(cost.Plasteel, cost.Gold, cost.ComponentSpacer);

                Command_Action upg = new Command_Action
                {
                    defaultLabel = "SM_CraftServerUpgradeLabel".Translate(nextLv),
                    defaultDesc = "SM_CraftServerUpgradeDesc".Translate(
                        nextLv,
                        costText,
                        Mathf.RoundToInt(SMCraftServerLogic.GetMaxSpeedBonus(nextLv) * 100f),
                        SMCraftServerLogic.GetSkillBonus(nextLv, 1f),
                        SMCraftServerLogic.GetMaxQualityForServer(nextLv, 1f).GetLabel().CapitalizeFirst()),
                    icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_CraftServer", false) ?? BaseContent.BadTex,
                    action = () => ConfirmUpgradeFromPool(nextLv, costText)
                };
                if (!researchDone)
                {
                    string resLabel = reqRes != null ? reqRes.LabelCap.ToString() : cost.RequiredResearchDefName;
                    upg.Disable("SM_CraftServerNeedResearch".Translate(resLabel));
                }
                else if (!IsPowered)
                {
                    upg.Disable("SM_InspectOffline".Translate());
                }
                yield return upg;

                if (Prefs.DevMode)
                {
                    yield return new Command_Action
                    {
                        defaultLabel = "DEV: Lv." + nextLv,
                        defaultDesc = "Instant dev upgrade for testing.",
                        action = () =>
                        {
                            serverLevel = SMCraftServerLogic.ClampLevel(nextLv);
                            RefreshLoadAndThermal(0);
                            Messages.Message("SM_CraftServerUpgradedMsg".Translate(DisplayServerName), MessageTypeDefOf.PositiveEvent, false);
                        }
                    };
                }
            }

            if (Map != null) yield return Building_SMTerminal.CreateOpenVaultGizmo(Map, Position);
        }

        private void ConfirmUpgradeFromPool(int nextLv, string costText)
        {
            string confirm = "SM_CraftServerUpgradeConfirm".Translate(DisplayServerName, nextLv, costText);
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(confirm, () => TryExecuteUpgradeFromPool(nextLv)));
        }

        private void TryExecuteUpgradeFromPool(int nextLv)
        {
            // Re-validate exact next level, ownership, power, and research inside the confirmation callback.
            if (Destroyed || !Spawned || Map == null || Map.Disposed || Faction != Faction.OfPlayer) return;
            if (nextLv != ServerLevel + 1 || nextLv > SMCraftServerLogic.MaxLevel) return;
            if (!IsPowered)
            {
                Messages.Message("SM_InspectOffline".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            SMServerUpgradeCost cost = SMCraftServerLogic.GetUpgradeCost(nextLv);
            if (!string.IsNullOrEmpty(cost.RequiredResearchDefName))
            {
                ResearchProjectDef reqRes = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(cost.RequiredResearchDefName);
                if (reqRes == null || !reqRes.IsFinished)
                {
                    Messages.Message("SM_CraftServerNeedResearch".Translate(reqRes != null ? reqRes.LabelCap.ToString() : cost.RequiredResearchDefName),
                        MessageTypeDefOf.RejectInput, false);
                    return;
                }
            }

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null || pool.ActiveUnitCount <= 0 || !pool.AllowsAutoWithdraw)
            {
                Messages.Message("SM_CraftServerUpgradeNoPool".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }

            var reqs = new List<(ThingDef def, int need)>
            {
                (ThingDefOf.Plasteel, cost.Plasteel),
                (ThingDefOf.Gold, cost.Gold),
                (ThingDefOf.ComponentSpacer, cost.ComponentSpacer)
            };

            var planned = new List<(Thing stack, int take)>(12);
            foreach (var (def, need) in reqs)
            {
                if (def == null || need <= 0) continue;
                int left = need;
                List<Thing> stacks = pool.GetStacksOfDef(def);
                if (stacks != null)
                {
                    for (int i = 0; i < stacks.Count && left > 0; i++)
                    {
                        Thing s = stacks[i];
                        if (s == null || s.Destroyed || !pool.IsStackUsable(s, null)) continue;
                        int avail = pool.AvailableToWithdraw(s, null);
                        if (avail <= 0) continue;
                        int take = Math.Min(avail, left);
                        planned.Add((s, take));
                        left -= take;
                    }
                }
                if (left > 0)
                {
                    Messages.Message("SM_CraftServerUpgradeMissing".Translate(def.LabelCap, left), MessageTypeDefOf.RejectInput, false);
                    return;
                }
            }

            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            bool committed = false;
            try
            {
                for (int i = 0; i < planned.Count; i++)
                {
                    int moved = pool.TryWithdrawToContainer(this, planned[i].stack, planned[i].take, temp, out _);
                    if (moved < planned[i].take) throw new InvalidOperationException("Partial withdrawal during server upgrade.");
                }
                // Commit server level BEFORE irreversible ingredient cleanup so a mid-cleanup error never loses materials without upgrading.
                serverLevel = SMCraftServerLogic.ClampLevel(nextLv);
                committed = true;
                try { temp.ClearAndDestroyContents(DestroyMode.Vanish); }
                catch (Exception ex) { Bootstrap.ReportError("CraftServerUpgradeCleanup", ex); }
                RefreshLoadAndThermal(0);
                FleckMaker.ThrowLightningGlow(DrawPos, Map, 1.2f);
                Messages.Message("SM_CraftServerUpgradedMsg".Translate(DisplayServerName), MessageTypeDefOf.PositiveEvent, false);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("CraftServerUpgrade", ex);
                if (!committed) Messages.Message("SM_CraftServerUpgradeNoPool".Translate(), MessageTypeDefOf.RejectInput, false);
            }
            finally
            {
                if (!committed && temp.Count > 0)
                {
                    try
                    {
                        for (int i = temp.Count - 1; i >= 0; i--)
                        {
                            Thing item = temp[i];
                            if (item != null && !item.Destroyed) pool.TryStoreFromOwner(temp, item, item.stackCount);
                        }
                    }
                    catch (Exception ex) { Bootstrap.ReportError("CraftServerUpgradeRollback", ex); }
                    finally
                    {
                        if (temp.Count > 0) pool.RescueAllFromTempOwner(temp, Position);
                    }
                }
            }
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!string.IsNullOrEmpty(baseStr)) sb.AppendLine(baseStr);

            bool isPrimary = IsPowered && Map != null && !Map.Disposed && ReferenceEquals(SMCraftServerLogic.FindPrimaryServer(Map), this);
            float effectiveTf = isPrimary ? cachedThermalFactor : 0f;
            float roomTemp = Map != null && !Map.Disposed ? Position.GetTemperature(Map) : 21f;
            int speedPct = isPrimary ? Mathf.RoundToInt(SMCraftServerLogic.GetSpeedBonus(ServerLevel, effectiveTf) * 100f) : 0;
            int skillAdd = isPrimary ? SMCraftServerLogic.GetSkillBonus(ServerLevel, effectiveTf) : 0;
            float leg = 0f, mw = 0f;
            if (isPrimary) SMCraftServerLogic.GetQualityWeights(ServerLevel, effectiveTf, out leg, out mw, out _, out _);

            string roleStr = !IsPowered
                ? "SM_InspectOffline".Translate().ToString()
                : (isPrimary ? "SM_CraftServerRolePrimary" : "SM_CraftServerRoleStandby").Translate().ToString();
            sb.AppendLine("SM_CraftServerInspectHead".Translate(
                DisplayServerName,
                roleStr,
                cachedActiveTerminals,
                cachedOnlineTerminals));
            sb.AppendLine("SM_CraftServerInspectBonus".Translate(
                speedPct,
                skillAdd,
                Mathf.RoundToInt(mw * 100f),
                (leg * 100f).ToString("0.#")));
            if (thermalShutdown)
            {
                sb.Append("SM_CraftServerInspectOverheat".Translate(roomTemp.ToString("0.0")));
            }
            else if (cachedThermalFactor < 0.99f)
            {
                sb.Append("SM_CraftServerInspectThrottle".Translate(
                    roomTemp.ToString("0.0"),
                    Mathf.RoundToInt(cachedThermalFactor * 100f),
                    cachedHeatPerSec.ToString("0")));
            }
            else
            {
                sb.Append("SM_CraftServerInspectThermalOk".Translate(
                    roomTemp.ToString("0.0"),
                    cachedHeatPerSec.ToString("0")));
            }
            return sb.ToString().TrimEnd();
        }
    }

    internal sealed class Dialog_SMRenameCraftServer : Window
    {
        private readonly Building_SMCraftServer server;
        private string curName;

        public override Vector2 InitialSize => new Vector2(360f, 156f);

        public Dialog_SMRenameCraftServer(Building_SMCraftServer server)
        {
            this.server = server;
            curName = server?.CustomName ?? string.Empty;
            forcePause = true;
            doCloseX = true;
            absorbInputAroundWindow = true;
            closeOnClickedOutside = true;
        }

        public override void OnAcceptKeyPressed()
        {
            Confirm();
            Event.current?.Use();
        }

        private void Confirm()
        {
            if (server != null && !server.Destroyed)
            {
                server.SetCustomName(curName);
                Messages.Message("SM_CraftServerRenamedMsg".Translate(server.DisplayServerName), MessageTypeDefOf.NeutralEvent, false);
            }
            Close();
        }

        public override void DoWindowContents(Rect inRect)
        {
            Text.Font = GameFont.Small;
            Widgets.Label(new Rect(0f, 0f, inRect.width, 26f), "SM_CraftServerRenamePrompt".Translate());
            curName = Widgets.TextField(new Rect(0f, 32f, inRect.width, 32f), curName ?? string.Empty);
            float half = (inRect.width - 8f) * 0.5f;
            if (Widgets.ButtonText(new Rect(0f, 76f, half, 32f), "CancelButton".Translate())) Close();
            if (Widgets.ButtonText(new Rect(half + 8f, 76f, half, 32f), "OK".Translate())) Confirm();
        }
    }
}
