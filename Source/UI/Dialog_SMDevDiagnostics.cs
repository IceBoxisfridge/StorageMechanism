using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // Developer diagnostic panel & 500-entry read-only audit log viewer.
    public sealed class Dialog_SMDevDiagnostics : SMScrollableWindow
    {
        private readonly Map map;
        private int activeTab;
        private Vector2 auditScrollPos;

        public override Vector2 InitialSize => new Vector2(760f, 600f);

        public Dialog_SMDevDiagnostics(Map map)
        {
            this.map = map;
            doCloseX = true;
            draggable = true;
            resizeable = true;
            absorbInputAroundWindow = false;
        }

        protected override void DrawContents(Rect inRect)
        {
            MapComponent_StoragePool pool = MapComponent_StoragePool.Get(map);
            if (map == null || pool == null)
            {
                Close();
                return;
            }

            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width, 32f), "SM_DevDiagTitle".Translate());
            Text.Font = GameFont.Small;

            float y = inRect.y + 38f;
            float tabW = 200f;
            int auditCount = pool.AuditLog != null ? pool.AuditLog.Count : 0;

            if (SMDialogControls.Choice(new Rect(inRect.x, y, tabW, 28f), "SM_DevDiagTabOverview".Translate(), activeTab == 0))
            {
                activeTab = 0;
            }
            if (SMDialogControls.Choice(new Rect(inRect.x + tabW + 8f, y, tabW + 40f, 28f), "SM_DevDiagTabAudit".Translate(auditCount), activeTab == 1))
            {
                activeTab = 1;
            }
            y += 36f;

            float footerH = 38f;
            Rect contentRect = new Rect(inRect.x, y, inRect.width, Math.Max(100f, inRect.yMax - footerH - y - 6f));
            if (activeTab == 0)
            {
                DrawOverviewTab(contentRect, pool);
            }
            else
            {
                DrawAuditTab(contentRect, pool);
            }

            float fy = inRect.yMax - 32f;
            if (Widgets.ButtonText(new Rect(inRect.xMax - 120f, fy, 120f, 30f), "SM_DevDiagClose".Translate()))
            {
                Close();
            }
        }

        private static void DrawOverviewTab(Rect rect, MapComponent_StoragePool pool)
        {
            Listing_Standard ls = new Listing_Standard();
            ls.Begin(rect);

            pool.GetTotalSlotStats(out long used, out long total);
            ls.Label("SM_DevDiagPoolStats".Translate(
                SMFormat.Exact(used),
                SMFormat.Capacity(total, pool.HasInfiniteCapacity),
                pool.ActiveUnitCount,
                pool.ActiveTerminalCount,
                pool.ActiveHopperCount));

            bool hideWealth = StorageMechanismMod.Settings != null && StorageMechanismMod.Settings.hidePoolWealth;
            string wealthLabel = (hideWealth ? "SM_DevDiagYes" : "SM_DevDiagNo").Translate().ToString();
            string modeLabel = SMReadinessLogic.GetLabelKey(pool.ReadinessMode).Translate().ToString();
            ls.Label("SM_DevDiagGateStats".Translate(
                modeLabel,
                wealthLabel,
                pool.ActiveClaimCount,
                pool.ActiveReabsorbLeaseCount));

            ls.Label("SM_DevDiagTxStats".Translate(
                pool.CommittedTxCount,
                pool.RolledBackTxCount,
                pool.PendingTxCount,
                pool.TxStagingCount));

            ls.Gap(8f);
            int cryoStacks = pool.CryoVault != null ? pool.CryoVault.FrozenStackCount : 0;
            long cryoItems = pool.CryoVault != null ? pool.CryoVault.FrozenItemCount : 0L;
            ls.Label("SM_DevDiagCryoStats".Translate(cryoStacks, SMFormat.Exact(cryoItems)));

            SMSelfHealReport rep = pool.LastSelfHealReport;
            ls.Label("SM_DevDiagSelfHealStats".Translate(
                rep != null ? rep.lastRunTick : 0,
                rep != null ? rep.stage1RemovedNullOrDestroyed : 0,
                rep != null ? rep.stage2DedupedReferences : 0,
                rep != null ? rep.stage3RehomedOrphans : 0,
                rep != null ? rep.stage4PrunedStaleClaimsAndLeases : 0));

            ls.Gap(14f);
            Rect btnRow = ls.GetRect(32f);
            if (Widgets.ButtonText(new Rect(btnRow.x, btnRow.y, 210f, 30f), "SM_DevDiagRunSelfHeal".Translate()))
            {
                SMSelfHealReport res = SMGhostSelfHealer.RunStagedSelfHeal(pool);
                int healed = res != null ? res.TotalHealed : 0;
                Messages.Message("SM_DevDiagSelfHealDone".Translate(healed), MessageTypeDefOf.NeutralEvent, false);
            }
            if (pool.HasCryoItems && Widgets.ButtonText(new Rect(btnRow.x + 220f, btnRow.y, 190f, 30f), "SM_DevDiagThawNow".Translate()))
            {
                pool.ThawCryoVaultWithFeedback();
            }

            ls.End();
        }

        private void DrawAuditTab(Rect rect, MapComponent_StoragePool pool)
        {
            Rect topRow = new Rect(rect.x, rect.y, rect.width, 30f);
            if (Widgets.ButtonText(new Rect(topRow.xMax - 200f, topRow.y, 200f, 28f), "SM_DevDiagClearAudit".Translate()))
            {
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("SM_ClearAuditConfirm".Translate(),
                    () => { pool.AuditLog?.Clear(); auditScrollPos = Vector2.zero; }));
            }

            Rect listOuter = new Rect(rect.x, topRow.yMax + 6f, rect.width, Math.Max(60f, rect.height - 36f));
            Widgets.DrawBoxSolid(listOuter, new Color(0.11f, 0.12f, 0.14f, 0.72f));

            IReadOnlyList<SMAuditEntry> entries = pool.AuditLog != null ? pool.AuditLog.Entries : null;
            if (entries == null || entries.Count == 0)
            {
                GUI.color = Color.gray;
                Widgets.Label(listOuter.ContractedBy(8f), "SM_DevDiagAuditEmpty".Translate());
                GUI.color = Color.white;
                return;
            }

            float rowH = 22f;
            Rect viewRect = new Rect(0f, 0f, listOuter.width - 26f, entries.Count * rowH + 8f);
            Widgets.BeginScrollView(listOuter.ContractedBy(4f), ref auditScrollPos, viewRect);
            // Display newest first.
            for (int i = 0; i < entries.Count; i++)
            {
                SMAuditEntry e = entries[entries.Count - 1 - i];
                if (e == null)
                {
                    continue;
                }
                Rect row = new Rect(4f, i * rowH + 2f, viewRect.width - 8f, rowH);
                string line = "[" + e.tick + "] [" + e.kind + "] "
                    + (string.IsNullOrEmpty(e.itemDefName) ? "-" : e.itemDefName)
                    + " x" + e.count
                    + (string.IsNullOrEmpty(e.detail) ? string.Empty : " — " + e.detail);
                SMDialogControls.Label(row, line);
            }
            Widgets.EndScrollView();
        }
    }
}
