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
        private static readonly Color SweepHighlightColor = new Color(0.24f, 0.92f, 0.85f);

        public override DrawStyleCategoryDef DrawStyleCategory => DrawStyleCategoryDefOf.FilledRectangle;
        public override bool DragDrawMeasurements => true;

        public Designator_SMVoidSweep()
        {
            defaultLabel = "SM_SweepDesignatorLabel".Translate();
            defaultDesc = "SM_SweepDesignatorDesc".Translate();
            icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_VoidSweep", false)
                ?? ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_Hopper", false)
                ?? BaseContent.BadTex;
            soundDragSustain = SoundDefOf.Designate_DragStandard;
            soundDragChanged = SoundDefOf.Designate_DragStandard_Changed;
            useMouseIcon = true;
            soundSucceeded = SoundDefOf.Designate_Haul;
        }

        public override void RenderHighlight(List<IntVec3> dragCells)
        {
            DesignatorUtility.RenderHighlightOverSelectableCells(this, dragCells);
            if (dragCells == null || dragCells.Count == 0) return;
            List<IntVec3> validCells = new List<IntVec3>();
            for (int i = 0; i < dragCells.Count; i++)
            {
                if (CanDesignateCell(dragCells[i]).Accepted) validCells.Add(dragCells[i]);
            }
            if (validCells.Count > 0) GenDraw.DrawFieldEdges(validCells, SweepHighlightColor);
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
            HashSet<int> seenIds = new HashSet<int>();
            foreach (IntVec3 c in cells)
            {
                if (!c.InBounds(Map) || c.Fogged(Map)) continue;
                List<Thing> things = c.GetThingList(Map);
                for (int i = 0; i < things.Count && targets.Count < MaxStacksPerSweep; i++)
                {
                    Thing t = things[i];
                    if (IsSweepable(t, Map, pool) && seenIds.Add(t.thingIDNumber)) targets.Add(t);
                }
                if (targets.Count >= MaxStacksPerSweep) break;
            }

            if (targets.Count == 0)
            {
                Messages.Message("SM_SweepNothingMsg".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }

            // Fail-Closed energy pre-check: require at least 2 Wh stored per stack before vacuuming.
            const int WhPerStack = 2;
            PowerNet net = SMEnergy.Source(pool, 1, WhPerStack);
            if (net == null)
            {
                Messages.Message("SM_SweepErrNoPower".Translate(WhPerStack), MessageTypeDefOf.RejectInput, false);
                return;
            }

            int stacksMoved = 0;
            int itemsMoved = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                Thing t = targets[i];
                if (!IsSweepable(t, Map, pool)) continue;
                if (!SMEnergy.Draw(net, WhPerStack))
                {
                    net = SMEnergy.Source(pool, 1, WhPerStack);
                    if (net == null || !SMEnergy.Draw(net, WhPerStack)) break;
                }
                IntVec3 pos = t.Position;
                int stored = pool.TryStoreSpawned(t);
                if (stored > 0)
                {
                    stacksMoved++;
                    itemsMoved += stored;
                    if (Map != null && stacksMoved <= 12)
                    {
                        FleckMaker.ThrowLightningGlow(pos.ToVector3Shifted(), Map, 0.55f);
                    }
                }
                else
                {
                    SMEnergy.Refund(net, WhPerStack);
                }
            }
            if (stacksMoved > 0)
            {
                lastSweepTick = now;
                Messages.Message("SM_SweepDoneMsg".Translate(stacksMoved, SMFormat.Exact(itemsMoved)), MessageTypeDefOf.PositiveEvent, false);
            }
            else
            {
                Messages.Message("SM_SweepNothingMsg".Translate(), MessageTypeDefOf.RejectInput, false);
            }
        }

        public static void ActivateSweepMode()
        {
            Designator_SMVoidSweep d = new Designator_SMVoidSweep();
            Find.DesignatorManager?.Select(d);
        }

        public static Command_Action CreateQuickSweepGizmo(Map map) => new Command_Action
        {
            defaultLabel = "SM_SweepDesignatorLabel".Translate(),
            defaultDesc = "SM_SweepDesignatorDesc".Translate(),
            icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/SM_VoidSweep", false) ?? BaseContent.BadTex,
            action = ActivateSweepMode
        };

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
