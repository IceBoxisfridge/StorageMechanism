using System;
using System.Collections.Generic;

namespace StorageMechanism
{
    // Pure, runtime-free upgrade math & identity-preserving transfer helper so headless tests
    // can invoke every method directly without RimWorld / Verse / Unity assemblies.
    public struct SMUpgradeCostEntry
    {
        public string DefName;
        public int Count;

        public SMUpgradeCostEntry(string defName, int count)
        {
            DefName = defName;
            Count = count;
        }
    }

    public enum SMUpgradeMaterialSource
    {
        None = 0,
        Ground = 1,
        Pool = 2
    }

    public struct SMUpgradeDeliverySelection<TGround, TTerminal, TStack>
    {
        public SMUpgradeMaterialSource Source;
        public TGround Ground;
        public TTerminal Terminal;
        public TStack Stack;
        public int Count;
    }

    public static class SMUpgradeMath
    {
        public const float MinUpgradeWork = 600f;

        public static List<SMUpgradeCostEntry> ComputeDifferentialCosts(
            IReadOnlyList<SMUpgradeCostEntry> sourceCosts,
            IReadOnlyList<SMUpgradeCostEntry> targetCosts)
        {
            List<SMUpgradeCostEntry> result = new List<SMUpgradeCostEntry>();
            if (targetCosts == null || targetCosts.Count == 0) return result;

            Dictionary<string, long> sourceTotals = new Dictionary<string, long>(StringComparer.Ordinal);
            if (sourceCosts != null)
            {
                for (int i = 0; i < sourceCosts.Count; i++)
                {
                    SMUpgradeCostEntry e = sourceCosts[i];
                    if (string.IsNullOrEmpty(e.DefName) || e.Count <= 0) continue;
                    long cur;
                    sourceTotals.TryGetValue(e.DefName, out cur);
                    sourceTotals[e.DefName] = ClampAdd(cur, e.Count);
                }
            }

            List<string> order = new List<string>();
            Dictionary<string, long> targetTotals = new Dictionary<string, long>(StringComparer.Ordinal);
            for (int i = 0; i < targetCosts.Count; i++)
            {
                SMUpgradeCostEntry e = targetCosts[i];
                if (string.IsNullOrEmpty(e.DefName) || e.Count <= 0) continue;
                if (!targetTotals.ContainsKey(e.DefName))
                {
                    order.Add(e.DefName);
                    targetTotals[e.DefName] = 0L;
                }
                targetTotals[e.DefName] = ClampAdd(targetTotals[e.DefName], e.Count);
            }

            for (int i = 0; i < order.Count; i++)
            {
                string defName = order[i];
                long source;
                if (!sourceTotals.TryGetValue(defName, out source)) source = 0L;
                long diff = targetTotals[defName] - source;
                if (diff <= 0L) continue;
                result.Add(new SMUpgradeCostEntry(defName, diff > int.MaxValue ? int.MaxValue : (int)diff));
            }
            return result;
        }

        private static long ClampAdd(long current, int delta)
        {
            long next = current + delta;
            return next > int.MaxValue ? int.MaxValue : next;
        }

        public static float ComputeUpgradeWork(float sourceWork, float targetWork, float explicitWork)
        {
            if (!float.IsNaN(explicitWork) && !float.IsInfinity(explicitWork) && explicitWork > 0f)
            {
                return explicitWork;
            }
            float diff = SanitizeWorkDone(targetWork) - SanitizeWorkDone(sourceWork);
            return diff > MinUpgradeWork ? diff : MinUpgradeWork;
        }

        public static int ComputeMissingCount(int required, int delivered)
        {
            if (required <= 0) return 0;
            if (delivered <= 0) return required;
            return delivered >= required ? 0 : (required - delivered);
        }

        public static int ComputeDeliveryCount(int missing, int available, int carrySpace)
        {
            if (missing <= 0 || available <= 0 || carrySpace <= 0) return 0;
            return Math.Min(missing, Math.Min(available, carrySpace));
        }

        public static SMUpgradeMaterialSource ChooseMaterialSource(
            bool hasGround, int groundDistSq, bool hasPool, int terminalDistSq)
        {
            hasGround = hasGround && groundDistSq >= 0;
            hasPool = hasPool && terminalDistSq >= 0;
            if (!hasGround) return hasPool ? SMUpgradeMaterialSource.Pool : SMUpgradeMaterialSource.None;
            if (!hasPool) return SMUpgradeMaterialSource.Ground;
            return terminalDistSq < groundDistSq ? SMUpgradeMaterialSource.Pool : SMUpgradeMaterialSource.Ground;
        }

