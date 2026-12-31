using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Pure RimWorld 1.7 core hooks that painlessly adapt vanilla, DLC, and any third-party mod
    // reusing vanilla search, turret, medical, styling, accessibility, or interaction APIs.
    // All demand hooks are strictly read-only on caller state and route physical delivery through
    // SMShelfDemand / SMTerminalDemand and D0 SMStockAccess.

    // 1. Core Dye search primitive: covers vanilla painting, Dubs Paint Shop, Naname Floors, and future paint mods.
    [HarmonyPatch(typeof(PaintUtility), nameof(PaintUtility.FindNearbyDyes))]
    internal static class SMPaintUtilityDyeDemand
    {
        private static void Postfix(List<Thing> __result, Pawn pawn)
        {
            if (pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || pawn.Map == null || ThingDefOf.Dye == null)
                return;
            try
            {
                var pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled) return;
                if (!__result.NullOrEmpty())
                {
                    pool.ResolveDemand(pawn, ThingDefOf.Dye);
                    return;
                }
                int batch = Math.Min(10, ThingDefOf.Dye.stackLimit);
                pool.NoteFixedDemand(pawn, ThingDefOf.Dye, batch, minCount: 1);
            }
            catch (Exception ex) { Bootstrap.ReportError("CoreDemand.PaintUtility", ex); }
        }
    }

    // 2. Core manned turret / mortar ammo & barrel/fuel search (40-cell vanilla radius).
    // Adapts vanilla mortars, Fortified artillery/missile stations, and all modded Building_TurretGun turrets.
    [HarmonyPatch(typeof(JobDriver_ManTurret), nameof(JobDriver_ManTurret.FindAmmoForTurret))]
    internal static class SMManTurretAmmoDemand
    {
        private const float TurretSearchRadius = 40f;

        private static void Postfix(Thing __result, Pawn pawn, Building_TurretGun gun)
        {
            if (pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || pawn.Map == null ||
                gun == null || !gun.Spawned || gun.Map != pawn.Map || gun.Faction != pawn.Faction) return;
            try
            {
                var pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled) return;
                if (__result != null)
                {
                    pool.ResolveDemand(pawn, __result.def, targetId: gun.thingIDNumber);
                    return;
                }
                CompChangeableProjectile comp = gun.gun?.TryGetComp<CompChangeableProjectile>();
                if (comp == null || comp.Loaded) return;
                StorageSettings allowed = (pawn.IsColonist || pawn.IsColonyMech) ? comp.allowedShellsSettings : null;

                ThingDef chosen = PickAllowedShell(pool, pawn, allowed);
                if (chosen != null)
                {
                    int batch = Math.Min(5, chosen.stackLimit);
                    pool.NoteFixedDemand(pawn, chosen, batch, minCount: 1,
                        targetId: gun.thingIDNumber, root: gun.Position, radius: TurretSearchRadius);
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CoreDemand.ManTurretAmmo", ex); }
        }

        private static ThingDef PickAllowedShell(MapComponent_StoragePool pool, Pawn pawn, StorageSettings allowed)
        {
            foreach (KeyValuePair<ThingDef, List<Thing>> pair in pool.GetIndexedStacks())
            {
                ThingDef def = pair.Key;
                if (def == null || !def.IsShell || !pool.CanAcceptDemandMaterial(def)) continue;
                if (allowed != null && !allowed.AllowedToAccept(def)) continue;
                if (pool.PoolDeliverableCount(pawn, def, 1) <= 0) continue;
                List<Thing> stacks = pair.Value;
                if (stacks == null) continue;
                for (int i = 0; i < stacks.Count; i++)
                {
                    Thing s = stacks[i];
                    if (s == null || s.Destroyed || !pool.IsStackUsable(s, pawn) ||
                        SMThingLedgerItemOps.IsUniqueInstance(s) || !s.questTags.NullOrEmpty()) continue;
                    if (allowed != null && !allowed.AllowedToAccept(s)) continue;
                    if (pool.AvailableToWithdraw(s) > 0) return def;
                }
            }
            return null;
        }
    }

    [HarmonyPatch(typeof(JobDriver_ManTurret), nameof(JobDriver_ManTurret.FindFuelForTurret))]
    internal static class SMManTurretFuelDemand
    {
        private const float TurretSearchRadius = 40f;

        private static void Postfix(Thing __result, Pawn pawn, Building_TurretGun gun)
        {
            if (pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || pawn.Map == null ||
                gun == null || !gun.Spawned || gun.Map != pawn.Map || gun.Faction != pawn.Faction) return;
            try
            {
                var pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled) return;
                if (__result != null)
                {
                    pool.ResolveDemand(pawn, __result.def, targetId: gun.thingIDNumber);
                    return;
                }
                CompRefuelable comp = gun.TryGetComp<CompRefuelable>();
                ThingFilter filter = comp?.Props?.fuelFilter;
                if (comp == null || comp.HasFuel || filter == null) return;

                ThingDef chosen = PickAllowedFilterDef(pool, pawn, filter);
                if (chosen != null)
                {
                    pool.NoteFixedDemand(pawn, chosen, 1, minCount: 1,
                        targetId: gun.thingIDNumber, root: gun.Position, radius: TurretSearchRadius);
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CoreDemand.ManTurretFuel", ex); }
        }

        private static ThingDef PickAllowedFilterDef(MapComponent_StoragePool pool, Pawn pawn, ThingFilter filter)
        {
            foreach (ThingDef def in filter.AllowedThingDefs)
            {
                if (def == null || !pool.CanAcceptDemandMaterial(def) || pool.PoolDeliverableCount(pawn, def, 1) <= 0)
                    continue;
                List<Thing> stacks = pool.GetStacksOfDef(def);
                if (stacks == null) continue;
                for (int i = 0; i < stacks.Count; i++)
                {
                    Thing s = stacks[i];
                    if (s == null || s.Destroyed || !pool.IsStackUsable(s, pawn) ||
                        SMThingLedgerItemOps.IsUniqueInstance(s) || !s.questTags.NullOrEmpty()) continue;
                    if (filter.Allows(s) && pool.AvailableToWithdraw(s) > 0) return def;
                }
            }
            return null;
        }
    }

    // 3. Core global medicine finder: covers WorkGiver_TendEntity (Anomaly Holding Platforms),
    // JobDriver_TendPatient.FindMoreMedicineToil, drafted platform tending, and third-party medical mods.
    // Suppressed during standard WorkGiver_Tend.JobOnThing when SM_TakeMedicineAndTend handles it directly.
    [HarmonyPatch(typeof(WorkGiver_Tend), nameof(WorkGiver_Tend.JobOnThing))]
    internal static class SMWorkGiverTendMedicineGuard
    {
        [ThreadStatic]
        internal static bool SuppressMedicineDemand;

        private static void Prefix(Pawn pawn, out bool __state)
        {
            __state = SuppressMedicineDemand;
            if (pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer || pawn.Map == null ||
                SMJobDefOf.SM_TakeMedicineAndTend == null) return;
            var pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool != null && pool.AllowsAutoWithdraw && pool.ActiveUnitCount > 0 &&
                (pool.HasAnyActiveTerminal || SMDirectLinkHelper.HasActiveDirectLinkChip(pawn)))
            {
                SuppressMedicineDemand = true;
            }
        }

        private static Exception Finalizer(bool __state, Exception __exception)
        {
            SuppressMedicineDemand = __state;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(HealthAIUtility), nameof(HealthAIUtility.FindBestMedicine))]
    internal static class SMFindBestMedicineDemand
    {
        private static void Postfix(Thing __result, Pawn healer, Pawn patient, bool onlyUseInventory)
        {
            if (onlyUseInventory || SMWorkGiverTendMedicineGuard.SuppressMedicineDemand) return;
            if (healer?.Spawned != true || healer.Faction != Faction.OfPlayer || healer.Map == null ||
                patient == null || patient.MapHeld != healer.Map) return;
            try
            {
                var pool = MapComponent_StoragePool.Get(healer.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled) return;
                if (__result != null)
                {
                    pool.ResolveDemand(healer, __result.def);
                    return;
                }
                MedicalCareCategory care = patient.playerSettings != null
                    ? patient.playerSettings.medCare
                    : MedicalCareCategory.NoMeds;
                if (care <= MedicalCareCategory.NoMeds) return;
                int needed = Medicine.GetMedicineCountToFullyHeal(patient);
                if (needed <= 0) return;

                ThingDef bestDef = null;
                float bestPotency = -1f;
                foreach (KeyValuePair<ThingDef, List<Thing>> kv in pool.GetIndexedStacks())
                {
                    ThingDef def = kv.Key;
                    if (def == null || !def.IsMedicine || !care.AllowsMedicine(def)) continue;
                    if (!pool.CanAcceptDemandMaterial(def) || pool.PoolDeliverableCount(healer, def, 1) <= 0) continue;
                    float pot = def.GetStatValueAbstract(StatDefOf.MedicalPotency);
                    if (pot > bestPotency)
                    {
                        bestPotency = pot;
                        bestDef = def;
                    }
                }
                if (bestDef != null)
                {
                    pool.NoteFixedDemand(healer, bestDef, Math.Min(needed, bestDef.stackLimit), minCount: 1);
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CoreDemand.FindBestMedicine", ex); }
        }
    }

    // 4. Ideology Styling Station hair dyeing & apparel recoloring (vanilla reads ListerThings.ThingsOfDef(Dye) directly).
    [HarmonyPatch(typeof(JobGiver_DyeHair), "TryGiveJob")]
    internal static class SMStylingDyeHairDemand
    {
        private static bool Prepare() => SMFeatureGate.Ideology;

        private static void Postfix(Pawn pawn, Job __result)
        {
            if (__result != null || pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer ||
                pawn.Map == null || ThingDefOf.Dye == null || ThingDefOf.StylingStation == null) return;
            try
            {
                if (pawn.style?.nextHairColor == null || pawn.style.nextHairColor == pawn.story?.HairColor) return;
                var pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled ||
                    !pool.CanAcceptDemandMaterial(ThingDefOf.Dye) ||
                    pool.PoolDeliverableCount(pawn, ThingDefOf.Dye, 1) <= 0) return;

                Thing station = GenClosest.ClosestThing_Global_Reachable(
                    pawn.Position, pawn.Map,
                    pawn.Map.listerBuildings.AllBuildingsColonistOfDef(ThingDefOf.StylingStation),
                    PathEndMode.InteractionCell, TraverseParms.For(pawn), 9999f,
                    x => !x.IsForbidden(pawn) && pawn.CanReserve(x));
                if (station != null)
                {
                    pool.NoteFixedDemand(pawn, ThingDefOf.Dye, 1, minCount: 1, targetId: station.thingIDNumber);
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CoreDemand.DyeHair", ex); }
        }
    }

    [HarmonyPatch(typeof(JobGiver_OptimizeApparel), nameof(JobGiver_OptimizeApparel.TryCreateRecolorJob))]
    internal static class SMStylingRecolorApparelDemand
    {
        private static bool Prepare() => SMFeatureGate.Ideology;

        private static void Postfix(Pawn pawn, bool dryRun, bool __result)
        {
            if (__result || dryRun || pawn?.Spawned != true || pawn.Faction != Faction.OfPlayer ||
                pawn.Map == null || ThingDefOf.Dye == null || ThingDefOf.StylingStation == null) return;
            try
            {
                if (pawn.apparel == null || !pawn.apparel.AnyApparelNeedsRecoloring) return;
                var pool = MapComponent_StoragePool.Get(pawn.Map);
                if (pool == null || !pool.HasDemandDeliveryEnabled ||
                    !pool.CanAcceptDemandMaterial(ThingDefOf.Dye) ||
                    pool.PoolDeliverableCount(pawn, ThingDefOf.Dye, 1) <= 0) return;

                int needed = 0;
                List<Apparel> worn = pawn.apparel.WornApparel;
                for (int i = 0; i < worn.Count; i++)
                {
                    if (worn[i]?.DesiredColor.HasValue == true) needed++;
                }
                if (needed <= 0) return;

                Thing station = GenClosest.ClosestThingReachable(
                    pawn.Position, pawn.Map, ThingRequest.ForDef(ThingDefOf.StylingStation),
                    PathEndMode.Touch, TraverseParms.For(pawn), 9999f,
                    t => !t.IsForbidden(pawn) && pawn.CanReserve(t) && pawn.CanReserveSittableOrSpot(t.InteractionCell));
                if (station != null)
                {
                    pool.NoteFixedDemand(pawn, ThingDefOf.Dye, Math.Min(needed, ThingDefOf.Dye.stackLimit),
                        minCount: 1, targetId: station.thingIDNumber);
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("CoreDemand.RecolorApparel", ex); }
        }
    }
}
