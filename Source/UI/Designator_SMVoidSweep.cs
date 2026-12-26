using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // Battlefield / area drag-box sweep designator: vacuums loose, unforbidden, unreserved,
    // unleased, intake-allowed items in the dragged area directly into the D0 Void Pool.
    public sealed class Designator_SMVoidSweep : Designator
    {
        private const int MaxStacksPerSweep = 48;
        private const int SweepCooldownTicks = 300;
        private static int lastSweepTick = -10000;

        public override DrawStyleCategoryDef DrawStyleCategory => DrawStyleCategoryDefOf.FilledRectangle;
        public override bool DragDrawMeasurements => true;

        public Designator_SMVoidSweep()
        {
            defaultLabel = "SM_SweepDesignatorLabel".Translate();
            defaultDesc = "SM_SweepDesignatorDesc".Translate();
            icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_Hopper", false) ?? BaseContent.BadTex;
            soundDragSustain = SoundDefOf.Designate_DragStandard;
            soundDragChanged = SoundDefOf.Designate_DragStandard_Changed;
            useMouseIcon = true;
            soundSucceeded = SoundDefOf.Designate_Haul;
        }

        public override AcceptanceReport CanDesignateCell(IntVec3 loc)
        {
            if (Map == null || !loc.InBounds(Map) || loc.Fogged(Map)) return false;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null || !pool.HasActiveCore || !pool.AllowsHopperContactAbsorb) return false;
            List<Thing> things = loc.GetThingList(Map);
            for (int i = 0; i < things.Count; i++)
            {
                if (IsSweepable(things[i], Map, pool)) return true;
            }
            return false;
        }

        public override void DesignateSingleCell(IntVec3 c) => DesignateMultiCell(new[] { c });

        public override void DesignateMultiCell(IEnumerable<IntVec3> cells)
        {
            if (Map == null || cells == null) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(Map);
            if (pool == null || !pool.HasActiveCore || !pool.AllowsHopperContactAbsorb)
            {
                Messages.Message("SM_SweepErrOffline".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (now - lastSweepTick < SweepCooldownTicks && now >= lastSweepTick)
            {
                int waitSec = Math.Max(1, (SweepCooldownTicks - (now - lastSweepTick) + 59) / 60);
                Messages.Message("SM_SweepCooldownMsg".Translate(waitSec), MessageTypeDefOf.RejectInput, false);
                return;
            }

            List<Thing> targets = new List<Thing>(32);
            foreach (IntVec3 c in cells)
            {
                if (!c.InBounds(Map) || c.Fogged(Map)) continue;
                List<Thing> things = c.GetThingList(Map);
                for (int i = 0; i < things.Count && targets.Count < MaxStacksPerSweep; i++)
                {
                    if (IsSweepable(things[i], Map, pool)) targets.Add(things[i]);
                }
                if (targets.Count >= MaxStacksPerSweep) break;
            }

            int stacksMoved = 0;
            int itemsMoved = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                int stored = pool.TryStoreSpawned(targets[i]);
                if (stored > 0)
                {
                    stacksMoved++;
                    itemsMoved += stored;
                }
            }
            if (stacksMoved > 0)
            {
                lastSweepTick = now;
                PowerNet net = SMEnergy.Source(pool, 1, stacksMoved * 2);
                if (net != null) SMEnergy.Draw(net, stacksMoved * 2);
                Messages.Message("SM_SweepDoneMsg".Translate(stacksMoved, SMFormat.Exact(itemsMoved)), MessageTypeDefOf.PositiveEvent, false);
            }
            else
            {
                Messages.Message("SM_SweepNothingMsg".Translate(), MessageTypeDefOf.RejectInput, false);
            }
        }

        internal static bool IsSweepable(Thing t, Map map, MapComponent_StoragePool pool)
        {
            if (t == null || t.Destroyed || !t.Spawned || t.stackCount <= 0) return false;
            if (t.def == null || t.def.category != ThingCategory.Item || t is Pawn || t is Corpse) return false;
            if (t.IsForbidden(Faction.OfPlayer) || t.IsBurning() || t.IsInAnyStorage()) return false;
            if (!pool.AllowsIntake(t) || pool.IsProtectedFromReabsorb(t)) return false;
            if (map.reservationManager != null && map.reservationManager.IsReservedByAnyoneOf(t, Faction.OfPlayer)) return false;
            if (map.physicalInteractionReservationManager != null && map.physicalInteractionReservationManager.IsReserved(t)) return false;
            return pool.CanAcceptAnyOf(t);
        }
    }
}
