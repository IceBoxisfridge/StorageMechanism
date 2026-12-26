using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public static class SMChipPolicyHelper
    {
        public static SMChipPawnGroup ClassifyPawn(Pawn p)
        {
            if (p == null) return SMChipPawnGroup.Unauthorized;
            bool aliveSpawned = !p.Dead && p.Spawned && p.Map != null;
            bool hostile = p.HostileTo(Faction.OfPlayer);
            // Slaves of the colony are handled under the Prisoner/Captive policy tier rather than
            // inheriting full free-colonist drug/combat/direct-link privileges automatically.
            bool prisonerOrSlave = p.IsPrisonerOfColony || p.IsSlaveOfColony;
            // Only explicit quest lodgers or hosted colony guests qualify as Guests (excludes
            // unrelated caravan guards / allied military passersby).
            bool explicitGuest = !prisonerOrSlave && !hostile &&
                (p.IsQuestLodger() || (p.guest != null && p.guest.HostFaction == Faction.OfPlayer));
            bool freeColonist = p.Faction == Faction.OfPlayer && p.IsFreeNonSlaveColonist && !prisonerOrSlave && !explicitGuest;
            return SMChipPolicyLogic.ClassifyGroup(
                p.RaceProps != null && p.RaceProps.Humanlike,
                aliveSpawned,
                hostile,
                freeColonist,
                prisonerOrSlave,
                explicitGuest);
        }

        public static bool IsFeatureAllowed(Pawn pawn, SMChipFeature feature)
        {
            SMChipPawnGroup group = ClassifyPawn(pawn);
            if (group == SMChipPawnGroup.Unauthorized || pawn?.Map == null) return false;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(pawn.Map);
            SMChipPolicyConfig cfg = pool?.ChipPolicy;
            return SMChipPolicyLogic.IsFeatureAllowed(cfg, group, feature);
        }

        public static bool MatchesCategory(ThingDef def, SMStockWatchCategory cat)
        {
            if (def == null) return false;
            switch (cat)
            {
                case SMStockWatchCategory.Medicine:
                    return def.IsMedicine;
                case SMStockWatchCategory.Meals:
                    return def.IsNutritionGivingIngestible && !def.IsDrug && def.ingestible != null &&
                        def.ingestible.preferability >= FoodPreferability.MealAwful;
                case SMStockWatchCategory.KeyDrugs:
                    return def.IsDrug && (def.defName == "Penoxycyline" || SMAutonomicChipLogic.IsKnownMaintenanceDef(def.defName));
                default:
                    return false;
            }
        }
    }

    public sealed partial class MapComponent_StoragePool
    {
        private SMChipPolicyConfig chipPolicy = new SMChipPolicyConfig();
        private int lastChipMonitorTick = -1;
        private readonly int[] lastLowStockMsgTicks = { -1, -1, -1 };
        private readonly int[] lastBillWakeupTicks = { -1, -1, -1 };
        private readonly long[] cachedCategoryStocks = new long[3];
        private readonly bool[] cachedLowStockFlags = new bool[3];

        public SMChipPolicyConfig ChipPolicy
        {
            get
            {
                if (chipPolicy == null) chipPolicy = new SMChipPolicyConfig();
                return chipPolicy;
            }
        }

        public bool HasAnyLowChipStock => cachedLowStockFlags[0] || cachedLowStockFlags[1] || cachedLowStockFlags[2];

        public long GetCachedChipCategoryStock(SMStockWatchCategory cat)
        {
            int idx = (int)cat;
            return idx >= 0 && idx < cachedCategoryStocks.Length ? cachedCategoryStocks[idx] : 0L;
        }

        public bool IsChipCategoryLow(SMStockWatchCategory cat)
        {
            int idx = (int)cat;
            return idx >= 0 && idx < cachedLowStockFlags.Length && cachedLowStockFlags[idx];
        }

        internal void ExposeChipPolicyData()
        {
            Scribe_Deep.Look(ref chipPolicy, "chipPolicy");
            if (chipPolicy == null) chipPolicy = new SMChipPolicyConfig();
            chipPolicy.Clamp();
        }

        internal void TickChipPolicyMonitor(int tick)
        {
            if (!SMAutonomicChipLogic.ShouldEvaluate(tick, lastChipMonitorTick, SMChipPolicyLogic.MonitorIntervalTicks))
            {
                return;
            }
            lastChipMonitorTick = tick;

            if (ActiveUnitCount <= 0)
            {
                Array.Clear(cachedCategoryStocks, 0, cachedCategoryStocks.Length);
                cachedLowStockFlags[0] = cachedLowStockFlags[1] = cachedLowStockFlags[2] = false;
                return;
            }

            SMChipPolicyConfig cfg = ChipPolicy;
            cfg.Clamp();

            long medStock = 0L;
            long mealStock = 0L;
            long drugStock = 0L;
            IReadOnlyDictionary<ThingDef, List<Thing>> indexed = GetIndexedStacks();
            if (indexed != null)
            {
                foreach (KeyValuePair<ThingDef, List<Thing>> kv in indexed)
                {
                    ThingDef d = kv.Key;
                    if (d == null || kv.Value == null) continue;
                    bool isMed = SMChipPolicyHelper.MatchesCategory(d, SMStockWatchCategory.Medicine);
                    bool isMeal = !isMed && SMChipPolicyHelper.MatchesCategory(d, SMStockWatchCategory.Meals);
                    bool isDrug = !isMed && !isMeal && SMChipPolicyHelper.MatchesCategory(d, SMStockWatchCategory.KeyDrugs);
                    if (!isMed && !isMeal && !isDrug) continue;

                    long sum = 0L;
                    List<Thing> bucket = kv.Value;
                    for (int i = 0; i < bucket.Count; i++)
                    {
                        Thing s = bucket[i];
                        if (s != null && !s.Destroyed && s.stackCount > 0 && IsStackUsable(s, null))
                        {
                            sum += AvailableToWithdraw(s);
                        }
                    }
                    if (isMed) medStock += sum;
                    else if (isMeal) mealStock += sum;
                    else if (isDrug) drugStock += sum;
                }
            }

            EvaluateStockCategory(SMStockWatchCategory.Medicine, medStock, cfg, tick);
            EvaluateStockCategory(SMStockWatchCategory.Meals, mealStock, cfg, tick);
            EvaluateStockCategory(SMStockWatchCategory.KeyDrugs, drugStock, cfg, tick);
        }

        private void EvaluateStockCategory(SMStockWatchCategory cat, long stock, SMChipPolicyConfig cfg, int now)
        {
            int idx = (int)cat;
            cachedCategoryStocks[idx] = stock;
            int thresh = cfg.GetThreshold(cat);
            bool low = SMChipPolicyLogic.IsLowStock(stock, thresh, cfg.lowStockAlertEnabled);
            cachedLowStockFlags[idx] = low;

            if (SMChipPolicyLogic.ShouldEmitLowStockMessage(stock, thresh, cfg.lowStockAlertEnabled, now, lastLowStockMsgTicks[idx]))
            {
                lastLowStockMsgTicks[idx] = now;
                Messages.Message("SM_LowStockMsg".Translate(GetCategoryLabel(cat), SMFormat.Exact(stock), thresh),
                    MessageTypeDefOf.CautionInput, false);
            }

            if (AllowsAutoWithdraw && cfg.autoWakeupBillsEnabled && thresh > 0 && stock < thresh &&
                SMAutonomicChipLogic.IsCooldownReady(now, lastBillWakeupTicks[idx], SMChipPolicyLogic.AutoWakeupCooldownTicks))
            {
                TryWakeupOnePausedBill(cat, stock, thresh, now);
            }
        }

        private bool TryWakeupOnePausedBill(SMStockWatchCategory cat, long stock, int thresh, int now)
        {
            List<Building> buildings = map?.listerBuildings?.allBuildingsColonist;
            if (buildings == null) return false;

            // First pass: if any operational workbench already has an active (unsuspended) bill
            // producing this category, skip wakeup to keep production strictly deduplicated.
            for (int i = 0; i < buildings.Count; i++)
            {
                if (!IsOperationalWorkTable(buildings[i], out Building_WorkTable activeTable)) continue;
                BillStack st = activeTable.BillStack;
                if (st == null) continue;
                for (int b = 0; b < st.Count; b++)
                {
                    if (st[b] is Bill_Production ap && !(ap is Bill_Autonomous) && !ap.DeletedOrDereferenced && !ap.suspended &&
                        SMChipPolicyHelper.MatchesCategory(ap.recipe?.ProducedThingDef, cat) && NeedsProduction(ap))
                    {
                        return false;
                    }
                }
            }

            for (int i = 0; i < buildings.Count; i++)
            {
                if (!IsOperationalWorkTable(buildings[i], out Building_WorkTable table)) continue;
                BillStack stack = table.BillStack;
                if (stack == null) continue;
                for (int b = 0; b < stack.Count; b++)
                {
                    if (!(stack[b] is Bill_Production bp) || bp is Bill_Autonomous || bp.DeletedOrDereferenced) continue;
                    ThingDef prod = bp.recipe?.ProducedThingDef;
                    if (!SMChipPolicyHelper.MatchesCategory(prod, cat)) continue;

                    if (!bp.suspended || Ops.rules.Exists(r => r.billID == bp.GetUniqueLoadID())) continue;
                    bool needsProd = NeedsProduction(bp);
                    if (!SMChipPolicyLogic.ShouldWakeupPausedBill(true, bp.suspended, needsProd, stock, thresh, now, lastBillWakeupTicks[(int)cat]))
                    {
                        continue;
                    }

                    bp.suspended = false;
                    lastBillWakeupTicks[(int)cat] = now;
                    RecordAudit(SMAuditKind.AutoBillWakeup, prod.defName, (int)Math.Min(int.MaxValue, stock), table.LabelShort + ":" + bp.LabelCap);
                    Messages.Message("SM_AutoBillWakeupMsg".Translate(bp.LabelCap, table.LabelShort), table, MessageTypeDefOf.NeutralEvent, false);
                    return true;
                }
            }
            return false;
        }

        // Compare each bill against its own product, quality, stockpile and pause settings.
        // Do not toggle suspended just to query ShouldDoNow, which mutates paused.
        internal static bool TargetNeedsWork(int products, int target, bool pauseWhenSatisfied, bool paused, int resumeAt)
            => products < target && (!pauseWhenSatisfied || !paused || products <= resumeAt);

        private static bool NeedsProduction(Bill_Production bill)
        {
            if (bill.repeatMode == BillRepeatModeDefOf.Forever) return true;
            if (bill.repeatMode == BillRepeatModeDefOf.RepeatCount) return bill.repeatCount > 0;
            if (bill.repeatMode != BillRepeatModeDefOf.TargetCount || bill.recipe == null) return false;
            try
            {
                var counter = bill.recipe.WorkerCounter;
                return counter != null && counter.CanCountProducts(bill)
                    && TargetNeedsWork(counter.CountProducts(bill), bill.targetCount, bill.pauseWhenSatisfied,
                        bill.paused, bill.unpauseWhenYouHave);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("Stock monitor product count", ex);
                // Avoid starting a second bill when a modded counter cannot tell us its state.
                return !bill.suspended;
            }
        }

        private static bool IsOperationalWorkTable(Building b, out Building_WorkTable table)
        {
            table = b as Building_WorkTable;
            if (table == null || !table.Spawned || table.Destroyed || table.IsForbidden(Faction.OfPlayer)) return false;
            CompPowerTrader power = table.GetComp<CompPowerTrader>();
            if (power != null && !power.PowerOn) return false;
            CompBreakdownable brk = table.GetComp<CompBreakdownable>();
            if (brk != null && brk.BrokenDown) return false;
            return true;
        }

        internal static string GetCategoryLabel(SMStockWatchCategory cat)
        {
            switch (cat)
            {
                case SMStockWatchCategory.Medicine: return "SM_StockCatMedicine".Translate();
                case SMStockWatchCategory.Meals: return "SM_StockCatMeals".Translate();
                case SMStockWatchCategory.KeyDrugs: return "SM_StockCatKeyDrugs".Translate();
                default: return cat.ToString();
            }
        }
    }

    // RimWorld right-side alert for low chip life-support supplies.
    public sealed class Alert_SMLowChipStock : Alert
    {
        public Alert_SMLowChipStock()
        {
            defaultPriority = AlertPriority.Medium;
        }

        public override string GetLabel()
        {
            return "SM_AlertLowChipStockLabel".Translate();
        }

        public override TaggedString GetExplanation()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("SM_AlertLowChipStockHeader".Translate());
            List<Map> maps = Find.Maps;
            if (maps != null)
            {
                for (int i = 0; i < maps.Count; i++)
                {
                    MapComponent_StoragePool pool = MapComponent_StoragePool.Get(maps[i]);
                    if (pool == null || !pool.HasAnyLowChipStock) continue;
                    AppendCat(sb, pool, SMStockWatchCategory.Medicine);
                    AppendCat(sb, pool, SMStockWatchCategory.Meals);
                    AppendCat(sb, pool, SMStockWatchCategory.KeyDrugs);
                }
            }
            return sb.ToString().TrimEnd();
        }

        private static void AppendCat(StringBuilder sb, MapComponent_StoragePool pool, SMStockWatchCategory cat)
        {
            if (!pool.IsChipCategoryLow(cat)) return;
            sb.AppendLine("SM_AlertLowChipStockLine".Translate(
                MapComponent_StoragePool.GetCategoryLabel(cat),
                SMFormat.Exact(pool.GetCachedChipCategoryStock(cat)),
                pool.ChipPolicy.GetThreshold(cat)));
        }

        public override AlertReport GetReport()
        {
            List<Map> maps = Find.Maps;
            if (maps == null) return AlertReport.Inactive;
            for (int i = 0; i < maps.Count; i++)
            {
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(maps[i]);
                if (pool != null && pool.HasAnyLowChipStock) return AlertReport.Active;
            }
            return AlertReport.Inactive;
        }
    }
}
