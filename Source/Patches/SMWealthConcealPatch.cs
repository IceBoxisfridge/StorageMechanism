using HarmonyLib;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    [HarmonyPatch(typeof(WealthWatcher), "WealthItemsFilter")]
    public static class SMWealthConcealPatch
    {
        private static void Postfix(IThingHolder x, ref bool __result)
        {
            if (!__result || x == null || StorageMechanismMod.Settings == null || !StorageMechanismMod.Settings.hidePoolWealth) return;
            if (x is Building_SMStorageUnit || x is SMCryoVault || x is MapComponent_StoragePool) __result = false;
        }
    }
}
