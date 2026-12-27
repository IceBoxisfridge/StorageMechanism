using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // In-session clipboard for copying & pasting Building_SMHopper spatial settings
    // (absorb radius and KeepStock; item filtering strictly follows the Main Core).
    public static class SMHopperClipboard
    {
        private static SMHopperFilterConfig copiedConfig;

        public static bool HasData => copiedConfig != null;

        public static void CopyFrom(Building_SMHopper hopper)
        {
            if (hopper?.FilterConfig == null) return;
            copiedConfig = CloneConfig(hopper.FilterConfig);
            Messages.Message("SM_HopperCopiedMsg".Translate(), hopper, MessageTypeDefOf.NeutralEvent, false);
        }

        public static bool PasteTo(Building_SMHopper hopper)
        {
            if (!HasData || hopper?.FilterConfig == null) return false;
            ApplyConfig(copiedConfig, hopper.FilterConfig);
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
