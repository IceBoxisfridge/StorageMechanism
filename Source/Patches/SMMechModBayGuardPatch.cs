using HarmonyLib;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // S28 safety guard: blocks uninstalling, minifying (including Minify Everything),
    // or deconstructing SM_MechModBay while a mechanoid/exosuit is docked or orders are queued.
    // Covers designators, runtime WorkGivers (prevents pre-existing designations from executing
    // after docking), and a fail-safe prefix on MinifyUtility.MakeMinified.
    public static class SMMechModBayGuardLogic
    {
        public static bool ShouldBlockUninstallOrDeconstruct(bool isMechModBay, bool hasDockedMech, int pendingOrderCount)
        {
            return isMechModBay && (hasDockedMech || pendingOrderCount > 0);
        }
    }

    [HarmonyPatch(typeof(Designator_Uninstall), nameof(Designator_Uninstall.CanDesignateThing))]
    internal static class Patch_MechModBayBlockUninstall
    {
        private static bool Prepare() => SMFeatureGate.MechBay;

        private static void Postfix(Thing t, ref AcceptanceReport __result)
        {
            if (!__result.Accepted) return;
            Building_SMMechModBay bay = t as Building_SMMechModBay;
            if (bay != null && bay.IsLockedForDeconstructOrMinify)
            {
                __result = new AcceptanceReport("SM_MechBayGuardOccupied".Translate());
            }
        }
    }

    [HarmonyPatch(typeof(Designator_Deconstruct), nameof(Designator_Deconstruct.CanDesignateThing))]
    internal static class Patch_MechModBayBlockDeconstruct
    {
        private static bool Prepare() => SMFeatureGate.MechBay;

        private static void Postfix(Thing t, ref AcceptanceReport __result)
        {
            if (!__result.Accepted) return;
            Building_SMMechModBay bay = t as Building_SMMechModBay;
            if (bay != null && bay.IsLockedForDeconstructOrMinify)
            {
                __result = new AcceptanceReport("SM_MechBayGuardOccupied".Translate());
            }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_Deconstruct), nameof(WorkGiver_Deconstruct.HasJobOnThing))]
    internal static class Patch_MechModBayBlockDeconstructWork
    {
        private static bool Prepare() => SMFeatureGate.MechBay;

        private static void Postfix(Thing t, ref bool __result)
        {
            if (!__result) return;
            Building_SMMechModBay bay = t as Building_SMMechModBay;
            if (bay != null && bay.IsLockedForDeconstructOrMinify)
            {
                __result = false;
            }
        }
    }

    [HarmonyPatch(typeof(WorkGiver_Uninstall), nameof(WorkGiver_Uninstall.HasJobOnThing))]
    internal static class Patch_MechModBayBlockUninstallWork
    {
        private static bool Prepare() => SMFeatureGate.MechBay;

        private static void Postfix(Thing t, ref bool __result)
        {
            if (!__result) return;
            Building_SMMechModBay bay = t as Building_SMMechModBay;
            if (bay != null && bay.IsLockedForDeconstructOrMinify)
            {
                __result = false;
            }
        }
    }

    [HarmonyPatch(typeof(MinifyUtility), nameof(MinifyUtility.MakeMinified))]
    internal static class Patch_MechModBaySafeMinifyCleanup
    {
        private static bool Prepare() => SMFeatureGate.MechBay;

        private static void Prefix(Thing thing)
        {
            Building_SMMechModBay bay = thing as Building_SMMechModBay;
            if (bay != null && bay.IsLockedForDeconstructOrMinify)
            {
                // Last-resort cleanup if a third-party mod invokes MakeMinified directly.
                bay.UndockMech("forced_minify", true);
            }
        }
    }
}
