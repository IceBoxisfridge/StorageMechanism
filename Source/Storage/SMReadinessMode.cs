using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public enum SMReadinessMode { Normal = 0, CombatDefense = 1, EmergencySilent = 2 }

    public static class SMReadinessLogic
    {
        public static SMReadinessMode Clamp(int raw) => raw >= 0 && raw <= 2 ? (SMReadinessMode)raw : SMReadinessMode.Normal;
        public static bool AllowsHopperContactAbsorb(SMReadinessMode mode) => mode != SMReadinessMode.EmergencySilent;
        public static bool AllowsHopperRangeAbsorb(SMReadinessMode mode) => mode == SMReadinessMode.Normal;
        public static bool AllowsAutoWithdraw(SMReadinessMode mode) => mode != SMReadinessMode.EmergencySilent;
        public static bool AllowsAmmoAndCombatMed(SMReadinessMode mode) => mode != SMReadinessMode.EmergencySilent;
        public static string GetLabelKey(SMReadinessMode mode) => mode == SMReadinessMode.CombatDefense ? "SM_ReadinessCombatDefense" : mode == SMReadinessMode.EmergencySilent ? "SM_ReadinessEmergencySilent" : "SM_ReadinessNormal";
    }

    public static class SMReadinessUI
    {
        public static Command_Action CreateReadinessGizmo(Map map)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            SMReadinessMode mode = pool != null ? pool.ReadinessMode : SMReadinessMode.Normal;
            return new Command_Action
            {
                defaultLabel = "SM_ReadinessGizmoLabel".Translate(SMReadinessLogic.GetLabelKey(mode).Translate()),
                defaultDesc = "SM_ReadinessGizmoDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("StorageMechanism/UI/VaultInventory", false) ?? BaseContent.BadTex,
                action = delegate
                {
                    if (pool == null) return;
                    List<FloatMenuOption> options = new List<FloatMenuOption>();
                    Add(options, pool, SMReadinessMode.Normal);
                    Add(options, pool, SMReadinessMode.CombatDefense);
                    Add(options, pool, SMReadinessMode.EmergencySilent);
                    Find.WindowStack.Add(new FloatMenu(options));
                }
            };
        }
        private static void Add(List<FloatMenuOption> options, MapComponent_StoragePool pool, SMReadinessMode target)
        {
            options.Add(new FloatMenuOption(SMReadinessLogic.GetLabelKey(target).Translate(), delegate
            {
                int released = pool.SetReadinessMode(target);
                if (target == SMReadinessMode.EmergencySilent && released > 0) Messages.Message("SM_ReadinessSilentReleased".Translate(released), MessageTypeDefOf.NeutralEvent, false);
                else Messages.Message("SM_ReadinessSwitched".Translate(SMReadinessLogic.GetLabelKey(target).Translate()), MessageTypeDefOf.NeutralEvent, false);
            }));
        }
    }
}
