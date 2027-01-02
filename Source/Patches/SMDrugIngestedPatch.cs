using System;
using HarmonyLib;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    [HarmonyPatch(typeof(CompDrug), nameof(CompDrug.PostIngested))]
    internal static class SMDrugIngestedPatch
    {
        private static void Postfix(CompDrug __instance, Pawn ingester)
        {
            try
            {
                SMChipWorkCoordinator.NotifyDrugIngested(ingester, __instance.parent.def);
            }
            catch (Exception ex) { Bootstrap.ReportError("SMDrugIngestedPatch", ex); }
        }
    }
}
