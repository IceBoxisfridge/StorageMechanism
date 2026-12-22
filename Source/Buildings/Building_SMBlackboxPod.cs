using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public static class SMBlackboxLogic
    {
        // Deploy a physical 3,000 HP fireproof/vacuum-proof Blackbox Escape Pod whenever a
        // shipboard unit is destroyed, a unit is destroyed in a vacuum biome, or the last
        // active storage unit on the map is lost while holding items.
        public static bool ShouldDeployBlackbox(bool isShipboardUnit, bool isVacuumBiome, int remainingActiveUnits, int storedStackCount)
        {
            if (storedStackCount <= 0)
            {
                return false;
            }
            return isShipboardUnit || isVacuumBiome || remainingActiveUnits <= 0;
        }
    }

    // High-durability (3,000 HP), fireproof, vacuum-proof crash-landing blackbox escape pod.
    // Holds exact original Thing instances under IThingHolder + 3-arg Scribe_Deep.Look so
    // cortical stacks, weapon mods, and genepacks survive shipboard destruction intact.
    public sealed class Building_SMBlackboxPod : Building, IThingHolder
    {
        private const int CurrentSchemaVersion = 1;
        private const float SearchRadius = 10f;

        private int schemaVersion = CurrentSchemaVersion;
        private ThingOwner<Thing> innerContainer;
        private string sourceUnitLabel;
        private bool relocatingAcrossMaps;

        public ThingOwner<Thing> InnerContainer => innerContainer;
        public int StoredStackCount => innerContainer != null ? innerContainer.Count : 0;

        public long StoredItemCount
        {
            get
            {
                long total = 0L;
                if (innerContainer != null)
                {
                    for (int i = 0; i < innerContainer.Count; i++)
                    {
                        Thing t = innerContainer[i];
                        if (t != null && !t.Destroyed) total += t.stackCount;
                    }
                }
                return total;
            }
        }

        public Building_SMBlackboxPod()
        {
            innerContainer = new ThingOwner<Thing>(this, false, LookMode.Deep) { dontTickContents = true };
        }

        public ThingOwner GetDirectlyHeldThings() => innerContainer;

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
        }

        public override void PreSwapMap()
        {
            relocatingAcrossMaps = true;
            base.PreSwapMap();
        }

        public override void PostSwapMap()
        {
            base.PostSwapMap();
            relocatingAcrossMaps = false;
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            relocatingAcrossMaps = false;
            base.SpawnSetup(map, respawningAfterLoad);
            if (innerContainer != null) innerContainer.dontTickContents = true;
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            Map prevMap = Map;
            IntVec3 prevPos = Position;
            bool preserveForTransfer = relocatingAcrossMaps || Building_SMStorageUnit.IsGeneratingGravship();
            if (!preserveForTransfer && prevMap != null && innerContainer != null && innerContainer.Count > 0)
            {
                // Fail-closed: transfer remaining items into persistent map CryoVault or RecoveryContainer
                // without ever detaching items into limbo or dropping into vacuum.
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(prevMap);
                if (pool?.CryoVault != null)
                {
                    pool.CryoVault.SealFromOwner(innerContainer, out _);
                }
                if (innerContainer.Count > 0 && pool?.RecoveryContainer != null)
                {
                    for (int i = innerContainer.Count - 1; i >= 0; i--)
                    {
                        Thing t = innerContainer[i];
                        if (t != null && !t.Destroyed && t.stackCount > 0)
                        {
                            innerContainer.TryTransferToContainer(t, pool.RecoveryContainer, t.stackCount, false);
                        }
                    }
                }
                if (innerContainer.Count > 0)
                {
                    // Last-resort safe pressurized drop if pool was unavailable.
                    for (int i = innerContainer.Count - 1; i >= 0; i--)
                    {
                        Thing t = innerContainer[i];
                        if (t == null || t.Destroyed || t.stackCount <= 0) continue;
                        if (SMSafeDropResolver.TryResolveDropCell(prevMap, prevPos, t, out IntVec3 safeCell, out _))
                        {
                            innerContainer.TryDrop(t, safeCell, prevMap, ThingPlaceMode.Direct, out _);
                        }
                    }
                }
            }
            base.DeSpawn(mode);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref schemaVersion, "schemaVersion", CurrentSchemaVersion);
            Scribe_Values.Look(ref sourceUnitLabel, "sourceUnitLabel");
            Scribe_Deep.Look(ref innerContainer, "innerContainer", this);
            if (innerContainer == null)
            {
                innerContainer = new ThingOwner<Thing>(this, false, LookMode.Deep);
            }
            innerContainer.dontTickContents = true;
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                schemaVersion = CurrentSchemaVersion;
            }
        }

        public static bool TryDeployFromUnit(Map map, Building_SMStorageUnit unit, IntVec3 origin, out Building_SMBlackboxPod pod)
        {
            if (!SMFeatureGate.Odyssey) { pod = null; return false; }
            pod = null;
            if (map == null || unit?.InnerContainer == null || unit.InnerContainer.Count == 0)
            {
                return false;
            }
            ThingDef podDef = DefDatabase<ThingDef>.GetNamedSilentFail("SM_BlackboxPod");
            if (podDef == null || !TryFindPodSpawnCell(map, origin, out IntVec3 spawnCell))
            {
                return false;
            }

            Building_SMBlackboxPod created = ThingMaker.MakeThing(podDef) as Building_SMBlackboxPod;
            if (created == null)
            {
                return false;
            }
            created.SetFactionDirect(unit.Faction ?? Faction.OfPlayer);
            created.sourceUnitLabel = unit.LabelCap;

            ThingOwner<Thing> src = unit.InnerContainer;
            int moved = 0;
            long items = 0L;
            try
            {
                // Spawn the empty pod first with VanishOrMoveAside so no ground items are wiped,
                // and items never enter an unspawned pod if spawning throws.
                Thing spawned = GenSpawn.Spawn(created, spawnCell, map, WipeMode.VanishOrMoveAside);
                if (spawned == null || !spawned.Spawned)
                {
                    if (!created.Destroyed) created.Destroy(DestroyMode.Vanish);
                    return false;
                }

                for (int i = src.Count - 1; i >= 0; i--)
                {
                    Thing t = src[i];
                    if (t == null || t.Destroyed || t.stackCount <= 0) continue;
                    int xfer = src.TryTransferToContainer(t, created.innerContainer, t.stackCount, false);
                    if (xfer > 0)
                    {
                        moved++;
                        items += xfer;
                    }
                }
                if (moved <= 0)
                {
                    if (created.innerContainer.Count == 0 && !created.Destroyed)
                    {
                        created.Destroy(DestroyMode.Vanish);
                    }
                    return false;
                }

                pod = created;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
                pool?.RecordAudit(SMAuditKind.BlackboxPod, null, (int)Math.Min(int.MaxValue, items), unit.LabelCap);
                Find.LetterStack?.ReceiveLetter(
                    "SM_BlackboxDeployedTitle".Translate(),
                    "SM_BlackboxDeployedBody".Translate(unit.LabelCap, moved, SMFormat.Exact(items)),
                    LetterDefOf.NegativeEvent,
                    pod);
                return true;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("BlackboxDeploy", ex);
                RollbackFailedPod(map, created, src);
                return false;
            }
        }

        private static void RollbackFailedPod(Map map, Building_SMBlackboxPod pod, ThingOwner<Thing> src)
        {
            if (pod == null) return;
            if (pod.innerContainer != null && pod.innerContainer.Count > 0)
            {
                if (src != null)
                {
                    for (int i = pod.innerContainer.Count - 1; i >= 0; i--)
                    {
                        Thing t = pod.innerContainer[i];
                        if (t != null && !t.Destroyed && t.stackCount > 0)
                        {
                            pod.innerContainer.TryTransferToContainer(t, src, t.stackCount, false);
                        }
                    }
                }
                if (pod.innerContainer.Count > 0)
                {
                    MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
                    pool?.CryoVault?.SealFromOwner(pod.innerContainer, out _);
                }
            }
            // Fail-closed: never destroy a pod that still holds un-transferred items.
            if ((pod.innerContainer == null || pod.innerContainer.Count == 0) && !pod.Destroyed)
            {
                pod.Destroy(DestroyMode.Vanish);
            }
        }

        private static bool TryFindPodSpawnCell(Map map, IntVec3 origin, out IntVec3 cell)
        {
            cell = IntVec3.Invalid;
            IntVec3 anchor = origin.IsValid && origin.InBounds(map) ? origin : map.Center;
            IntVec3 vacuumFallback = IntVec3.Invalid;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(anchor, SearchRadius, true))
            {
                if (!c.InBounds(map) || !c.Standable(map) || c.Fogged(map)
                    || c.GetEdifice(map) != null || c.GetFirstBuilding(map) != null)
                {
                    continue;
                }
                if (!SMSafeDropResolver.IsCellInVacuum(map, c))
                {
                    cell = c;
                    return true;
                }
                if (!vacuumFallback.IsValid)
                {
                    vacuumFallback = c;
                }
            }
            if (vacuumFallback.IsValid)
            {
                cell = vacuumFallback;
                return true;
            }
            return false;
        }

        public int RecoverToPoolWithFeedback()
        {
            if (Map == null || innerContainer == null) return 0;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null) return 0;

            int movedStacks = 0;
            long movedItems = 0L;
            for (int i = innerContainer.Count - 1; i >= 0; i--)
            {
                Thing item = innerContainer[i];
                if (item == null || item.Destroyed || item.stackCount <= 0)
                {
                    innerContainer.Remove(item);
                    continue;
                }
                int acceptable = pool.ComputeAcceptableCount(item);
                if (acceptable <= 0) continue;
                int want = Math.Min(item.stackCount, acceptable);
                int stored = pool.TryStoreFromOwner(innerContainer, item, want);
                if (stored > 0)
                {
                    movedStacks++;
                    movedItems += stored;
                }
            }
            pool.MarkDirty();
            Map.resourceCounter?.UpdateResourceCounts();

            int remain = innerContainer.Count;
            if (remain == 0)
            {
                if (movedStacks > 0)
                {
                    pool.RecordAudit(SMAuditKind.BlackboxPod, null, (int)Math.Min(int.MaxValue, movedItems), "recovered all");
                    Messages.Message("SM_BlackboxRecoverAll".Translate(movedStacks, SMFormat.Exact(movedItems)), MessageTypeDefOf.PositiveEvent, false);
                }
                if (Spawned && !Destroyed) Destroy(DestroyMode.Vanish);
            }
            else if (movedStacks == 0)
            {
                Messages.Message("SM_BlackboxRecoverFull".Translate(remain), this, MessageTypeDefOf.RejectInput, false);
            }
            else
            {
                pool.RecordAudit(SMAuditKind.BlackboxPod, null, (int)Math.Min(int.MaxValue, movedItems), "recovered partial");
                Messages.Message("SM_BlackboxRecoverPartial".Translate(movedStacks, SMFormat.Exact(movedItems), remain), this, MessageTypeDefOf.PositiveEvent, false);
            }
            return movedStacks;
        }

        public int SafeUnloadWithFeedback()
        {
            if (Map == null || innerContainer == null) return 0;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            int droppedStacks = 0;
            long droppedItems = 0L;
            string lastFailKey = null;

            for (int i = innerContainer.Count - 1; i >= 0; i--)
            {
                Thing item = innerContainer[i];
                if (item == null || item.Destroyed || item.stackCount <= 0)
                {
                    innerContainer.Remove(item);
                    continue;
                }
                if (!SMSafeDropResolver.TryResolveDropCell(Map, Position, item, out IntVec3 safeCell, out string failKey))
                {
                    lastFailKey = failKey;
                    break;
                }
                int prevCount = item.stackCount;
                if (innerContainer.TryDrop(item, safeCell, Map, ThingPlaceMode.Direct, out Thing dropped) && dropped != null)
                {
                    int actualMoved = (item.Destroyed || !innerContainer.Contains(item))
                        ? prevCount
                        : Math.Max(0, prevCount - item.stackCount);
                    pool?.GrantReabsorbLease(dropped);
                    droppedStacks++;
                    droppedItems += actualMoved > 0 ? actualMoved : dropped.stackCount;
                }
            }
            if (innerContainer.Count == 0 && Spawned && !Destroyed)
            {
                if (droppedStacks > 0)
                {
                    Messages.Message("SM_BlackboxUnloadDone".Translate(droppedStacks, SMFormat.Exact(droppedItems)), MessageTypeDefOf.PositiveEvent, false);
                }
                Destroy(DestroyMode.Vanish);
            }
            else if (droppedStacks == 0)
            {
                string reason = !string.IsNullOrEmpty(lastFailKey) ? lastFailKey.Translate().ToString() : "SM_DumpErrNoSafeCell".Translate().ToString();
                Messages.Message(reason, this, MessageTypeDefOf.RejectInput, false);
            }
            else
            {
                Messages.Message("SM_BlackboxUnloadDone".Translate(droppedStacks, SMFormat.Exact(droppedItems)), this, MessageTypeDefOf.PositiveEvent, false);
            }
            return droppedStacks;
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos()) yield return g;
            if (Faction != Faction.OfPlayer) yield break;

            yield return new Command_Action
            {
                defaultLabel = "SM_BlackboxRecoverLabel".Translate(StoredStackCount),
                defaultDesc = "SM_BlackboxRecoverDesc".Translate(StoredStackCount, SMFormat.Exact(StoredItemCount)),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_BlackboxPod", false) ?? BaseContent.BadTex,
                action = delegate { RecoverToPoolWithFeedback(); }
            };
            yield return new Command_Action
            {
                defaultLabel = "SM_BlackboxUnloadLabel".Translate(),
                defaultDesc = "SM_BlackboxUnloadDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/VaultInventory", false) ?? BaseContent.BadTex,
                action = delegate { SafeUnloadWithFeedback(); }
            };
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!string.IsNullOrEmpty(baseStr)) sb.AppendLine(baseStr);
            if (!string.IsNullOrEmpty(sourceUnitLabel))
            {
                sb.AppendLine("SM_BlackboxInspectOrigin".Translate(sourceUnitLabel));
            }
            sb.Append("SM_BlackboxInspectContents".Translate(StoredStackCount, SMFormat.Exact(StoredItemCount)));
            return sb.ToString().TrimEnd();
        }
    }
}
