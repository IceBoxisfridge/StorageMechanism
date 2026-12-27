using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public enum SMHopperRejectReason
    {
        None = 0,
        EmergencySilent,
        CombatDefenseFrozen,
        ForeignStorageCell,
        BuildingOccupiedCell,
        Forbidden,
        ReservedByPawn,
        TaintedApparel,
        BiocodedWeapon,
        QualityOutOfRange,
        HitPointsOutOfRange,
        StorageFilterDisallowed,
        ReabsorbLeaseActive,
        KeepStockReserved,
        PoolFull,
        MapFilterDisallowed
    }

    public sealed class SMHopperRejectEntry
    {
        public string ItemLabel;
        public SMHopperRejectReason Reason;
        public int DetailInt;
        public IntVec3 Cell;
    }

    public sealed class SMHopperFilterConfig : IExposable
    {
        public const int MinRadius = 0;
        public const int MaxRadius = 5;
        public const int MinKeepStock = 0;
        public const int MaxKeepStock = 9999;

        public int absorbRadius = 0;
        public bool disallowTainted = true;
        public bool disallowBiocoded = true;
        public QualityCategory minQuality = QualityCategory.Awful;
        public QualityCategory maxQuality = QualityCategory.Legendary;
        public float minHitPointsPct = 0f;
        public float maxHitPointsPct = 1f;
        public int keepStockCount = 0;

        public void Clamp()
        {
            absorbRadius = Math.Max(MinRadius, Math.Min(MaxRadius, absorbRadius));
            keepStockCount = Math.Max(MinKeepStock, Math.Min(MaxKeepStock, keepStockCount));
            if (float.IsNaN(minHitPointsPct) || float.IsInfinity(minHitPointsPct)) minHitPointsPct = 0f;
            if (float.IsNaN(maxHitPointsPct) || float.IsInfinity(maxHitPointsPct)) maxHitPointsPct = 1f;
            minHitPointsPct = Math.Max(0f, Math.Min(1f, minHitPointsPct));
            maxHitPointsPct = Math.Max(minHitPointsPct, Math.Max(0f, Math.Min(1f, maxHitPointsPct)));
            if (!Enum.IsDefined(typeof(QualityCategory), minQuality)) minQuality = QualityCategory.Awful;
            if (!Enum.IsDefined(typeof(QualityCategory), maxQuality)) maxQuality = QualityCategory.Legendary;
            if (minQuality > maxQuality) maxQuality = minQuality;
        }

        public void ResetToDefaults()
        {
            absorbRadius = 0;
            disallowTainted = true;
            disallowBiocoded = true;
            minQuality = QualityCategory.Awful;
            maxQuality = QualityCategory.Legendary;
            minHitPointsPct = 0f;
            maxHitPointsPct = 1f;
            keepStockCount = 0;
        }

        // Runtime view when item filtering is delegated strictly to the Main Core's map-wide filter.
        public SMHopperFilterConfig ForCoreDelegation()
        {
            Clamp();
            return new SMHopperFilterConfig { absorbRadius = absorbRadius, disallowTainted = false, disallowBiocoded = false, minQuality = QualityCategory.Awful, maxQuality = QualityCategory.Legendary, minHitPointsPct = 0f, maxHitPointsPct = 1f, keepStockCount = keepStockCount };
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref absorbRadius, "absorbRadius", 0);
            Scribe_Values.Look(ref disallowTainted, "disallowTainted", true);
            Scribe_Values.Look(ref disallowBiocoded, "disallowBiocoded", true);
            Scribe_Values.Look(ref minQuality, "minQuality", QualityCategory.Awful);
            Scribe_Values.Look(ref maxQuality, "maxQuality", QualityCategory.Legendary);
            Scribe_Values.Look(ref minHitPointsPct, "minHitPointsPct", 0f);
            Scribe_Values.Look(ref maxHitPointsPct, "maxHitPointsPct", 1f);
            Scribe_Values.Look(ref keepStockCount, "keepStockCount", 0);
            Clamp();
        }
    }

    public struct SMHopperItemFacts
    {
        public bool IsRangeCell;
        public bool IsForeignStorageCell;
        public bool IsBuildingOccupiedCell;
        public bool IsForbidden;
        public bool IsReservedByPawn;
        public bool IsTaintedApparel;
        public bool IsBiocoded;
        public bool IsBiocodedWhitelisted;
        public bool HasQuality;
        public QualityCategory Quality;
        public bool UsesHitPoints;
        public float HitPointsPct;
        public bool AllowedByStorageFilter;
        public bool HasReabsorbLease;
        public int LeaseSecondsRemaining;
        public int StackCount;
        public int GroundDefTotal;
        public int PoolAcceptableCount;
    }

    public struct SMHopperEvalResult
    {
        public bool Accepted;
        public int AbsorbCount;
        public SMHopperRejectReason Reason;
        public int DetailInt;
    }

    public static class SMHopperFilterEvaluator
    {
        public static int EffectiveRadius(int configuredRadius, bool tier2Unlocked)
        {
            if (!tier2Unlocked)
            {
                return 0;
            }
            return Math.Max(SMHopperFilterConfig.MinRadius, Math.Min(SMHopperFilterConfig.MaxRadius, configuredRadius));
        }

        private static SMHopperEvalResult Reject(SMHopperRejectReason reason, int detail = 0)
        {
            return new SMHopperEvalResult
            {
                Accepted = false,
                AbsorbCount = 0,
                Reason = reason,
                DetailInt = detail
            };
        }

        public static SMHopperEvalResult Evaluate(SMHopperFilterConfig cfg, SMReadinessMode mode, SMHopperItemFacts f)
        {
            if (cfg == null)
            {
                cfg = new SMHopperFilterConfig();
            }
            cfg.Clamp();

            if (!SMReadinessLogic.AllowsHopperContactAbsorb(mode))
            {
                return Reject(SMHopperRejectReason.EmergencySilent);
            }
            if (f.IsRangeCell && !SMReadinessLogic.AllowsHopperRangeAbsorb(mode))
            {
                return Reject(SMHopperRejectReason.CombatDefenseFrozen);
            }
            if (f.IsRangeCell && f.IsForeignStorageCell)
            {
                return Reject(SMHopperRejectReason.ForeignStorageCell);
            }
            if (f.IsRangeCell && f.IsBuildingOccupiedCell)
            {
                return Reject(SMHopperRejectReason.BuildingOccupiedCell);
            }
            if (f.IsForbidden)
            {
                return Reject(SMHopperRejectReason.Forbidden);
            }
            if (f.IsReservedByPawn)
            {
                return Reject(SMHopperRejectReason.ReservedByPawn);
            }
            if (cfg.disallowTainted && f.IsTaintedApparel)
            {
                return Reject(SMHopperRejectReason.TaintedApparel);
            }
            if (cfg.disallowBiocoded && f.IsBiocoded && !f.IsBiocodedWhitelisted)
            {
                return Reject(SMHopperRejectReason.BiocodedWeapon);
            }
            if (f.HasQuality && (f.Quality < cfg.minQuality || f.Quality > cfg.maxQuality))
            {
                return Reject(SMHopperRejectReason.QualityOutOfRange);
            }
            if (f.UsesHitPoints && (f.HitPointsPct < cfg.minHitPointsPct - 0.0001f || f.HitPointsPct > cfg.maxHitPointsPct + 0.0001f))
            {
                return Reject(SMHopperRejectReason.HitPointsOutOfRange);
            }
            if (!f.AllowedByStorageFilter)
            {
                return Reject(SMHopperRejectReason.StorageFilterDisallowed);
            }
            if (f.HasReabsorbLease)
            {
                return Reject(SMHopperRejectReason.ReabsorbLeaseActive, Math.Max(1, f.LeaseSecondsRemaining));
            }

            int want = f.StackCount;
            if (want <= 0)
            {
                return Reject(SMHopperRejectReason.PoolFull);
            }
            if (cfg.keepStockCount > 0)
            {
                int excess = f.GroundDefTotal - cfg.keepStockCount;
                if (excess <= 0)
                {
                    return Reject(SMHopperRejectReason.KeepStockReserved, cfg.keepStockCount);
                }
                want = Math.Min(want, excess);
            }
            if (f.PoolAcceptableCount <= 0)
            {
                return Reject(SMHopperRejectReason.PoolFull);
            }
            int finalCount = Math.Min(want, f.PoolAcceptableCount);
            if (finalCount <= 0)
            {
                return Reject(SMHopperRejectReason.PoolFull);
            }
            return new SMHopperEvalResult
            {
                Accepted = true,
                AbsorbCount = finalCount,
                Reason = SMHopperRejectReason.None,
                DetailInt = 0
            };
        }

        public static string FormatReason(SMHopperRejectReason reason, int detailInt)
        {
            switch (reason)
            {
                case SMHopperRejectReason.EmergencySilent:
                    return "SM_RejectEmergencySilent".Translate();
                case SMHopperRejectReason.CombatDefenseFrozen:
                    return "SM_RejectCombatDefense".Translate();
                case SMHopperRejectReason.ForeignStorageCell:
                    return "SM_RejectForeignStorage".Translate();
                case SMHopperRejectReason.BuildingOccupiedCell:
                    return "SM_RejectBuildingCell".Translate();
                case SMHopperRejectReason.Forbidden:
                    return "SM_RejectForbidden".Translate();
                case SMHopperRejectReason.ReservedByPawn:
                    return "SM_RejectReserved".Translate();
                case SMHopperRejectReason.TaintedApparel:
                    return "SM_RejectTainted".Translate();
                case SMHopperRejectReason.BiocodedWeapon:
                    return "SM_RejectBiocoded".Translate();
                case SMHopperRejectReason.QualityOutOfRange:
                    return "SM_RejectQuality".Translate();
                case SMHopperRejectReason.HitPointsOutOfRange:
                    return "SM_RejectHitPoints".Translate();
                case SMHopperRejectReason.MapFilterDisallowed:
                    return "SM_MapFilterRejected".Translate();
                case SMHopperRejectReason.StorageFilterDisallowed:
                    return "SM_RejectStorageFilter".Translate();
                case SMHopperRejectReason.ReabsorbLeaseActive:
                    return "SM_RejectReabsorbLease".Translate(Math.Max(1, detailInt));
                case SMHopperRejectReason.KeepStockReserved:
                    return "SM_RejectKeepStock".Translate(Math.Max(0, detailInt));
                case SMHopperRejectReason.PoolFull:
                    return "SM_RejectPoolFull".Translate();
                default:
                    return string.Empty;
            }
        }
    }

    // S28 mech heavy-weapon biocoded whitelist registry (open for extension without editing hopper code).
    public static class SMBiocodedWhitelist
    {
        private static readonly List<Func<Thing, bool>> predicates = new List<Func<Thing, bool>>();
        private static readonly HashSet<string> whitelistedDefNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static void RegisterPredicate(Func<Thing, bool> predicate)
        {
            if (predicate != null && !predicates.Contains(predicate))
            {
                predicates.Add(predicate);
            }
        }

        public static void RegisterDefName(string defName)
        {
            if (!string.IsNullOrWhiteSpace(defName))
            {
                whitelistedDefNames.Add(defName.Trim());
            }
        }

        public static bool IsDefNameWhitelisted(string defName)
        {
            return !string.IsNullOrEmpty(defName) && whitelistedDefNames.Contains(defName);
        }

        internal static void ClearForTest()
        {
            predicates.Clear();
            whitelistedDefNames.Clear();
        }

        public static bool IsWhitelisted(Thing item)
        {
            if (item == null)
            {
                return false;
            }
            if (item.def != null && IsDefNameWhitelisted(item.def.defName))
            {
                return true;
            }
            for (int i = 0; i < predicates.Count; i++)
            {
                try
                {
                    if (predicates[i](item))
                    {
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    Bootstrap.ReportError("SMBiocodedWhitelist", ex);
                }
            }
            return false;
        }
    }

    public static partial class SMForeignStorageDetector
    {
        public static bool IsForeignStorageName(string typeOrDefName)
        {
            if (string.IsNullOrEmpty(typeOrDefName))
            {
                return false;
            }
            return typeOrDefName.IndexOf("MagicStorage", StringComparison.OrdinalIgnoreCase) >= 0
                || typeOrDefName.IndexOf("VoidVault", StringComparison.OrdinalIgnoreCase) >= 0
                || typeOrDefName.StartsWith("MS_", StringComparison.OrdinalIgnoreCase)
                || typeOrDefName.StartsWith("VV_", StringComparison.OrdinalIgnoreCase)
                || SMExternalCompatLogic.IsVfeFactoryOrPipeTypeName(typeOrDefName);
        }

        private static bool IsActiveForeignStorageName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return (SMFeatureGate.Active("mjcg.magicstorage") && (name.IndexOf("MagicStorage", StringComparison.OrdinalIgnoreCase) >= 0 || name.StartsWith("MS_", StringComparison.OrdinalIgnoreCase)))
                || (SMFeatureGate.VoidVault && (name.IndexOf("VoidVault", StringComparison.OrdinalIgnoreCase) >= 0 || name.StartsWith("VV_", StringComparison.OrdinalIgnoreCase)))
                || (SMFeatureGate.Factories && SMExternalCompatLogic.IsVfeFactoryOrPipeTypeName(name));
        }

        public static bool IsForeignStorageBuilding(Building b)
        {
            if (b == null || Compat_MinesAndRimefeller.IsRimefellerOutputBay(b))
            {
                return false;
            }
            if (b is Building_Storage || b is ISMTerminal || b is Building_SMStorageUnit || b is Building_WorkTable ||
                (b.GetType().FullName == "Fortified.Building_MechCapsule" && SMFeatureGate.MechStorage))
            {
                return true;
            }
            if (IsActiveForeignStorageName(b.def != null ? b.def.defName : null)
                || IsActiveForeignStorageName(b.GetType().FullName))
            {
                return true;
            }
            List<ThingComp> comps = b.AllComps;
            if (comps != null)
            {
                for (int i = 0; i < comps.Count; i++)
                {
                    if (SMFeatureGate.Factories && comps[i] != null && SMExternalCompatLogic.IsVfeFactoryOrPipeTypeName(comps[i].GetType().FullName))
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }

    internal static class SMHopperHaulGuard
    {
        public static bool AllowsHaulItem(Building_SMHopper hopper, SMHopperFilterConfig cfg, Thing item, MapComponent_StoragePool pool)
        {
            if (hopper == null || !hopper.IsActive || cfg == null || item == null || item.Destroyed || item.stackCount <= 0 || pool == null || !pool.AllowsHopperContactAbsorb) return false;
            if (!pool.AllowsIntake(item) || pool.IsProtectedFromReabsorb(item)) return false;
            StorageSettings ss = hopper.GetStoreSettings();
            bool hasQ = item.TryGetQuality(out QualityCategory q);
            bool usesHp = item.def != null && item.def.useHitPoints && item.MaxHitPoints > 0;
            bool bio = CompBiocodable.IsBiocoded(item);
            int projectedGround = item.stackCount;
            if (cfg.keepStockCount > 0 && hopper.Map != null && item.def != null)
            {
                foreach (IntVec3 c in hopper.AllSlotCells())
                {
                    List<Thing> tl = c.GetThingList(hopper.Map);
                    for (int i = 0; i < tl.Count; i++)
                        if (tl[i] != null && tl[i] != item && tl[i].def == item.def && !tl[i].Destroyed && !tl[i].IsForbidden(Faction.OfPlayer))
                            projectedGround = SMCapacityMath.ClampToInt((long)projectedGround + tl[i].stackCount);
                }
            }
            bool bioWhitelisted = bio && SMBiocodedWhitelist.IsWhitelisted(item);
            bool allowedByStore = ss == null || ss.AllowedToAccept(item) || (bioWhitelisted && (hopper.GetParentStoreSettings()?.AllowedToAccept(item) ?? true));
            SMHopperItemFacts f = new SMHopperItemFacts { IsTaintedApparel = item is Apparel ap && ap.WornByCorpse, IsBiocoded = bio, IsBiocodedWhitelisted = bioWhitelisted, HasQuality = hasQ, Quality = q, UsesHitPoints = usesHp, HitPointsPct = usesHp ? (float)item.HitPoints / item.MaxHitPoints : 1f, AllowedByStorageFilter = allowedByStore, StackCount = item.stackCount, GroundDefTotal = projectedGround, PoolAcceptableCount = pool.ComputeAcceptableCount(item) };
            return SMHopperFilterEvaluator.Evaluate(cfg.ForCoreDelegation(), pool.ReadinessMode, f).Accepted;
        }
    }

    public static partial class SMForeignStorageDetector
    {

        public static void ClassifyRangeCell(
            Map map,
            IntVec3 cell,
            Building_SMHopper self,
            out bool isForeignStorage,
            out bool isBuildingOccupied)
        {
            isForeignStorage = false;
            isBuildingOccupied = false;
            if (map == null || !cell.InBounds(map))
            {
                return;
            }

            List<Thing> things = cell.GetThingList(map);
            for (int i = 0; i < things.Count; i++)
            {
                if (things[i] is MinifiedThing packed && packed.InnerThing?.GetType().FullName == "Fortified.Building_MechCapsule"
                    && SMFeatureGate.MechStorage) { isForeignStorage = true; return; }
                Building b = things[i] as Building;
                if (b == null || b == self)
                {
                    continue;
                }
                if (Compat_MinesAndRimefeller.IsRimefellerOutputBay(b)) continue;
                if (IsForeignStorageBuilding(b))
                {
                    isForeignStorage = true;
                }
                if (b.def != null
                    && b.def.altitudeLayer != AltitudeLayer.Conduits
                    && b.def.altitudeLayer != AltitudeLayer.FloorEmplacement
                    && b.def.altitudeLayer != AltitudeLayer.Floor
                    && !(b is Frame))
                {
                    isBuildingOccupied = true;
                }
            }

            if (isForeignStorage)
            {
                return;
            }

            // Detect Magic Storage / VoidVault / SM Terminal output interaction cells adjacent to this cell.
            for (int d = 0; d < GenAdj.CardinalDirections.Length; d++)
            {
                IntVec3 neighbor = cell + GenAdj.CardinalDirections[d];
                if (!neighbor.InBounds(map))
                {
                    continue;
                }
                List<Thing> neighborThings = neighbor.GetThingList(map);
                for (int i = 0; i < neighborThings.Count; i++)
                {
                    Building b = neighborThings[i] as Building;
                    if (b == null || b == self || b.def == null) continue;
                    ISMTerminal terminal = SMTerminalResolver.Resolve(b);
                    if ((terminal != null && (self != null || b is ISMTerminal) && terminal.DropCell == cell) ||
                        (b.def.hasInteractionCell && b.InteractionCell == cell && IsForeignStorageBuilding(b)))
                    {
                        isForeignStorage = true;
                        return;
                    }
                }
            }
        }
    }
}
