using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    // S31 Configuration Dialog for Building_SMSupplyCrate:
    // Manage target supply quotas, resupply day cycle, quick expedition presets, and manual top-up.
    public sealed class Dialog_SMSupplyCrateConfig : SMScrollableWindow
    {
        private static readonly int[] IntervalPresets = { 1, 2, 3, 5, 7, 15 };
        private static readonly string[] QuickPresetDefs =
        {
            "MealSurvivalPack",
            "MealSimple",
            "MedicineIndustrial",
            "Chemfuel",
            "Steel",
            "ComponentIndustrial"
        };

        private readonly Building_SMSupplyCrate crate;
        private readonly List<ThingDef> catalogDefs = new List<ThingDef>(64);
        private string searchText = string.Empty;
        private string cachedSearch = null;
        private Vector2 quotaScroll;
        private Vector2 catalogScroll;

        private static readonly Color BgPanel = new Color(0.08f, 0.10f, 0.12f, 0.92f);
        private static readonly Color BorderCol = new Color(0.28f, 0.34f, 0.40f, 0.90f);
        private static readonly Color RowAlt = new Color(1f, 1f, 1f, 0.04f);
        private static readonly Color ColOnline = new Color(0.36f, 0.84f, 0.48f);
        private static readonly Color ColOffline = new Color(0.95f, 0.36f, 0.34f);
        private static readonly Color ColMuted = new Color(0.65f, 0.68f, 0.72f);

        public override Vector2 InitialSize => new Vector2(840f, 600f);

        public Dialog_SMSupplyCrateConfig(Building_SMSupplyCrate crate)
        {
            this.crate = crate;
            doCloseX = true;
            doCloseButton = true;
            absorbInputAroundWindow = true;
            closeOnClickedOutside = true;
        }

        protected override void DrawContents(Rect inRect)
        {
            if (crate == null || crate.Destroyed || !crate.Spawned || crate.Faction != Faction.OfPlayer)
            {
                Close();
                return;
            }

            float y = inRect.y;

            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(inRect.x, y, inRect.width - 210f, 32f), "SM_SupplyCrateDialogTitle".Translate(crate.LabelCap));
            Text.Font = GameFont.Small;

            WorldComponent_SMGlobalGrid grid = WorldComponent_SMGlobalGrid.Get();
            SMGridOfflineReason reason = grid != null ? grid.GetSupplyCrateLinkStatus(crate) : SMGridOfflineReason.GlobalDisabled;
            bool online = (crate.SupplyMode == 0 ? reason : crate.LocalStatus()) == SMGridOfflineReason.None;
            DrawLabel(new Rect(inRect.xMax - 205f, y + 4f, 174f, 24f),
                (online ? "SM_GlobalGridStatusOnline" : "SM_GlobalGridStatusOffline").Translate(),
                online ? ColOnline : ColOffline, TextAnchor.MiddleRight);
            y += 36f;

            float modeW = (inRect.width - 8f) / 3f;
            for (int i = 0; i < 3; i++)
                if (SMDialogControls.Choice(new Rect(inRect.x + i * (modeW + 4f), y, modeW, 28f),
                    Building_SMSupplyCrate.SupplyKey(i).Translate(), crate.SupplyMode == i))
                    crate.SetSupplyMode(i);
            y += 34f;
            // Schedule & toggle bar
            bool autoOn = crate.AutoResupplyEnabled;
            Widgets.CheckboxLabeled(new Rect(inRect.x, y, 200f, 26f), "SM_LogAuto".Translate(), ref autoOn);
            if (autoOn != crate.AutoResupplyEnabled) crate.SetAutoResupply(autoOn);

            if (crate.SupplyMode != 0)
                Widgets.Label(new Rect(inRect.x + 216f, y + 2f, inRect.width - 216f, 28f),
                    (crate.SupplyMode == 1 ? "SM_LogKeepHint" : "SM_LogDefenseHint").Translate());
            else
            {
            Widgets.Label(new Rect(inRect.x + 216f, y + 2f, 110f, 24f), "SM_SupplyCrateIntervalLabel".Translate());
            float ix = inRect.x + 328f;
            for (int i = 0; i < IntervalPresets.Length; i++)
            {
                int days = IntervalPresets[i];
                Rect br = new Rect(ix + i * 54f, y, 50f, 26f);
                if (SMDialogControls.Choice(br, "SM_SupplyCrateDaysBtn".Translate(days), crate.IntervalDays == days))
                {
                    crate.SetIntervalDays(days);
                }
            }
            }
            y += 34f;
            // Quick presets row
            Widgets.Label(new Rect(inRect.x, y + 2f, 96f, 24f), "SM_SupplyCrateQuickAddLabel".Translate());
            float qx = inRect.x + 100f;
            float qBtnW = (inRect.width - 100f - (QuickPresetDefs.Length - 1) * 4f) / QuickPresetDefs.Length;
            for (int i = 0; i < QuickPresetDefs.Length; i++)
            {
                ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(QuickPresetDefs[i]);
                if (d == null) continue;
                Rect pr = new Rect(qx + i * (qBtnW + 4f), y, qBtnW, 26f);
                TooltipHandler.TipRegion(pr, d.LabelCap.ToString());
                if (Widgets.ButtonText(pr, d.LabelCap.ToString().Truncate(pr.width - 8f)))
                {
                    int defAmt = d.stackLimit > 0 ? Math.Min(d.stackLimit, 30) : 10;
                    crate.SetOrAddQuota(d.defName, defAmt);
                }
            }
            y += 34f;

            // Two-column layout: Left = Configured Quotas, Right = Add Stackable Supply
            float colGap = 10f;
            float leftW = inRect.width * 0.56f;
            float rightW = inRect.width - leftW - colGap;
            float bodyH = Math.Max(180f, inRect.yMax - y - 48f);

            DrawQuotaList(new Rect(inRect.x, y, leftW, bodyH));
            DrawCatalogList(new Rect(inRect.x + leftW + colGap, y, rightW, bodyH));
        }

        private void DrawQuotaList(Rect rect)
        {
            SMDialogControls.Label(new Rect(rect.x, rect.y, rect.width, 22f),
                "SM_SupplyCrateQuotaHeader".Translate(crate.Quotas.Count, SMSupplyCrateScheduleLogic.MaxQuotaEntries)
                + "   ·   " + "SM_LogDispenseHint".Translate());
            Rect box = new Rect(rect.x, rect.y + 24f, rect.width, rect.height - 24f);
            Widgets.DrawBoxSolid(box, BgPanel);
            GUI.color = BorderCol;
            Widgets.DrawBox(box, 1);
            GUI.color = Color.white;

            Rect inner = box.ContractedBy(4f);
            IReadOnlyList<SMSupplyQuota> list = crate.Quotas;
            if (list.Count == 0)
            {
                DrawLabel(inner, "SM_SupplyCrateQuotaEmpty".Translate(), ColMuted, TextAnchor.MiddleCenter);
                return;
            }

            float rowH = 32f;
            Rect view = new Rect(0f, 0f, inner.width - 16f, list.Count * rowH);
            Widgets.BeginScrollView(inner, ref quotaScroll, view);
            for (int i = 0; i < list.Count; i++)
            {
                SMSupplyQuota q = list[i];
                ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(q.DefName);
                Rect row = new Rect(0f, i * rowH, view.width, rowH);
                if (i % 2 == 1) Widgets.DrawBoxSolid(row, RowAlt);
                Widgets.DrawHighlightIfMouseover(row);

                if (d != null) Widgets.ThingIcon(new Rect(4f, row.y + 4f, 24f, 24f), d);
                string label = d != null ? d.LabelCap.ToString() : q.DefName;
                int stored = crate.CountStoredOfDef(d);
                float bx = view.width - 150f;
                Rect name = new Rect(32f, row.y, bx - 143f, rowH);
                string amount = stored + " / " + q.TargetCount;
                DrawLabel(name, label.Truncate(name.width), stored > 0 ? ColOnline : Color.white, TextAnchor.MiddleLeft);
                TooltipHandler.TipRegion(name, label + "  " + amount + "\n" + "SM_LogDispenseHint".Translate());
                if (stored > 0 && Widgets.ButtonInvisible(name))
                    Find.WindowStack.Add(new Dialog_SMWithdrawAmount(label, stored, Math.Min(stored, d.stackLimit),
                        n => crate.Dispense(d, n)));
                DrawLabel(new Rect(bx - 106f, row.y, 100f, rowH), amount.Truncate(100f),
                    stored >= q.TargetCount ? ColOnline : Color.white, TextAnchor.MiddleRight);
                if (Widgets.ButtonText(new Rect(bx, row.y + 3f, 34f, 26f), "-10")) crate.SetOrAddQuota(q.DefName, Math.Max(1, q.TargetCount - 10));
                if (Widgets.ButtonText(new Rect(bx + 36f, row.y + 3f, 28f, 26f), "-1")) crate.SetOrAddQuota(q.DefName, Math.Max(1, q.TargetCount - 1));
                if (Widgets.ButtonText(new Rect(bx + 66f, row.y + 3f, 28f, 26f), "+1")) crate.SetOrAddQuota(q.DefName, q.TargetCount + 1);
                if (Widgets.ButtonText(new Rect(bx + 96f, row.y + 3f, 34f, 26f), "+10")) crate.SetOrAddQuota(q.DefName, q.TargetCount + 10);
                if (Widgets.ButtonText(new Rect(bx + 132f, row.y + 3f, 18f, 26f), "×"))
                {
                    crate.RemoveQuota(q.DefName);
                    break;
                }
            }
            Widgets.EndScrollView();
        }

        private void DrawCatalogList(Rect rect)
        {
            Widgets.Label(new Rect(rect.x, rect.y, rect.width, 22f), "SM_SupplyCrateAddHeader".Translate());
            searchText = SMDialogControls.Search(new Rect(rect.x, rect.y + 24f, rect.width, 26f), searchText, ref catalogScroll);
            RebuildCatalogIfNeeded();

            Rect box = new Rect(rect.x, rect.y + 54f, rect.width, rect.height - 54f);
            Widgets.DrawBoxSolid(box, BgPanel);
            GUI.color = BorderCol;
            Widgets.DrawBox(box, 1);
            GUI.color = Color.white;

            Rect inner = box.ContractedBy(4f);
            if (catalogDefs.Count == 0) { Widgets.Label(inner, "SM_NoMatches".Translate()); return; }
            float rowH = 28f;
            Rect view = new Rect(0f, 0f, inner.width - 16f, catalogDefs.Count * rowH);
            Widgets.BeginScrollView(inner, ref catalogScroll, view);
            for (int i = 0; i < catalogDefs.Count; i++)
            {
                ThingDef d = catalogDefs[i];
                Rect row = new Rect(0f, i * rowH, view.width, rowH);
                if (i % 2 == 1) Widgets.DrawBoxSolid(row, RowAlt);
                Widgets.DrawHighlightIfMouseover(row);
                Widgets.ThingIcon(new Rect(4f, row.y + 3f, 22f, 22f), d);
                DrawLabel(new Rect(30f, row.y, view.width - 88f, rowH), d.LabelCap.ToString().Truncate(view.width - 92f), Color.white, TextAnchor.MiddleLeft);
                if (Widgets.ButtonText(new Rect(view.width - 52f, row.y + 2f, 48f, 24f), "SM_SupplyCrateAddBtn".Translate()))
                {
                    int defAmt = d.stackLimit > 0 ? Math.Min(d.stackLimit, 25) : 10;
                    crate.SetOrAddQuota(d.defName, defAmt);
                }
            }
            Widgets.EndScrollView();
        }

        private void RebuildCatalogIfNeeded()
        {
            if (cachedSearch == searchText) return;
            cachedSearch = searchText;
            catalogDefs.Clear();
            string needle = string.IsNullOrWhiteSpace(searchText) ? null : searchText.Trim().ToLowerInvariant();
            List<ThingDef> all = DefDatabase<ThingDef>.AllDefsListForReading;
            if (all == null) return;
            for (int i = 0; i < all.Count; i++)
            {
                ThingDef d = all[i];
                if (!WorldComponent_SMGlobalGrid.IsValidSupplyCrateDef(d)) continue;
                if (needle != null)
                {
                    string key = (d.label + " " + d.defName).ToLowerInvariant();
                    if (key.IndexOf(needle, StringComparison.Ordinal) < 0) continue;
                }
                catalogDefs.Add(d);
                if (catalogDefs.Count >= 120) break;
            }
            catalogDefs.Sort((a, b) => string.Compare(a.label, b.label, StringComparison.CurrentCultureIgnoreCase));
        }

        private static void DrawLabel(Rect rect, string text, Color color, TextAnchor anchor)
        {
            TextAnchor prevA = Text.Anchor;
            Color prevC = GUI.color;
            Text.Anchor = anchor;
            GUI.color = color;
            Widgets.Label(rect, text);
            GUI.color = prevC;
            Text.Anchor = prevA;
        }
    }
}
