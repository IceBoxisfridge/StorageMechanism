using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    // Strictly isolated Combat Extended compatibility module.
    // Policy (CHARTER v7.5): All CombatExtended detection & bridge code MUST reside exclusively
    // in this file and remain 100% inert when CombatExtended is not loaded in the active mod list.
    [StaticConstructorOnStartup]
    public static class Compat_CombatExtended
    {
        public static bool IsLoaded { get; private set; }
        public static bool BridgeActive { get; private set; }

        private static Type compAmmoUserType;
        private static Type compInventoryType;
        private static PropertyInfo propUseAmmo;
        private static PropertyInfo propCurrentAmmo;
        private static PropertyInfo propCurMagCount;
        private static PropertyInfo propMagSize;
        private static MethodInfo methodLoadAmmo;
        private static PropertyInfo propInvContainer;
        private static PropertyInfo propTurretGun;

        static Compat_CombatExtended()
        {
            try
            {
                if (!SMFeatureGate.Active("CETeam.CombatExtended"))
                {
                    IsLoaded = false;
                    return;
                }
                compAmmoUserType = GenTypes.GetTypeInAnyAssembly("CombatExtended.CompAmmoUser");
                if (compAmmoUserType == null)
                {
                    IsLoaded = false;
                    return;
                }
                IsLoaded = true;
                compInventoryType = GenTypes.GetTypeInAnyAssembly("CombatExtended.CompInventory");
                propUseAmmo = compAmmoUserType.GetProperty("UseAmmo", BindingFlags.Public | BindingFlags.Instance);
                propCurrentAmmo = compAmmoUserType.GetProperty("CurrentAmmo", BindingFlags.Public | BindingFlags.Instance);
                propCurMagCount = compAmmoUserType.GetProperty("CurMagCount", BindingFlags.Public | BindingFlags.Instance);
                propMagSize = compAmmoUserType.GetProperty("MagSize", BindingFlags.Public | BindingFlags.Instance);
                methodLoadAmmo = compAmmoUserType.GetMethod("LoadAmmo", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Thing), typeof(bool) }, null)
                    ?? compAmmoUserType.GetMethod("LoadAmmo", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Thing) }, null);
                if (compInventoryType != null)
                {
                    propInvContainer = compInventoryType.GetProperty("container", BindingFlags.Public | BindingFlags.Instance);
                }
                Type ceTurretType = GenTypes.GetTypeInAnyAssembly("CombatExtended.Building_TurretGunCE");
                propTurretGun = ceTurretType?.GetProperty("Gun", BindingFlags.Public | BindingFlags.Instance);

                SMAmmoCompatRegistry.Register(TrySupplyTurretAmmo);
                BridgeActive = true;
                Log.Message("[StorageMechanism] CombatExtended detected; D0 turret ammo bridge registered with SM_AmmoPylon.");
            }
            catch (Exception ex)
            {
                IsLoaded = false;
                BridgeActive = false;
                Bootstrap.ReportError("Compat_CombatExtended", ex);
            }
        }

        private static bool TrySupplyTurretAmmo(MapComponent_StoragePool pool, Building turret, out int suppliedCount)
        {
            suppliedCount = 0;
            if (!BridgeActive || pool == null || turret == null || compAmmoUserType == null) return false;

            ThingComp ammoComp = FindAmmoComp(turret);
            if (ammoComp == null) return false;
            if (propUseAmmo != null && propUseAmmo.GetValue(ammoComp) is bool use && !use) return false;

            ThingDef ammoDef = propCurrentAmmo?.GetValue(ammoComp) as ThingDef;
            if (ammoDef == null) return false;

            int curMag = propCurMagCount != null && propCurMagCount.GetValue(ammoComp) is int cm ? cm : 0;
            int magSize = propMagSize != null && propMagSize.GetValue(ammoComp) is int ms ? ms : 0;
            if (magSize <= 0) return false;

            // Prefer topping up CE turret CompInventory if present (lets CE reload naturally from turret inventory),
            // otherwise load directly via CompAmmoUser.LoadAmmo when below 75% magazine.
            ThingOwner invContainer = FindTurretInventory(turret);
            int needed;
            if (invContainer != null)
            {
                int reserveTarget = Math.Max(magSize * 2, Math.Min(ammoDef.stackLimit, magSize * 4));
                int inInv = invContainer.TotalStackCountOfDef(ammoDef);
                needed = reserveTarget - inInv;
                if (needed <= 0 || inInv >= magSize) return false;
            }
            else
            {
                if (curMag >= (int)Math.Ceiling(magSize * 0.75f)) return false;
                needed = magSize - curMag;
            }

            List<Thing> stacks = pool.GetStacksOfDef(ammoDef);
            if (stacks == null || stacks.Count == 0) return false;

            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            bool committed = false;
            try
            {
                int movedTotal = 0;
                foreach (Thing s in new List<Thing>(stacks))
                {
                    if (movedTotal >= needed) break;
                    if (s == null || s.Destroyed || !pool.IsStackUsable(s, null)) continue;
                    int want = Math.Min(needed - movedTotal, pool.AvailableToWithdraw(s, turret));
                    if (want <= 0) continue;
                    int got = pool.TryWithdrawToContainer(turret, s, want, temp, out _);
                    if (got > 0) movedTotal += got;
                }
                if (movedTotal <= 0) return false;

                if (invContainer != null)
                {
                    int transferred = 0;
                    for (int i = temp.Count - 1; i >= 0; i--)
                    {
                        Thing item = temp[i];
                        if (item == null || item.Destroyed) continue;
                        transferred += temp.TryTransferToContainer(item, invContainer, item.stackCount, true);
                    }
                    suppliedCount = transferred;
                    committed = transferred > 0;
                }
                else if (methodLoadAmmo != null)
                {
                    int before = propCurMagCount != null && propCurMagCount.GetValue(ammoComp) is int b ? b : curMag;
                    ParameterInfo[] ps = methodLoadAmmo.GetParameters();
                    for (int i = temp.Count - 1; i >= 0; i--)
                    {
                        Thing item = temp[i];
                        if (item == null || item.Destroyed) continue;
                        temp.Remove(item);
                        try
                        {
                            object[] args = ps.Length == 2 ? new object[] { item, false } : new object[] { item };
                            methodLoadAmmo.Invoke(ammoComp, args);
                        }
                        finally
                        {
                            if (!item.Destroyed && item.stackCount > 0 && item.holdingOwner == null && !item.Spawned)
                            {
                                temp.TryAdd(item, true);
                            }
                        }
                    }
                    int after = propCurMagCount != null && propCurMagCount.GetValue(ammoComp) is int a ? a : before;
                    suppliedCount = Math.Max(0, after - before);
                    committed = suppliedCount > 0;
                }
                return committed;
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("Compat_CombatExtended.TrySupplyTurretAmmo", ex);
                return false;
            }
            finally
            {
                if (temp.Count > 0)
                {
                    for (int i = temp.Count - 1; i >= 0; i--)
                    {
                        Thing rem = temp[i];
                        if (rem != null && !rem.Destroyed) pool.TryStoreFromOwner(temp, rem, rem.stackCount);
                    }
                    if (temp.Count > 0) pool.RescueAllFromTempOwner(temp, turret.Position);
                }
            }
        }

        private static ThingComp FindAmmoComp(Building turret)
        {
            ThingComp onTurret = FindCompOfType(turret.AllComps, compAmmoUserType);
            if (onTurret != null) return onTurret;
            ThingWithComps gun = null;
            if (turret is Building_TurretGun tg) gun = tg.GunCompEq?.parent;
            if (gun == null && propTurretGun != null && propTurretGun.DeclaringType.IsInstanceOfType(turret))
                gun = propTurretGun.GetValue(turret) as ThingWithComps;
            return gun != null ? FindCompOfType(gun.AllComps, compAmmoUserType) : null;
        }

        private static ThingOwner FindTurretInventory(Building turret)
        {
            if (compInventoryType == null || propInvContainer == null) return null;
            ThingComp inv = FindCompOfType(turret.AllComps, compInventoryType);
            return inv != null ? propInvContainer.GetValue(inv) as ThingOwner : null;
        }

        private static ThingComp FindCompOfType(List<ThingComp> comps, Type target)
        {
            if (comps == null || target == null) return null;
            for (int i = 0; i < comps.Count; i++)
            {
                ThingComp c = comps[i];
                if (c != null && target.IsInstanceOfType(c)) return c;
            }
            return null;
        }
    }
}
