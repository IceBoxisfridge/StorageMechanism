using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed class MainButtonWorker_SMVault : MainButtonWorker
    {
        public override bool Visible
        {
            get
            {
                if (StorageMechanismMod.Settings != null && !StorageMechanismMod.Settings.showMainTabButton)
                    return false;
                if (Current.ProgramState != ProgramState.Playing) return false;
                Map map = Find.CurrentMap;
                if (map == null || map.Disposed) return false;
                MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
                return pool != null && (pool.ActiveUnitCount > 0 || pool.ActiveTerminalCount > 0 || pool.HasCryoItems);
            }
        }

        public override void Activate()
        {
            Map map = Find.CurrentMap;
            if (map == null || map.Disposed) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null) return;
            SMInventoryInput.Toggle(pool, pool.GetFallbackDropCell());
        }

        public override void DoButton(Rect rect)
        {
            base.DoButton(rect);
            Map map = Find.CurrentMap;
            if (map == null || map.Disposed) return;
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (pool == null) return;

            bool open = Find.WindowStack?.WindowOfType<Dialog_SMControlHub>() != null;
            if (open)
            {
                Widgets.DrawBoxSolid(new Rect(rect.x + 2f, rect.yMax - 3f, rect.width - 4f, 3f), SMInventoryVisuals.AccentCyan);
            }

            pool.GetTotalSlotStats(out long used, out long total);
            float ratio = !pool.HasInfiniteCapacity && total > 0 ? (float)used / total : 0f;
            int alert = SMInventoryVisuals.EvaluateAlertLevel(ratio, pool.HasInfiniteCapacity, pool.HasCryoItems, pool.IsOrbitalScanActive);
            if (alert > 0)
            {
                Color dotColor = alert >= 2 ? SMInventoryVisuals.AlertCoral : SMInventoryVisuals.WarnAmber;
                Widgets.DrawBoxSolid(new Rect(rect.xMax - 11f, rect.y + 4f, 7f, 7f), dotColor);
            }
        }
    }
}
