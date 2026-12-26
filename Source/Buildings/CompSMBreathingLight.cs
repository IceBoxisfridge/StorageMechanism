using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed class CompProperties_SMBreathingLight : CompProperties
    {
        public string texPath;
        public bool directional = false;
        public Vector2 drawSize = Vector2.one;
        public float pulsePeriod = 3.2f;
        public float warningPulsePeriod = 1.6f;
        public float minAlpha = 0.35f;
        public float maxAlpha = 0.95f;
        public float warningFillRatio = 0.90f;
        public float altitudeOffset = 0.04f;
        public Color normalColor = new Color(0.28f, 0.92f, 0.84f, 1f);
        public Color warningColor = new Color(0.96f, 0.68f, 0.18f, 1f);

        public CompProperties_SMBreathingLight()
        {
            compClass = typeof(CompSMBreathingLight);
        }
    }

    // Renders a zero-allocation emissive breathing-light overlay (_light.png) on active
    // StorageMechanism buildings. Dark when unpowered/offline, smooth cyan breathing when
    // powered, amber faster pulse when map pool >= 90% full, and ready for S34 custom tint.
    public sealed class CompSMBreathingLight : ThingComp
    {
        private const int AlphaSteps = 16;

        private static readonly HashSet<string> ValidPaths = new HashSet<string>();
        private static readonly HashSet<string> MissingPaths = new HashSet<string>();

        private CompPowerTrader powerComp;
        private CompFlickable flickComp;
        private string cachedSinglePath;
        private string[] cachedDirPaths;
        private int lastStatusTick;
        private bool cachedWarningState;
        private bool drawFaulted;

        private bool hasCustomColor;
        private Color customColor = Color.white;

        public CompProperties_SMBreathingLight Props => (CompProperties_SMBreathingLight)props;

        // Optional RGB override for future S34 skin/LED tinting (alpha is driven by breathing wave).
        public Color? CustomColorOverride
        {
            get => hasCustomColor ? (Color?)customColor : null;
            set
            {
                if (value.HasValue)
                {
                    hasCustomColor = true;
                    customColor = value.Value;
                }
                else
                {
                    hasCustomColor = false;
                }
            }
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            powerComp = parent.GetComp<CompPowerTrader>();
            flickComp = parent.GetComp<CompFlickable>();
            drawFaulted = false;
            int stagger = parent != null ? Math.Abs(parent.thingIDNumber) % 30 : 0;
            lastStatusTick = -30 - stagger;

            string basePath = Props != null ? Props.texPath : null;
            if (!string.IsNullOrEmpty(basePath))
            {
                if (Props.directional)
                {
                    cachedDirPaths = new[]
                    {
                        basePath + "_north_light",
                        basePath + "_east_light",
                        basePath + "_south_light",
                        basePath + "_west_light"
                    };
                    cachedSinglePath = null;
                }
                else
                {
                    cachedSinglePath = basePath + "_light";
                    cachedDirPaths = null;
                }
            }
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref hasCustomColor, "smLightHasCustomColor", false);
            if (hasCustomColor || Scribe.mode == LoadSaveMode.LoadingVars)
            {
                Scribe_Values.Look(ref customColor, "smLightCustomColor", Color.white);
            }
        }

        private bool IsBuildingActive()
        {
            if (parent == null || !parent.Spawned || parent.Destroyed || parent.Map == null)
            {
                return false;
            }
            if (parent is Building_SMStorageUnit unit) return unit.IsActive;
            if (parent is Building_SMDecoyCore decoy) return decoy.IsTaunting;
            if (parent is Building_SMMechModBay bay) return bay.IsActive;
            if (parent is Building_SMHopper hopper) return hopper.IsActive;
            if (parent is Building_SMTerminal terminal) return terminal.IsActive;
            bool powered = (powerComp == null || powerComp.PowerOn) && (flickComp == null || flickComp.SwitchIsOn);
            return powered && parent.Faction == Faction.OfPlayer && !FireUtility.IsBurning(parent);
        }

        private bool IsPoolNearFull()
        {
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (now - lastStatusTick >= 30 || now < lastStatusTick)
            {
                lastStatusTick = now;
                cachedWarningState = false;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(parent.Map);
                if (pool != null && !pool.HasInfiniteCapacity)
                {
                    pool.GetTotalSlotStats(out long used, out long total);
                    if (total > 0L && (double)used / (double)total >= Props.warningFillRatio)
                    {
                        cachedWarningState = true;
                    }
                }
            }
            return cachedWarningState;
        }

        private string ResolveTexPath()
        {
            if (Props == null)
            {
                return null;
            }
            if (!Props.directional)
            {
                return cachedSinglePath;
            }
            if (cachedDirPaths == null)
            {
                return null;
            }
            int idx = parent.Rotation.AsInt;
            return (idx >= 0 && idx < 4) ? cachedDirPaths[idx] : cachedDirPaths[2];
        }

        private static bool HasValidTexture(string path)
        {
            if (string.IsNullOrEmpty(path) || MissingPaths.Contains(path))
            {
                return false;
            }
            if (ValidPaths.Contains(path))
            {
                return true;
            }
            Texture2D tex = ContentFinder<Texture2D>.Get(path, false);
            if (tex == null)
            {
                MissingPaths.Add(path);
                return false;
            }
            ValidPaths.Add(path);
            return true;
        }

        public override void PostDraw()
        {
            if (drawFaulted || !IsBuildingActive())
            {
                return;
            }
            if (parent.Map != Find.CurrentMap || parent.Position.Fogged(parent.Map))
            {
                return;
            }
            try
            {
                string path = ResolveTexPath();
                if (!HasValidTexture(path))
                {
                    return;
                }

                Vector2 size = Props.drawSize;
                if (size.x <= 0f || size.y <= 0f)
                {
                    return;
                }
                if (parent.Rotation.IsHorizontal && Mathf.Abs(size.x - size.y) > 0.001f)
                {
                    size = new Vector2(size.y, size.x);
                }

                bool warning = IsPoolNearFull() ||
                    (parent is Building_SMStorageUnit su && (su.IsRunningOnSupercapacitor || su.IsOverloadThrottled));
                float period = warning ? Props.warningPulsePeriod : Props.pulsePeriod;
                if (period < 0.2f) period = 0.2f;

                float phase = (parent.thingIDNumber % 37) * 0.17f;
                float wave = 0.5f + 0.5f * Mathf.Sin((Time.realtimeSinceStartup / period) * Mathf.PI * 2f + phase);
                float rawAlpha = Mathf.Lerp(Props.minAlpha, Props.maxAlpha, wave);
                float qAlpha = Mathf.Clamp01(Mathf.Round(rawAlpha * AlphaSteps) / AlphaSteps);

                Color baseColor = warning
                    ? Props.warningColor
                    : (hasCustomColor ? customColor : SMVisualThemeService.ResolveActiveLedColor(Props.normalColor));
                // Quantize RGB channels to keep MaterialPool variants strictly bounded across custom LED changes.
                float qr = Mathf.Clamp01(Mathf.Round(baseColor.r * 8f) / 8f);
                float qg = Mathf.Clamp01(Mathf.Round(baseColor.g * 8f) / 8f);
                float qb = Mathf.Clamp01(Mathf.Round(baseColor.b * 8f) / 8f);
                Color finalColor = new Color(qr, qg, qb, qAlpha);

                Material mat = MaterialPool.MatFrom(path, ShaderDatabase.MoteGlow, finalColor);
                if (mat == null)
                {
                    return;
                }

                Mesh mesh = MeshPool.GridPlane(size);
                Vector3 drawPos = parent.DrawPos;
                if (parent.def?.graphicData != null) drawPos += parent.def.graphicData.DrawOffsetForRot(parent.Rotation);
                drawPos.y += Props.altitudeOffset;
                Matrix4x4 matrix = Matrix4x4.TRS(drawPos, Quaternion.identity, Vector3.one);
                Graphics.DrawMesh(mesh, matrix, mat, 0);
            }
            catch (Exception ex)
            {
                drawFaulted = true;
                Bootstrap.ReportError("CompSMBreathingLight.PostDraw", ex);
            }
        }
    }
}
