using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public struct SMMechBridgeCapabilities
    {
        public bool HasFortified;
        public bool HasExosuit;
        public bool HasExosuitModuleApi;
        public bool HasDmsMechStorage;

        public bool AnyExternalBridge => HasFortified || HasExosuit || HasDmsMechStorage;

        public string BuildSummary()
        {
            List<string> parts = new List<string>(3);
            if (HasFortified) parts.Add("DMS/Fortified");
            if (HasExosuit) parts.Add(HasExosuitModuleApi ? "Exosuit(API)" : "Exosuit");
            if (HasDmsMechStorage) parts.Add("DMS.MechStorage");
            return parts.Count > 0 ? string.Join(" + ", parts) : "Biotech";
        }
    }

    // S28 three-layer crash-proof soft reflection bridge (Capability Detect -> Adapter -> Biotech Fallback).
    // Zero hard DLL dependency on DMS / Fortified / Exosuit Framework / dms.mechstorage.
    public static class SMMechModSoftBridge
    {
        private sealed class ExosuitRollbackToken
        {
            public Apparel Core;
            public List<Thing> BeforeModules;
        }

        private static bool initialized;
        private static SMMechBridgeCapabilities caps;

        private static Type exosuitCoreType;
        private static Type exosuitModuleCompPropType;
        private static Type exosuitModuleWeaponCompPropType;
        private static Type fortifiedHeavyCompPropType;
        private static MethodInfo exosuitTryAddModuleMethod;
        private static Type exosuitTryAddParamType;
        private static bool exosuitTryAddReturnsBool;
        private static MethodInfo exosuitRemoveModuleMethod;
        private static Type exosuitRemoveParamType;
        private static PropertyInfo exosuitModulesProp;
        private static FieldInfo exosuitModulesField;

        public static SMMechBridgeCapabilities Capabilities => caps;
        public static bool IsInitialized => initialized;

        public static void Initialize()
        {
            if (!SMFeatureGate.MechBay || initialized) return;
            initialized = true;

            try
            {
                DetectCapabilities();
            }
            catch (Exception ex)
            {
                ResetReflectionCache();
                Log.Warning("[StorageMechanism] S28 soft bridge capability detect fell back to Biotech: " + ex.Message);
            }

            SMBiocodedWhitelist.RegisterPredicate(IsMechHeavyWeaponOrModule);
            if (caps.HasExosuitModuleApi) SMMechModSwapEngine.ExternalModuleInstaller = new SMMechModuleSoftInstaller();

            if (caps.AnyExternalBridge)
            {
                Log.Message("[StorageMechanism] S28 MechModBay soft bridge active: " + caps.BuildSummary());
            }
        }

        private static void ResetReflectionCache()
        {
            caps = default(SMMechBridgeCapabilities);
            exosuitCoreType = null;
            exosuitModuleCompPropType = null;
            exosuitModuleWeaponCompPropType = null;
            fortifiedHeavyCompPropType = null;
            exosuitTryAddModuleMethod = null;
            exosuitTryAddParamType = null;
            exosuitTryAddReturnsBool = false;
            exosuitRemoveModuleMethod = null;
            exosuitRemoveParamType = null;
            exosuitModulesProp = null;
            exosuitModulesField = null;
        }

        private static void DetectCapabilities()
        {
            ResetReflectionCache();

            // 1. DMS / Fortified detection
            Type fortifiedCapsule = SMFeatureGate.OptionalType(SMFeatureGate.Fortified, "Fortified.Building_MechCapsule");
            Type fortifiedDeactivated = SMFeatureGate.OptionalType(SMFeatureGate.Fortified, "Fortified.Building_DeactivatedMech");
            fortifiedHeavyCompPropType = SMFeatureGate.OptionalType(SMFeatureGate.Fortified, "Fortified.CompProperties_HeavyEquip")
                ?? SMFeatureGate.OptionalType(SMFeatureGate.Fortified, "Fortified.CompProperties_WeaponExtension");
            caps.HasFortified = fortifiedCapsule != null || fortifiedDeactivated != null || fortifiedHeavyCompPropType != null;

            // 2. Exosuit Framework detection (strict unambiguous signature + readable module collection required)
            exosuitCoreType = SMFeatureGate.OptionalType(SMFeatureGate.Exosuit, "Exosuit.Exosuit_Core");
            exosuitModuleCompPropType = SMFeatureGate.OptionalType(SMFeatureGate.Exosuit, "Exosuit.CompProperties_ExosuitModule");
            exosuitModuleWeaponCompPropType = SMFeatureGate.OptionalType(SMFeatureGate.Exosuit, "Exosuit.CompProperties_ModuleWeapon")
                ?? SMFeatureGate.OptionalType(SMFeatureGate.Exosuit, "Exosuit.CompModuleWeapon");
            caps.HasExosuit = exosuitCoreType != null;

            if (exosuitCoreType != null)
            {
                BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                exosuitTryAddModuleMethod = FindStrictModuleMethod(exosuitCoreType, new[] { "TryAddModule", "AddModule", "EquipModule" }, flags, out exosuitTryAddParamType, out exosuitTryAddReturnsBool);
                exosuitRemoveModuleMethod = FindStrictModuleMethod(exosuitCoreType, new[] { "RemoveModule", "TryRemoveModule", "UnequipModule" }, flags, out exosuitRemoveParamType, out _);
                exosuitModulesProp = exosuitCoreType.GetProperty("Modules", flags) ?? exosuitCoreType.GetProperty("EquippedModules", flags);
                exosuitModulesField = exosuitCoreType.GetField("modules", flags) ?? exosuitCoreType.GetField("equippedModules", flags);

                bool hasReadableCollection = exosuitModulesProp != null || exosuitModulesField != null;
                caps.HasExosuitModuleApi = exosuitTryAddModuleMethod != null
                    && exosuitRemoveModuleMethod != null
                    && hasReadableCollection;
            }

            // 3. dms.mechstorage detection
            Type mechStorageMod = SMFeatureGate.OptionalType(SMFeatureGate.MechStorage, "WhiteGiver.DMSMechStorage.DMSMechStorageMod")
                ?? SMFeatureGate.OptionalType(SMFeatureGate.MechStorage, "WhiteGiver.DMSMechStorage.StoredMechWeapons")
                ?? SMFeatureGate.OptionalType(SMFeatureGate.MechStorage, "DMSMechStorage.DMSMechStorageMod")
                ?? SMFeatureGate.OptionalType(SMFeatureGate.MechStorage, "DMSMechStorage.StoredMechWeapons");
            caps.HasDmsMechStorage = mechStorageMod != null;
        }

        private static MethodInfo FindStrictModuleMethod(
            Type type, string[] names, BindingFlags flags, out Type paramType, out bool returnsBool)
        {
            paramType = null;
            returnsBool = false;
            MethodInfo[] methods = type.GetMethods(flags);
            for (int n = 0; n < names.Length; n++)
            {
                MethodInfo match = null;
                int matchCount = 0;
                for (int m = 0; m < methods.Length; m++)
                {
                    MethodInfo mi = methods[m];
                    if (mi.IsGenericMethod || !string.Equals(mi.Name, names[n], StringComparison.Ordinal)) continue;
                    if (mi.ReturnType != typeof(bool) && mi.ReturnType != typeof(void)) continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 1) continue;
                    if (!typeof(Thing).IsAssignableFrom(ps[0].ParameterType)) continue;
                    match = mi;
                    matchCount++;
                }
                // Reject ambiguous overloads (Fail-Closed).
                if (matchCount == 1 && match != null)
                {
                    paramType = match.GetParameters()[0].ParameterType;
                    returnsBool = match.ReturnType == typeof(bool);
                    return match;
                }
            }
            return null;
        }

        public static bool IsExosuitPilot(Pawn pawn)
        {
            return FindWornExosuitCore(pawn) != null;
        }

        public static Apparel FindWornExosuitCore(Pawn pawn)
        {
            // Strictly require verified Exosuit capability (no name-guessing fallback).
            if (!caps.HasExosuit || exosuitCoreType == null) return null;
            if (pawn == null || pawn.apparel == null || pawn.apparel.WornApparel == null) return null;
            List<Apparel> worn = pawn.apparel.WornApparel;
            for (int i = 0; i < worn.Count; i++)
            {
                Apparel app = worn[i];
                if (app != null && exosuitCoreType.IsInstanceOfType(app))
                {
                    return app;
                }
            }
            return null;
        }

        public static bool IsMechOrExosuitUnit(Pawn pawn)
        {
            if (pawn == null) return false;
            if ((SMFeatureGate.Biotech || SMFeatureGate.Dms) && pawn.RaceProps != null && pawn.RaceProps.IsMechanoid) return true;
            return IsExosuitPilot(pawn);
        }

        public static bool IsExosuitModuleDef(ThingDef def)
        {
            if (!caps.HasExosuit || exosuitModuleCompPropType == null || def == null || def.comps == null) return false;
            for (int i = 0; i < def.comps.Count; i++)
            {
                if (exosuitModuleCompPropType.IsInstanceOfType(def.comps[i])) return true;
            }
            return false;
        }

        public static bool IsExosuitModuleItem(Thing item)
        {
            return item != null && IsExosuitModuleDef(item.def);
        }

        // Pure static classifier for unit testing biocoded mech heavy-weapon whitelist rules.
        // Fail-Closed: biocoded items with unknown/missing coder or non-player faction are ALWAYS rejected.
        public static bool EvaluateBiocodedWhitelistRules(
            bool isBiocoded,
            bool hasCodedPawn,
            bool codedPawnIsPlayerFaction,
            bool codedPawnIsMechanoid,
            string defName,
            bool isWeaponOrApparelOrModule,
            IReadOnlyList<string> weaponTags,
            bool hasMechOrExosuitComp)
        {
            if (isBiocoded)
            {
                // Fail-Closed: unknown coder or enemy coder is never whitelisted.
                if (!hasCodedPawn || !codedPawnIsPlayerFaction)
                {
                    return false;
                }
                // Equipment biocoded directly to our own mechanoid is always whitelisted.
                if (codedPawnIsMechanoid)
                {
                    return true;
                }
                // Player human / exosuit pilot: must ALSO be a verified mech heavy weapon or exosuit module
                // so ordinary biocoded colonist rifles are not broadly exempted.
            }

            if (!isWeaponOrApparelOrModule) return false;
            if (hasMechOrExosuitComp) return true;
            if (!string.IsNullOrEmpty(defName) &&
                (defName.StartsWith("DMS_", StringComparison.OrdinalIgnoreCase) ||
                 defName.StartsWith("Exosuit_", StringComparison.OrdinalIgnoreCase) ||
                 defName.StartsWith("WalkerGear_", StringComparison.OrdinalIgnoreCase) ||
                 defName.StartsWith("Fortified_", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
            if (weaponTags != null)
            {
                for (int i = 0; i < weaponTags.Count; i++)
                {
                    string tag = weaponTags[i];
                    if (string.IsNullOrEmpty(tag)) continue;
                    if (tag.IndexOf("Mech", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tag.IndexOf("DMS_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tag.IndexOf("Exosuit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tag.IndexOf("HeavyWeapon", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public static bool IsMechHeavyWeaponOrModule(Thing item)
        {
            if (!SMFeatureGate.MechBay) return false;
            if (item == null || item.Destroyed || item.def == null) return false;

            CompBiocodable bio = item.TryGetComp<CompBiocodable>();
            bool isBiocoded = bio != null && bio.Biocoded;
            Pawn codedPawn = isBiocoded ? bio.CodedPawn : null;
            bool hasCodedPawn = codedPawn != null;
            bool codedIsPlayer = hasCodedPawn && codedPawn.Faction == Faction.OfPlayer;
            bool codedIsMech = (SMFeatureGate.Biotech || SMFeatureGate.Dms) && codedIsPlayer && codedPawn.RaceProps != null && codedPawn.RaceProps.IsMechanoid;

            bool isEquipOrMod = item.def.IsWeapon || item.def.IsApparel || item.def.isTechHediff ||
                SMMechModBayRules.ClassifyThingDef(item.def, out _);

            if (!SMFeatureGate.Dms && !SMFeatureGate.Exosuit) return isBiocoded && codedIsMech;
            return EvaluateBiocodedWhitelistRules(
                isBiocoded,
                hasCodedPawn,
                codedIsPlayer,
                codedIsMech,
                item.def.defName,
                isEquipOrMod,
                item.def.weaponTags,
                HasMechOrExosuitComp(item.def));
        }

        public static bool HasMechOrExosuitComp(ThingDef def)
        {
            if (def == null || def.comps == null) return false;
            for (int i = 0; i < def.comps.Count; i++)
            {
                CompProperties cp = def.comps[i];
                if (cp == null) continue;
                if (exosuitModuleCompPropType != null && exosuitModuleCompPropType.IsInstanceOfType(cp)) return true;
                if (exosuitModuleWeaponCompPropType != null && exosuitModuleWeaponCompPropType.IsInstanceOfType(cp)) return true;
                if (fortifiedHeavyCompPropType != null && fortifiedHeavyCompPropType.IsInstanceOfType(cp)) return true;
                string fullName = cp.GetType().FullName;
                if (!string.IsNullOrEmpty(fullName) &&
                    (fullName.IndexOf("ExosuitModule", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     fullName.IndexOf("CompModuleWeapon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     fullName.IndexOf("CompProperties_HeavyEquip", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     fullName.IndexOf("CompProperties_WeaponExtension", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool TrySnapshotModules(Apparel core, out List<Thing> snapshot)
        {
            snapshot = null;
            if (core == null) return false;
            try
            {
                object listObj = exosuitModulesProp != null
                    ? exosuitModulesProp.GetValue(core, null)
                    : (exosuitModulesField != null ? exosuitModulesField.GetValue(core) : null);
                if (!(listObj is IEnumerable en)) return false;
                snapshot = new List<Thing>(8);
                foreach (object entry in en)
                {
                    if (entry is Thing t) snapshot.Add(t);
                }
                return true;
            }
            catch
            {
                snapshot = null;
                return false;
            }
        }

        internal sealed class SMMechModuleSoftInstaller : ISMMechModuleInstaller
        {
            public bool CanInstall(Pawn mech, Thing item, out string failReasonKey)
            {
                if (!caps.HasExosuitModuleApi || exosuitTryAddModuleMethod == null || exosuitRemoveModuleMethod == null)
                {
                    failReasonKey = "SM_MechBaySwapFailNoModuleSlot";
                    return false;
                }
                Apparel core = FindWornExosuitCore(mech);
                if (core == null || !IsExosuitModuleItem(item) ||
                    !exosuitTryAddParamType.IsInstanceOfType(item) ||
                    !exosuitRemoveParamType.IsInstanceOfType(item) ||
                    !TrySnapshotModules(core, out _))
                {
                    failReasonKey = "SM_MechBaySwapFailExosuitMismatch";
                    return false;
                }
                failReasonKey = null;
                return true;
            }

            public bool TryInstall(Pawn mech, Thing item, List<Thing> displacedOut, out object rollbackToken)
            {
                rollbackToken = null;
                Apparel core = FindWornExosuitCore(mech);
                if (core == null || !caps.HasExosuitModuleApi || exosuitTryAddModuleMethod == null) return false;
                if (!TrySnapshotModules(core, out List<Thing> before)) return false;

                ExosuitRollbackToken token = new ExosuitRollbackToken { Core = core, BeforeModules = before };
                rollbackToken = token;

                try
                {
                    object ret = exosuitTryAddModuleMethod.Invoke(core, new object[] { item });
                    if (exosuitTryAddReturnsBool && !(ret is bool ok && ok))
                    {
                        return false;
                    }
                    if (!TrySnapshotModules(core, out List<Thing> after))
                    {
                        return false;
                    }
                    bool present = false;
                    for (int i = 0; i < after.Count; i++)
                    {
                        if (ReferenceEquals(after[i], item)) { present = true; break; }
                    }
                    if (!present) return false;

                    // Record every original module displaced by the install so commit settles them cleanly.
                    if (displacedOut != null)
                    {
                        for (int i = 0; i < before.Count; i++)
                        {
                            Thing oldMod = before[i];
                            if (oldMod == null || ReferenceEquals(oldMod, item)) continue;
                            bool stillPresent = false;
                            for (int j = 0; j < after.Count; j++)
                            {
                                if (ReferenceEquals(after[j], oldMod)) { stillPresent = true; break; }
                            }
                            if (!stillPresent) displacedOut.Add(oldMod);
                        }
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    Log.Warning("[StorageMechanism] Exosuit module soft-install failed cleanly: " + ex.Message);
                    return false;
                }
            }

            public void Rollback(Pawn mech, Thing item, List<Thing> displaced, object rollbackToken)
            {
                ExosuitRollbackToken token = rollbackToken as ExosuitRollbackToken;
                Apparel core = token?.Core ?? FindWornExosuitCore(mech);
                if (core == null || exosuitRemoveModuleMethod == null) return;

                // 1. Remove newly installed module if present.
                if (item != null && TrySnapshotModules(core, out List<Thing> cur) && cur.Contains(item))
                {
                    try { exosuitRemoveModuleMethod.Invoke(core, new object[] { item }); }
                    catch (Exception ex) { Log.Warning("[StorageMechanism] Exosuit rollback remove warning: " + ex.Message); }
                }

                // 2. Restore any displaced original modules back into the Exosuit core and verify.
                if (token?.BeforeModules != null && exosuitTryAddModuleMethod != null)
                {
                    TrySnapshotModules(core, out List<Thing> currentAfterRemove);
                    for (int i = 0; i < token.BeforeModules.Count; i++)
                    {
                        Thing oldMod = token.BeforeModules[i];
                        if (oldMod == null || oldMod.Destroyed) continue;
                        if (currentAfterRemove != null && currentAfterRemove.Contains(oldMod)) continue;
                        if (!exosuitTryAddParamType.IsInstanceOfType(oldMod)) continue;
                        try
                        {
                            if (oldMod.holdingOwner != null) oldMod.holdingOwner.Remove(oldMod);
                            exosuitTryAddModuleMethod.Invoke(core, new object[] { oldMod });
                        }
                        catch (Exception ex)
                        {
                            Log.Warning("[StorageMechanism] Exosuit rollback restore warning: " + ex.Message);
                        }
                    }
                    // Keep any un-restored original module in displaced so engine rescues it safely.
                    if (displaced != null && TrySnapshotModules(core, out List<Thing> finalMods))
                    {
                        displaced.Clear();
                        for (int i = 0; i < token.BeforeModules.Count; i++)
                        {
                            Thing oldMod = token.BeforeModules[i];
                            if (oldMod != null && !oldMod.Destroyed && !finalMods.Contains(oldMod))
                            {
                                displaced.Add(oldMod);
                            }
                        }
                    }
                }
            }
        }
    }
}
