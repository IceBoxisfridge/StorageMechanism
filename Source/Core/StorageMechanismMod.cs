using HarmonyLib;
using Verse;

namespace StorageMechanism
{
    /// <summary>Mod entry point. Applies all Harmony patches in this assembly.</summary>
    public sealed class StorageMechanismMod : Mod
    {
        public const string HarmonyId = "local.storagemechanism";
        public const string Version = "0.0.1";

        public static StorageMechanismMod Instance { get; private set; }
        public static Harmony Harmony { get; private set; }

        public StorageMechanismMod(ModContentPack content) : base(content)
        {
            Instance = this;
            Harmony = new Harmony(HarmonyId);
            Harmony.PatchAll(typeof(StorageMechanismMod).Assembly);

            int patched = 0;
            foreach (var _ in Harmony.GetPatchedMethods()) patched++;
            Log.Message("[StorageMechanism] loaded v" + Version + "; Harmony patches applied: " + patched);
        }
    }
}
