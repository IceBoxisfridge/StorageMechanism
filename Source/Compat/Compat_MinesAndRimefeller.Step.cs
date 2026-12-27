using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public static partial class Compat_MinesAndRimefeller
    {
        public static bool StepLinkedRimefellerMachine(
            Building_SMCraftTerminal terminal,
            MapComponent_StoragePool pool,
            Building machine,
            float combinedSpeedFactor,
            out bool activeWork,
            out string statusKey,
            out string statusArg)
        {
            activeWork = false;
            statusKey = "SM_RfStatusIdle";
            statusArg = machine != null ? machine.LabelShortCap : string.Empty;
            if (!rimefellerLoaded || terminal == null || pool == null || machine == null || !machine.Spawned) return false;
            // Only the single primary terminal claims and drives this Rimefeller machine.
            if (!ReferenceEquals(FindPrimaryTerminalForRimefellerMachine(machine), terminal)) return true;

            try
            {
                if (tResourceConsole != null && tResourceConsole.IsInstanceOfType(machine))
                    return StepResourceConsole(machine, out activeWork, out statusKey, out statusArg);

                if (tAutoclave != null && tAutoclave.IsInstanceOfType(machine))
                    return StepAutoclave(terminal, pool, machine, out activeWork, out statusKey, out statusArg);

                ThingComp derrick = FindComp(machine, tCompOilDerrick);
                if (derrick != null)
                    return StepOilDerrick(terminal, pool, machine, derrick, combinedSpeedFactor, out activeWork, out statusKey, out statusArg);

                ThingComp siphon = FindComp(machine, tCompSiphon);
                if (siphon != null)
                    return StepChemfuelSiphon(terminal, pool, machine, siphon, out activeWork, out statusKey, out statusArg);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("Compat_Rimefeller.Step", ex);
            }
            return false;
        }

        private static bool StepResourceConsole(Building console, out bool activeWork, out string statusKey, out string statusArg)
        {
            activeWork = false;
            statusArg = console.LabelShortCap;
            bool workingNow = pConsoleWorkingNow?.GetValue(console) is bool b && b;
            if (!workingNow)
            {
                statusKey = "SM_CraftStatusBenchOffline";
                return true;
            }
            if (ConsoleNeedsOperator(console))
            {
                mConsoleUsed?.Invoke(console, null);
                activeWork = true;
                statusKey = "SM_RfStatusConsole";
                return true;
            }
            statusKey = "SM_RfStatusIdle";
            return true;
        }

        private static bool ConsoleNeedsOperator(Building console)
        {
            if (fConsoleComp != null && fCompPipeNets != null && fNetCanCrack != null)
            {
                object mapComp = fConsoleComp.GetValue(console);
                if (mapComp != null && fCompPipeNets.GetValue(mapComp) is System.Collections.IEnumerable nets)
                {
                    foreach (object net in nets)
                    {
                        if (net != null && fNetCanCrack.GetValue(net) is bool canCrack && canCrack) return true;
                    }
                }
            }
            if (pConsoleBillStack?.GetValue(console) is BillStack bs && bs.Bills != null)
            {
                for (int i = 0; i < bs.Bills.Count; i++)
                {
                    Bill bill = bs.Bills[i];
                    if (bill != null && !bill.deleted && !bill.suspended && bill.ShouldDoNow()) return true;
                }
            }
            return false;
        }

        private static bool StepOilDerrick(
            Building_SMCraftTerminal terminal,
            MapComponent_StoragePool pool,
            Building machine,
            ThingComp derrick,
            float combinedSpeedFactor,
            out bool activeWork,
            out string statusKey,
            out string statusArg)
        {
            activeWork = false;
            statusArg = machine.LabelShortCap;
            bool isDrilled = pDerrickIsDrilled?.GetValue(derrick) is bool d && d;
            if (isDrilled)
            {
                statusKey = "SM_RfStatusDrilled";
                return true;
            }
            CompRefuelable fuel = fDerrickFuelComp?.GetValue(derrick) as CompRefuelable ?? machine.GetComp<CompRefuelable>();
            if (fuel != null && fuel.GetFuelCountToFullyRefuel() > 0 && ThingDefOf.Steel != null)
            {
                TryRefuelFromPool(terminal, pool, fuel, ThingDefOf.Steel);
            }
            bool workingNow = pDerrickWorkingNow?.GetValue(derrick) is bool w && w;
            if (!workingNow || (fuel != null && !fuel.HasFuel))
            {
                statusKey = "SM_CraftStatusBenchOffline";
                return true;
            }
            float prog = SMCraftTerminalLogic.WorkStepTicks * Mathf.Clamp(combinedSpeedFactor, 0.5f, 4f);
            mDerrickDrill?.Invoke(derrick, new object[] { prog });
            activeWork = true;
            statusKey = "SM_RfStatusDrilling";
            return true;
        }

        private static void TryRefuelFromPool(Building_SMCraftTerminal terminal, MapComponent_StoragePool pool, CompRefuelable fuel, ThingDef fuelDef)
        {
            int need = fuel.GetFuelCountToFullyRefuel();
            if (need <= 0) return;
            List<Thing> stacks = pool.GetStacksOfDef(fuelDef);
            if (stacks == null || stacks.Count == 0) return;
            ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
            bool committed = false;
            try
            {
                int left = need;
                List<Thing> snap = new List<Thing>(stacks);
                for (int i = 0; i < snap.Count && left > 0; i++)
                {
                    Thing s = snap[i];
                    if (s == null || s.Destroyed || !pool.IsStackUsable(s, null)) continue;
                    int avail = pool.AvailableToWithdraw(s, null);
                    if (avail <= 0) continue;
                    int take = Math.Min(avail, left);
                    int moved = pool.TryWithdrawToContainer(terminal, s, take, temp, out _);
                    if (moved > 0) left -= moved;
                }
                int loaded = 0;
                for (int i = 0; i < temp.Count; i++) loaded += temp[i].stackCount;
                if (loaded > 0)
                {
                    float fuelBefore = fuel.Fuel;
                    try { fuel.Refuel(loaded); }
                    finally
                    {
                        // Commit strictly by observed fuel gain so we never double-credit steel on cleanup error.
                        if (fuel.Fuel > fuelBefore + 0.0001f) committed = true;
                    }
                    if (committed)
                    {
                        try { temp.ClearAndDestroyContents(DestroyMode.Vanish); }
                        catch (Exception ex) { Bootstrap.ReportError("Compat_Rimefeller.RefuelCleanup", ex); }
                    }
                }
            }
            finally
            {
                if (!committed && temp.Count > 0)
                {
                    try
                    {
                        for (int i = temp.Count - 1; i >= 0; i--)
                        {
                            Thing r = temp[i];
                            if (r != null && !r.Destroyed) pool.TryStoreFromOwner(temp, r, r.stackCount);
                        }
                    }
                    finally
                    {
                        if (temp.Count > 0) pool.RescueAllFromTempOwner(temp, terminal.Position);
                    }
                }
            }
        }

        private static bool StepAutoclave(
            Building_SMCraftTerminal terminal,
            MapComponent_StoragePool pool,
            Building autoclave,
            out bool activeWork,
            out string statusKey,
            out string statusArg)
        {
            activeWork = false;
            statusArg = autoclave.LabelShortCap;

            // 1. Extract cured product into terminal's Scribe-persisted pendingProducts container for D0 delivery/retry.
            bool canEmpty = pAutoCanEmptyNow?.GetValue(autoclave) is bool ce && ce;
            if (canEmpty && mAutoRemoveProduct != null)
            {
                ThingDef prodDef = pAutoProduct?.GetValue(autoclave) as ThingDef;
                if (prodDef != null && mAutoRemoveProduct.ReturnType == typeof(int))
                {
                    int removed = mAutoRemoveProduct.Invoke(autoclave, null) is int n ? n : 0;
                    if (removed > 0)
                    {
                        terminal.EnqueueExternalProducts(pool, prodDef, removed);
                        activeWork = true;
                        statusKey = "SM_RfStatusAutoclave";
                        return true;
                    }
                }
            }

            // 2. Load uncured material atomically with strict exception-safe remainder recovery.
            bool canLoad = pAutoCanLoadNow?.GetValue(autoclave) is bool cl && cl;
            int spaceLeft = pAutoSpaceLeft?.GetValue(autoclave) is int sl ? sl : 0;
            ThingDef uncuredDef = pAutoUncured?.GetValue(autoclave) as ThingDef;
            if (canLoad && spaceLeft > 0 && uncuredDef != null && mAutoInsertMaterial != null)
            {
                List<Thing> stacks = pool.GetStacksOfDef(uncuredDef);
                if (stacks != null && stacks.Count > 0)
                {
                    ThingOwner<Thing> temp = new ThingOwner<Thing>(pool, false, LookMode.Deep);
                    try
                    {
                        int left = spaceLeft;
                        List<Thing> snap = new List<Thing>(stacks);
                        for (int i = 0; i < snap.Count && left > 0; i++)
                        {
                            Thing s = snap[i];
                            if (s == null || s.Destroyed || !pool.IsStackUsable(s, null)) continue;
                            int avail = pool.AvailableToWithdraw(s, null);
                            if (avail <= 0) continue;
                            int take = Math.Min(avail, left);
                            int moved = pool.TryWithdrawToContainer(terminal, s, take, temp, out Thing withdrawn);
                            if (moved <= 0 || withdrawn == null || withdrawn.Destroyed) continue;

                            int before = withdrawn.stackCount;
                            temp.Remove(withdrawn);
                            try
                            {
                                mAutoInsertMaterial.Invoke(autoclave, new object[] { withdrawn });
                            }
                            finally
                            {
                                int after = withdrawn.Destroyed ? 0 : withdrawn.stackCount;
                                int consumed = Math.Max(0, before - after);
                                left = Math.Max(0, left - consumed);
                                if (consumed > 0) activeWork = true;
                                if (!withdrawn.Destroyed && withdrawn.stackCount > 0 && withdrawn.holdingOwner == null)
                                {
                                    if (!temp.TryAdd(withdrawn, false)) pool.TryRescueOrphan(withdrawn, terminal.Position);
                                }
                            }
                        }
                    }
                    finally
                    {
                        try
                        {
                            for (int i = temp.Count - 1; i >= 0; i--)
                            {
                                Thing r = temp[i];
                                if (r != null && !r.Destroyed) pool.TryStoreFromOwner(temp, r, r.stackCount);
                            }
                        }
                        finally
                        {
                            if (temp.Count > 0) pool.RescueAllFromTempOwner(temp, terminal.Position);
                        }
                    }
                }
            }

            statusKey = "SM_RfStatusAutoclave";
            return true;
        }

        private static bool StepChemfuelSiphon(
            Building_SMCraftTerminal terminal,
            MapComponent_StoragePool pool,
            Building siphonBuilding,
            ThingComp siphonComp,
            out bool activeWork,
            out string statusKey,
            out string statusArg)
        {
            activeWork = false;
            statusArg = siphonBuilding.LabelShortCap;
            bool workingNow = pSiphonWorkingNow?.GetValue(siphonComp) is bool w && w;
            if (!workingNow || ThingDefOf.Chemfuel == null)
            {
                statusKey = "SM_RfStatusIdle";
                return true;
            }
            int onPad = 0;
            List<Thing> cellThings = siphonBuilding.Position.GetThingList(siphonBuilding.Map);
            for (int i = 0; i < cellThings.Count; i++)
            {
                Thing ct = cellThings[i];
                if (ct == null || ct.def?.category != ThingCategory.Item) continue;
                if (ct.def != ThingDefOf.Chemfuel) { statusKey = "SM_RfStatusIdle"; return true; }
                onPad += ct.stackCount;
            }
            int space = Math.Max(0, Math.Min(75, ThingDefOf.Chemfuel.stackLimit) - onPad);
            if (space >= 15)
            {
                List<Thing> stacks = pool.GetStacksOfDef(ThingDefOf.Chemfuel);
                if (stacks != null)
                {
                    for (int i = 0; i < stacks.Count; i++)
                    {
                        Thing s = stacks[i];
                        if (s == null || s.Destroyed || !pool.IsStackUsable(s, null)) continue;
                        int avail = pool.AvailableToWithdraw(s, null);
                        if (avail <= 0) continue;
                        int take = Math.Min(avail, space);
                        if (pool.TryWithdrawToGround(s, take, siphonBuilding.Position, out Thing dropped, "RimefellerSiphon", ThingPlaceMode.Direct))
                        {
                            if (dropped != null) pool.GrantReabsorbLease(dropped, 2400);
                            activeWork = true;
                            break;
                        }
                    }
                }
            }
            statusKey = "SM_RfStatusSiphon";
            return true;
        }

        private static ThingComp FindComp(Building b, Type compType)
        {
            if (b?.AllComps == null || compType == null) return null;
            for (int i = 0; i < b.AllComps.Count; i++)
            {
                if (b.AllComps[i] != null && compType.IsInstanceOfType(b.AllComps[i])) return b.AllComps[i];
            }
            return null;
        }
    }
}
