using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public sealed class SMIntakePresetData
    {
        public readonly List<string> AllowedDefs = new List<string>(256);
        public readonly List<string> DisallowedSpecialFilters = new List<string>(16);
        public FloatRange HitPointsRange = FloatRange.ZeroToOne;
        public QualityRange QualityRange = QualityRange.All;
        public FloatRange MentalBreakRange = FloatRange.ZeroToOne;
        internal bool HasAllowedDefsSection;
        public bool HasAnyRule => HasAllowedDefsSection || AllowedDefs.Count > 0 || DisallowedSpecialFilters.Count > 0;
    }

    /// <summary>
    /// Loads and saves the mod's default map-wide intake ThingFilter preset.
    /// Reads user-saved preset from ModSettings first, falling back to the bundled
    /// Presets/DefaultIntakeFilter.xml exported from the player's configured save.
    /// Missing defs from unloaded optional mods are skipped silently (zero red errors).
    /// </summary>
    public static class SMDefaultIntakePreset
    {
        private static string ExtractInner(string xml, string tagName)
        {
            string open = "<" + tagName + ">";
            string close = "</" + tagName + ">";
            int s = xml.IndexOf(open, StringComparison.Ordinal);
            if (s < 0) return null;
            s += open.Length;
            int e = xml.IndexOf(close, s, StringComparison.Ordinal);
            return e >= s ? xml.Substring(s, e - s) : null;
        }

        private static void ExtractListItems(string block, List<string> dest)
        {
            if (string.IsNullOrEmpty(block)) return;
            int pos = 0;
            while (pos < block.Length)
            {
                int s = block.IndexOf("<li>", pos, StringComparison.Ordinal);
                if (s < 0) break;
                s += 4;
                int e = block.IndexOf("</li>", s, StringComparison.Ordinal);
                if (e < 0) break;
                string v = block.Substring(s, e - s).Trim();
                if (!string.IsNullOrEmpty(v)) dest.Add(v);
                pos = e + 5;
            }
        }

        public static SMIntakePresetData ParsePresetXml(string xml)
        {
            SMIntakePresetData data = new SMIntakePresetData();
            if (string.IsNullOrWhiteSpace(xml)) return data;

            string allowed = ExtractInner(xml, "allowedDefs");
            data.HasAllowedDefsSection = allowed != null;
            ExtractListItems(allowed, data.AllowedDefs);
            ExtractListItems(ExtractInner(xml, "disallowedSpecialFilters"), data.DisallowedSpecialFilters);
            data.HitPointsRange = ParseRange(ExtractInner(xml, "allowedHitPointsPercents"));
            data.MentalBreakRange = ParseRange(ExtractInner(xml, "allowedMentalBreakChance"));

            string qRaw = ExtractInner(xml, "allowedQualityLevels");
            if (!string.IsNullOrEmpty(qRaw))
            {
                string[] parts = qRaw.Trim().Split('~');
                if (parts.Length == 2
                    && Enum.TryParse(parts[0], true, out QualityCategory qMin)
                    && Enum.TryParse(parts[1], true, out QualityCategory qMax)
                    && Enum.IsDefined(typeof(QualityCategory), qMin)
                    && Enum.IsDefined(typeof(QualityCategory), qMax))
                {
                    if ((int)qMin > (int)qMax) { QualityCategory tmp = qMin; qMin = qMax; qMax = tmp; }
                    data.QualityRange = new QualityRange(qMin, qMax);
                }
            }

            return data;
        }

        private static FloatRange ParseRange(string raw)
        {
            string[] parts = raw?.Trim().Split('~');
            if (parts == null || parts.Length != 2 ||
                !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float lo) ||
                !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float hi) ||
                float.IsNaN(lo) || float.IsInfinity(lo) || float.IsNaN(hi) || float.IsInfinity(hi))
                return FloatRange.ZeroToOne;
            lo = Math.Max(0f, Math.Min(1f, lo));
            hi = Math.Max(0f, Math.Min(1f, hi));
            return new FloatRange(Math.Min(lo, hi), Math.Max(lo, hi));
        }

        private static readonly string[] FallbackDisallowedSpecials =
        {
            "AllowLargeCorpses", "AllowCorpsesColonist", "AllowCorpsesStranger", "AllowCorpsesSlave",
            "AllowCorpsesUnnatural", "AllowCorpsesMechFriendly", "AllowCorpsesMechEnemy",
            "AllowRotten", "AllowBiocodedWeapons", "AllowDeadmansApparel"
        };

        public static string ReadBundledPresetXml()
        {
            string root = StorageMechanismMod.ModRootDir;
            if (string.IsNullOrEmpty(root)) return null;
            string path = Path.Combine(root, "Presets", "DefaultIntakeFilter.xml");
            if (!File.Exists(path)) return null;
            try { return File.ReadAllText(path, Encoding.UTF8); }
            catch (Exception ex) { Bootstrap.ReportError("SMDefaultIntakePreset.Read", ex); return null; }
        }

        public static ThingFilter BuildDefaultFilter()
        {
            try
            {
                SMIntakePresetData data = ParsePresetXml(StorageMechanismMod.Settings?.customDefaultIntakePresetXml);
                if (!data.HasAnyRule) data = ParsePresetXml(ReadBundledPresetXml());

                ThingFilter filter = new ThingFilter();
                if (!data.HasAnyRule)
                {
                    // Fail-Closed fallback: never silently allow rotten/corpses/biocoded/tainted if preset XML is unavailable.
                    filter.SetAllowAll(null);
                    for (int i = 0; i < FallbackDisallowedSpecials.Length; i++)
                    {
                        SpecialThingFilterDef sf = DefDatabase<SpecialThingFilterDef>.GetNamedSilentFail(FallbackDisallowedSpecials[i]);
                        if (sf != null) filter.SetAllow(sf, false);
                    }
                    return filter;
                }

                filter.SetDisallowAll();
                for (int i = 0; i < data.AllowedDefs.Count; i++)
                {
                    ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(data.AllowedDefs[i]);
                    if (def != null) filter.SetAllow(def, true);
                }

                HashSet<string> disallowed = new HashSet<string>(data.DisallowedSpecialFilters, StringComparer.Ordinal);
                List<SpecialThingFilterDef> allSpecials = DefDatabase<SpecialThingFilterDef>.AllDefsListForReading;
                for (int i = 0; i < allSpecials.Count; i++)
                {
                    SpecialThingFilterDef sf = allSpecials[i];
                    if (sf != null) filter.SetAllow(sf, !disallowed.Contains(sf.defName));
                }

                filter.AllowedHitPointsPercents = data.HitPointsRange;
                filter.AllowedMentalBreakChance = data.MentalBreakRange;
                filter.AllowedQualityLevels = data.QualityRange;
                return filter;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("SMDefaultIntakePreset.Build", ex);
                return null;
            }
        }

        public static string SerializeFilter(ThingFilter filter)
        {
            if (filter == null) return string.Empty;
            StringBuilder sb = new StringBuilder(4096);
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            sb.AppendLine("<smIntakeFilter>");

            sb.AppendLine("  <disallowedSpecialFilters>");
            List<SpecialThingFilterDef> allSpecials = DefDatabase<SpecialThingFilterDef>.AllDefsListForReading;
            for (int i = 0; i < allSpecials.Count; i++)
            {
                SpecialThingFilterDef sf = allSpecials[i];
                if (sf != null && !filter.Allows(sf))
                {
                    sb.Append("    <li>").Append(sf.defName).AppendLine("</li>");
                }
            }
            sb.AppendLine("  </disallowedSpecialFilters>");

            sb.AppendLine("  <allowedDefs>");
            foreach (ThingDef def in filter.AllowedThingDefs)
            {
                if (def != null && !string.IsNullOrEmpty(def.defName))
                {
                    sb.Append("    <li>").Append(def.defName).AppendLine("</li>");
                }
            }
            sb.AppendLine("  </allowedDefs>");

            FloatRange hp = filter.AllowedHitPointsPercents;
            sb.Append("  <allowedHitPointsPercents>")
              .Append(hp.min.ToString("0.###", CultureInfo.InvariantCulture))
              .Append('~')
              .Append(hp.max.ToString("0.###", CultureInfo.InvariantCulture))
              .AppendLine("</allowedHitPointsPercents>");

            FloatRange mental = filter.AllowedMentalBreakChance;
            sb.Append("  <allowedMentalBreakChance>")
              .Append(mental.min.ToString("R", CultureInfo.InvariantCulture)).Append('~')
              .Append(mental.max.ToString("R", CultureInfo.InvariantCulture))
              .AppendLine("</allowedMentalBreakChance>");

            QualityRange qr = filter.AllowedQualityLevels;
            sb.Append("  <allowedQualityLevels>")
              .Append(qr.min)
              .Append('~')
              .Append(qr.max)
              .AppendLine("</allowedQualityLevels>");

            sb.AppendLine("</smIntakeFilter>");
            return sb.ToString();
        }

        public static bool SaveAsDefaultPreset(ThingFilter filter)
        {
            if (filter == null || StorageMechanismMod.Settings == null) return false;
            try
            {
                string xml = SerializeFilter(filter);
                StorageMechanismMod.Settings.customDefaultIntakePresetXml = xml;
                StorageMechanismMod.Instance?.WriteSettings();
                return true;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("SMDefaultIntakePreset.Save", ex);
                return false;
            }
        }
    }
}
