using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public enum SMDoseAttemptResult { NotConsumed = 0, Consumed = 1, IndeterminateConsumed = 2 }

    // Stage III Autonomic Life-Support Chip implant (S21).
    // Monitors addictions, Biotech genetic chemical dependencies, Luciferium, and scheduled
    // maintenance consumables (Ambrosia, Psychite Tea, Beer, Insect Jelly, K/stimulants, etc.)
    // using absolute TicksGame deltas so tick-rate throttling mods never distort dosing.
    // All withdrawals go through MapComponent_StoragePool D0 atomic transactions.
    public sealed partial class Hediff_SMAutonomicChip : Hediff_Implant
    {
        private int lastEvalTick = -1;
        private int dayWindowStartTick = -1;
        private int dailyDosesUsed;
        private int dailyDoseCap = SMAutonomicChipLogic.DefaultDailyDoseCap;
        private int totalDosesAdministered;
        private string lastDrugLabel;
        private int lastDrugTick = -1;
        private Dictionary<string, int> lastDoseTickByDef = new Dictionary<string, int>(StringComparer.Ordinal);
        private List<string> scribeKeys;
        private List<int> scribeVals;

        public int DailyDosesUsed => dailyDosesUsed;
        public int DailyDoseCap => SMAutonomicChipLogic.ClampDailyCap(dailyDoseCap);
        public int TotalDosesAdministered => totalDosesAdministered;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref lastEvalTick, "smChipLastEvalTick", -1);
            Scribe_Values.Look(ref dayWindowStartTick, "smChipDayWindowStart", -1);
            Scribe_Values.Look(ref dailyDosesUsed, "smChipDailyDoses", 0);
            Scribe_Values.Look(ref dailyDoseCap, "smChipDailyCap", SMAutonomicChipLogic.DefaultDailyDoseCap);
            Scribe_Values.Look(ref totalDosesAdministered, "smChipTotalDoses", 0);
            Scribe_Values.Look(ref lastDrugLabel, "smChipLastDrugLabel");
            Scribe_Values.Look(ref lastDrugTick, "smChipLastDrugTick", -1);
            Scribe_Collections.Look(ref lastDoseTickByDef, "smChipLastDoseByDef", LookMode.Value, LookMode.Value, ref scribeKeys, ref scribeVals);
            ExposePreventiveAndCombatData();
            if (lastDoseTickByDef == null)
            {
                lastDoseTickByDef = new Dictionary<string, int>(StringComparer.Ordinal);
            }
            dailyDoseCap = SMAutonomicChipLogic.ClampDailyCap(dailyDoseCap);
        }

        public override void PostTick()
        {
            base.PostTick();
            if (!IsPawnAuthorizedForPool(pawn)) return;

            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (!SMAutonomicChipLogic.ShouldEvaluate(now, lastEvalTick)) return;
            lastEvalTick = now;

            try
            {
                EvaluateAndAdminister(now);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("Hediff_SMAutonomicChip.PostTick", ex);
            }
        }

        // Authorization via S25 map-wide Chip Policy (Colonists / Prisoners / Guests; excludes hostiles).
        private static bool IsPawnAuthorizedForPool(Pawn p)
        {
            return SMChipPolicyHelper.ClassifyPawn(p) != SMChipPawnGroup.Unauthorized;
        }

        private void EvaluateAndAdminister(int now)
        {
            // Always refresh daily window before checking pool availability so UI never shows stale counts.
            SMAutonomicChipLogic.RefreshDailyWindow(now, ref dayWindowStartTick, ref dailyDosesUsed);

            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            if (pool == null || pool.ActiveUnitCount <= 0) return;

            SMChipEvalContext ctx = new SMChipEvalContext
            {
                NowTick = now,
                LastEvalTick = lastEvalTick,
                DayWindowStartTick = dayWindowStartTick,
                DailyDosesUsed = dailyDosesUsed,
                DailyDoseCap = DailyDoseCap,
                OverdoseSeverity = GetOverdoseSeverity(),
                IsTeetotaler = IsTeetotaler(pawn),
                IsDrafted = pawn.Drafted,
                ReadinessMode = pool.ReadinessMode
            };

            // Strict clinical priority:
            // 1) Emergency Hemostasis (active fatal bleed-out)
            if (TryRunEmergencyHemostasis(pool, ctx)) return;

            bool allowDrugs = SMChipPolicyHelper.IsFeatureAllowed(pawn, SMChipFeature.AutonomicDrugs);
            List<SMChipDrugCandidate> candidates = new List<SMChipDrugCandidate>(12);
            List<Thing> candidateStacks = new List<Thing>(12);
            if (allowDrugs) CollectCandidates(pool, ctx, candidates, candidateStacks);

            // 2) Life-critical S21 dependencies & Luciferium BEFORE non-critical combat stim or preventive mode.
            int chosenIdx = SMAutonomicChipLogic.SelectBestCandidateIndex(ctx, candidates);
            if (chosenIdx >= 0 && chosenIdx < candidateStacks.Count && candidates[chosenIdx].IsLifeCritical)
            {
                if (TryAdministerOneDose(pool, candidateStacks[chosenIdx], candidates[chosenIdx], now) != SMDoseAttemptResult.NotConsumed)
                {
                    return;
                }
            }

            // 3) Secondary combat first-aid (stimulant) & preventive mode (disease tend / hypothermia / Penoxycyline).
            if (TryRunSecondaryAidActions(pool, ctx)) return;

            // 4) Routine S21 addiction & scheduled maintenance.
            if (chosenIdx >= 0 && chosenIdx < candidateStacks.Count && !candidates[chosenIdx].IsLifeCritical)
            {
                TryAdministerOneDose(pool, candidateStacks[chosenIdx], candidates[chosenIdx], now);
            }
        }

        private bool CanTakeNonCriticalConsumables()
        {
            if (pawn.Downed || !pawn.Awake() || pawn.InMentalState) return false;
            if (pawn.DevelopmentalStage.Baby()) return false;
            if (pawn.health?.capacities != null && !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Consciousness)) return false;
            return true;
        }

        private bool IsIdeoWillingToTakeDrug(ThingDef drug)
        {
            if (!SMFeatureGate.Ideology) return true;
            if (drug == null || !drug.IsDrug) return true;
            try
            {
                if (!new HistoryEvent(HistoryEventDefOf.IngestedDrug, pawn.Named(HistoryEventArgsNames.Doer)).DoerWillingToDo())
                {
                    return false;
                }
                if (drug.ingestible?.drugCategory == DrugCategory.Hard &&
                    !new HistoryEvent(HistoryEventDefOf.IngestedHardDrug, pawn.Named(HistoryEventArgsNames.Doer)).DoerWillingToDo())
                {
                    return false;
                }
                if (drug.ingestible?.drugCategory == DrugCategory.Social &&
                    !new HistoryEvent(HistoryEventDefOf.IngestedRecreationalDrug, pawn.Named(HistoryEventArgsNames.Doer)).DoerWillingToDo())
                {
                    return false;
                }
            }
            catch
            {
                return false; // Fail-closed on ideology check error for non-critical drugs.
            }
            return true;
        }

        private void CollectCandidates(
            MapComponent_StoragePool pool,
            SMChipEvalContext ctx,
            List<SMChipDrugCandidate> outCandidates,
            List<Thing> outStacks)
        {
            // 1) Biotech genetic chemical dependencies (life-critical; evaluate all matching drugs).
            if (SMFeatureGate.Biotech && pawn.health?.hediffSet?.hediffs != null)
            {
                List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
                for (int i = 0; i < hediffs.Count; i++)
                {
                    if (!(hediffs[i] is Hediff_ChemicalDependency dep)) continue;
                    if (dep.Severity < SMAutonomicChipLogic.DependencyTriggerSeverity || dep.chemical == null) continue;
                    CollectPoolDrugsForChemical(pool, dep.chemical, SMChipDoseReason.GeneticDependency, true, outCandidates, outStacks);
                }
            }

            // 2) Chemical addictions (Hediff_Addiction) — strictly respects DrugPolicy.allowedForAddiction
            //    (fail-closed if policy entry missing), except fatal Luciferium.
            if (pawn.health?.hediffSet?.hediffs != null)
            {
                List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
                for (int i = 0; i < hediffs.Count; i++)
                {
                    if (!(hediffs[i] is Hediff_Addiction addiction)) continue;
                    Need_Chemical chemNeed = addiction.Need;
                    ChemicalDef chem = addiction.Chemical;
                    if (chemNeed == null || chem == null) continue;
                    if (chemNeed.CurLevelPercentage > SMAutonomicChipLogic.AddictionTriggerLevel) continue;
                    bool isLuci = chem.defName == "Luciferium";
                    if (!isLuci && !CanTakeNonCriticalConsumables()) continue;
                    CollectPoolDrugsForChemical(pool, chem, SMChipDoseReason.Addiction, isLuci, outCandidates, outStacks);
                }
            }

            if (!CanTakeNonCriticalConsumables() || ctx.IsTeetotaler || ctx.IsDrafted) return;

            // 3) Scheduled / daily maintenance (Ambrosia, PsychiteTea, Beer, K/stimulants, etc.).
            if (pawn.drugs?.CurrentPolicy != null)
            {
                DrugPolicy policy = pawn.drugs.CurrentPolicy;
                for (int i = 0; i < policy.Count; i++)
                {
                    DrugPolicyEntry entry = policy[i];
                    if (entry?.drug == null || !entry.allowScheduled) continue;
                    if (!ShouldTakeScheduledEntry(entry) || !IsIdeoWillingToTakeDrug(entry.drug)) continue;
                    Thing stack = FindUsablePoolStack(pool, entry.drug);
                    if (stack == null) continue;
                    AddCandidate(outCandidates, outStacks, stack, SMChipDoseReason.ScheduledMaintenance, false, entry.allowedForAddiction, true);
                }
            }

            // 4) InsectJelly recreation maintenance when recreation is low.
            if (pawn.needs?.joy != null && pawn.needs.joy.CurLevelPercentage <= SMAutonomicChipLogic.JellyJoyTriggerLevel)
            {
                ThingDef jellyDef = ThingDefOf.InsectJelly;
                if (jellyDef != null && (pawn.foodRestriction?.CurrentFoodPolicy == null || pawn.foodRestriction.CurrentFoodPolicy.Allows(jellyDef)))
                {
                    Thing jellyStack = FindUsablePoolStack(pool, jellyDef);
                    if (jellyStack != null)
                    {
                        AddCandidate(outCandidates, outStacks, jellyStack, SMChipDoseReason.ScheduledMaintenance, false, false, true);
                    }
                }
            }
        }

        private void CollectPoolDrugsForChemical(
            MapComponent_StoragePool pool,
            ChemicalDef chem,
            SMChipDoseReason reason,
            bool isLifeCritical,
            List<SMChipDrugCandidate> outCandidates,
            List<Thing> outStacks)
        {
            if (pool == null || chem == null) return;
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = pool.GetIndexedStacks();
            if (indexed == null) return;
            foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
            {
                ThingDef d = kv.Key;
                if (d == null || !d.IsDrug || d.ingestible == null) continue;
                CompProperties_Drug dp = d.GetCompProperties<CompProperties_Drug>();
                if (dp == null || dp.chemical != chem) continue;
                Thing usable = FindUsableFromBucket(pool, kv.Value);
                if (usable == null) continue;
                DrugPolicyEntry policyEntry = GetPolicyEntry(d);
                // Fail-closed: missing DrugPolicyEntry does NOT authorize non-critical addiction dosing.
                bool allowAddict = policyEntry != null && policyEntry.allowedForAddiction;
                AddCandidate(outCandidates, outStacks, usable, reason, isLifeCritical, allowAddict, false);
            }
        }

        private void AddCandidate(
            List<SMChipDrugCandidate> outCandidates,
            List<Thing> outStacks,
            Thing stack,
            SMChipDoseReason reason,
            bool isLifeCritical,
            bool policyAllowsAddiction,
            bool policyAllowsScheduled)
        {
            if (stack?.def == null) return;
            if (SMChipWorkCoordinator.ShouldSkipChipRoutineDrug(isLifeCritical,
                SMChipWorkCoordinator.HasPendingDrugIngestion(pawn, stack.def))) return;
            int lastTick = lastDoseTickByDef.TryGetValue(stack.def.defName, out int t) ? t : -1;
            outCandidates.Add(new SMChipDrugCandidate
            {
                DefName = stack.def.defName,
                Reason = reason,
                IsLifeCritical = isLifeCritical,
                PolicyAllowsAddiction = policyAllowsAddiction,
                PolicyAllowsScheduled = policyAllowsScheduled,
                ProjectedOverdoseDelta = ComputeProjectedOverdoseDelta(stack.def),
                LastDoseTick = lastTick,
                MinCooldownTicks = isLifeCritical
                    ? SMAutonomicChipLogic.CriticalDrugCooldownTicks
                    : SMAutonomicChipLogic.DefaultDrugCooldownTicks
            });
            outStacks.Add(stack);
        }

        private bool HasChemicalDependencyFor(ChemicalDef chem)
        {
            if (!SMFeatureGate.Biotech || chem == null || pawn?.health?.hediffSet?.hediffs == null) return false;
            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < hediffs.Count; i++)
            {
                if (hediffs[i] is Hediff_ChemicalDependency dep && dep.chemical == chem) return true;
            }
            return false;
        }

        private float ComputeProjectedOverdoseDelta(ThingDef def)
        {
            if (def == null || !def.IsDrug) return 0f;
            CompProperties_Drug dp = def.GetCompProperties<CompProperties_Drug>();
            if (dp == null) return 0f;
            float bodySize = pawn != null ? pawn.BodySize : 0f;
            float curOd = GetOverdoseSeverity();
            return SMAutonomicChipLogic.ComputeProjectedOverdoseDelta(
                dp.overdoseSeverityOffset.max,
                dp.largeOverdoseChance,
                bodySize,
                curOd,
                HasChemicalDependencyFor(dp.chemical));
        }

        private bool ShouldTakeScheduledEntry(DrugPolicyEntry entry)
        {
            if (entry == null || entry.drug == null) return false;
            if (entry.onlyIfMoodBelow < 1f && pawn.needs?.mood != null && pawn.needs.mood.CurLevelPercentage >= entry.onlyIfMoodBelow)
            {
                return false;
            }
            if (entry.onlyIfJoyBelow < 1f && pawn.needs?.joy != null && pawn.needs.joy.CurLevelPercentage >= entry.onlyIfJoyBelow)
            {
                return false;
            }
            if (pawn.drugs != null && !pawn.drugs.AllowedToTakeScheduledNow(entry.drug))
            {
                return false;
            }
            return true;
        }

        private Thing FindUsablePoolStack(MapComponent_StoragePool pool, ThingDef def)
        {
            if (pool == null || def == null) return null;
            return FindUsableFromBucket(pool, pool.GetStacksOfDef(def));
        }

        private Thing FindUsableFromBucket(MapComponent_StoragePool pool, List<Thing> bucket)
        {
            if (bucket == null || bucket.Count == 0) return null;
            for (int i = 0; i < bucket.Count; i++)
            {
                Thing s = bucket[i];
                if (s != null && !s.Destroyed && s.IngestibleNow && pool.IsStackUsable(s, pawn) && pool.AvailableToWithdraw(s, this) >= 1)
                {
                    return s;
                }
            }
            return null;
        }

        private SMDoseAttemptResult TryAdministerOneDose(MapComponent_StoragePool pool, Thing stack, SMChipDrugCandidate cand, int now)
        {
            if (pool == null || stack == null || stack.Destroyed || !stack.IngestibleNow) return SMDoseAttemptResult.NotConsumed;
            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            Thing dose = null;
            string defName = null;
            string label = null;
            bool ingestionStarted = false;
            try
            {
                int moved = pool.TryWithdrawToContainer(this, stack, 1, temp, out dose);
                if (moved <= 0 || dose == null || dose.Destroyed || !dose.IngestibleNow) return SMDoseAttemptResult.NotConsumed;

                defName = dose.def?.defName;
                label = dose.LabelShortCap;
                int beforeCount = dose.stackCount;
                temp.Remove(dose);

                // Irreversible consumption boundary: once Ingested() starts, effects may already
                // be applied to the pawn; any exception MUST NOT refund the dose to storage.
                ingestionStarted = true;
                dose.Ingested(pawn, 0f);

                int afterCount = dose.Destroyed ? 0 : dose.stackCount;
                if (afterCount >= beforeCount)
                {
                    // Clean no-op (nothing consumed): safe to return to pool without recording success.
                    if (!dose.Destroyed && dose.stackCount > 0 && !temp.TryAdd(dose, false))
                    {
                        pool.RescueOrphan(dose, pawn.Position);
                    }
                    return SMDoseAttemptResult.NotConsumed;
                }

                // Destroy any unexpected residual of the single-dose item rather than returning partial effects.
                if (!dose.Destroyed && dose.stackCount > 0)
                {
                    dose.Destroy(DestroyMode.Vanish);
                }

                if (!string.IsNullOrEmpty(defName)) lastDoseTickByDef[defName] = now;
                lastDrugLabel = label;
                lastDrugTick = now;
                dailyDosesUsed++;
                totalDosesAdministered++;
                pool.RecordAudit(SMAuditKind.ChipDose, defName, 1, pawn.LabelShort + ":" + cand.Reason);

                if (pawn.Map == Find.CurrentMap && !pawn.Position.Fogged(pawn.Map))
                {
                    MoteMaker.ThrowText(pawn.DrawPos, pawn.Map, "SM_ChipDosedMote".Translate(label), new Color(0.32f, 0.92f, 0.86f), 2.2f);
                }
                return SMDoseAttemptResult.Consumed;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("Hediff_SMAutonomicChip.TryAdministerOneDose", ex);
                if (ingestionStarted)
                {
                    // Record cooldown and daily count and consume residual so a throwing PostIngested
                    // can never refund the dose or trigger repeated free-effect loops.
                    if (!string.IsNullOrEmpty(defName)) lastDoseTickByDef[defName] = now;
                    dailyDosesUsed++;
                    totalDosesAdministered++;
                    if (dose != null && !dose.Destroyed) dose.Destroy(DestroyMode.Vanish);
                    return SMDoseAttemptResult.IndeterminateConsumed;
                }
                else if (dose != null && !dose.Destroyed && dose.stackCount > 0 && !temp.Contains(dose))
                {
                    if (!temp.TryAdd(dose, false)) pool.RescueOrphan(dose, pawn.Position);
                }
                return SMDoseAttemptResult.NotConsumed;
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

        private DrugPolicyEntry GetPolicyEntry(ThingDef drug)
        {
            if (drug == null || pawn?.drugs?.CurrentPolicy == null) return null;
            return pawn.drugs.CurrentPolicy[drug];
        }

        private float GetOverdoseSeverity()
        {
            Hediff od = pawn?.health?.hediffSet?.GetFirstHediffOfDef(HediffDefOf.DrugOverdose);
            return od != null ? od.Severity : 0f;
        }

        internal void RecordExternalDrugAdministered(ThingDef drugDef, int tick)
        { if (!string.IsNullOrEmpty(drugDef?.defName)) lastDoseTickByDef[drugDef.defName] = tick; }

        internal bool WasRecentlyAdministered(ThingDef drugDef, int tick, int windowTicks) =>
            !string.IsNullOrEmpty(drugDef?.defName) && windowTicks >= 0 &&
            lastDoseTickByDef.TryGetValue(drugDef.defName, out int lastTick) &&
            tick >= lastTick && tick - lastTick <= windowTicks;

        internal bool IsDrugOverdoseSafeNow(ThingDef drugDef)
        {
            float curOd = GetOverdoseSeverity(); float delta = ComputeProjectedOverdoseDelta(drugDef);
            return SMAutonomicChipLogic.IsOverdoseSafe(curOd, delta, false);
        }

        private static bool IsTeetotaler(Pawn p)
        {
            return p?.story?.traits != null && p.story.traits.DegreeOfTrait(TraitDefOf.DrugDesire) < 0;
        }

        public override string TipStringExtra
        {
            get
            {
                int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
                int displayWin = dayWindowStartTick;
                int displayUsed = dailyDosesUsed;
                SMAutonomicChipLogic.RefreshDailyWindow(now, ref displayWin, ref displayUsed);

                StringBuilder sb = new StringBuilder();
                string baseTip = base.TipStringExtra;
                if (!string.IsNullOrEmpty(baseTip)) sb.AppendLine(baseTip);
                sb.Append("SM_ChipTipDailyDoses".Translate(displayUsed, DailyDoseCap, totalDosesAdministered));
                sb.AppendLine();
                sb.Append("SM_ChipTipModes".Translate(
                    (preventiveModeEnabled ? "SM_ChipModeOn" : "SM_ChipModeOff").Translate(),
                    (combatFirstAidEnabled ? "SM_ChipModeOn" : "SM_ChipModeOff").Translate()));
                if (!string.IsNullOrEmpty(lastDrugLabel) && lastDrugTick >= 0)
                {
                    sb.AppendLine();
                    sb.Append("SM_ChipTipLastDose".Translate(lastDrugLabel));
                }
                MapComponent_StoragePool pool = pawn?.Map != null ? MapComponent_StoragePool.Get(pawn.Map) : null;
                if (pool != null && pool.ReadinessMode == SMReadinessMode.EmergencySilent)
                {
                    sb.AppendLine();
                    sb.Append("SM_ChipTipPausedSilent".Translate());
                }
                return sb.ToString().TrimEnd();
            }
        }
    }
}