        // Compare sources within the first deliverable cost. Both lookups are queries only.
        public static bool TrySelectDeliveryCandidate<TReq, TGround, TTerminal, TStack>(
            IReadOnlyList<TReq> costs, Func<TReq, int> getMissing, Func<TReq, int> getCarrySpace,
            Func<TReq, (TTerminal Terminal, TStack Stack, int Available, int DistSq)> findPool,
            Func<TReq, bool, int, (TGround Ground, int Available, int DistSq)> findGround,
            out SMUpgradeDeliverySelection<TGround, TTerminal, TStack> plan)
            where TGround : class where TTerminal : class where TStack : class
        {
            plan = default;
            if (costs == null || getMissing == null || getCarrySpace == null ||
                findPool == null || findGround == null) return false;

            for (int i = 0; i < costs.Count; i++)
            {
                TReq req = costs[i];
                if (req is null) continue;
                int missing = getMissing(req);
                if (missing <= 0) continue;
                int space = getCarrySpace(req);
                if (space <= 0) continue;

                var pool = findPool(req);
                int poolCount = ComputeDeliveryCount(missing, pool.Available, space);
                bool hasPool = pool.Terminal != null && pool.Stack != null && poolCount > 0 && pool.DistSq >= 0;
                var ground = findGround(req, hasPool, hasPool ? pool.DistSq : 0);
                int groundCount = ComputeDeliveryCount(missing, ground.Available, space);
                bool hasGround = ground.Ground != null && groundCount > 0;

                plan.Source = ChooseMaterialSource(hasGround, ground.DistSq, hasPool, pool.DistSq);
                if (plan.Source == SMUpgradeMaterialSource.None) continue;
                if (plan.Source == SMUpgradeMaterialSource.Ground)
                {
                    plan.Ground = ground.Ground;
                    plan.Count = groundCount;
                }
                else
                {
                    plan.Terminal = pool.Terminal;
                    plan.Stack = pool.Stack;
                    plan.Count = poolCount;
                }
                return true;
            }
            return false;
        }

        public static float SanitizeWorkDone(float workDone)
        {
            if (float.IsNaN(workDone) || float.IsInfinity(workDone) || workDone < 0f) return 0f;
            return workDone;
        }

        public static float ComputeProgressFraction(float workDone, float totalWork)
        {
            float safeTotal = SanitizeWorkDone(totalWork);
            if (safeTotal <= 0f) return 1f;
            float fraction = SanitizeWorkDone(workDone) / safeTotal;
            if (float.IsNaN(fraction) || fraction < 0f) return 0f;
            return fraction > 1f ? 1f : fraction;
        }
    }

    public static class SMUpgradeTransfer
    {
        // Moves every stack from sourceSnapshot into the target container while keeping the exact
        // Thing instances (no DTO rebuild, no stack merging). On any failure every moved stack is
        // rolled back so neither container can ever lose or duplicate items.
        public static bool TransferAllPreservingIdentity<TItem>(
            IReadOnlyList<TItem> sourceSnapshot,
            Func<TItem, bool> removeFromSource,
            Func<TItem, bool> addToSource,
            Func<TItem, bool> addToTarget,
            Func<TItem, bool> removeFromTarget,
            Func<TItem, int> getCount,
            out int transferredStacks,
            out long transferredCount,
            Action<Exception> onRollbackError = null) where TItem : class
        {
            transferredStacks = 0;
            transferredCount = 0L;
            if (removeFromSource == null || addToSource == null || addToTarget == null ||
                removeFromTarget == null || getCount == null)
            {
                return false;
            }
            if (sourceSnapshot == null || sourceSnapshot.Count == 0) return true;

            List<TItem> moved = new List<TItem>(sourceSnapshot.Count);
            long total = 0L;
            for (int i = 0; i < sourceSnapshot.Count; i++)
            {
                TItem item = sourceSnapshot[i];
                if (item == null) continue;
                int count = getCount(item);
                if (count <= 0) continue;

                bool removed = false;
                bool failed = false;
                try
                {
                    if (!removeFromSource(item)) failed = true;
                    else
                    {
                        removed = true;
                        if (!addToTarget(item)) failed = true;
                    }
                }
                catch (Exception ex)
                {
                    onRollbackError?.Invoke(ex);
                    failed = true;
                }

                if (failed)
                {
                    // Item already left the source: put it straight back before unwinding.
                    if (removed) TryInvoke(addToSource, item, onRollbackError);
                    Rollback(moved, removeFromTarget, addToSource, onRollbackError);
                    transferredStacks = 0;
                    transferredCount = 0L;
                    return false;
                }
                moved.Add(item);
                total += count;
            }

            transferredStacks = moved.Count;
            transferredCount = total;
            return true;
        }

        private static void Rollback<TItem>(List<TItem> moved, Func<TItem, bool> removeFromTarget, Func<TItem, bool> addToSource, Action<Exception> onRollbackError)
            where TItem : class
        {
            for (int i = moved.Count - 1; i >= 0; i--)
            {
                TItem back = moved[i];
                if (back == null) continue;
                TryInvoke(removeFromTarget, back, onRollbackError);
                TryInvoke(addToSource, back, onRollbackError);
            }
        }

        private static void TryInvoke<TItem>(Func<TItem, bool> action, TItem item, Action<Exception> onRollbackError)
        {
            if (action == null) return;
            try
            {
                if (!action(item))
                {
                    onRollbackError?.Invoke(new InvalidOperationException("Upgrade transfer rollback step returned false."));
                }
            }
            catch (Exception ex)
            {
                onRollbackError?.Invoke(ex);
            }
        }
    }
}
