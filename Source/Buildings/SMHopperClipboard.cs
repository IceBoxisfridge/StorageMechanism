using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // In-session clipboard for copying & pasting advanced Building_SMHopper configurations
    // (radius, tainted/biocoded flags, quality/HP ranges, KeepStock, and local ThingFilter).
    public static class SMHopperClipboard
    {
        private static SMHopperFilterConfig copiedConfig;
        private static ThingFilter copiedFilter;

        public static bool HasData => copiedConfig != null;

        public static void CopyFrom(Building_SMHopper hopper)
        {
            if (hopper?.FilterConfig == null) return;
            copiedConfig = CloneConfig(hopper.FilterConfig);
            StorageSettings ss = hopper.GetStoreSettings();
            if (ss?.filter != null)
            {
                copiedFilter = new ThingFilter();
                copiedFilter.CopyAllowancesFrom(ss.filter);
            }
            else
            {
                copiedFilter = null;
            }
            Messages.Message("SM_HopperCopiedMsg".Translate(), hopper, MessageTypeDefOf.NeutralEvent, false);
        }

        public static bool PasteTo(Building_SMHopper hopper)
        {
            if (!HasData || hopper?.FilterConfig == null) return false;
            ApplyConfig(copiedConfig, hopper.FilterConfig);
            if (copiedFilter != null && hopper.GetStoreSettings()?.filter != null)
            {
                hopper.GetStoreSettings().filter.CopyAllowancesFrom(copiedFilter);
            }
            Messages.Message("SM_HopperPastedMsg".Translate(), hopper, MessageTypeDefOf.PositiveEvent, false);
            return true;
        }

        public static SMHopperFilterConfig CloneConfig(SMHopperFilterConfig src)
        {
            SMHopperFilterConfig dst = new SMHopperFilterConfig();
            ApplyConfig(src, dst);
            return dst;
        }

        public static void ApplyConfig(SMHopperFilterConfig src, SMHopperFilterConfig dst)
        {
            if (src == null || dst == null) return;
            dst.absorbRadius = src.absorbRadius;
            dst.disallowTainted = src.disallowTainted;
            dst.disallowBiocoded = src.disallowBiocoded;
            dst.minQuality = src.minQuality;
            dst.maxQuality = src.maxQuality;
            dst.minHitPointsPct = src.minHitPointsPct;
            dst.maxHitPointsPct = src.maxHitPointsPct;
            dst.keepStockCount = src.keepStockCount;
            dst.Clamp();
        }

        internal static void ClearForTest()
        {
            copiedConfig = null;
            copiedFilter = null;
        }

        public static Command_Action CreateCopyGizmo(Building_SMHopper hopper) => new Command_Action
        {
            defaultLabel = "SM_HopperCopyLabel".Translate(),
            defaultDesc = "SM_HopperCopyDesc".Translate(),
            icon = ContentFinder<Texture2D>.Get("UI/Commands/CopySettings", false) ?? BaseContent.BadTex,
            action = () => CopyFrom(hopper)
        };

        public static Command_Action CreatePasteGizmo(Building_SMHopper hopper) => new Command_Action
        {
            defaultLabel = "SM_HopperPasteLabel".Translate(),
            defaultDesc = "SM_HopperPasteDesc".Translate(),
            icon = ContentFinder<Texture2D>.Get("UI/Commands/PasteSettings", false) ?? BaseContent.BadTex,
            action = () => PasteTo(hopper)
        };
    }
}
