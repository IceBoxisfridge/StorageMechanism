using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Direct vault-to-facility / transporter / portal / opportunistic-weapon patches inspired by
    // Magic Storage (FacilitySupply) and SuperDimensionalStorage (SDS). All paths reuse existing
    // D0-conserving JobDefs (SM_DeliverFacilityNutritionFromPool / SM_TakeApparelAndWear) with zero
    // save schema changes and zero ghost/mirror entities.
    internal static class SMExtraWorkGiverHelper
    {
        internal static bool TryPlanFixedDefDelivery(
            Pawn pawn,
            Thing target,
            ThingDef neededDef,
            int neededCount,
            bool forced,
            out ISMTerminal terminal,
            out Thing stack,
            out int take)
        {
            terminal = null;
            stack = null;
            take = 0;
            if (pawn == null || target == null || neededDef == null || neededCount <= 0 ||
                pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.carryTracker == null ||
                !target.Spawned || target.Destroyed || target.Map != pawn.Map)
            {
                return false;
            }
            if (!forced && target.IsForbidden(pawn)) return false;
            Danger maxDanger = forced || FloatMenuMakerMap.makingFor == pawn ? Danger.Deadly : pawn.NormalMaxDanger();
            if (!pawn.CanReserveAndReach(target, PathEndMode.Touch, maxDanger, 1, -1, null, forced))
            {
                return false;
            }
            int carrySpace = pawn.carryTracker.AvailableStackSpace(neededDef);
            if (carrySpace <= 0) return false;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.AllowsAutoWithdraw) return false;
            if (!pool.TryFindStackOfDef(pawn, neededDef, out terminal, out stack, out int avail, maxDanger))
            {
                return false;
            }
            take = Math.Min(neededCount, Math.Min(carrySpace, avail));
            return take > 0;
        }

        internal static Job MakeDeliveryJob(ISMTerminal terminal, Thing target, Thing stack, int count)
        {
            if (SMJobDefOf.SM_DeliverFacilityNutritionFromPool == null || terminal?.AsBuilding == null ||
                target == null || stack == null || count <= 0)
            {
                return null;
            }
            Job job = JobMaker.MakeJob(SMJobDefOf.SM_DeliverFacilityNutritionFromPool, terminal.AsBuilding, target, stack);
            job.count = count;
            JobFailReason.Clear();
            return job;
        }

        internal static bool CanFillBarrelNow(Building_FermentingBarrel barrel)
        {
            if (barrel == null || barrel.Destroyed || !barrel.Spawned || barrel.Fermented ||
                barrel.SpaceLeftForWort <= 0 || barrel.IsBurning())
            {
                return false;
            }
            CompProperties_TemperatureRuinable tempProps = barrel.def.GetCompProperties<CompProperties_TemperatureRuinable>();
            if (tempProps != null)
            {
                float ambient = barrel.AmbientTemperature;
                if (ambient < tempProps.minSafeTemperature + 2f || ambient > tempProps.maxSafeTemperature - 2f)
                {
                    return false;
                }
            }
            return barrel.Map?.designationManager?.DesignationOn(barrel, DesignationDefOf.Deconstruct) == null;
        }

        internal static bool TryPlanTransferListDelivery(
            Pawn pawn,
            Thing containerThing,
            List<TransferableOneWay> leftToLoad,
            out ISMTerminal terminal,
            out Thing stack,
            out int take)
        {
            terminal = null;
            stack = null;
            take = 0;
            if (pawn == null || containerThing == null || leftToLoad == null || leftToLoad.Count == 0 ||
                pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Map == null || pawn.carryTracker == null ||
                !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation) ||
                !containerThing.Spawned || containerThing.Destroyed || containerThing.Map != pawn.Map ||
                containerThing.IsForbidden(pawn))
            {
                return false;
            }
            Danger maxDanger = pawn.NormalMaxDanger();
            if (!pawn.CanReach(containerThing, PathEndMode.Touch, maxDanger)) return false;

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return false;
            ISMTerminal nearest = pool.FindNearestTerminal(pawn, containerThing.Position, maxDanger);
            if (nearest == null) return false;

            // Subtract items already being hauled to this container by vanilla or SM jobs.
            Dictionary<TransferableOneWay, int> inFlight = CountInFlightToContainer(pawn, containerThing, leftToLoad);

            for (int i = 0; i < leftToLoad.Count; i++)
            {
                TransferableOneWay tr = leftToLoad[i];
                if (tr == null) continue;
                int already = inFlight != null && inFlight.TryGetValue(tr, out int cur) ? cur : 0;
                int remaining = tr.CountToTransfer - already;
                if (remaining <= 0) continue;

                ThingDef def = tr.ThingDef;
                if (def == null || def.category != ThingCategory.Item || typeof(Pawn).IsAssignableFrom(def.thingClass))
                {
                    continue;
                }
                int carrySpace = pawn.carryTracker.AvailableStackSpace(def);
                if (carrySpace <= 0) continue;

                List<Thing> stacks = pool.GetStacksOfDef(def);
                if (stacks == null || stacks.Count == 0) continue;
                Thing proto = tr.HasAnyThing ? tr.AnyThing : null;

                for (int s = 0; s < stacks.Count; s++)
                {
                    Thing candidate = stacks[s];
                    if (candidate == null || candidate.Destroyed || candidate is Pawn || !pool.IsStackUsable(candidate, pawn))
                    {
                        continue;
                    }
                    if (proto != null && !TransferableUtility.TransferAsOne(candidate, proto, TransferAsOneMode.PodsOrCaravanPacking))
                    {
                        continue;
                    }
                    int avail = pool.AvailableToWithdrawPrechecked(candidate);
                    if (avail <= 0) continue;
                    terminal = nearest;
                    stack = candidate;
                    take = Math.Min(remaining, Math.Min(carrySpace, avail));
                    return take > 0;
                }
            }
            return false;
        }

        private static Dictionary<TransferableOneWay, int> CountInFlightToContainer(
            Pawn self,
            Thing container,
            List<TransferableOneWay> leftToLoad)
        {
            IReadOnlyList<Pawn> pawns = container.Map?.mapPawns?.AllPawnsSpawned;
            if (pawns == null || pawns.Count == 0) return null;
            Dictionary<TransferableOneWay, int> totals = null;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn other = pawns[i];
                if (other == null || other == self || other.CurJob == null) continue;
                Thing item = null;
                int qty = 0;
                if (other.CurJobDef == JobDefOf.HaulToTransporter && other.jobs?.curDriver is JobDriver_HaulToTransporter dTrans &&
                    dTrans.Container == container)
                {
                    item = dTrans.ThingToCarry;
                    qty = dTrans.initialCount;
                }
                else if (other.CurJobDef == JobDefOf.HaulToPortal && other.jobs?.curDriver is JobDriver_HaulToPortal dPort &&
                    dPort.Container == container)
                {
                    item = dPort.ThingToCarry;
                    qty = dPort.initialCount;
                }
                else if (other.CurJobDef == SMJobDefOf.SM_DeliverFacilityNutritionFromPool &&
                    other.CurJob.targetB.Thing == container)
                {
                    item = other.carryTracker?.CarriedThing ?? other.CurJob.targetC.Thing;
                    qty = other.CurJob.count;
                }
                if (item == null || qty <= 0) continue;
                TransferableOneWay match = TransferableUtility.TransferableMatchingDesperate(item, leftToLoad, TransferAsOneMode.PodsOrCaravanPacking);
                if (match == null) continue;
                if (totals == null) totals = new Dictionary<TransferableOneWay, int>(4);
                totals.TryGetValue(match, out int prev);
                totals[match] = prev + qty;
            }
            return totals;
        }
    }

    // ==================== 1. WorkGiver_FillFermentingBarrel (Wort) ====================

    [HarmonyPatch(typeof(WorkGiver_FillFermentingBarrel), "HasJobOnThing")]
    internal static class Patch_FillFermentingBarrelHasJob
    {
        private static void Postfix(Pawn pawn, Thing t, bool forced, ref bool __result)
        {
            if (__result || !(t is Building_FermentingBarrel barrel) || !SMExtraWorkGiverHelper.CanFillBarrelNow(barrel))
                return;
            if (SMExtraWorkGiverHelper.TryPlanFixedDefDelivery(pawn, barrel, ThingDefOf.Wort, barrel.SpaceLeftForWort, forced, out _, out _, out _))
            {
                JobFailReason.Clear();
                __result = true;
            }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_FillFermentingBarrel), "JobOnThing")]
    internal static class Patch_FillFermentingBarrelJob
    {
        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result != null && __result.targetB.IsValid) return;
            if (!(t is Building_FermentingBarrel barrel) || !SMExtraWorkGiverHelper.CanFillBarrelNow(barrel)) return;
            if (SMExtraWorkGiverHelper.TryPlanFixedDefDelivery(pawn, barrel, ThingDefOf.Wort, barrel.SpaceLeftForWort, forced,
                out ISMTerminal term, out Thing stack, out int take))
            {
                __result = SMExtraWorkGiverHelper.MakeDeliveryJob(term, barrel, stack, take);
            }
        }
    }

    // ==================== 2. WorkGiver_HaulToAtomizer (Wastepack) ====================

    [HarmonyPatch(typeof(WorkGiver_HaulToAtomizer), "HasJobOnThing")]
    internal static class Patch_HaulToAtomizerHasJob
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Pawn pawn, Thing t, bool forced, ref bool __result)
        {
            if (__result) return;
            CompAtomizer comp = t?.TryGetComp<CompAtomizer>();
            if (comp == null || comp.Full || (!forced && (!comp.AutoLoad || comp.FillPercent > 0.5f)) || comp.SpaceLeft <= 0)
                return;
            if (SMExtraWorkGiverHelper.TryPlanFixedDefDelivery(pawn, t, comp.Props.thingDef, comp.SpaceLeft, forced, out _, out _, out _))
            {
                JobFailReason.Clear();
                __result = true;
            }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_HaulToAtomizer), "JobOnThing")]
    internal static class Patch_HaulToAtomizerJob
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result != null) return;
            CompAtomizer comp = t?.TryGetComp<CompAtomizer>();
            if (comp == null || comp.Full || (!forced && (!comp.AutoLoad || comp.FillPercent > 0.5f)) || comp.SpaceLeft <= 0) return;
            if (SMExtraWorkGiverHelper.TryPlanFixedDefDelivery(pawn, t, comp.Props.thingDef, comp.SpaceLeft, forced,
                out ISMTerminal term, out Thing stack, out int take))
            {
                __result = SMExtraWorkGiverHelper.MakeDeliveryJob(term, t, stack, take);
            }
        }
    }

    // ==================== 3. WorkGiver_HaulResourcesToCarrier (Warqueen etc.) ====================

    [HarmonyPatch(typeof(WorkGiver_HaulResourcesToCarrier), "HasJobOnThing")]
    internal static class Patch_HaulResourcesToCarrierHasJob
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Pawn pawn, Thing t, bool forced, ref bool __result)
        {
            if (__result || !(t is Pawn carrier) || !carrier.IsColonyMech || !carrier.Spawned || carrier.Downed) return;
            CompMechCarrier comp = carrier.GetComp<CompMechCarrier>();
            if (comp == null || comp.AmountToAutofill <= 0) return;
            if (SMExtraWorkGiverHelper.TryPlanFixedDefDelivery(pawn, carrier, comp.Props.fixedIngredient, comp.AmountToAutofill, forced, out _, out _, out _))
            {
                JobFailReason.Clear();
                __result = true;
            }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_HaulResourcesToCarrier), "JobOnThing")]
    internal static class Patch_HaulResourcesToCarrierJob
    {
        private static bool Prepare() => SMFeatureGate.Biotech;

        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Job __result)
        {
            if (__result != null || !(t is Pawn carrier) || !carrier.IsColonyMech || !carrier.Spawned || carrier.Downed) return;
            CompMechCarrier comp = carrier.GetComp<CompMechCarrier>();
            if (comp == null || comp.AmountToAutofill <= 0) return;
            if (SMExtraWorkGiverHelper.TryPlanFixedDefDelivery(pawn, carrier, comp.Props.fixedIngredient, comp.AmountToAutofill, forced,
                out ISMTerminal term, out Thing stack, out int take))
            {
                __result = SMExtraWorkGiverHelper.MakeDeliveryJob(term, carrier, stack, take);
            }
        }
    }

    // ==================== 4. Transporter / Shuttle & MapPortal Auto-Load ====================

    [HarmonyPatch(typeof(LoadTransportersJobUtility), nameof(LoadTransportersJobUtility.HasJobOnTransporter))]
    internal static class Patch_LoadTransporterHasJobFromVault
    {
        private static void Postfix(Pawn pawn, CompTransporter transporter, ref bool __result)
        {
            if (__result || transporter == null || !transporter.AnythingLeftToLoad || transporter.parent == null) return;
            if (SMExtraWorkGiverHelper.TryPlanTransferListDelivery(pawn, transporter.parent, transporter.leftToLoad, out _, out _, out _))
            {
                __result = true;
            }
        }
    }

    [HarmonyPatch(typeof(LoadTransportersJobUtility), nameof(LoadTransportersJobUtility.JobOnTransporter))]
    internal static class Patch_LoadTransporterJobFromVault
    {
        private static void Postfix(Pawn p, CompTransporter transporter, ref Job __result)
        {
            if (transporter == null || !transporter.AnythingLeftToLoad || transporter.parent == null) return;
            // Vanilla JobOnTransporter always returns JobDefOf.HaulToTransporter; leave other mods' jobs untouched.
            if (__result != null && __result.def != JobDefOf.HaulToTransporter) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(p?.Map);
            if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return;
            // Only replace vanilla HaulToTransporter when ground search has nothing to load.
            if (LoadTransportersJobUtility.FindThingToLoad(p, transporter).Thing != null) return;
            if (SMExtraWorkGiverHelper.TryPlanTransferListDelivery(p, transporter.parent, transporter.leftToLoad,
                out ISMTerminal term, out Thing stack, out int take))
            {
                Job job = SMExtraWorkGiverHelper.MakeDeliveryJob(term, transporter.parent, stack, take);
                if (job != null) __result = job;
            }
        }
    }

    [HarmonyPatch(typeof(EnterPortalUtility), nameof(EnterPortalUtility.HasJobOnPortal))]
    internal static class Patch_EnterPortalHasJobFromVault
    {
        private static void Postfix(Pawn pawn, MapPortal portal, ref bool __result)
        {
            if (__result || portal == null || portal.leftToLoad.NullOrEmpty()) return;
            if (SMExtraWorkGiverHelper.TryPlanTransferListDelivery(pawn, portal, portal.leftToLoad, out _, out _, out _))
            {
                __result = true;
            }
        }
    }

    [HarmonyPatch(typeof(EnterPortalUtility), nameof(EnterPortalUtility.JobOnPortal))]
    internal static class Patch_EnterPortalJobFromVault
    {
        private static void Postfix(Pawn p, MapPortal portal, ref Job __result)
        {
            if (portal == null || portal.leftToLoad.NullOrEmpty()) return;
            // Vanilla JobOnPortal always returns JobDefOf.HaulToPortal; leave other mods' jobs untouched.
            if (__result != null && __result.def != JobDefOf.HaulToPortal) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(p?.Map);
            if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return;
            if (EnterPortalUtility.FindThingToLoad(p, portal).Thing != null) return;
            if (SMExtraWorkGiverHelper.TryPlanTransferListDelivery(p, portal, portal.leftToLoad,
                out ISMTerminal term, out Thing stack, out int take))
            {
                Job job = SMExtraWorkGiverHelper.MakeDeliveryJob(term, portal, stack, take);
                if (job != null) __result = job;
            }
        }
    }

    // ==================== 5. Opportunistic Weapon Pickup from Vault ====================

    [HarmonyPatch(typeof(JobGiver_PickUpOpportunisticWeapon), "TryGiveJob")]
    internal static class Patch_OpportunisticWeaponFromVault
    {
        private static bool HasShieldBelt(Pawn pawn)
        {
            List<Apparel> worn = pawn?.apparel?.WornApparel;
            if (worn == null) return false;
            for (int i = 0; i < worn.Count; i++)
            {
                if (worn[i]?.def == ThingDefOf.Apparel_ShieldBelt) return true;
            }
            return false;
        }

        internal static bool IsSafeOpportunisticWeapon(ThingDef def, bool hasShieldBelt, bool noShooting)
        {
            if (def == null || !def.IsWeapon || def.IsApparel || def.destroyOnDrop) return false;
            if (def.IsRangedWeapon && (hasShieldBelt || noShooting)) return false;
            // Skip single-use consumables (e.g. Doomsday / Triple Rocket / Orbital Targeters).
            if (def.Verbs != null)
            {
                for (int i = 0; i < def.Verbs.Count; i++)
                {
                    if (def.Verbs[i]?.verbClass != null && typeof(Verb_ShootOneUse).IsAssignableFrom(def.Verbs[i].verbClass))
                        return false;
                }
            }
            return def.HasComp(typeof(CompEquippable));
        }

        private static void Postfix(Pawn pawn, ref Job __result)
        {
            if (__result != null || SMJobDefOf.SM_TakeApparelAndWear == null || pawn == null ||
                !pawn.Spawned || pawn.Map == null || !pawn.IsFreeColonist || pawn.IsSlaveOfColony || pawn.Downed ||
                pawn.equipment == null || pawn.equipment.Primary != null || pawn.carryTracker == null)
            {
                return;
            }
            if (pawn.WorkTagIsDisabled(WorkTags.Violent) || !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
            {
                return;
            }
            try
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.AllowsAutoWithdraw || pool.ActiveUnitCount <= 0) return;
                bool hasShield = HasShieldBelt(pawn);
                bool noShoot = pawn.WorkTagIsDisabled(WorkTags.Shooting);
                if (!pool.TryFindBestStack(
                    pawn,
                    def => IsSafeOpportunisticWeapon(def, hasShield, noShoot),
                    w =>
                    {
                        if (!(w is ThingWithComps) || w.IsBurning() || !EquipmentUtility.CanEquip(w, pawn))
                            return float.NegativeInfinity;
                        return w.MarketValue;
                    },
                    out ISMTerminal term, out Thing weapon, out int avail, pawn.NormalMaxDanger()) || avail < 1)
                {
                    return;
                }
                Job job = JobMaker.MakeJob(SMJobDefOf.SM_TakeApparelAndWear, term.AsBuilding, weapon);
                job.count = 1;
                job.expiryInterval = 60;
                __result = job;
            }
            catch (Exception ex) { Bootstrap.ReportError("OpportunisticWeapon", ex); }
        }
    }
}
