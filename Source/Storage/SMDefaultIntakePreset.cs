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
        internal bool IsMalformed;
        public bool HasAnyRule => !IsMalformed && (HasAllowedDefsSection || AllowedDefs.Count > 0 || DisallowedSpecialFilters.Count > 0);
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

        private static bool HasSelfClosingTag(string xml, string tagName)
        {
            string prefix = "<" + tagName;
            int idx = xml.IndexOf(prefix, StringComparison.Ordinal);
            while (idx >= 0)
            {
                int after = idx + prefix.Length;
                int close = xml.IndexOf('>', after);
                if (close > after && xml[close - 1] == '/')
                {
                    char next = xml[after];
                    if (next == '/' || char.IsWhiteSpace(next)) return true;
                }
                idx = xml.IndexOf(prefix, after, StringComparison.Ordinal);
            }
            return false;
        }

        // Lightweight zero-dependency single-root XML validator: rejects DTDs, truncated/unclosed tags,
        // mismatched tags, multiple sibling root elements, and unexpected root names.
        private static bool IsWellFormedXml(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml)) return false;
            var stack = new Stack<string>(8);
            int i = 0, len = xml.Length, rootCount = 0;
            string rootName = null;
            while (i < len)
            {
                int lt = xml.IndexOf('<', i);
                if (lt < 0)
                {
                    if (xml.IndexOf('>', i) >= 0) return false;
                    if (stack.Count == 0 && !string.IsNullOrWhiteSpace(xml.Substring(i))) return false;
                    break;
                }
                if (xml.IndexOf('>', i, lt - i) >= 0) return false;
                if (stack.Count == 0 && !string.IsNullOrWhiteSpace(xml.Substring(i, lt - i))) return false;
                if (lt + 1 >= len) return false;
                if (xml[lt + 1] == '?')
                {
                    int endPi = xml.IndexOf("?>", lt + 2, StringComparison.Ordinal);
                    if (endPi < 0) return false;
                    i = endPi + 2;
                    continue;
                }
                if (lt + 3 < len && xml[lt + 1] == '!' && xml[lt + 2] == '-' && xml[lt + 3] == '-')
                {
                    int endCmt = xml.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                    if (endCmt < 0) return false;
                    i = endCmt + 3;
                    continue;
                }
                int gt = xml.IndexOf('>', lt + 1);
                if (gt < 0) return false;
                if (xml.IndexOf('<', lt + 1, gt - lt - 1) >= 0) return false;
                string raw = xml.Substring(lt + 1, gt - lt - 1).Trim();
                if (raw.Length == 0 || raw[0] == '!') return false;
                if (raw[0] == '/')
                {
                    string closeName = raw.Substring(1).Trim();
                    if (stack.Count == 0 || !string.Equals(stack.Pop(), closeName, StringComparison.Ordinal)) return false;
                }
                else
                {
                    bool selfClose = raw[raw.Length - 1] == '/';
                    string body = selfClose ? raw.Substring(0, raw.Length - 1).TrimEnd() : raw;
                    int sp = body.IndexOfAny(new[] { ' ', '\t', '\r', '\n' });
                    string name = sp >= 0 ? body.Substring(0, sp) : body;
                    if (string.IsNullOrEmpty(name)) return false;
                    if (stack.Count == 0)
                    {
                        rootCount++;
                        if (rootCount > 1) return false;
                        rootName = name;
                    }
                    if (!selfClose) stack.Push(name);
                }
                i = gt + 1;
            }
            return rootCount == 1 && stack.Count == 0 &&
                (string.Equals(rootName, "smIntakeFilter", StringComparison.Ordinal) ||
                 string.Equals(rootName, "allowedDefs", StringComparison.Ordinal));
        }

        public static SMIntakePresetData ParsePresetXml(string xml)
        {
            SMIntakePresetData data = new SMIntakePresetData();
            if (string.IsNullOrWhiteSpace(xml)) return data;
            if (!IsWellFormedXml(xml))
            {
                data.IsMalformed = true;
                return data;
            }

            string allowed = ExtractInner(xml, "allowedDefs");
            data.HasAllowedDefsSection = allowed != null || HasSelfClosingTag(xml, "allowedDefs");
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

        public static ThingFilter BuildAllowAllCleanFilter()
        {
            ThingFilter filter = new ThingFilter();
            filter.SetAllowAll(null);
            for (int i = 0; i < FallbackDisallowedSpecials.Length; i++)
            {
                SpecialThingFilterDef sf = DefDatabase<SpecialThingFilterDef>.GetNamedSilentFail(FallbackDisallowedSpecials[i]);
                if (sf != null) filter.SetAllow(sf, false);
            }
            return filter;
        }

        public static ThingFilter BuildDefaultFilter()
        {
            string customXml = StorageMechanismMod.Settings?.customDefaultIntakePresetXml;
            bool hasCustom = !string.IsNullOrWhiteSpace(customXml);
            try
            {
                // Honor user-saved custom preset first; only when truly unconfigured use Allow-All minus 10 exclusions.
                if (!hasCustom) return BuildAllowAllCleanFilter();
                SMIntakePresetData data = ParsePresetXml(customXml);
                if (!data.HasAnyRule)
                {
                    Log.Warning("[StorageMechanism] Custom intake preset XML could not be parsed; failing closed with restrictive filter.");
                    ThingFilter restricted = new ThingFilter();
                    restricted.SetDisallowAll();
                    return restricted;
                }

                ThingFilter filter = new ThingFilter();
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
                ThingFilter fallback = new ThingFilter();
                fallback.SetDisallowAll();
                return fallback;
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
