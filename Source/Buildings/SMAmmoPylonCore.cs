using System;
using System.Collections.Generic;
using System.Reflection;
using Verse;

namespace StorageMechanism
{
    public delegate bool SMExternalTurretSupplyHandler(MapComponent_StoragePool pool, Building turret, out int suppliedCount);

    // Neutral extension point for optional external turret-ammo compatibility modules.
    public static class SMAmmoCompatRegistry
    {
        private static readonly List<SMExternalTurretSupplyHandler> Handlers = new List<SMExternalTurretSupplyHandler>();

        public static int HandlerCount => Handlers.Count;

        public static void Register(SMExternalTurretSupplyHandler handler)
        {
            if (handler != null && !Handlers.Contains(handler))
            {
                Handlers.Add(handler);
            }
        }

        public static bool TrySupplyExtra(MapComponent_StoragePool pool, Building turret, out int suppliedCount)
        {
            suppliedCount = 0;
            if (pool == null || turret == null || Handlers.Count == 0) return false;
            for (int i = 0; i < Handlers.Count; i++)
            {
                try
                {
                    if (Handlers[i](pool, turret, out suppliedCount) && suppliedCount > 0)
                    {
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    Bootstrap.ReportError("SMAmmoCompatRegistry", ex);
                }
            }
            return false;
        }
    }

    // Pure, runtime-free decision math for SM_AmmoPylon unit tests.
    public static class SMAmmoPylonLogic
    {
        public const float DefaultSupplyRadius = 12.9f;
        public const float DefaultThreshold = 0.75f;
        public const float PipelineEmergencyFloor = 0.15f;
        public const int ScanIntervalTicks = 60;
        public const int MaxRefillsPerScan = 4;

        public static float ClampThreshold(float raw)
        {
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return DefaultThreshold;
            if (raw < 0.25f) return 0.25f;
            if (raw > 0.95f) return 0.95f;
            return raw;
        }

        public static float NextThreshold(float current)
        {
            if (current < 0.40f) return 0.50f;
            if (current < 0.65f) return 0.75f;
            if (current < 0.85f) return 0.90f;
            return 0.25f;
        }

        public static bool ShouldSupplyRefuelable(
            float fuelPct,
            float threshold,
            bool isFull,
            int needed,
            bool pipelineHasReserve,
            bool yieldToPipeline)
        {
            if (isFull || needed <= 0) return false;
            float limit = ClampThreshold(threshold);
            if (yieldToPipeline && pipelineHasReserve && fuelPct >= PipelineEmergencyFloor)
            {
                return false;
            }
            return fuelPct < limit;
        }

        public static bool ShouldSupplyMortar(bool alreadyLoaded, bool pipelineHasReserve, bool yieldToPipeline)
        {
            if (alreadyLoaded) return false;
            return !(yieldToPipeline && pipelineHasReserve);
        }
    }

    // Soft-reflection detector for Reel's Turret Pipeline / ammo-specific PipeSystem networks.
    public static class SMTurretPipelineDetector
    {
        private static readonly Dictionary<Type, PropertyInfo> PipeNetPropCache = new Dictionary<Type, PropertyInfo>();
        private static readonly Dictionary<Type, PropertyInfo> StoredPropCache = new Dictionary<Type, PropertyInfo>();
        private static readonly Dictionary<Type, PropertyInfo> DefPropCache = new Dictionary<Type, PropertyInfo>();

        public static bool HasActiveAmmoPipeline(Building turret)
        {
            if (!SMFeatureGate.AmmoPipeline) return false;
            if (turret?.AllComps == null) return false;
            for (int i = 0; i < turret.AllComps.Count; i++)
            {
                ThingComp comp = turret.AllComps[i];
                if (comp == null) continue;
                Type t = comp.GetType();
                string fullName = t.FullName ?? t.Name;
                if (!LooksLikeAmmoPipeComp(fullName)) continue;

                PropertyInfo netProp = GetCachedProp(PipeNetPropCache, t, "PipeNet");
                if (netProp == null) continue;
                try
                {
                    object net = netProp.GetValue(comp);
                    if (net == null) continue;
                    // For generic PipeSystem comps, confirm the PipeNet def actually carries ammo/shells.
                    if (fullName.IndexOf("TurretPipeline", StringComparison.OrdinalIgnoreCase) < 0
                        && fullName.IndexOf("AmmoPipe", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        PropertyInfo defProp = GetCachedProp(DefPropCache, net.GetType(), "def");
                        Def netDef = defProp?.GetValue(net) as Def;
                        if (netDef == null || !LooksLikeAmmoPipeNetDef(netDef.defName)) continue;
                    }
                    PropertyInfo storedProp = GetCachedProp(StoredPropCache, net.GetType(), "Stored");
                    if (storedProp != null)
                    {
                        object val = storedProp.GetValue(net);
                        if (val != null && Convert.ToDouble(val) > 0.5)
                        {
                            return true;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.WarningOnce("[StorageMechanism] Turret pipeline reflection probe failed on " + fullName + ": " + ex.Message, 8821801);
                }
            }
            return false;
        }

        public static bool LooksLikeAmmoPipeComp(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return false;
            return typeName.IndexOf("TurretPipeline", StringComparison.OrdinalIgnoreCase) >= 0
                || typeName.IndexOf("PipeSystem.CompResource", StringComparison.OrdinalIgnoreCase) >= 0
                || typeName.IndexOf("AmmoPipe", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool LooksLikeAmmoPipeNetDef(string defName)
        {
            if (string.IsNullOrEmpty(defName)) return false;
            return defName.IndexOf("Ammo", StringComparison.OrdinalIgnoreCase) >= 0
                || defName.IndexOf("Shell", StringComparison.OrdinalIgnoreCase) >= 0
                || defName.IndexOf("Turret", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static PropertyInfo GetCachedProp(Dictionary<Type, PropertyInfo> cache, Type type, string propName)
        {
            if (cache.TryGetValue(type, out PropertyInfo prop)) return prop;
            prop = type.GetProperty(propName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            cache[type] = prop;
            return prop;
        }
    }
}
