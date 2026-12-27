using System;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // v1.8.0 moved the default vault key from V to I / Alpha5, and v1.8.1 moved to I / U.
    // RimWorld persists every binding in KeyPrefs.xml, so existing players keep old defaults unless migrated.
    // Migrate on the main thread, verify SetBinding + read-back before marking done, and never overwrite custom keys.
    internal static class SMHotkeyMigration
    {
        internal static bool ShouldMigrate(bool alreadyDone, KeyCode currentA, KeyCode currentB)
            => !alreadyDone && (
                (currentA == KeyCode.V && currentB == KeyCode.None) ||
                (currentA == KeyCode.I && currentB == KeyCode.Alpha5));

        internal static void TryRun()
        {
            try
            {
                StorageMechanismSettings settings = StorageMechanismMod.Settings;
                KeyBindingDef def = SMKeyBindingDefOf.SM_OpenVaultHotkey;
                KeyPrefsData data = KeyPrefs.KeyPrefsData;
                if (settings == null || def == null || data == null || settings.hotkeyMigrated181) return;

                KeyCode a = data.GetBoundKeyCode(def, KeyPrefs.BindingSlot.A);
                KeyCode b = data.GetBoundKeyCode(def, KeyPrefs.BindingSlot.B);

                if (ShouldMigrate(settings.hotkeyMigrated181, a, b))
                {
                    bool okA = data.SetBinding(def, KeyPrefs.BindingSlot.A, def.defaultKeyCodeA);
                    bool okB = data.SetBinding(def, KeyPrefs.BindingSlot.B, def.defaultKeyCodeB);
                    KeyCode verifyA = data.GetBoundKeyCode(def, KeyPrefs.BindingSlot.A);
                    KeyCode verifyB = data.GetBoundKeyCode(def, KeyPrefs.BindingSlot.B);
                    if (!okA || !okB || verifyA != def.defaultKeyCodeA || verifyB != def.defaultKeyCodeB)
                    {
                        Log.Warning("[StorageMechanism] Vault hotkey migration verification failed; will retry on next launch.");
                        return;
                    }
                    KeyPrefs.Save();
                    Log.Message("[StorageMechanism] Vault hotkey migrated from " + a + " / " + b + " to " + def.defaultKeyCodeA + " / " + def.defaultKeyCodeB + ".");
                }
                settings.hotkeyMigrated180 = true;
                settings.hotkeyMigrated181 = true;
                settings.Write();
            }
            catch (Exception ex) { Bootstrap.ReportError("HotkeyMigration", ex); }
        }
    }
}
