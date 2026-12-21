using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    // Pure, runtime-free aggro scoring & priority logic for headless S19 unit tests.
    public static class SMRaiderAggroLogic
    {
        public const float DecoyScoreBonus = 40f;
        public const float RealCoreAggroRadius = 20f;

        public static float ComputeDecoyShootingBonus(bool isEligibleHostile, bool isActiveDecoy, float vanillaScore, float distSq, float maxRadius)
        {
            if (!isEligibleHostile || !isActiveDecoy || vanillaScore <= 0f) return 0f;
            if (float.IsNaN(vanillaScore) || float.IsInfinity(vanillaScore)
                || float.IsNaN(distSq) || float.IsInfinity(distSq) || distSq < 0f
                || float.IsNaN(maxRadius) || float.IsInfinity(maxRadius) || maxRadius <= 0f)
            {
                return 0f;
            }
            float maxSq = maxRadius * maxRadius;
            if (distSq > maxSq) return 0f;
            float falloff = 1f - (distSq / (maxSq * 2f));
            return DecoyScoreBonus * falloff;
        }

        // Priority selector: active decoy (rank 2) strictly beats real core (rank 1),
        // ties broken by shorter squared distance.
        public static int SelectTargetPriorityRank(bool isActiveDecoy, bool isActiveRealCore)
        {
            if (isActiveDecoy) return 2;
            if (isActiveRealCore) return 1;
            return 0;
        }
    }

    internal static class SMRaiderAggroHelper
    {
        public static bool IsEligibleRaider(Pawn pawn)
        {
            return pawn != null && pawn.Spawned && pawn.Map != null
                && pawn.Faction != null && pawn.Faction != Faction.OfPlayer
                && pawn.Faction.HostileTo(Faction.OfPlayer)
                && !pawn.InMentalState;
        }

        public static Building FindPriorityRaidTarget(Pawn raider)
        {
            if (!IsEligibleRaider(raider)) return null;

            Map map = raider.Map;
            List<Building> buildings = map.listerBuildings?.allBuildingsColonist;
            if (buildings == null || buildings.Count == 0) return null;

            Building best = null;
            int bestRank = 0;
            int bestDistSq = int.MaxValue;

            for (int i = 0; i < buildings.Count; i++)
            {
                Building b = buildings[i];
                if (b == null || b.Destroyed || !b.Spawned || b.Faction != Faction.OfPlayer) continue;
                if (b.Position.Fogged(map) || !raider.HostileTo(b)) continue;

                bool isDecoy = b is Building_SMDecoyCore decoy && decoy.IsTaunting;
                bool isCore = !isDecoy && b is Building_SMStorageUnit unit && unit.IsCore && unit.IsActive;
                int rank = SMRaiderAggroLogic.SelectTargetPriorityRank(isDecoy, isCore);
                if (rank <= 0 || rank < bestRank) continue;

                float radius = isDecoy ? ((Building_SMDecoyCore)b).LureRadius : SMRaiderAggroLogic.RealCoreAggroRadius;
                int distSq = b.Position.DistanceToSquared(raider.Position);
                if (distSq > radius * radius) continue;
                if (rank == bestRank && distSq >= bestDistSq) continue;

                if (!TrashUtility.ShouldTrashBuilding(raider, b, false)) continue;
                if (!raider.CanReach(b, PathEndMode.Touch, Danger.Some)) continue;
                best = b;
                bestRank = rank;
                bestDistSq = distSq;
            }
            return best;
        }

        public static void TryRedirectTrashJob(Pawn pawn, ref Job result)
        {
            // Only redirect when vanilla already chose an eligible trash job so normal combat
            // AI fallthrough and close-range search bounds are never bypassed.
            if (result == null || !IsEligibleRaider(pawn))
            {
                return;
            }
            if (result.targetA.Thing is Building_SMDecoyCore existingDecoy && existingDecoy.IsTaunting)
            {
                return;
            }
            Building priorityTarget = FindPriorityRaidTarget(pawn);
            if (priorityTarget == null || ReferenceEquals(priorityTarget, result.targetA.Thing)) return;

            Job trashJob = TrashUtility.TrashJob(pawn, priorityTarget, allowPunchingInert: false, killIncappedTarget: false);
            if (trashJob != null)
            {
                result = trashJob;
            }
        }
    }

    [HarmonyPatch(typeof(AttackTargetFinder), "GetShootingTargetScore")]
    internal static class Patch_RaiderShootingAggroScore
    {
        private static void Postfix(IAttackTarget target, IAttackTargetSearcher searcher, ref float __result)
        {
            if (target == null || searcher == null || __result <= 0f) return;
            try
            {
                Thing attacker = searcher.Thing;
                Thing victim = target.Thing;
                if (attacker == null || victim == null || attacker.Map == null || attacker.Map != victim.Map) return;
                if (attacker.Faction == null || attacker.Faction == Faction.OfPlayer || !attacker.Faction.HostileTo(Faction.OfPlayer)) return;
                if (attacker is Pawn p && p.InMentalState) return;
                if (!attacker.HostileTo(victim)) return;

                if (victim is Building_SMDecoyCore decoy && decoy.IsTaunting)
                {
                    float distSq = attacker.Position.DistanceToSquared(victim.Position);
                    __result += SMRaiderAggroLogic.ComputeDecoyShootingBonus(true, true, __result, distSq, decoy.LureRadius);
                }
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("RaiderShootingAggroScore", ex);
            }
        }
    }

    [HarmonyPatch(typeof(JobGiver_AITrashColonyClose), "TryGiveJob")]
    internal static class Patch_RaiderTrashCloseCoreAggro
    {
        private static void Postfix(Pawn pawn, ref Job __result)
        {
            try
            {
                SMRaiderAggroHelper.TryRedirectTrashJob(pawn, ref __result);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("RaiderTrashCloseCoreAggro", ex);
            }
        }
    }

    [HarmonyPatch(typeof(JobGiver_AITrashBuildingsDistant), "TryGiveJob")]
    internal static class Patch_RaiderTrashDistantCoreAggro
    {
        private static void Postfix(Pawn pawn, ref Job __result)
        {
            try
            {
                SMRaiderAggroHelper.TryRedirectTrashJob(pawn, ref __result);
            }
            catch (Exception ex)
            {
                Bootstrap.ReportError("RaiderTrashDistantCoreAggro", ex);
            }
        }
    }
}
