using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public static class SMCraftTerminalLogic
    {
        public const float StandbyPowerWatts = 80f;
        public const float ActivePowerWatts = 650f;
        public const float ActiveHeatPerSecond = 8f;
        public const int IdleScanIntervalTicks = 60;
        public const int WorkStepTicks = 10;

        public static int GetEffectiveSkill(int techTier)
        {
            if (techTier >= 6) return 16;
            if (techTier == 5) return 14;
            if (techTier == 4) return 12;
            return 10;
        }

        public static float GetWorkSpeedFactor(int techTier)
        {
            if (techTier >= 6) return 1.20f;
            if (techTier == 5) return 1.05f;
            if (techTier == 4) return 0.90f;
            return 0.75f;
        }

        public static int ClampBillEffectiveSkill(int rawSkill) => Mathf.Clamp(rawSkill, 0, 20);

        public static void GetBaseQualityChances(int effectiveSkill, out float excellentChance, out float goodChance)
        {
            if (effectiveSkill >= 16) { excellentChance = 0.45f; goodChance = 0.45f; }
            else if (effectiveSkill >= 14) { excellentChance = 0.30f; goodChance = 0.50f; }
            else if (effectiveSkill >= 12) { excellentChance = 0.20f; goodChance = 0.45f; }
            else { excellentChance = 0.10f; goodChance = 0.35f; }
        }

        // Capped strictly at Excellent so human master crafters and inspirations stay irreplaceable.
        public static QualityCategory RollQuality(int effectiveSkill, float roll01)
        {
            float r = Mathf.Clamp01(roll01);
            GetBaseQualityChances(effectiveSkill, out float excellentChance, out float goodChance);
            if (r < excellentChance) return QualityCategory.Excellent;
            if (r < excellentChance + goodChance) return QualityCategory.Good;
            return QualityCategory.Normal;
        }

        // Applies float tolerance matching completion check so 7.0000004768 never rounds up to 8.
        public static int ComputeMixedTakeCount(float remainingValue, float valPerUnit, int available)
        {
            if (remainingValue <= 0.0001f || valPerUnit <= 0f || available <= 0) return 0;
            int want = Mathf.CeilToInt(Mathf.Max(0f, remainingValue - 0.0001f) / valPerUnit);
            return Math.Min(available, Math.Max(1, want));
        }

        public static bool IsIngredientDefAllowed(bool slotAllows, bool isFixedIngredient, bool billAllows, bool fixedFilterAllows)
        {
            if (!slotAllows) return false;
            if (isFixedIngredient) return true;
            return billAllows && fixedFilterAllows;
        }

        public static bool IsRecipeSupported(RecipeDef recipe, int effectiveSkill, out string rejectReasonKey)
        {
            rejectReasonKey = null;
            if (recipe == null || recipe.IsSurgery)
            {
                rejectReasonKey = "SM_CraftSkipUnsupported";
                return false;
            }
            if (recipe.products == null || recipe.products.Count == 0 ||
                (recipe.specialProducts != null && recipe.specialProducts.Count > 0))
            {
                rejectReasonKey = "SM_CraftSkipUnsupported";
                return false;
            }
            if (recipe.workerClass != null && recipe.workerClass != typeof(RecipeWorker) &&
                !Compat_MinesAndRimefeller.IsAllowedExtraRecipeWorker(recipe.workerClass))
            {
                rejectReasonKey = "SM_CraftSkipUnsupported";
                return false;
            }
            for (int i = 0; i < recipe.products.Count; i++)
            {
                ThingDef prodDef = recipe.products[i]?.thingDef;
                if (prodDef == null || (prodDef.category != ThingCategory.Item && !prodDef.Minifiable))
                {
                    rejectReasonKey = "SM_CraftSkipUnsupported";
                    return false;
                }
            }
            if (recipe.skillRequirements != null)
            {
                for (int i = 0; i < recipe.skillRequirements.Count; i++)
                {
                    SkillRequirement req = recipe.skillRequirements[i];
                    if (req != null && req.minLevel > effectiveSkill)
                    {
                        rejectReasonKey = "SM_CraftSkipSkill";
                        return false;
                    }
                }
            }
            return true;
        }

        public static bool IsQualityRangeReachable(QualityRange range, QualityCategory maxProducible)
            => range.min <= maxProducible && range.max >= QualityCategory.Normal;

        public static bool IsPrimaryTerminalForBench(Map map, Building_WorkTable bench, Building_SMCraftTerminal self)
        {
            if (map == null || bench == null || self == null) return false;
            if (bench.def.hasInteractionCell) return bench.InteractionCell == self.Position;
            Building_SMCraftTerminal best = null;
            CellRect edge = bench.OccupiedRect().ExpandedBy(1);
            foreach (IntVec3 c in edge.EdgeCells)
            {
                if (!c.InBounds(map)) continue;
                List<Thing> things = c.GetThingList(map);
                for (int i = 0; i < things.Count; i++)
                {
                    if (things[i] is Building_SMCraftTerminal t && t.Spawned && t.IsPowered && t.AutoCraftEnabled &&
                        ReferenceEquals(FindLinkedWorkbench(map, t.Position), bench) &&
                        (best == null || t.thingIDNumber < best.thingIDNumber))
                        best = t;
                }
            }
            return ReferenceEquals(best, self);
        }

        public static bool IsBillSupported(Bill_Production bill, int effectiveSkill, QualityCategory maxProducibleQuality, out string rejectReasonKey, Building_WorkTable bench = null)
        {
            rejectReasonKey = null;
            if (bill == null || bill.deleted || bill.suspended)
            {
                rejectReasonKey = "SM_CraftSkipUnsupported";
                return false;
            }
            // Respect vanilla pawn/slave/mech/mechanitor restrictions and allowed skill range.
            if (bill.PawnRestriction != null || bill.SlavesOnly || bill.MechsOnly || (bill.recipe != null && bill.recipe.mechanitorOnlyRecipe))
            {
                rejectReasonKey = "SM_CraftSkipUnsupported";
                return false;
            }
            int billSkill = ClampBillEffectiveSkill(effectiveSkill);
            if (bill.recipe?.workSkill != null &&
                (billSkill < bill.allowedSkillRange.min || billSkill > bill.allowedSkillRange.max))
            {
                rejectReasonKey = "SM_CraftSkipSkill";
                return false;
            }
            // Skip specific-stockpile TargetCount or delivery bills so colonists handle targeted stockpile quotas.
            if (bill.GetIncludeSlotGroup() != null || bill.GetStoreMode() == BillStoreModeDefOf.SpecificStockpile)
            {
                rejectReasonKey = "SM_CraftSkipUnsupported";
                return false;
            }
            // Never race with an in-progress or awaiting-pickup autonomous bill on Building_WorkTableAutonomous.
            if (bench is Building_WorkTableAutonomous autoBench && autoBench.ActiveBill != null)
            {
                rejectReasonKey = "SM_CraftSkipUnsupported";
                return false;
            }
            if (bill is Bill_Autonomous autoBill && autoBill.State != FormingState.Gathering)
            {
                rejectReasonKey = "SM_CraftSkipUnsupported";
                return false;
            }
            // Skip bills already bound to a colonist's in-progress unfinished thing.
            if (bill is Bill_ProductionWithUft uft && uft.BoundUft != null)
            {
                rejectReasonKey = "SM_CraftSkipUnsupported";
                return false;
            }
            if (!IsRecipeSupported(bill.recipe, effectiveSkill, out rejectReasonKey)) return false;
            if (bench != null && Compat_MinesAndRimefeller.IsAllowedExtraRecipeWorker(bill.recipe.workerClass) &&
                bill.recipe.Worker != null && !bill.recipe.Worker.AvailableOnNow(bench))
            {
                rejectReasonKey = "SM_CraftSkipUnsupported";
                return false;
            }

            // For TargetCount bills on quality items, ensure the bill's target quality range is reachable
            // so the terminal never wastes materials endlessly trying to reach an unattainable tier.
            if (bill.repeatMode == BillRepeatModeDefOf.TargetCount && bill.recipe.products != null)
            {
                for (int i = 0; i < bill.recipe.products.Count; i++)
                {
                    ThingDef pd = bill.recipe.products[i]?.thingDef;
                    if (pd != null && pd.HasComp(typeof(CompQuality)) && !IsQualityRangeReachable(bill.qualityRange, maxProducibleQuality))
                    {
                        rejectReasonKey = "SM_CraftSkipUnsupported";
                        return false;
                    }
                }
            }
            return true;
        }

        private static bool IsVerifiedAutonomousBench(ThingDef def)
        {
            if (def == null) return false;
            if (def.defName == "DMS_AutoConstructorSmall" || def.defName == "DMS_AutoConstructorLarge") return true;
            return def.thingClass != null && string.Equals(def.thingClass.FullName, "DMS.Building_AutoConstructor", StringComparison.Ordinal);
        }

        public static bool IsSupportedWorkTable(Building_WorkTable bench)
        {
            if (bench == null || bench.def == null) return false;
            if (bench is Building_MechGestator || bench.def.IsMechGestator) return false;
            if (bench is Building_WorkTableAutonomous) return IsVerifiedAutonomousBench(bench.def);
            return true;
        }

        public static bool IsSupportedWorkTableDef(ThingDef entityDef)
        {
            if (entityDef?.thingClass == null) return false;
            if (!typeof(Building_WorkTable).IsAssignableFrom(entityDef.thingClass)) return false;
            if (typeof(Building_MechGestator).IsAssignableFrom(entityDef.thingClass) || entityDef.IsMechGestator) return false;
            if (typeof(Building_WorkTableAutonomous).IsAssignableFrom(entityDef.thingClass)) return IsVerifiedAutonomousBench(entityDef);
            return true;
        }

        public static Building_WorkTable FindLinkedWorkbench(Map map, IntVec3 terminalPos)
        {
            if (map == null || !terminalPos.InBounds(map)) return null;
            for (int i = 0; i < 4; i++)
            {
                IntVec3 c = terminalPos + GenAdj.CardinalDirections[i];
                if (!c.InBounds(map)) continue;
                List<Thing> things = c.GetThingList(map);
                for (int j = 0; j < things.Count; j++)
                {
                    if (things[j] is Building_WorkTable bench &&
                        IsSupportedWorkTable(bench) &&
                        bench.Spawned &&
                        bench.Faction == Faction.OfPlayer &&
                        (bench.def.hasInteractionCell ? bench.InteractionCell == terminalPos : true))
                    {
                        return bench;
                    }
                }
            }
            return null;
        }

        public static Thing FindLinkableWorkbenchOrBlueprint(Map map, IntVec3 terminalPos)
        {
            Building_WorkTable live = FindLinkedWorkbench(map, terminalPos);
            if (live != null) return live;
            if (map == null || !terminalPos.InBounds(map)) return null;
            for (int i = 0; i < 4; i++)
            {
                IntVec3 c = terminalPos + GenAdj.CardinalDirections[i];
                if (!c.InBounds(map)) continue;
                List<Thing> things = c.GetThingList(map);
                for (int j = 0; j < things.Count; j++)
                {
                    Thing t = things[j];
                    if (t == null || t.Faction != Faction.OfPlayer) continue;
                    ThingDef entityDef = t.def?.entityDefToBuild as ThingDef;
                    if (!IsSupportedWorkTableDef(entityDef)) continue;
                    if (!entityDef.hasInteractionCell) return t;
                    IntVec3 spot = ThingUtility.InteractionCellWhenAt(entityDef, t.Position, t.Rotation, map);
                    if (spot == terminalPos) return t;
                }
            }
            return null;
        }

        public static bool HasActiveAutoCrafterOnBench(Building_WorkTable bench)
        {
            if (bench == null || !bench.Spawned || bench.Map == null) return false;
            if (bench.def.hasInteractionCell)
            {
                IntVec3 spot = bench.InteractionCell;
                if (!spot.InBounds(bench.Map)) return false;
                List<Thing> things = spot.GetThingList(bench.Map);
                for (int i = 0; i < things.Count; i++)
                {
                    if (things[i] is Building_SMCraftTerminal crafter && crafter.Spawned && crafter.IsClaimingSpecificBench(bench))
                        return true;
                }
                return false;
            }
            CellRect edge = bench.OccupiedRect().ExpandedBy(1);
            foreach (IntVec3 c in edge.EdgeCells)
            {
                if (!c.InBounds(bench.Map)) continue;
                List<Thing> things = c.GetThingList(bench.Map);
                for (int i = 0; i < things.Count; i++)
                {
                    if (things[i] is Building_SMCraftTerminal crafter && crafter.Spawned && crafter.IsClaimingSpecificBench(bench))
                        return true;
                }
            }
            return false;
        }

        public static Rot4 PreferredFacingToward(IntVec3 terminalPos, IntVec3 benchPos)
        {
            int dx = benchPos.x - terminalPos.x;
            int dz = benchPos.z - terminalPos.z;
            if (Math.Abs(dx) >= Math.Abs(dz))
                return dx >= 0 ? Rot4.East : Rot4.West;
            return dz >= 0 ? Rot4.North : Rot4.South;
        }
    }

    public sealed class PlaceWorker_SMCraftTerminal : PlaceWorker
    {
        private static readonly Color LinkColor = new Color(0.28f, 0.92f, 0.84f);

        public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map, Thing thingToIgnore = null, Thing thing = null)
        {
            if (map == null || !loc.InBounds(map)) return false;
            Thing bench = SMCraftTerminalLogic.FindLinkableWorkbenchOrBlueprint(map, loc)
                ?? Compat_MinesAndRimefeller.FindLinkableRimefellerMachineOrBlueprint(map, loc);
            if (bench == null)
                return "SM_CraftPlaceNeedBenchSpot".Translate();
            return true;
        }

        public override void DrawGhost(ThingDef def, IntVec3 center, Rot4 rot, Color ghostCol, Thing thing = null)
        {
            Map map = Find.CurrentMap;
            if (map == null) return;
            Thing bench = SMCraftTerminalLogic.FindLinkableWorkbenchOrBlueprint(map, center)
                ?? Compat_MinesAndRimefeller.FindLinkableRimefellerMachineOrBlueprint(map, center);
            if (bench != null)
            {
                GenDraw.DrawLineBetween(GenThing.TrueCenter(center, rot, def.size, def.Altitude), bench.TrueCenter(), SimpleColor.Cyan);
                GenDraw.DrawFieldEdges(new List<IntVec3> { center }, LinkColor);
            }
        }
    }

    // Colonists yield automatic DoBill jobs ONLY when a linked Auto-Fabrication Terminal is
    // actively working on or ready to run a supported bill on this exact workbench.
    [HarmonyPatch(typeof(WorkGiver_DoBill), nameof(WorkGiver_DoBill.JobOnThing))]
    internal static class Patch_DoBillSkipAutoCraftedBench
    {
        internal static bool Prefix(Thing thing, bool forced, ref Job __result)
        {
            if (forced) return true;
            if (thing is Building_WorkTable bench &&
                !(bench is Building_WorkTableAutonomous ab && ab.ActiveBill != null) &&
                SMCraftTerminalLogic.HasActiveAutoCrafterOnBench(bench))
            {
                __result = null;
                return false;
            }
            return true;
        }

        private static bool PrefixAutonomous(Thing __1, bool __2, ref Job __result)
            => Prefix(__1, __2, ref __result);

        // Soft optional compat: let colonists also yield Fortified.WorkGiver_DoAutonomousBill (e.g. DMS AutoConstructor).
        internal static void TryPatchAutonomousWorkGivers(Harmony harmony)
        {
            if (harmony == null) return;
            try
            {
                Type wgType = AccessTools.TypeByName("Fortified.WorkGiver_DoAutonomousBill");
                if (wgType == null) return;
                var m = AccessTools.DeclaredMethod(wgType, "JobOnThing", new[] { typeof(Pawn), typeof(Thing), typeof(bool) });
                if (m == null) return;
                var pre = AccessTools.Method(typeof(Patch_DoBillSkipAutoCraftedBench), nameof(PrefixAutonomous));
                if (pre != null) harmony.Patch(m, prefix: new HarmonyMethod(pre));
            }
            catch (Exception ex) { Bootstrap.ReportError("PatchAutonomousWorkGiver", ex); }
        }
    }
}
