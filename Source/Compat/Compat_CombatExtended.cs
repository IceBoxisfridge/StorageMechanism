using System;
using Verse;

namespace StorageMechanism
{
    // Strictly isolated Combat Extended compatibility module.
    // Policy (CHARTER v7.5): All CombatExtended detection & bridge code MUST reside exclusively
    // in this file and remain 100% inert when CombatExtended is not loaded in the active mod list.
    [StaticConstructorOnStartup]
    public static class Compat_CombatExtended
    {
        public static bool IsLoaded { get; private set; }

        static Compat_CombatExtended()
        {
            try
            {
                if (!SMFeatureGate.Active("CETeam.CombatExtended"))
                {
                    IsLoaded = false;
                    return;
                }
                IsLoaded = GenTypes.GetTypeInAnyAssembly("CombatExtended.CompAmmoUser") != null;
                if (!IsLoaded)
                {
                    return;
                }
                Log.Message("[StorageMechanism] CombatExtended detected; CE turret ammo bridge remains frozen in safe standby mode.");
            }
            catch (Exception ex)
            {
                IsLoaded = false;
                Bootstrap.ReportError("Compat_CombatExtended", ex);
            }
        }
    }
}
