using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    /// <summary>
    /// Extensible registry of random blind-box physiological buffs granted by SM_IceboxNutrientPaste.
    /// Third-party mods can append extra HediffDef names via StorageMechanismAPI.RegisterIceboxBuff.
    /// </summary>
    public static class SMIceboxBuffRegistry
    {
        public static readonly string[] BuiltInBuffDefNames =
        {
            "SM_IceboxBuff_Aim",
            "SM_IceboxBuff_Speed",
            "SM_IceboxBuff_Work",
            "SM_IceboxBuff_Pain",
            "SM_IceboxBuff_Immunity",
            "SM_IceboxBuff_Melee",
            "SM_IceboxBuff_Research",
            "SM_IceboxBuff_Medical",
            "SM_IceboxBuff_Craft",
            "SM_IceboxBuff_Social",
            "SM_IceboxBuff_Harvest",
            "SM_IceboxBuff_Endurance"
        };

        private static readonly List<string> ExtraBuffDefNames = new List<string>();

        public static bool RegisterExtraBuff(string hediffDefName)
        {
            if (string.IsNullOrWhiteSpace(hediffDefName)) return false;
            string clean = hediffDefName.Trim();
            for (int i = 0; i < BuiltInBuffDefNames.Length; i++)
            {
                if (string.Equals(BuiltInBuffDefNames[i], clean, StringComparison.Ordinal)) return true;
            }
            if (!ExtraBuffDefNames.Contains(clean)) ExtraBuffDefNames.Add(clean);
            return true;
        }

        public static int RegisteredCount => BuiltInBuffDefNames.Length + ExtraBuffDefNames.Count;

        public static void CollectResolvedBuffs(List<HediffDef> outDefs)
        {
            if (outDefs == null) return;
            outDefs.Clear();
            for (int i = 0; i < BuiltInBuffDefNames.Length; i++)
            {
                HediffDef d = DefDatabase<HediffDef>.GetNamedSilentFail(BuiltInBuffDefNames[i]);
                if (d != null) outDefs.Add(d);
            }
            for (int i = 0; i < ExtraBuffDefNames.Count; i++)
            {
                HediffDef d = DefDatabase<HediffDef>.GetNamedSilentFail(ExtraBuffDefNames[i]);
                if (d != null && !outDefs.Contains(d)) outDefs.Add(d);
            }
        }

        public static int SelectRandomIndex(int count, float roll01)
        {
            if (count <= 0) return -1;
            int idx = (int)Math.Floor(Mathf.Clamp(roll01, 0f, 0.999999f) * count);
            return Math.Max(0, Math.Min(count - 1, idx));
        }
    }

    /// <summary>
    /// Grants one random blind-box buff upon eating SM_IceboxNutrientPaste.
    /// Replaces any previously active Icebox blind-box buff so pawns cannot stack all 12 simultaneously.
    /// </summary>
    public sealed class IngestionOutcomeDoer_SMIceboxRandomBuff : IngestionOutcomeDoer
    {
        protected override void DoIngestionOutcomeSpecial(Pawn pawn, Thing ingested, int ingestedCount)
        {
            try
            {
                if (pawn == null || pawn.Dead || pawn.health?.hediffSet == null) return;
                if (pawn.RaceProps == null || !pawn.RaceProps.Humanlike) return;

                List<HediffDef> pool = new List<HediffDef>(16);
                SMIceboxBuffRegistry.CollectResolvedBuffs(pool);
                if (pool.Count == 0) return;

                // Remove any prior Icebox blind-box buff to enforce single-slot non-stacking balance.
                List<Hediff> existing = pawn.health.hediffSet.hediffs;
                for (int i = existing.Count - 1; i >= 0; i--)
                {
                    Hediff h = existing[i];
                    if (h?.def != null && pool.Contains(h.def))
                    {
                        pawn.health.RemoveHediff(h);
                    }
                }

                int idx = SMIceboxBuffRegistry.SelectRandomIndex(pool.Count, Rand.Value);
                if (idx < 0) return;
                HediffDef chosen = pool[idx];
                Hediff applied = HediffMaker.MakeHediff(chosen, pawn);
                applied.Severity = 1.0f;
                pawn.health.AddHediff(applied);

                if (pawn.Spawned && pawn.Map != null && pawn.Map == Find.CurrentMap && !pawn.Position.Fogged(pawn.Map))
                {
                    MoteMaker.ThrowText(pawn.DrawPos, pawn.Map, chosen.LabelCap, new Color(0.34f, 0.94f, 0.96f), 2.4f);
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("IceboxRandomBuff", ex);
            }
        }
    }
}
