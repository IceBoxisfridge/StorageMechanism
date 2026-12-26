using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace StorageMechanism
{
    public sealed partial class Building_SMSupplyCrate
    {
        // 0 preserves the original timed global-grid deliveries.
        private int supplyMode;
        private int nextQuota;
        public int SupplyMode => supplyMode;
        public static string SupplyKey(int mode)
            => mode == 1 ? "SM_LogKeep" : mode == 2 ? "SM_LogDefense" : "SM_LogTimed";
        public void SetSupplyMode(int mode)
        {
            supplyMode = mode == 1 || mode == 2 ? mode : 0;
            WorldComponent_SMGlobalGrid.Get()?.SyncCrateToLedger(this);
        }

        internal SMGridOfflineReason LocalStatus()
        {
            if (!Spawned || Map == null || Map.Disposed || Destroyed) return SMGridOfflineReason.MapUnloaded;
            var pool = MapComponent_StoragePool.Get(Map);
            if (Faction != Faction.OfPlayer || this.IsForbidden(Faction.OfPlayer) || this.IsBurning())
                return SMGridOfflineReason.MapLinkDisabled;
            if (pool == null || pool.ActiveUnitCount == 0) return SMGridOfflineReason.MapNoGridCore;
            return pool.AllowsAutoWithdraw ? SMGridOfflineReason.None : SMGridOfflineReason.MapEmergencySilent;
        }

        internal int FillLocal(int budget)
        {
            if (supplyMode == 0 || quotas.Count == 0 || LocalStatus() != SMGridOfflineReason.None) return 0;
            var pool = MapComponent_StoragePool.Get(Map);
            int total = 0;
            for (int q = 0; q < quotas.Count && budget > 0; q++)
            {
                if (nextQuota >= quotas.Count) nextQuota = 0;
                SMSupplyQuota quota = quotas[nextQuota++];
                ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(quota.DefName);
                if (!WorldComponent_SMGlobalGrid.IsValidSupplyCrateDef(def)) continue;
                int need = SMSupplyCrateScheduleLogic.ComputeTopUpDeficit(quota.TargetCount, CountStoredOfDef(def));
                // Re-query the index after every withdrawal. The old bucket may be rebuilt by MarkDirty.
                while (need > 0 && budget > 0 && InnerContainer.Count < SMSupplyCrateScheduleLogic.MaxCrateStacks)
                {
                    Thing stack = SMGridBalance.Pick(pool, def, null, out int avail);
                    if (stack == null) break;
                    int ask = Math.Min(need, Math.Min(avail, def.stackLimit));
                    budget--;
                    int moved = pool.TryWithdrawToContainer(this, stack, ask, InnerContainer, out Thing delivered);
                    if (moved <= 0) break;
                    need -= moved;
                    total += moved;
                    pool.RecordAudit(SMAuditKind.SupplyCrateResupply, def.defName, moved, "local#" + thingIDNumber);
                    MergeIncoming(delivered);
                }
            }
            return total;
        }

        private void MergeIncoming(Thing delivered)
        {
            if (delivered == null || delivered.Destroyed || delivered.stackCount >= delivered.def.stackLimit) return;
            var ops = new SMThingLedgerItemOps();
            for (int i = 0; i < InnerContainer.Count && !delivered.Destroyed; i++)
            {
                Thing other = InnerContainer[i];
                if (other == delivered || other.def != delivered.def || !ops.CanStackWith(other, delivered)) continue;
                try { ops.TryAbsorbStack(other, delivered, out _); }
                finally
                {
                    if (!delivered.Destroyed && delivered.stackCount > 0 && delivered.holdingOwner == null && !delivered.Spawned)
                        if (!InnerContainer.TryAdd(delivered, false))
                            MapComponent_StoragePool.Get(Map)?.RescueOrphan(delivered, Position);
                }
            }
        }

        internal void Dispense(ThingDef def, int count)
        {
            if (!Spawned || Map != Find.CurrentMap || Faction != Faction.OfPlayer || def == null || count < 1) return;
            int moved = 0;
            var pool = MapComponent_StoragePool.Get(Map);
            for (int i = InnerContainer.Count - 1; i >= 0 && moved < count; i--)
            {
                Thing t = InnerContainer[i];
                if (t == null || t.Destroyed || t.def != def) continue;
                if (!SMSafeDropResolver.TryResolveDropCell(Map, Position, t, out IntVec3 cell, out _, true,
                        c => c.DistanceToSquared(Position) <= 25 && c.GetFirstItem(Map) == null)) break;
                int ask = Math.Min(t.stackCount, Math.Min(def.stackLimit, count - moved));
                if (!InnerContainer.TryDrop(t, cell, Map, ThingPlaceMode.Direct, ask, out Thing placed)) break;
                pool?.GrantReabsorbLease(placed, 3600);
                moved += ask;
            }
            Messages.Message("SM_LogDispensed".Translate(moved, count), this,
                moved > 0 ? MessageTypeDefOf.NeutralEvent : MessageTypeDefOf.RejectInput, false);
        }
    }
}
