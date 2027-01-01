using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Universal mechanoid / DMS HumanlikeMech / Exosuit / Drone detection, bay auto-repair,
    // and autonomous self-docking dispatch for Building_SMMechModBay.
    internal static class SMMechBayAutoRepair
    {
        private const int MechRepairPulsesPerStep = 4;
        private const int ExosuitHpPerStep = 4;

        private static bool reflectionReady;
        private static Type iHumanlikeMechType;
        private static Type artificialOrganismType;
        private static Type compExosuitDroneType;
        private static Type compSuitModuleType;
        private static PropertyInfo moduleHpProp;
        private static PropertyInfo moduleMaxHpProp;
        private static PropertyInfo moduleWreckedProp;
        private static PropertyInfo coreHealthProp;
        private static PropertyInfo coreHealthMaxProp;
        private static MethodInfo coreRefreshHpMethod;
        private static MethodInfo coreSetHpDirtyMethod;
        private static FieldInfo coreModulesField;

        private static void EnsureReflection()
        {
            if (reflectionReady) return;
            reflectionReady = true;
            try
            {
                iHumanlikeMechType = AccessTools.TypeByName("Fortified.IHumanlikeMech") ?? AccessTools.TypeByName("Fortified.HumanlikeMech");
                artificialOrganismType = AccessTools.TypeByName("Fortified.ArtificialOrganism");
                compExosuitDroneType = AccessTools.TypeByName("Exosuit.CompExosuitDrone");
                compSuitModuleType = AccessTools.TypeByName("Exosuit.CompSuitModule");
                if (compSuitModuleType != null)
                {
                    moduleHpProp = AccessTools.Property(compSuitModuleType, "HP");
                    moduleMaxHpProp = AccessTools.Property(compSuitModuleType, "MaxHP");
                    moduleWreckedProp = AccessTools.Property(compSuitModuleType, "Wrecked");
                }
                Type coreType = AccessTools.TypeByName("Exosuit.Exosuit_Core");
                if (coreType != null)
                {
                    coreHealthProp = AccessTools.Property(coreType, "Health");
                    coreHealthMaxProp = AccessTools.Property(coreType, "HealthMax");
                    coreRefreshHpMethod = AccessTools.Method(coreType, "RefreshHP");
                    coreSetHpDirtyMethod = AccessTools.Method(coreType, "SetHPDirty");
                    coreModulesField = AccessTools.Field(coreType, "modules");
                }
            }
            catch (Exception ex) { Bootstrap.ReportError("SMMechBayAutoRepair.Reflection", ex); }
        }

        public static bool IsExosuitDrone(Pawn pawn)
        {
            if (pawn == null) return false;
            EnsureReflection();
            if (compExosuitDroneType != null && pawn.AllComps != null)
            {
                for (int i = 0; i < pawn.AllComps.Count; i++)
                {
                    if (compExosuitDroneType.IsInstanceOfType(pawn.AllComps[i])) return true;
                }
            }
            return false;
        }

        public static bool IsMechanicalOrSyntheticPawn(Pawn pawn)
        {
            if (pawn == null) return false;
            EnsureReflection();
            if (pawn.RaceProps != null && (pawn.RaceProps.IsMechanoid || pawn.RaceProps.FleshType == FleshTypeDefOf.Mechanoid))
                return true;
            if (pawn.IsColonyMech) return true;
            if (pawn.GetComp<CompMechRepairable>() != null) return true;
            if (iHumanlikeMechType != null && iHumanlikeMechType.IsInstanceOfType(pawn)) return true;
            if (artificialOrganismType != null && artificialOrganismType.IsInstanceOfType(pawn)) return true;
            if (IsExosuitDrone(pawn)) return true;
            if (pawn.AllComps != null)
            {
                for (int i = 0; i < pawn.AllComps.Count; i++)
                {
                    string n = pawn.AllComps[i]?.GetType().Name;
                    if (n == "CompDeadManSwitch" || n == "CompOverseerSubject" || n == "CompDrone" || n == "CompExosuitDrone")
                        return true;
                }
            }
            return false;
        }

        public static bool NeedsRepair(Pawn pawn, out float healthPct)
        {
            healthPct = 1f;
            if (pawn == null || pawn.Dead || pawn.Destroyed) return false;
            EnsureReflection();

            bool needs = false;
            float worstPct = 1f;

            if (MechRepairUtility.CanRepair(pawn))
            {
                needs = true;
                worstPct = Mathf.Min(worstPct, pawn.health?.summaryHealth?.SummaryHealthPercent ?? 0.5f);
            }

            Apparel core = SMMechModSoftBridge.FindWornExosuitCore(pawn);
            if (core != null && HasDamagedExosuitModule(core, out float corePct))
            {
                needs = true;
                worstPct = Mathf.Min(worstPct, corePct);
            }

            healthPct = Mathf.Clamp01(worstPct);
            return needs;
        }

        public static bool StepRepair(Building_SMMechModBay bay, Pawn pawn, out float healthPct)
        {
            healthPct = 1f;
            if (bay == null || pawn == null || pawn.Dead || pawn.Destroyed || !bay.IsActive) return false;
            EnsureReflection();

            bool repairedAny = false;
            if (MechRepairUtility.CanRepair(pawn))
            {
                for (int i = 0; i < MechRepairPulsesPerStep && MechRepairUtility.CanRepair(pawn); i++)
                {
                    MechRepairUtility.RepairTick(pawn);
                    repairedAny = true;
                }
            }

            Apparel core = SMMechModSoftBridge.FindWornExosuitCore(pawn);
            if (core != null && TryRepairExosuitCoreStep(core, ExosuitHpPerStep))
            {
                repairedAny = true;
            }

            if (repairedAny && bay.Map != null && bay.IsHashIntervalTick(45))
            {
                try { FleckMaker.ThrowMicroSparks(pawn.DrawPos, bay.Map); }
                catch { }
            }

            NeedsRepair(pawn, out healthPct);
            return repairedAny;
        }

        public static bool TryDispatchAutoRepair(Building_SMMechModBay bay)
        {
            if (bay == null || !bay.IsActive || !bay.AutoRepairEnabled || bay.HasDockedMech ||
                bay.HasPendingRemovalDesignation() || bay.IsForbidden(Faction.OfPlayer) || bay.Map == null)
                return false;

            JobDef enterDef = DefDatabase<JobDef>.GetNamedSilentFail("SM_EnterMechModBay");
            if (enterDef == null) return false;

            List<Pawn> candidates = bay.Map.mapPawns?.SpawnedPawnsInFaction(Faction.OfPlayer);
            if (candidates == null || candidates.Count == 0) return false;

            Pawn best = null;
            float bestScore = float.NegativeInfinity;

            for (int i = 0; i < candidates.Count; i++)
            {
                Pawn p = candidates[i];
                if (!IsAutoRepairCandidate(bay, p, enterDef, out float hpPct)) continue;

                float dist = (p.Position - bay.DockCell).LengthHorizontal;
                float score = (1f - hpPct) * 240f - dist;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = p;
                }
            }

            if (best == null) return false;
            Job job = JobMaker.MakeJob(enterDef, bay);
            job.count = 1; // 1 = auto-repair docking mode (auto-undocks when full HP & no pending mod orders)
            return best.jobs != null && best.jobs.TryTakeOrderedJob(job, JobTag.Misc);
        }

        private static bool IsAutoRepairCandidate(Building_SMMechModBay bay, Pawn p, JobDef enterDef, out float hpPct)
        {
            hpPct = 1f;
            if (p == null || !p.Spawned || p.Dead || p.Downed || p.Drafted || p.InMentalState) return false;
            if (!bay.CanAcceptMech(p, out _, allowDrafted: false)) return false;
            if (!NeedsRepair(p, out hpPct)) return false;

            Job cur = p.CurJob;
            if (cur != null)
            {
                if (cur.playerForced) return false;
                JobDef cd = cur.def;
                if (cd == enterDef || cd == JobDefOf.MechCharge || cd == JobDefOf.AttackMelee ||
                    cd == JobDefOf.AttackStatic || cd == JobDefOf.Flee || cd == JobDefOf.FleeAndCower ||
                    cd == JobDefOf.Wait_Combat || cd == JobDefOf.Ingest || cd == JobDefOf.LayDown)
                    return false;
            }

            // Human exosuit pilots: only auto-dock when idle/wandering and suit HP < 85% so colony work is never interrupted.
            bool isHumanPilotOnly = !IsMechanicalOrSyntheticPawn(p);
            if (isHumanPilotOnly)
            {
                if (hpPct >= 0.85f) return false;
                if (cur != null && cur.def != JobDefOf.Wait_Wander && cur.def != JobDefOf.GotoWander && cur.def != JobDefOf.Wait)
                    return false;
            }

            if (bay.Map.reservationManager != null)
            {
                if (bay.Map.reservationManager.IsReservedByAnyoneOf(p, Faction.OfPlayer)) return false;
                if (!p.CanReserve(bay.DockCell, 1, -1, null, false)) return false;
            }
            return p.CanReach(bay.DockCell, PathEndMode.OnCell, Danger.Some);
        }

        private static bool HasDamagedExosuitModule(Apparel core, out float pct)
        {
            pct = 1f;
            if (core == null || compSuitModuleType == null || moduleHpProp == null || moduleMaxHpProp == null) return false;
            try
            {
                if (coreHealthProp != null && coreHealthMaxProp != null)
                {
                    float cur = Convert.ToSingle(coreHealthProp.GetValue(core, null));
                    float max = Convert.ToSingle(coreHealthMaxProp.GetValue(core, null));
                    if (max > 0f) pct = Mathf.Clamp01(cur / max);
                }
                if (!(coreModulesField?.GetValue(core) is IEnumerable mods)) return false;
                bool anyDamaged = false;
                foreach (object obj in mods)
                {
                    if (!(obj is ThingWithComps twc) || twc.AllComps == null) continue;
                    ThingComp comp = FindSuitModuleComp(twc);
                    if (comp == null) continue;
                    if (moduleWreckedProp != null && Convert.ToBoolean(moduleWreckedProp.GetValue(comp, null))) continue;
                    int hp = Convert.ToInt32(moduleHpProp.GetValue(comp, null));
                    int maxHp = Convert.ToInt32(moduleMaxHpProp.GetValue(comp, null));
                    if (maxHp > 0 && hp < maxHp)
                    {
                        anyDamaged = true;
                        pct = Mathf.Min(pct, Mathf.Clamp01((float)hp / maxHp));
                    }
                }
                return anyDamaged;
            }
            catch { }
            return false;
        }

        private static bool TryRepairExosuitCoreStep(Apparel core, int amount)
        {
            if (core == null || amount <= 0 || compSuitModuleType == null || moduleHpProp == null || moduleMaxHpProp == null)
                return false;
            try
            {
                if (!(coreModulesField?.GetValue(core) is IEnumerable mods)) return false;
                ThingComp target = null;
                int targetHp = 0;
                int targetMax = 0;
                float lowestRatio = 2f;
                foreach (object obj in mods)
                {
                    if (!(obj is ThingWithComps twc) || twc.AllComps == null) continue;
                    ThingComp comp = FindSuitModuleComp(twc);
                    if (comp == null) continue;
                    if (moduleWreckedProp != null && Convert.ToBoolean(moduleWreckedProp.GetValue(comp, null))) continue;
                    int hp = Convert.ToInt32(moduleHpProp.GetValue(comp, null));
                    int maxHp = Convert.ToInt32(moduleMaxHpProp.GetValue(comp, null));
                    if (maxHp <= 0 || hp >= maxHp) continue;
                    float ratio = (float)hp / maxHp;
                    if (ratio < lowestRatio)
                    {
                        lowestRatio = ratio;
                        target = comp;
                        targetHp = hp;
                        targetMax = maxHp;
                    }
                }
                if (target == null) return false;
                moduleHpProp.SetValue(target, Math.Min(targetMax, targetHp + amount), null);
                coreSetHpDirtyMethod?.Invoke(core, null);
                coreRefreshHpMethod?.Invoke(core, null);
                return true;
            }
            catch { return false; }
        }

        private static ThingComp FindSuitModuleComp(ThingWithComps twc)
        {
            for (int i = 0; i < twc.AllComps.Count; i++)
            {
                if (compSuitModuleType.IsInstanceOfType(twc.AllComps[i])) return twc.AllComps[i];
            }
            return null;
        }
    }
}
