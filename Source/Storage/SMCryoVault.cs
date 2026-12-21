using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed class SMCryoVault : IThingHolder, IExposable
    {
        private IThingHolder parentHolder;
        private ThingOwner<Thing> cryoContainer;
        private int sealedUnitCount;

        public SMCryoVault() : this(null) { }

        public SMCryoVault(IThingHolder parent)
        {
            parentHolder = parent;
            cryoContainer = new ThingOwner<Thing>(this, false, LookMode.Deep) { dontTickContents = true };
        }

        public void SetParentHolder(IThingHolder parent) { parentHolder = parent; }
        public IThingHolder ParentHolder => parentHolder;
        public ThingOwner GetDirectlyHeldThings() => cryoContainer;

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
        }

        public ThingOwner<Thing> InnerContainer => cryoContainer;
        public int FrozenStackCount => cryoContainer != null ? cryoContainer.Count : 0;

        public long FrozenItemCount
        {
            get
            {
                long total = 0;
                if (cryoContainer != null)
                {
                    for (int i = 0; i < cryoContainer.Count; i++)
                    {
                        Thing t = cryoContainer[i];
                        if (t != null && !t.Destroyed) total += t.stackCount;
                    }
                }
                return total;
            }
        }

        public int SealedUnitCount => sealedUnitCount;
        public bool HasFrozenItems => FrozenStackCount > 0;

        public int SealFromOwner(ThingOwner<Thing> source, out long itemCount)
        {
            itemCount = 0;
            if (source == null || cryoContainer == null) return 0;
            int moved = 0;
            for (int i = source.Count - 1; i >= 0; i--)
            {
                Thing item = source[i];
                if (item == null || item.Destroyed || item.stackCount <= 0) continue;
                int transferred = source.TryTransferToContainer(item, cryoContainer, item.stackCount, false);
                if (transferred > 0)
                {
                    moved++;
                    itemCount += transferred;
                }
            }
            if (moved > 0) sealedUnitCount++;
            return moved;
        }

        public int ThawAllToPool(MapComponent_StoragePool pool, out long thawedItems, out int remainingStacks)
        {
            thawedItems = 0;
            int moved = 0;
            if (pool != null && cryoContainer != null)
            {
                for (int i = cryoContainer.Count - 1; i >= 0; i--)
                {
                    Thing item = cryoContainer[i];
                    if (item == null || item.Destroyed || item.stackCount <= 0) continue;
                    // Only withdraw what the active pool can actually accept so un-thawed items stay frozen in cryoContainer.
                    int acceptable = pool.ComputeAcceptableCount(item);
                    if (acceptable <= 0) continue;
                    int want = Math.Min(item.stackCount, acceptable);
                    int stored = pool.TryStoreFromOwner(cryoContainer, item, want);
                    if (stored > 0)
                    {
                        moved++;
                        thawedItems += stored;
                    }
                }
            }
            remainingStacks = cryoContainer != null ? cryoContainer.Count : 0;
            if (remainingStacks == 0) sealedUnitCount = 0;
            return moved;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref sealedUnitCount, "sealedUnitCount", 0);
            // 3-arg Scribe_Deep.Look is required for ThingOwner<Thing> on .NET 10.
            Scribe_Deep.Look(ref cryoContainer, "cryoContainer", this);
            if (cryoContainer == null)
            {
                cryoContainer = new ThingOwner<Thing>(this, false, LookMode.Deep) { dontTickContents = true };
            }
            else
            {
                cryoContainer.dontTickContents = true;
            }
        }

        public static Command_Action CreateThawGizmo(Map map)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            int stacks = pool?.CryoVault != null ? pool.CryoVault.FrozenStackCount : 0;
            long items = pool?.CryoVault != null ? pool.CryoVault.FrozenItemCount : 0L;
            return new Command_Action
            {
                defaultLabel = "SM_CryoThawGizmoLabel".Translate(stacks),
                defaultDesc = "SM_CryoThawGizmoDesc".Translate(stacks, SMFormat.Exact(items)),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/VaultInventory", false) ?? BaseContent.BadTex,
                action = delegate { pool?.ThawCryoVaultWithFeedback(); }
            };
        }
    }
}
