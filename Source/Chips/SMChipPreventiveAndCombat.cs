using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // S22 partial extension of Hediff_SMAutonomicChip: Preventive & Combat First-Aid execution.
    public sealed partial class Hediff_SMAutonomicChip
    {
        private bool preventiveModeEnabled = true;
        private bool combatFirstAidEnabled = true;
        private float bleedRateThreshold = SMChipPreventiveAndCombatLogic.DefaultBleedThreshold;
        private float painThreshold = SMChipPreventiveAndCombatLogic.DefaultPainThreshold;
        private float hypothermiaThreshold = SMChipPreventiveAndCombatLogic.DefaultHypothermiaThreshold;

        private int lastHemostasisTick = -1;
        private int lastCombatStimTick = -1;
        private int lastDiseaseTendTick = -1;
        private int lastHypothermiaTick = -1;
        private int lastProphylaxisTick = -1;

        public bool PreventiveModeEnabled { get => preventiveModeEnabled; set => preventiveModeEnabled = value; }
        public bool CombatFirstAidEnabled { get => combatFirstAidEnabled; set => combatFirstAidEnabled = value; }

        private void ExposePreventiveAndCombatData()
        {
            Scribe_Values.Look(ref preventiveModeEnabled, "smChipPreventiveEnabled", true);
            Scribe_Values.Look(ref combatFirstAidEnabled, "smChipCombatAidEnabled", true);
            Scribe_Values.Look(ref bleedRateThreshold, "smChipBleedThresh", SMChipPreventiveAndCombatLogic.DefaultBleedThreshold);
            Scribe_Values.Look(ref painThreshold, "smChipPainThresh", SMChipPreventiveAndCombatLogic.DefaultPainThreshold);
            Scribe_Values.Look(ref hypothermiaThreshold, "smChipHypoThresh", SMChipPreventiveAndCombatLogic.DefaultHypothermiaThreshold);
            Scribe_Values.Look(ref lastHemostasisTick, "smChipLastHemostasisTick", -1);
            Scribe_Values.Look(ref lastCombatStimTick, "smChipLastCombatStimTick", -1);
            Scribe_Values.Look(ref lastDiseaseTendTick, "smChipLastDiseaseTendTick", -1);
            Scribe_Values.Look(ref lastHypothermiaTick, "smChipLastHypoTick", -1);
            Scribe_Values.Look(ref lastProphylaxisTick, "smChipLastProphylaxisTick", -1);
        }

        private SMChipAidEvalInput BuildAidEvalInput(SMChipEvalContext ctx)
        {
            int now = ctx.NowTick;
            bool recentlyHarmed = pawn.mindState != null && pawn.mindState.lastHarmTick > 0 && (now - pawn.mindState.lastHarmTick) <= 600;
            Hediff hypo = pawn.health?.hediffSet?.GetFirstHediffOfDef(HediffDefOf.Hypothermia);
            return new SMChipAidEvalInput
            {
                NowTick = now,
                ReadinessMode = ctx.ReadinessMode,
                PreventiveEnabled = preventiveModeEnabled && SMChipPolicyHelper.IsFeatureAllowed(pawn, SMChipFeature.Preventive),
                CombatFirstAidEnabled = combatFirstAidEnabled && SMChipPolicyHelper.IsFeatureAllowed(pawn, SMChipFeature.CombatFirstAid),
                IsDraftedOrInCombat = pawn.Drafted || recentlyHarmed,
                CanTakeNonCritical = CanTakeNonCriticalConsumables() && !pawn.Drafted,
                IsTeetotaler = ctx.IsTeetotaler,
                DailyDosesUsed = ctx.DailyDosesUsed,
                DailyDoseCap = ctx.DailyDoseCap,
                OverdoseSeverity = ctx.OverdoseSeverity,
                BleedRateTotal = pawn.health?.hediffSet?.BleedRateTotal ?? 0f,
                BleedThreshold = bleedRateThreshold,
                HasTendableBleedingWound = HasTendableBleedingWound(),
                PainTotal = pawn.health?.hediffSet?.PainTotal ?? 0f,
                PainThreshold = painThreshold,
                HasUntendedDisease = FindFirstUntendedDisease() != null,
                HypothermiaSeverity = hypo != null ? hypo.Severity : 0f,
                HypothermiaThreshold = hypothermiaThreshold,
                NeedsPenoxycyline = NeedsPenoxycylineProphylaxis(),
                LastHemostasisTick = lastHemostasisTick,
                LastCombatStimTick = lastCombatStimTick,
                LastDiseaseTendTick = lastDiseaseTendTick,
                LastHypothermiaTick = lastHypothermiaTick,
                LastProphylaxisTick = lastProphylaxisTick
            };
        }

        private bool TryRunEmergencyHemostasis(MapComponent_StoragePool pool, SMChipEvalContext ctx)
        {
            List<SMChipAidKind> order = new List<SMChipAidKind>(5);
            SMChipPreventiveAndCombatLogic.CollectEligibleAids(BuildAidEvalInput(ctx), order);
            return order.Contains(SMChipAidKind.CombatHemostasis) && TryExecuteCombatHemostasis(pool, ctx.NowTick);
        }

        private bool TryRunSecondaryAidActions(MapComponent_StoragePool pool, SMChipEvalContext ctx)
        {
            List<SMChipAidKind> order = new List<SMChipAidKind>(5);
            SMChipPreventiveAndCombatLogic.CollectEligibleAids(BuildAidEvalInput(ctx), order);
            Hediff hypo = pawn.health?.hediffSet?.GetFirstHediffOfDef(HediffDefOf.Hypothermia);
            for (int i = 0; i < order.Count; i++)
            {
                bool handled = false;
                switch (order[i])
                {
                    case SMChipAidKind.CombatHemostasis:
                        continue; // Already attempted ahead of life-critical dependencies.
                    case SMChipAidKind.CombatStim:
                        handled = TryExecuteCombatStim(pool, ctx);
                        break;
                    case SMChipAidKind.PreventiveDiseaseTend:
                        handled = TryExecutePreventiveDiseaseTend(pool, ctx.NowTick);
                        break;
                    case SMChipAidKind.PreventiveHypothermia:
                        handled = TryExecuteHypothermiaStabilize(pool, hypo, ctx.NowTick);
                        break;
                    case SMChipAidKind.PreventiveProphylaxis:
                        handled = TryExecutePenoxycyline(pool, ctx);
                        break;
                }
                if (handled) return true;
            }
            return false;
        }

        private bool HasTendableBleedingWound()
        {
            List<Hediff> list = pawn.health?.hediffSet?.hediffs;
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is Hediff_Injury inj && inj.Bleeding && inj.TendableNow()) return true;
            }
            return false;
        }

        private Hediff FindFirstUntendedDisease()
        {
            List<Hediff> list = pawn.health?.hediffSet?.hediffs;
            if (list == null) return null;
            for (int i = 0; i < list.Count; i++)
            {
                Hediff h = list[i];
                if (h == null || !h.TendableNow()) continue;
                if (h.TryGetComp<HediffComp_Immunizable>() != null) return h;
            }
            return null;
        }

        private bool NeedsPenoxycylineProphylaxis()
        {
            HediffDef highDef = DefDatabase<HediffDef>.GetNamedSilentFail("PenoxycylineHigh");
            if (highDef == null) return false;
            Hediff existing = pawn.health?.hediffSet?.GetFirstHediffOfDef(highDef);
            if (existing == null) return true;
            HediffComp_Disappears dis = existing.TryGetComp<HediffComp_Disappears>();
            if (dis != null) return dis.ticksToDisappear < SMAutonomicChipLogic.TicksPerDay;
            HediffComp_SeverityPerDay sev = existing.TryGetComp<HediffComp_SeverityPerDay>();
            if (sev != null)
            {
                float perDay = sev.SeverityChangePerDay();
                if (perDay < -0.0001f) return (existing.Severity / -perDay) < 1f;
            }
            return false;
        }

        private Thing FindBestAllowedMedicine(MapComponent_StoragePool pool)
        {
            MedicalCareCategory care = pawn.playerSettings != null ? pawn.playerSettings.medCare : MedicalCareCategory.Best;
            if (care == MedicalCareCategory.NoMeds || care == MedicalCareCategory.NoCare) return null;

            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
            if (indexed == null) return null;
            Thing best = null;
            float bestPotency = -1f;
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                ThingDef d = kv.Key;
                if (d == null || !d.IsMedicine || !care.AllowsMedicine(d)) continue;
                List<Thing> bucket = kv.Value;
                if (bucket == null) continue;
                for (int i = 0; i < bucket.Count; i++)
                {
                    Thing s = bucket[i];
                    if (s == null || s.Destroyed || !pool.IsStackUsable(s, pawn) || pool.AvailableToWithdraw(s, this) < 1) continue;
                    float pot = d.GetStatValueAbstract(StatDefOf.MedicalPotency);
                    if (pot > bestPotency)
                    {
                        bestPotency = pot;
                        best = s;
                    }
                    break;
                }
            }
            return best;
        }

        private bool TryConsumeMedicineForAction(
            MapComponent_StoragePool pool,
            Thing medStack,
            Func<float, bool> applyEffect,
            SMAuditKind auditKind,
            string auditDetail,
            string moteKey,
            int now,
            Action onApplied)
        {
            if (pool == null || medStack == null || medStack.Destroyed) return false;
            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            Thing med = null;
            bool effectStarted = false;
            bool accounted = false;
            try
            {
                int moved = pool.TryWithdrawToContainer(this, medStack, 1, temp, out med);
                if (moved <= 0 || med == null || med.Destroyed) return false;

                float potency = med.def != null ? med.def.GetStatValueAbstract(StatDefOf.MedicalPotency) : 0.6f;
                string defName = med.def?.defName;
                string label = med.LabelShortCap;
                temp.Remove(med);

                effectStarted = true;
                bool applied = applyEffect(potency);
                if (!applied)
                {
                    if (!med.Destroyed && med.stackCount > 0 && !temp.TryAdd(med, false))
                    {
                        pool.RescueOrphan(med, pawn.Position);
                    }
                    return false;
                }

                if (!med.Destroyed) med.Destroy(DestroyMode.Vanish);
                accounted = true;
                onApplied?.Invoke();
                lastDrugLabel = label;
                lastDrugTick = now;
                dailyDosesUsed++;
                totalDosesAdministered++;
                pool.RecordAudit(auditKind, defName, 1, pawn.LabelShort + ":" + auditDetail);

                if (pawn.Map == Find.CurrentMap && !pawn.Position.Fogged(pawn.Map))
                {
                    MoteMaker.ThrowText(pawn.DrawPos, pawn.Map, moteKey.Translate(label), new Color(0.96f, 0.72f, 0.24f), 2.4f);
                }
                return true;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("Hediff_SMAutonomicChip.TryConsumeMedicineForAction", ex);
                if (effectStarted)
                {
                    if (!accounted)
                    {
                        accounted = true;
                        onApplied?.Invoke();
                        dailyDosesUsed++;
                        totalDosesAdministered++;
                    }
                    if (med != null && !med.Destroyed) med.Destroy(DestroyMode.Vanish);
                    return true; // Stop further aid actions in this tick after crossing irreversible boundary.
                }
                else if (med != null && !med.Destroyed && med.stackCount > 0 && !temp.Contains(med))
                {
                    if (!temp.TryAdd(med, false)) pool.RescueOrphan(med, pawn.Position);
                }
                return false;
            }
            finally
            {
                if (temp.Count > 0)
                {
                    for (int i = temp.Count - 1; i >= 0; i--)
                    {
                        Thing r = temp[i];
                        if (r != null && !r.Destroyed) pool.TryStoreFromOwner(temp, r, r.stackCount);
                    }
                    if (temp.Count > 0) pool.RescueAllFromTempOwner(temp, pawn.Position);
                }
            }
        }

        private bool TryExecuteCombatHemostasis(MapComponent_StoragePool pool, int now)
        {
            Thing medStack = FindBestAllowedMedicine(pool);
            if (medStack == null) return false;

            return TryConsumeMedicineForAction(
                pool, medStack,
                potency =>
                {
                    List<Hediff_Injury> bleeders = new List<Hediff_Injury>(6);
                    List<Hediff> all = pawn.health?.hediffSet?.hediffs;
                    if (all != null)
                    {
                        for (int i = 0; i < all.Count; i++)
                        {
                            if (all[i] is Hediff_Injury inj && inj.Bleeding && inj.TendableNow()) bleeders.Add(inj);
                        }
                    }
                    if (bleeders.Count == 0) return false;
                    bleeders.Sort((a, b) => b.BleedRate.CompareTo(a.BleedRate));
                    float quality = SMChipPreventiveAndCombatLogic.ComputeMicroTendQuality(potency, true);
                    int count = Math.Min(bleeders.Count, SMChipPreventiveAndCombatLogic.MaxWoundsTendedPerHemostasis);
                    for (int i = 0; i < count; i++)
                    {
                        bleeders[i].Tended(quality, 1f);
                    }
                    return true;
                },
                SMAuditKind.ChipCombatAid, "hemostasis", "SM_ChipHemostasisMote", now,
                () => { lastHemostasisTick = now; });
        }

        private bool TryExecuteCombatStim(MapComponent_StoragePool pool, SMChipEvalContext ctx)
        {
            // Never administer non-critical combat stimulants to babies, unconscious, or downed non-drafted pawns.
            if (pawn.DevelopmentalStage.Baby()) return false;
            if (pawn.health?.capacities != null && !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Consciousness)) return false;
            if (!pawn.Drafted && !CanTakeNonCriticalConsumables()) return false;

            // Prefer GoJuice > Yayo > WakeUp > PsychiteTea for combat pain/mobility relief,
            // strictly guarded by projected overdose safety, shared S21 per-drug cooldown, and existing high check.
            string[] stimOrder = { "GoJuice", "Yayo", "WakeUp", "PsychiteTea" };
            bool extremePain = (pawn.health?.hediffSet?.PainTotal ?? 0f) >= 0.70f;
            for (int i = 0; i < stimOrder.Length; i++)
            {
                ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(stimOrder[i]);
                if (d == null || !d.IsDrug) continue;
                if (!pawn.CanTakeDrug(d)) continue;
                if (IsBlockedByAddictionRehab(d)) continue;
                if (!extremePain && (ctx.IsTeetotaler || !IsIdeoWillingToTakeDrug(d))) continue;
                if (HasActiveDrugHigh(d)) continue;
                int lastDefTick = lastDoseTickByDef.TryGetValue(d.defName, out int t) ? t : -1;
                if (!SMAutonomicChipLogic.IsCooldownReady(ctx.NowTick, lastDefTick, SMAutonomicChipLogic.DefaultDrugCooldownTicks)) continue;
                float odDelta = ComputeProjectedOverdoseDelta(d);
                if (!SMAutonomicChipLogic.IsOverdoseSafe(ctx.OverdoseSeverity, odDelta, false)) continue;
                Thing stack = FindUsablePoolStack(pool, d);
                if (stack == null) continue;

                SMChipDrugCandidate cand = new SMChipDrugCandidate
                {
                    DefName = d.defName,
                    Reason = SMChipDoseReason.ScheduledMaintenance,
                    IsLifeCritical = false,
                    ProjectedOverdoseDelta = odDelta
                };
                SMDoseAttemptResult res = TryAdministerOneDose(pool, stack, cand, ctx.NowTick);
                if (res != SMDoseAttemptResult.NotConsumed)
                {
                    lastCombatStimTick = ctx.NowTick;
                    return true; // Stop immediately on both Consumed and IndeterminateConsumed.
                }
            }
            return false;
        }

        private bool TryExecutePreventiveDiseaseTend(MapComponent_StoragePool pool, int now)
        {
            Hediff target = FindFirstUntendedDisease();
            if (target == null) return false;
            Thing medStack = FindBestAllowedMedicine(pool);
            if (medStack == null) return false;

            return TryConsumeMedicineForAction(
                pool, medStack,
                potency =>
                {
                    if (target == null || !target.TendableNow()) return false;
                    float quality = SMChipPreventiveAndCombatLogic.ComputeMicroTendQuality(potency, false);
                    target.Tended(quality, 1f);
                    return true;
                },
                SMAuditKind.ChipPreventive, "disease_tend:" + target.def?.defName, "SM_ChipPreventiveTendMote", now,
                () => { lastDiseaseTendTick = now; });
        }

        private bool TryExecuteHypothermiaStabilize(MapComponent_StoragePool pool, Hediff hypo, int now)
        {
            if (hypo == null || hypo.Severity < hypothermiaThreshold) return false;
            Thing medStack = FindBestAllowedMedicine(pool);
            if (medStack == null) return false;

            return TryConsumeMedicineForAction(
                pool, medStack,
                _ =>
                {
                    if (hypo == null || hypo.Severity <= SMChipPreventiveAndCombatLogic.HypothermiaMinRemaining) return false;
                    hypo.Severity = SMChipPreventiveAndCombatLogic.ComputeHypothermiaAfterStabilize(hypo.Severity);
                    return true;
                },
                SMAuditKind.ChipPreventive, "hypothermia_stabilize", "SM_ChipHypothermiaMote", now,
                () => { lastHypothermiaTick = now; });
        }

        private bool TryExecutePenoxycyline(MapComponent_StoragePool pool, SMChipEvalContext ctx)
        {
            ThingDef penoxDef = DefDatabase<ThingDef>.GetNamedSilentFail("Penoxycyline");
            if (penoxDef == null) return false;
            int lastDefTick = lastDoseTickByDef.TryGetValue(penoxDef.defName, out int t) ? t : -1;
            if (!SMAutonomicChipLogic.IsCooldownReady(ctx.NowTick, lastDefTick, SMAutonomicChipLogic.DefaultDrugCooldownTicks)) return false;
            float odDelta = ComputeProjectedOverdoseDelta(penoxDef);
            if (!SMAutonomicChipLogic.IsOverdoseSafe(ctx.OverdoseSeverity, odDelta, false)) return false;
            Thing stack = FindUsablePoolStack(pool, penoxDef);
            if (stack == null) return false;

            SMChipDrugCandidate cand = new SMChipDrugCandidate
            {
                DefName = penoxDef.defName,
                Reason = SMChipDoseReason.ScheduledMaintenance,
                IsLifeCritical = false,
                ProjectedOverdoseDelta = odDelta
            };
            SMDoseAttemptResult res = TryAdministerOneDose(pool, stack, cand, ctx.NowTick);
            if (res != SMDoseAttemptResult.NotConsumed)
            {
                lastProphylaxisTick = ctx.NowTick;
                return true;
            }
            return false;
        }

        private bool IsBlockedByAddictionRehab(ThingDef drugDef)
        {
            CompProperties_Drug dp = drugDef?.GetCompProperties<CompProperties_Drug>();
            if (dp?.chemical == null || pawn?.health?.hediffSet?.hediffs == null) return false;
            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < hediffs.Count; i++)
            {
                if (hediffs[i] is Hediff_Addiction add && add.Chemical == dp.chemical)
                {
                    DrugPolicyEntry entry = GetPolicyEntry(drugDef);
                    return entry == null || !entry.allowedForAddiction;
                }
            }
            return false;
        }

        private bool HasActiveDrugHigh(ThingDef drugDef)
        {
            if (drugDef?.ingestible?.outcomeDoers == null || pawn?.health?.hediffSet == null) return false;
            for (int i = 0; i < drugDef.ingestible.outcomeDoers.Count; i++)
            {
                if (drugDef.ingestible.outcomeDoers[i] is IngestionOutcomeDoer_GiveHediff give && give.hediffDef != null)
                {
                    Type hc = give.hediffDef.hediffClass;
                    if (hc != null && typeof(Hediff_High).IsAssignableFrom(hc) && pawn.health.hediffSet.HasHediff(give.hediffDef))
                        return true;
                }
            }
            return false;
        }
    }
}
