using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace StorageMechanism
{
    public sealed partial class Dialog_SMLogistics
    {
        private Vector2 catalogScroll;
        private List<ThingDef> catalog;
        private string search = "", builtSearch = "", status = "";
        private int preset;
        private Pawn person;

        private void DrawEditor(Rect r, bool gear)
        {
            float y = r.y;
            List<SMStockRule> entries;
            if (gear)
            {
                if (Btn(0, y, 125, "SM_LogNewKit", Plan.kits.Count < 12))
                {
                    Plan.kits.Add(new SMGearPreset { name = "SM_LogName".Translate(Plan.kits.Count + 1) });
                    preset = Plan.kits.Count - 1;
                    scroll = Vector2.zero;
                    status = "";
                }
                if (Plan.kits.Count == 0)
                {
                    Widgets.Label(new Rect(0, y + 48, r.width, 80), "SM_LogKitHelp".Translate());
                    return;
                }
                preset = Math.Min(preset, Plan.kits.Count - 1);
                var kit = Plan.kits[preset];
                if (Widgets.ButtonText(new Rect(131, y, 85, 28), (preset + 1) + " / " + Plan.kits.Count + "  ▾"))
                {
                    var menu = new List<FloatMenuOption>();
                    for (int i = 0; i < Plan.kits.Count; i++)
                    {
                        int choice = i;
                        menu.Add(new FloatMenuOption((i + 1) + "  " + Plan.kits[i].name, () =>
                        { preset = choice; status = ""; scroll = Vector2.zero; }));
                    }
                    Find.WindowStack.Add(new FloatMenu(menu));
                }
                kit.name = Widgets.TextField(new Rect(222, y, 166, 28), kit.name);
                if (kit.name.Length > 28) kit.name = kit.name.Substring(0, 28);
                if (Btn(394, y, 88, "SM_LogRemove"))
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("SM_LogDeleteKit".Translate(kit.name), () =>
                    { pool.Ops.RemoveKit(Plan.kits.IndexOf(kit)); Plan.kits.Remove(kit); preset = 0; status = ""; }));
                if (!SMKitIssue.Eligible(person, map)) person = null;
                string pawnName = person == null ? "SM_LogPawn".Translate().ToString() : person.LabelShortCap.ToString();
                if (Widgets.ButtonText(new Rect(502, y, 185, 28), pawnName.Truncate(175)))
                {
                    var options = new List<FloatMenuOption>();
                    foreach (Pawn colonist in map.mapPawns.FreeColonistsSpawned)
                    {
                        if (!SMKitIssue.Eligible(colonist, map)) continue;
                        Pawn picked = colonist;
                        options.Add(new FloatMenuOption(picked.LabelShortCap, () => { person = picked; status = ""; }));
                    }
                    if (options.Count > 0) Find.WindowStack.Add(new FloatMenu(options));
                    else status = "SM_LogKitUnavailable".Translate();
                }
                if (Btn(693, y, r.width - 693, "SM_LogIssue", person != null && kit.items.Count > 0))
                    status = SMKitIssue.Issue(pool, person, kit);
                entries = kit.items;
                Widgets.Label(new Rect(0, y + 37, r.width, 53), "SM_LogKitHelp".Translate());
            }
            else
            {
                Widgets.CheckboxLabeled(new Rect(0, y, 260, 27), "SM_LogAutoRoute".Translate(), ref Plan.autoBalance);
                var grid = WorldComponent_SMGlobalGrid.Get();
                var reason = grid?.GetMapLinkStatus(map) ?? SMGridOfflineReason.GlobalDisabled;
                Cell(276, y, r.width - 610, reason == SMGridOfflineReason.None ?
                    "SM_GlobalGridStatusOnline".Translate().ToString() : Dialog_SMGlobalGrid.FormatOfflineReasonPublic(reason),
                    reason == SMGridOfflineReason.None ? Teal : Muted);
                if (Btn(r.width - 332, y, 132, "SM_LogPreviewBtn"))
                    Find.WindowStack.Add(new Dialog_SMRoutePreview());
                if (Btn(r.width - 196, y, 196, "SM_LogGrid")) Find.WindowStack.Add(new Dialog_SMGlobalGrid(map));
                Widgets.Label(new Rect(0, y + 37, r.width, 53), "SM_LogRouteHelp".Translate());
                entries = Plan.rules;
            }
            y += 94;
            float left = 514f;
            Cell(0, y, 234, (gear ? "SM_LogItems" : "SM_LogStock").Translate() + "   " + entries.Count + (gear ? "/12" : "/40"), Teal);
            Cell(240, y, 130, "SM_LogTarget".Translate(), Muted);
            if (!gear) Cell(348, y, 157, "SM_LogDirection".Translate(), Muted);
            Rect list = new Rect(0, y + 32, left, r.yMax - y - 72);
            DrawRules(list, entries, gear);
            Rect right = new Rect(left + 12, y, r.width - left - 12, list.height + 32);
            DrawCatalog(right, entries, gear);
            Cell(0, r.yMax - 33, r.width, string.IsNullOrEmpty(status) ?
                (gear ? "SM_LogKitNote" : "SM_LogRouteNote").Translate().ToString() : status, Teal);
        }

        private void DrawRules(Rect box, List<SMStockRule> entries, bool gear)
        {
            Widgets.DrawBoxSolid(box, new Color(0, 0, 0, .16f));
            Rect view = new Rect(0, 0, box.width - 18, entries.Count * 39f);
            Widgets.BeginScrollView(box, ref scroll, view);
            try
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var rule = entries[i];
                    ThingDef def = rule.Def;
                    float y = i * 39 + 4;
                    if (i % 2 == 0) Widgets.DrawBoxSolid(new Rect(0, y - 4, view.width, 38), Stripe);
                    if (def != null) Widgets.ThingIcon(new Rect(4, y, 28, 28), def);
                    Cell(36, y, 192, def == null ? rule.item + " (?)" : def.LabelCap + "  ×" + SMFormat.Exact(pool.GetTotalCount(def)));
                    if (!gear || def?.IsMedicine == true)
                    {
                        if (Widgets.ButtonText(new Rect(238, y, 94, 28), rule.target.ToString()))
                            Find.WindowStack.Add(new Dialog_SMRuleAmount(rule, gear ? 100 : 999999));
                    }
                    else Cell(247, y, 68, "1");
                    if (!gear)
                    {
                        if (SMDialogControls.Choice(new Rect(338, y, 58, 28), "SM_LogIn".Translate(), rule.receive)) rule.receive = !rule.receive;
                        if (SMDialogControls.Choice(new Rect(400, y, 58, 28), "SM_LogOut".Translate(), rule.send)) rule.send = !rule.send;
                    }
                    if (Widgets.ButtonText(new Rect(463, y, 29, 28), "×"))
                    {
                        entries.RemoveAt(i);
                        status = "";
                        break;
                    }
                }
            }
            finally { Widgets.EndScrollView(); }
        }

        private void DrawCatalog(Rect r, List<SMStockRule> lines, bool gear)
        {
            search = SMDialogControls.Search(new Rect(r.x, r.y, r.width, 28), search, ref catalogScroll);
            if (catalog == null || builtSearch != search)
            {
                builtSearch = search;
                string needle = search.Trim();
                catalog = new List<ThingDef>();
                foreach (ThingDef d in DefDatabase<ThingDef>.AllDefsListForReading)
                {
                    if (gear ? !SMKitIssue.Allowed(d) : !WorldComponent_SMGlobalGrid.IsValidSupplyCrateDef(d)) continue;
                    if (SMInventoryInput.Matches(d.label ?? "", d.defName, needle)) catalog.Add(d);
                }
                catalog.Sort((a, b) => string.Compare(a.label, b.label, StringComparison.CurrentCultureIgnoreCase));
            }
            Rect box = new Rect(r.x, r.y + 32, r.width, r.height - 32);
            if (catalog.Count == 0) { Widgets.Label(box, "SM_NoMatches".Translate()); return; }
            Rect view = new Rect(0, 0, box.width - 18, catalog.Count * 34f);
            Widgets.BeginScrollView(box, ref catalogScroll, view);
            try
            {
                int first = Math.Max(0, (int)(catalogScroll.y / 34f));
                int end = Math.Min(catalog.Count, first + (int)Math.Ceiling(box.height / 34f) + 1);
                for (int i = first; i < end; i++)
                {
                    ThingDef d = catalog[i];
                    float y = i * 34;
                    if (i % 2 == 0) Widgets.DrawBoxSolid(new Rect(0, y, view.width, 34), Stripe);
                    Widgets.ThingIcon(new Rect(3, y + 3, 26, 26), d);
                    Cell(34, y, view.width - 102, d.LabelCap);
                    bool exists = lines.Exists(x => x.item == d.defName);
                    if (!Widgets.ButtonText(new Rect(view.width - 61, y + 2, 59, 28), exists ? "✓" : "+",
                        active: !exists && lines.Count < (gear ? 12 : 40))) continue;
                    if (gear && SMKitIssue.Weapon(d) && lines.Exists(x => SMKitIssue.Weapon(x.Def)))
                    {
                        status = "SM_LogOneWeapon".Translate();
                        continue;
                    }
                    lines.Add(new SMStockRule { item = d.defName, target = gear ? (d.IsMedicine ? 3 : 1) : 50 });
                    scroll.y = Mathf.Max(0f, lines.Count * 39f - box.height);
                    status = "";
                }
            }
            finally { Widgets.EndScrollView(); }
        }
    }

    internal sealed class Dialog_SMRuleAmount : Window
    {
        private readonly SMStockRule rule;
        private readonly int max;
        private string buffer;
        public override Vector2 InitialSize => new Vector2(370, 159);
        internal Dialog_SMRuleAmount(SMStockRule rule, int max)
        {
            this.rule = rule;
            this.max = max;
            buffer = rule.target.ToString();
            forcePause = absorbInputAroundWindow = closeOnClickedOutside = true;
        }
        public override void OnAcceptKeyPressed()
        {
            Event.current.Use();
            if (SMInventoryInput.TryAmount(buffer, max, out int n)) { rule.target = n; Close(); }
        }
        public override void DoWindowContents(Rect r)
        {
            Widgets.Label(new Rect(0, 0, r.width, 26), "SM_LogTarget".Translate() + "   (1 – " + max + ")");
            buffer = Widgets.TextField(new Rect(0, 32, r.width, 30), buffer);
            if (Widgets.ButtonText(new Rect(0, 72, 155, 30), "CancelButton".Translate())) Close();
            if (Widgets.ButtonText(new Rect(166, 72, r.width - 166, 30), "SM_LogApply".Translate(), active:
                SMInventoryInput.TryAmount(buffer, max, out int value))) { rule.target = value; Close(); }
        }
    }

    internal sealed class Dialog_SMRoutePreview : Window
    {
        private readonly List<SMGridBalance.SMGridPreviewRow> rows;
        private Vector2 scroll;
        public override Vector2 InitialSize => new Vector2(780f, 460f);
        internal Dialog_SMRoutePreview()
        {
            doCloseX = doCloseButton = closeOnClickedOutside = absorbInputAroundWindow = true;
            rows = SMGridBalance.PreviewTransfers(WorldComponent_SMGlobalGrid.Get());
        }
        public override void DoWindowContents(Rect r)
        {
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0, 0, r.width, 32f), "SM_LogPreviewTitle".Translate());
            Text.Font = GameFont.Small;
            Widgets.Label(new Rect(0, 34f, r.width, 24f), "SM_LogPreviewHint".Translate());
            Rect box = new Rect(0, 64f, r.width, r.height - 110f);
            if (rows.Count == 0)
            {
                Widgets.Label(box, "SM_LogPreviewEmpty".Translate());
                return;
            }
            Rect view = new Rect(0, 0, box.width - 18f, rows.Count * 32f);
            Widgets.BeginScrollView(box, ref scroll, view);
            try
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    float y = i * 32f;
                    if (i % 2 == 0) Widgets.DrawLightHighlight(new Rect(0, y, view.width, 30f));
                    SMDialogControls.Label(new Rect(4, y + 4, 210, 24), row.SourceLabel + " -> " + row.DestLabel);
                    SMDialogControls.Label(new Rect(218, y + 4, 180, 24), row.ItemLabel);
                    SMDialogControls.Label(new Rect(402, y + 4, 150, 24), "SM_LogPreviewNumbers".Translate(row.Deficit, row.Transferable));
                    SMDialogControls.Label(new Rect(556, y + 4, view.width - 560, 24), row.StatusKey.Translate());
                }
            }
            finally { Widgets.EndScrollView(); }
        }
    }
}
