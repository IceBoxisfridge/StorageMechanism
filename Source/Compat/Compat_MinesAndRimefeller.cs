using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    /// <summary>
    /// Strictly isolated, zero-hard-dependency compatibility module for Mines 2.0 (cain.mineshaft)
    /// and Rimefeller (dubwise.rimefeller). Split across partial files to keep each file concise.
    /// </summary>
    public static partial class Compat_MinesAndRimefeller
    {
        private static bool initialized;
        private static bool rimefellerLoaded;

        private static Type tResourceConsole;
        private static Type tAutoclave;
        private static Type tCompOilDerrick;
        private static Type tCompSiphon;

        private static PropertyInfo pConsoleWorkingNow;
        private static MethodInfo mConsoleUsed;
        private static PropertyInfo pConsoleBillStack;
        private static FieldInfo fConsoleComp;
        private static FieldInfo fCompPipeNets;
        private static FieldInfo fNetCanCrack;

        private static PropertyInfo pDerrickIsDrilled;
        private static PropertyInfo pDerrickWorkingNow;
        private static FieldInfo fDerrickFuelComp;
        private static MethodInfo mDerrickDrill;

        private static PropertyInfo pAutoCanLoadNow;
        private static PropertyInfo pAutoCanEmptyNow;
        private static PropertyInfo pAutoSpaceLeft;
        private static PropertyInfo pAutoUncured;
        private static PropertyInfo pAutoProduct;
        private static MethodInfo mAutoInsertMaterial;
        private static MethodInfo mAutoRemoveProduct;

        private static PropertyInfo pSiphonWorkingNow;

        public static bool IsRimefellerActive => rimefellerLoaded;

        public static void TryApply(Harmony harmony)
        {
            if (initialized) return;
            initialized = true;
            try
            {
                tResourceConsole = GenTypes.GetTypeInAnyAssembly("Rimefeller.Building_ResourceConsole");
                tAutoclave = GenTypes.GetTypeInAnyAssembly("Rimefeller.Building_Autoclave");
                tCompOilDerrick = GenTypes.GetTypeInAnyAssembly("Rimefeller.CompOilDerrick");
                tCompSiphon = GenTypes.GetTypeInAnyAssembly("Rimefeller.CompSiphon");
                rimefellerLoaded = tResourceConsole != null || tAutoclave != null || tCompOilDerrick != null;
                if (!rimefellerLoaded) return;

                const BindingFlags AnyInst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                if (tResourceConsole != null)
                {
                    pConsoleWorkingNow = tResourceConsole.GetProperty("WorkingNow", AnyInst);
                    mConsoleUsed = tResourceConsole.GetMethod("Used", AnyInst, null, Type.EmptyTypes, null);
                    pConsoleBillStack = tResourceConsole.GetProperty("BillStack", AnyInst);
                    fConsoleComp = tResourceConsole.GetField("comp", AnyInst);
                    if (fConsoleComp != null)
                    {
                        fCompPipeNets = fConsoleComp.FieldType.GetField("PipeNets", AnyInst)
                            ?? fConsoleComp.FieldType.BaseType?.GetField("PipeNets", AnyInst);
                        Type tNet = GenTypes.GetTypeInAnyAssembly("Rimefeller.PipelineNet");
                        if (tNet != null) fNetCanCrack = tNet.GetField("CanCrack", AnyInst);
                    }
                }
                if (tCompOilDerrick != null)
                {
                    pDerrickIsDrilled = tCompOilDerrick.GetProperty("IsDrilled", AnyInst);
                    pDerrickWorkingNow = tCompOilDerrick.GetProperty("WorkingNow", AnyInst);
                    fDerrickFuelComp = tCompOilDerrick.GetField("fuelComp", AnyInst);
                    mDerrickDrill = tCompOilDerrick.GetMethod("Drill", AnyInst, null, new[] { typeof(float) }, null);
                }
                if (tAutoclave != null)
                {
                    pAutoCanLoadNow = tAutoclave.GetProperty("CanLoadNow", AnyInst);
                    pAutoCanEmptyNow = tAutoclave.GetProperty("CanEmptyNow", AnyInst);
                    pAutoSpaceLeft = tAutoclave.GetProperty("SpaceLeft", AnyInst);
                    pAutoUncured = tAutoclave.GetProperty("Uncured", AnyInst);
                    pAutoProduct = tAutoclave.GetProperty("Product", AnyInst);
                    mAutoInsertMaterial = tAutoclave.GetMethod("InsertMaterial", AnyInst, null, new[] { typeof(Thing) }, null);
                    mAutoRemoveProduct = tAutoclave.GetMethod("RemoveProduct", AnyInst, null, Type.EmptyTypes, null);
                }
                if (tCompSiphon != null)
                {
                    pSiphonWorkingNow = tCompSiphon.GetProperty("WorkingNow", AnyInst);
                }

                if (harmony != null) PatchRimefellerWorkGivers(harmony);
                Log.Message("[StorageMechanism] Rimefeller & Mines 2.0 soft bridge active.");
            }
            catch (Exception ex)
            {
                rimefellerLoaded = false;
                Bootstrap.ReportError("Compat_MinesAndRimefeller.Init", ex);
            }
        }

        private static void PatchRimefellerWorkGivers(Harmony harmony)
        {
            MethodInfo skipHasJob = typeof(Compat_MinesAndRimefeller).GetMethod(nameof(PrefixSkipHasJob), BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo skipJob = typeof(Compat_MinesAndRimefeller).GetMethod(nameof(PrefixSkipJob), BindingFlags.NonPublic | BindingFlags.Static);
            Type[] sig = { typeof(Pawn), typeof(Thing), typeof(bool) };
            string[] wgNames =
            {
                "Rimefeller.WorkGiver_OperateResourceConsole",
                "Rimefeller.WorkGiver_SuperviseDrilling",
                "Rimefeller.WorkGiver_FillAutoclave",
                "Rimefeller.WorkGiver_EmptyAutoclave"
            };
            for (int i = 0; i < wgNames.Length; i++)
            {
                Type wg = GenTypes.GetTypeInAnyAssembly(wgNames[i]);
                if (wg == null) continue;
                try
                {
                    MethodInfo mHas = wg.GetMethod("HasJobOnThing", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, sig, null);
                    if (mHas != null && mHas.ReturnType == typeof(bool) && skipHasJob != null)
                        harmony.Patch(mHas, prefix: new HarmonyMethod(skipHasJob));
                }
                catch (Exception ex) { Bootstrap.ReportError("Compat_Rimefeller.PatchHasJob." + wg.Name, ex); }
                try
                {
                    MethodInfo mJob = wg.GetMethod("JobOnThing", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, sig, null);
                    if (mJob != null && typeof(Job).IsAssignableFrom(mJob.ReturnType) && skipJob != null)
                        harmony.Patch(mJob, prefix: new HarmonyMethod(skipJob));
                }
                catch (Exception ex) { Bootstrap.ReportError("Compat_Rimefeller.PatchJob." + wg.Name, ex); }
            }
        }

        // Positional Harmony parameters (__1 = Thing, __2 = forced) stay resilient across parameter renames.
        private static bool PrefixSkipHasJob(Thing __1, bool __2, ref bool __result)
        {
            if (__2 || !(__1 is Building b) || !HasActiveTerminalOnRimefellerMachine(b)) return true;
            __result = false;
            return false;
        }

        private static bool PrefixSkipJob(Thing __1, bool __2, ref Job __result)
        {
            if (__2 || !(__1 is Building b) || !HasActiveTerminalOnRimefellerMachine(b)) return true;
            __result = null;
            return false;
        }

        public static bool IsAllowedExtraRecipeWorker(Type workerClass)
            => workerClass != null && string.Equals(workerClass.FullName, "MinesAutomated.RecipeWorker_Mine", StringComparison.Ordinal);

        public static bool IsRimefellerOutputBay(Building b)
        {
            string dn = b?.def?.defName;
            if (dn != "RefineryLoadingBay" && dn != "ChemfuelHopper") return false;
            if (b.def.modContentPack != null)
            {
                string pkg = b.def.modContentPack.PackageId ?? string.Empty;
                return pkg.IndexOf("rimefeller", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            return true;
        }

        public static bool IsRimefellerAutomatableDef(ThingDef def)
        {
            if (def == null) return false;
            string dn = def.defName;
            if (dn == "ResourceConsole" || dn == "Autoclave" || dn == "OilWell" || dn == "DeepOilWell" || dn == "ChemfuelSiphon")
                return true;
            if (rimefellerLoaded && def.thingClass != null)
            {
                if (tResourceConsole != null && tResourceConsole.IsAssignableFrom(def.thingClass)) return true;
                if (tAutoclave != null && tAutoclave.IsAssignableFrom(def.thingClass)) return true;
            }
            return false;
        }

        public static bool IsRimefellerAutomatableBuilding(Building b)
        {
            if (b == null || !b.Spawned || b.Faction != Faction.OfPlayer) return false;
            if (IsRimefellerAutomatableDef(b.def)) return true;
            if (rimefellerLoaded && tCompOilDerrick != null && b.AllComps != null)
            {
                for (int i = 0; i < b.AllComps.Count; i++)
                {
                    if (b.AllComps[i] != null && tCompOilDerrick.IsInstanceOfType(b.AllComps[i])) return true;
                }
            }
            return false;
        }

        public static Building FindLinkedRimefellerMachine(Map map, IntVec3 terminalPos)
        {
            if (!rimefellerLoaded || map == null || !terminalPos.InBounds(map)) return null;
            for (int i = 0; i < 4; i++)
            {
                IntVec3 c = terminalPos + GenAdj.CardinalDirections[i];
                if (!c.InBounds(map)) continue;
                List<Thing> things = c.GetThingList(map);
                for (int j = 0; j < things.Count; j++)
                {
                    if (!(things[j] is Building b) || !IsRimefellerAutomatableBuilding(b)) continue;
                    if (tResourceConsole != null && tResourceConsole.IsInstanceOfType(b))
                    {
                        if (b.def.hasInteractionCell && b.InteractionCell == terminalPos) return b;
                        continue;
                    }
                    return b;
                }
            }
            return null;
        }

        public static Thing FindLinkableRimefellerMachineOrBlueprint(Map map, IntVec3 terminalPos)
        {
            Building live = FindLinkedRimefellerMachine(map, terminalPos);
            if (live != null) return live;
            if (!rimefellerLoaded || map == null || !terminalPos.InBounds(map)) return null;
            for (int i = 0; i < 4; i++)
            {
                IntVec3 c = terminalPos + GenAdj.CardinalDirections[i];
                if (!c.InBounds(map)) continue;
                List<Thing> things = c.GetThingList(map);
                for (int j = 0; j < things.Count; j++)
                {
                    Thing t = things[j];
                    if (t == null || t.Faction != Faction.OfPlayer) continue;
                    ThingDef entityDef = t.def?.entityDefToBuild as ThingDef;
                    if (!IsRimefellerAutomatableDef(entityDef)) continue;
                    if (entityDef.defName == "ResourceConsole" && entityDef.hasInteractionCell)
                    {
                        if (ThingUtility.InteractionCellWhenAt(entityDef, t.Position, t.Rotation, map) == terminalPos) return t;
                        continue;
                    }
                    return t;
                }
            }
            return null;
        }

        // Single authoritative owner selector shared by both execution and colonist WorkGiver yielding.
        public static Building_SMCraftTerminal FindPrimaryTerminalForRimefellerMachine(Building b)
        {
            if (!rimefellerLoaded || b == null || !b.Spawned || b.Map == null || b.Faction != Faction.OfPlayer) return null;
            if (!IsRimefellerAutomatableBuilding(b)) return null;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(b.Map);
            if (pool == null || pool.ActiveUnitCount <= 0 || !pool.AllowsAutoWithdraw || !pool.AllowsHopperContactAbsorb) return null;

            Building_SMCraftTerminal best = null;
            CellRect adjRect = b.OccupiedRect().ExpandedBy(1);
            foreach (IntVec3 c in adjRect.EdgeCells)
            {
                if (!c.InBounds(b.Map)) continue;
                List<Thing> things = c.GetThingList(b.Map);
                for (int i = 0; i < things.Count; i++)
                {
                    if (!(things[i] is Building_SMCraftTerminal term) || !term.Spawned || !term.IsPowered || !term.AutoCraftEnabled)
                        continue;
                    if (SMCraftTerminalLogic.FindLinkedWorkbench(b.Map, term.Position) != null) continue;
                    if (!ReferenceEquals(FindLinkedRimefellerMachine(b.Map, term.Position), b)) continue;
                    if (best == null || term.thingIDNumber < best.thingIDNumber) best = term;
                }
            }
            return best;
        }

        private static bool HasActiveTerminalOnRimefellerMachine(Building b)
            => FindPrimaryTerminalForRimefellerMachine(b) != null;
    }
}
