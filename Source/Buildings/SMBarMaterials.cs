using UnityEngine;
using Verse;

namespace StorageMechanism
{
    /// <summary>
    /// Centralized [StaticConstructorOnStartup] progress-bar materials shared by
    /// Building_SMCraftTerminal and Building_SMNutrientSynthesizer to eliminate
    /// RimWorld static-Material initialization warnings.
    /// </summary>
    [StaticConstructorOnStartup]
    internal static class SMBarMaterials
    {
        public static readonly Material CraftFilled =
            SolidColorMaterials.SimpleSolidColorMaterial(new Color(0.26f, 0.90f, 0.82f));
        public static readonly Material CraftUnfilled =
            SolidColorMaterials.SimpleSolidColorMaterial(new Color(0.08f, 0.12f, 0.15f, 0.85f));
        public static readonly Material NutFilled =
            SolidColorMaterials.SimpleSolidColorMaterial(new Color(0.32f, 0.94f, 0.96f));
        public static readonly Material NutUnfilled =
            SolidColorMaterials.SimpleSolidColorMaterial(new Color(0.06f, 0.12f, 0.16f, 0.85f));
    }
}
