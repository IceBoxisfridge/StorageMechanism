using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed class CompProperties_SMUpgradeable : CompProperties
    {
        public ThingDef targetDef;
        public float upgradeWork = 0f;
        public List<ThingDefCountClass> costList;

        public CompProperties_SMUpgradeable()
        {
            compClass = typeof(CompSMUpgradeInProgress);
        }
    }

    // In-place, non-disruptive upgrade: materials are delivered into the unit, work is performed
    // on the existing building, then the building is atomically swapped for its target def while
    // every stored item keeps its original Thing identity (no DTO rebuild, no duplication).
    [StaticConstructorOnStartup]
    public sealed partial class CompSMUpgradeInProgress : ThingComp, IThingHolder
    {
        private const int CurrentSchemaVersion = 1;

        private static Material buildingFillMat;
        private static Material waitingFillMat;
        private static Material barUnfilledMat;
        private static readonly Color BuildingBarColor = new Color(0.28f, 0.92f, 0.84f, 0.9f);
        private static readonly Color WaitingBarColor = new Color(0.96f, 0.68f, 0.18f, 0.9f);
        private static readonly Color UnfilledBarColor = new Color(0.1f, 0.1f, 0.1f, 0.65f);

        private int schemaVersion = CurrentSchemaVersion;
        private bool upgrading;
        private ThingDef targetDef;
        private float workDone;
        private ThingOwner<Thing> deliveredMaterials;
        private bool isCompletingUpgrade;
        private List<ThingDefCountClass> cachedCosts;
        private ThingDef cachedCostsForTarget;
        private bool drawFaulted;

        public CompSMUpgradeInProgress()
        {
            deliveredMaterials = new ThingOwner<Thing>(this, false, LookMode.Deep) { dontTickContents = true };
        }

        public ThingOwner GetDirectlyHeldThings() => deliveredMaterials;
        public void GetChildHolders(List<IThingHolder> outChildren) =>
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());

        public CompProperties_SMUpgradeable Props => (CompProperties_SMUpgradeable)props;
        public bool IsUpgrading => upgrading && targetDef != null;
        public ThingDef EffectiveTargetDef => targetDef ?? (Props != null ? Props.targetDef : null);
        public float WorkDone => workDone;
        public ThingOwner<Thing> DeliveredMaterials => deliveredMaterials;
        public float ProgressFraction => SMUpgradeMath.ComputeProgressFraction(workDone, TotalWorkRequired);

        public float TotalWorkRequired
        {
            get
            {
                ThingDef tgt = EffectiveTargetDef;
                float sourceWork = parent != null && parent.def != null ? parent.def.GetStatValueAbstract(StatDefOf.WorkToBuild) : 0f;
                float targetWork = tgt != null ? tgt.GetStatValueAbstract(StatDefOf.WorkToBuild) : 0f;
                return SMUpgradeMath.ComputeUpgradeWork(sourceWork, targetWork, Props != null ? Props.upgradeWork : 0f);
            }
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref schemaVersion, "smUpgradeSchemaVersion", CurrentSchemaVersion);
            Scribe_Values.Look(ref upgrading, "smUpgrading", false);
            Scribe_Defs.Look(ref targetDef, "smUpgradeTargetDef");
            Scribe_Values.Look(ref workDone, "smUpgradeWorkDone", 0f);
            Scribe_Deep.Look(ref deliveredMaterials, "smUpgradeDelivered", this);
            if (deliveredMaterials == null) deliveredMaterials = new ThingOwner<Thing>(this);
            deliveredMaterials.dontTickContents = true;
            if (Scribe.mode != LoadSaveMode.PostLoadInit) return;
            schemaVersion = CurrentSchemaVersion;
            workDone = SMUpgradeMath.SanitizeWorkDone(workDone);
            if (upgrading && targetDef == null) { upgrading = false; workDone = 0f; }
            cachedCosts = null;
            cachedCostsForTarget = null;
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            if (deliveredMaterials == null) deliveredMaterials = new ThingOwner<Thing>(this, false, LookMode.Deep);
            deliveredMaterials.dontTickContents = true;
            // Orphaned materials from a corrupted or interrupted save must never stay trapped.
            if (!IsUpgrading && deliveredMaterials.Count > 0 && parent != null && parent.Map != null)
                RefundDeliveredMaterials(parent.Map, parent.Position);
        }

        private bool costResolutionFailed;

        public override void PostDeSpawn(Map map, DestroyMode mode)
        {
            base.PostDeSpawn(map, mode);
            if (isCompletingUpgrade) return;
            if (!upgrading && (deliveredMaterials == null || deliveredMaterials.Count == 0)) return;
            // PostDeSpawn runs right after base.DeSpawn (parent.Spawned is false), while Position remains intact.
            IntVec3 origin = parent != null && parent.Position.IsValid ? parent.Position : IntVec3.Invalid;
            RefundDeliveredMaterials(map, origin);
            upgrading = false;
            targetDef = null;
            workDone = 0f;
        }

        public IReadOnlyList<ThingDefCountClass> GetRequiredCosts()
        {
            ThingDef tgt = EffectiveTargetDef;
            if (cachedCosts != null && cachedCostsForTarget == tgt) return cachedCosts;
            costResolutionFailed = false;
            List<ThingDefCountClass> built = new List<ThingDefCountClass>();
            if (Props != null && Props.costList != null && Props.costList.Count > 0)
            {
                for (int i = 0; i < Props.costList.Count; i++)
                {
                    ThingDefCountClass e = Props.costList[i];
                    if (e != null && e.thingDef != null && e.count > 0) built.Add(new ThingDefCountClass(e.thingDef, e.count));
                }
            }
            else if (tgt != null && parent != null && parent.def != null)
            {
                List<SMUpgradeCostEntry> diff = SMUpgradeMath.ComputeDifferentialCosts(
                    ToCostEntries(parent.def.costList), ToCostEntries(tgt.costList));
                for (int i = 0; i < diff.Count; i++)
                {
                    ThingDef def = ResolveCostDef(tgt.costList, diff[i].DefName);
                    if (def != null) built.Add(new ThingDefCountClass(def, diff[i].Count));
                    else
                    {
                        costResolutionFailed = true;
                        Log.ErrorOnce("[StorageMechanism] Unresolved upgrade cost defName '" + diff[i].DefName + "' for " + tgt.defName, (tgt.defName + ":" + diff[i].DefName).GetHashCode());
                    }
                }
            }
            cachedCosts = built;
            cachedCostsForTarget = tgt;
            return cachedCosts;
        }

        public int GetDeliveredCount(ThingDef def)
        {
            if (def == null || deliveredMaterials == null) return 0;
            int total = 0;
            for (int i = 0; i < deliveredMaterials.Count; i++)
            {
                Thing t = deliveredMaterials[i];
                if (t != null && !t.Destroyed && t.def == def) total += t.stackCount;
            }
            return total;
        }

        public int GetMissingCount(ThingDef def)
        {
            if (def == null) return 0;
            int required = 0;
            IReadOnlyList<ThingDefCountClass> costs = GetRequiredCosts();
            if (costs != null)
                for (int i = 0; i < costs.Count; i++)
                    if (costs[i] != null && costs[i].thingDef == def) required += costs[i].count;
            return SMUpgradeMath.ComputeMissingCount(required, GetDeliveredCount(def));
        }

        public bool HasMissingMaterials()
        {
            IReadOnlyList<ThingDefCountClass> costs = GetRequiredCosts();
            if (costResolutionFailed) return true;
            if (costs == null) return false;
            for (int i = 0; i < costs.Count; i++)
                if (costs[i] != null && costs[i].thingDef != null && GetMissingCount(costs[i].thingDef) > 0) return true;
            return false;
        }

        public bool TryGetFirstMissingMaterial(out ThingDef missingDef, out int missingCount)
        {
            missingDef = null;
            missingCount = 0;
            IReadOnlyList<ThingDefCountClass> costs = GetRequiredCosts();
            if (costs == null) return false;
            for (int i = 0; i < costs.Count; i++)
            {
                ThingDefCountClass e = costs[i];
                if (e == null || e.thingDef == null) continue;
                int missing = GetMissingCount(e.thingDef);
                if (missing <= 0) continue;
                missingDef = e.thingDef;
                missingCount = missing;
                return true;
            }
            return false;
        }

        public int ReceiveDeliveredThing(Thing item, ThingOwner sourceOwner = null)
        {
            if (!IsUpgrading || item == null || item.Destroyed || item.stackCount <= 0 || deliveredMaterials == null) return 0;
            int missing = GetMissingCount(item.def);
            if (missing <= 0) return 0;
            int take = Math.Min(missing, item.stackCount);
            if (take <= 0) return 0;

            ThingOwner origin = sourceOwner;
            Thing piece = null;
            try
            {
                if (sourceOwner != null && sourceOwner.Contains(item)) piece = sourceOwner.Take(item, take);
                else if (item.holdingOwner != null)
                {
                    origin = item.holdingOwner;
                    piece = item.holdingOwner.Take(item, take);
                }
                else
                {
                    piece = take >= item.stackCount ? item : item.SplitOff(take);
                    if (piece != null && piece.Spawned) piece.DeSpawn(DestroyMode.Vanish);
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CompSMUpgradeInProgress.ReceiveDeliveredThing(detach)", ex); piece = null; }

            if (piece == null || piece.Destroyed || piece.stackCount <= 0) return 0;
            try
            {
                if (deliveredMaterials.TryAdd(piece, true)) return take;
            }
            catch (Exception ex) { Bootstrap.ReportError("CompSMUpgradeInProgress.ReceiveDeliveredThing(add)", ex); }
            RestoreDetachedPiece(piece, origin);
            return 0;
        }

        public bool IsTargetResearchFinished()
        {
            ThingDef tgt = EffectiveTargetDef;
            if (tgt == null) return false;
            if (DebugSettings.godMode) return true;
            if (tgt.researchPrerequisites == null) return true;
            for (int i = 0; i < tgt.researchPrerequisites.Count; i++)
            {
                ResearchProjectDef project = tgt.researchPrerequisites[i];
                if (project != null && !project.IsFinished) return false;
            }
            return true;
        }

        public bool CanStartUpgrade()
        {
            if (IsUpgrading) return false;
            Building_SMStorageUnit unit = parent as Building_SMStorageUnit;
            if (unit == null || !unit.Spawned || unit.Destroyed || unit.Faction != Faction.OfPlayer) return false;
            if (Props == null || Props.targetDef == null || Props.targetDef.size != unit.def.size) return false;
            return IsTargetResearchFinished();
        }

        public bool StartUpgrade()
        {
            if (!CanStartUpgrade()) return false;
            upgrading = true;
            targetDef = Props.targetDef;
            workDone = 0f;
            cachedCosts = null;
            cachedCostsForTarget = null;
            Messages.Message("SM_UpgradeStarted".Translate(parent.LabelCap, targetDef.LabelCap),
                parent, MessageTypeDefOf.NeutralEvent, false);
            return true;
        }

        public void CancelUpgrade()
        {
            if (!upgrading && (deliveredMaterials == null || deliveredMaterials.Count == 0)) return;
            ThingDef tgt = EffectiveTargetDef;
            string tgtLabel = tgt != null ? tgt.LabelCap.ToString() : string.Empty;
            RefundDeliveredMaterials(parent != null ? parent.Map : null,
                parent != null && parent.Spawned ? parent.Position : IntVec3.Invalid);
            upgrading = false;
            targetDef = null;
            workDone = 0f;
            if (parent != null && parent.Spawned)
                Messages.Message("SM_UpgradeCancelled".Translate(parent.LabelCap, tgtLabel),
                    parent, MessageTypeDefOf.NeutralEvent, false);
        }

        public bool DoUpgradeWork(float workAmount, Pawn worker)
        {
            if (!IsUpgrading || HasMissingMaterials()) return false;
            if (float.IsNaN(workAmount) || float.IsInfinity(workAmount) || workAmount <= 0f) return false;
            workDone = SMUpgradeMath.SanitizeWorkDone(workDone) + workAmount;
            if (workDone >= TotalWorkRequired) return CompleteUpgrade(false);
            return false;
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            if (parent == null || !parent.Spawned || parent.Faction != Faction.OfPlayer) yield break;
            if (Props == null || Props.targetDef == null) yield break;
            if (!IsUpgrading)
            {
                if (!IsTargetResearchFinished()) yield break;
                ThingDef tgt = Props.targetDef;
                yield return new Command_Action
                {
                    defaultLabel = "SM_UpgradeGizmoLabel".Translate(tgt.LabelCap),
                    defaultDesc = "SM_UpgradeGizmoDesc".Translate(tgt.LabelCap, FormatTargetSlots(),
                        BuildCostSummary(false), SMFormat.Exact(Mathf.RoundToInt(TotalWorkRequired))),
                    icon = ResolveIcon(tgt), action = () => StartUpgrade()
                };
                yield break;
            }
            if (HasMissingMaterials())
            {
                yield return new Command_Action
                {
                    defaultLabel = "SM_UpgradePullFromPoolLabel".Translate(),
                    defaultDesc = "SM_UpgradePullFromPoolDesc".Translate(),
                    icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/VaultInventory", false) ?? BaseContent.BadTex,
                    action = () => TryPullMaterialsFromPool()
                };
            }
            yield return new Command_Action
            {
                defaultLabel = "SM_UpgradeCancelLabel".Translate(),
                defaultDesc = "SM_UpgradeCancelDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("UI/Designators/Cancel", false) ?? BaseContent.BadTex,
                action = () => CancelUpgrade()
            };
            if (Prefs.DevMode)
            {
                yield return new Command_Action
                {
                    defaultLabel = "SM_UpgradeDevInstantLabel".Translate(),
                    defaultDesc = "SM_UpgradeDevInstantDesc".Translate(),
                    icon = ResolveIcon(EffectiveTargetDef), action = () => CompleteUpgrade(true)
                };
            }
        }

        public override string CompInspectStringExtra()
        {
            if (!IsUpgrading) return null;
            ThingDef tgt = EffectiveTargetDef;
            if (tgt == null) return null;
            if (HasMissingMaterials()) return "SM_UpgradeInspectNeedMats".Translate(tgt.LabelCap, BuildCostSummary(true));
            return "SM_UpgradeInspectWorking".Translate(tgt.LabelCap, Mathf.RoundToInt(ProgressFraction * 100f));
        }

        public override void PostDraw()
        {
            base.PostDraw();
            if (drawFaulted || !IsUpgrading || parent == null || !parent.Spawned) return;
            Map map = parent.Map;
            if (map == null || map != Find.CurrentMap || parent.Position.Fogged(map)) return;
            try
            {
                EnsureBarMaterials();
                if (buildingFillMat == null || waitingFillMat == null || barUnfilledMat == null) return;
                bool waiting = HasMissingMaterials();
                bool narrow = parent.def != null && (parent.def.size.x == 1 || parent.def.size.z == 1);
                GenDraw.FillableBarRequest request = new GenDraw.FillableBarRequest
                {
                    center = parent.DrawPos + new Vector3(0f, 0.1f, -0.45f),
                    size = narrow ? new Vector2(0.85f, 0.12f) : new Vector2(1.2f, 0.14f),
                    fillPercent = waiting ? MaterialFillFraction() : ProgressFraction,
                    filledMat = waiting ? waitingFillMat : buildingFillMat, unfilledMat = barUnfilledMat, margin = 0.05f
                };
                GenDraw.DrawFillableBar(request);
            }
            catch (Exception ex)
            {
                drawFaulted = true;
                Bootstrap.ReportError("CompSMUpgradeInProgress.PostDraw", ex);
            }
        }
    }
}
