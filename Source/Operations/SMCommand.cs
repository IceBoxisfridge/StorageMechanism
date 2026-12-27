using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace StorageMechanism
{
    public sealed partial class Dialog_SMCommand : SMScrollableWindow
    {
        private readonly MapComponent_StoragePool pool;
        private SMOperations O => pool.Ops;
        private Map M => pool.map;
        private int Tab;
        private ThingDef selected = ThingDefOf.Steel;
        private Pawn person;
        private int amount = 10;
        private float y;
        private string result = "";
        private Vector2 scroll;
        private float height = 560;
        private readonly string[] pages = { "Adviser","Factory","Wallet","Combat","Bag","Technology","Evac","Audit" };
        private static readonly Color Accent = new Color(.40f,.92f,.81f);
        private static readonly Color Muted = new Color(.73f,.79f,.85f);
        private static readonly Color Coral = new Color(1f,.65f,.52f);
        private static string T(string key) => ("SM_O" + key).Translate();
        private static string L(string key, NamedArgument a) => ("SM_O" + key).Translate(a);
        private static string N(long n) => SMFormat.Exact(n);
        public override Vector2 InitialSize => new Vector2(978,682);

        public Dialog_SMCommand(MapComponent_StoragePool pool)
        {
            this.pool = pool;
            doCloseX = doCloseButton = forcePause = absorbInputAroundWindow = true;
            if (Find.Selector.SingleSelectedThing is Pawn pawn && pawn.Faction == Faction.OfPlayer) person = pawn;
            Refresh();
        }

        private string advice;
        private List<Thing> items;
        private List<Building> devices;
        private List<SMGridNodeSnapshot> targets;
        private List<(string text,Thing t)> rankings;
        private List<(SMDirective r,int n,int price,Thing stack)> sales;
        private int canShip;
        private long cashBase, cashFree;
        private long cashStockRevision = -1, cashClaimsRevision = -1;
        private void RefreshCash()
        {
            if (pool.Revision == cashStockRevision && pool.ReservationRevision == cashClaimsRevision) return;
            cashBase = pool.BeforeCashReserve(ThingDefOf.Silver);
            cashFree = Math.Max(0L,cashBase-(O.Get("Silver")?.keep ?? 0));
            cashStockRevision = pool.Revision;
            cashClaimsRevision = pool.ReservationRevision;
        }
        private void Refresh()
        {
            if (Tab==1 || O.projects) pool.Survey(true);
            advice = pool.Advice();
            items = pool.GetStacksOfDef(selected)?.Where(x => x != null && !x.Destroyed).ToList() ?? new List<Thing>();
            devices = pool.Devices().ToList();
            targets = pool.Destinations();
            canShip = pool.Surplus(selected);
            rankings = null; sales = null;
        }
        private void Page(int i)
        {
            result = ""; Tab = i; scroll = Vector2.zero; height = 560; Refresh();
        }
        private void Notice(string key) { result = T(key); Refresh(); }
        private void TextAt(float x,float dy,float w,string label,Color? color=null)
        {
            var old = GUI.color; GUI.color = color ?? Color.white;
            SMDialogControls.Label(new Rect(x,dy+3,w,26),label); GUI.color=old;
        }
        private bool Button(float x,float w,string text,bool active=true)
        {
            Rect r = new Rect(x,y,w,28f); TooltipHandler.TipRegion(r,text);
            return Widgets.ButtonText(r,text.Truncate(w-9f),active:active);
        }
        private void Head(string text)
        {
            y += 6;
            Widgets.DrawBoxSolid(new Rect(0,y,742,30),new Color(.09f,.23f,.26f,.92f));
            TextAt(9,y,720,text,Accent);
            y+=36;
        }
        private void Hint(string text)
        {
            float h = Mathf.Max(26,Text.CalcHeight(text,726)+5);
            var old = GUI.color; GUI.color=Muted;
            Widgets.Label(new Rect(6,y,726,h),text); GUI.color = old;
            y+=h+3;
        }
        private void Toggle(string key,ref bool value)
        {
            Widgets.CheckboxLabeled(new Rect(5,y,720,27),T(key),ref value);
            y+=33;
        }
        private void Number(int previous,int max,Action<int> set, bool zero=false)
        {
            Find.WindowStack.Add(new Dialog_SMNumber(previous,max,zero,n => { set(n); Refresh(); }));
        }
        private void SelectItem(ThingDef d) { selected=d; Page(Tab); }
        private void Choose(List<FloatMenuOption> options)
        {
            if (options.Count>0) Find.WindowStack.Add(new FloatMenu(options));
            else result=T("Empty");
        }
        private void PickPawn(bool pack)
        {
            var people = pack ? WorldComponent_SMGlobalGrid.Candidates().Where(p => p.Map == M || p.GetCaravan() != null) :
                M.mapPawns.FreeColonistsSpawned.Where(p => SMKitIssue.Eligible(p,M));
            Choose(people.Select(p => new FloatMenuOption(p.LabelShort + (p.Spawned ? "" : " / " + p.GetCaravan()?.Label),
                () => { person=p; Page(Tab); })).ToList());
        }
        private void Leave()
        {
            Close();
            Find.WindowStack.WindowOfType<Dialog_SMControlHub>()?.Close();
            Find.WindowStack.WindowOfType<Dialog_SMLogistics>()?.Close();
            Find.WindowStack.WindowOfType<Dialog_SMInventory>()?.Close();
        }

        internal void SelectTab(int tab, ThingDef focusDef = null)
        {
            bool changed = false;
            if (focusDef != null && selected != focusDef) { selected = focusDef; changed = true; }
            if (Tab != tab) { result = ""; Tab = tab; scroll = Vector2.zero; height = 560; changed = true; }
            if (changed) Refresh();
        }

        protected override void DrawContents(Rect rect)
        {
            if (M == null || M.Disposed || Find.CurrentMap != M) { if (!EmbeddedMode) Close(); return; }
            float contentX = EmbeddedMode ? 0f : 174f;
            float contentW = EmbeddedMode ? rect.width : rect.width - 174f;
            float topY = 0f;
            if (!EmbeddedMode)
            {
                Text.Font=GameFont.Medium;
                TextAt(0,0,610,T("Center") + "   /   " + WorldComponent_SMGlobalGrid.FormatMapLabel(M));
                Text.Font=GameFont.Small;
                TextAt(622,2,267,"T" + pool.Tech + "   /   " + SMReadinessLogic.GetLabelKey(pool.ReadinessMode).Translate(),Accent);
                for (int i=0;i<pages.Length;i++)
                {
                    if (SMDialogControls.Choice(new Rect(0,52+i*48,158,40),T(pages[i]),Tab==i)) Page(i);
                }
                if (Widgets.ButtonText(new Rect(0,451,158,32),"SM_LogTitle".Translate()))
                {
                    Close();
                    if (Find.WindowStack.WindowOfType<Dialog_SMLogistics>() == null)
                        Find.WindowStack.Add(new Dialog_SMLogistics(M));
                    return;
                }
                RefreshCash();
                TextAt(2,497,154,"SM_OSilverShort".Translate()+" "+N(cashFree),Muted);
                TextAt(2,525,154,"SM_OPointsShort".Translate()+" "+N(O.credits),Muted);
                topY = 50f;
            }
            else
            {
                RefreshCash();
                topY = 2f;
            }
            bool showItemPicker = !EmbeddedMode || (Tab != 0 && Tab != 3);
            float boxY;
            if (showItemPicker)
            {
                Widgets.ThingIcon(new Rect(contentX + 2f,topY,32,32),selected);
                if (Widgets.ButtonText(new Rect(contentX + 40f,topY,235,31),selected.LabelCap.ToString().Truncate(212)+" v"))
                    Find.WindowStack.Add(new Dialog_SMChooseDef(pool,SelectItem));
                TextAt(contentX + 284f,topY + 1f,206,T("Stored")+" "+N(pool.GetTotalCount(selected)),Muted);
                if (Widgets.ButtonText(new Rect(contentX + 492f,topY,115,31),"x "+amount))
                    Number(amount,5000,n=>amount=n);
                if (Widgets.ButtonText(new Rect(contentX + 613f,topY,Mathf.Max(90f, contentW - 615f),31),T("Refresh"))) Refresh();
                boxY = topY + 41f;
            }
            else
            {
                if (Widgets.ButtonText(new Rect(contentX + contentW - 110f, topY, 108f, 26f), T("Refresh"))) Refresh();
                boxY = topY + 32f;
            }
            float footerH = EmbeddedMode ? 32f : 84f;
            var box=new Rect(contentX,boxY,contentW,Mathf.Max(120f, rect.height - boxY - footerH));
            Widgets.DrawBoxSolid(box,new Color(.015f,.035f,.06f,.5f));
            Widgets.BeginScrollView(box,ref scroll,new Rect(0,0,Mathf.Max(744f, box.width - 18f),height));
            y=3;
            try
            {
                switch(Tab)
                {
                    case 0: Overview();break;
                    case 1: Factory();break;
                    case 2: Wallet();break;
                    case 3: Combat();break;
                    case 4: Packs();break;
                    case 5: Technology();break;
                    case 6: Evac();break;
                    default: Audit();break;
                }
                height=Math.Max(box.height,y+10);
            }
            finally { Widgets.EndScrollView(); }
            TextAt(contentX + 2f,rect.height - footerH + 4f,contentW - 4f,result.NullOrEmpty()?T("Hint"):result,result.NullOrEmpty()?Muted:Accent);
        }

        private void Overview()
        {
            Toggle("Notify",ref O.adviser);
            Head(T("Report"));
            Hint(advice.NullOrEmpty()?T("Normal"):advice);
            if (Button(4,176,T("Factory")))
            {
                if (EmbeddedMode) { Dialog_SMControlHub.Open(M, pool.GetFallbackDropCell(), SMHubSection.Production, 0); return; }
                Page(1);
            }
            if (Button(186,176,T("Combat")))
            {
                if (EmbeddedMode) { Dialog_SMControlHub.Open(M, pool.GetFallbackDropCell(), SMHubSection.Defense, 0); return; }
                Page(3);
            }
            if (Button(368,176,"SM_LogRoutes".Translate()))
            {
                if (EmbeddedMode) { Dialog_SMControlHub.Open(M, pool.GetFallbackDropCell(), SMHubSection.Logistics, 1); return; }
                Leave(); Find.WindowStack.Add(new Dialog_SMLogistics(M,3));return;
            }
            if (Button(550,182,T("Map")))
            {
                pool.ShowNetwork=!pool.ShowNetwork; Leave();return;
            }
            y+=35;
            Head(T("Network"));
            Hint(T("MapHint"));
            foreach (var b in devices)
            {
                if (b.Destroyed || !b.Spawned) continue;
                bool on = pool.Online(b);
                var flick = b.GetComp<CompFlickable>();
                TextAt(6,y,214,b.LabelCap);
                TextAt(225,y,101,b.Position.x+", "+b.Position.z,Muted);
                TextAt(330,y,102,on ? T("Online") : T("Off"),on?Accent:Coral);
                if (flick!=null && Button(435,147,T(flick.WantsFlick() ? "CancelFlick" : "Switch")))
                {
                    var command=flick.CompGetGizmosExtra().OfType<Command_Toggle>().FirstOrDefault(x => x.hotKey==KeyBindingDefOf.Command_TogglePower);
                    if (command!=null && !command.Disabled) command.toggleAction?.Invoke();
                }
                if (Button(590,140,T("Locate")))
                { Leave(); CameraJumper.TryJumpAndSelect(b);return; }
                y+=32;
            }
            Head(T("Priority"));
            Hint(T("PriorityHint"));
            string[] lanes={"Medic","Dress","Projects","Produce"};
            for(int i=0;i<4;i++)
            {
                TextAt(8,y,509,(i+1)+"   "+T(lanes[O.order[i]]));
                if(Button(530,92,"^",i>0)) (O.order[i-1],O.order[i])=(O.order[i],O.order[i-1]);
                if(Button(632,92,"v",i<3)) (O.order[i+1],O.order[i])=(O.order[i],O.order[i+1]);
                y+=33;
            }
        }

        private void Audit()
        {
            Head(T("Activity")+"    "+pool.AuditLog.Count+" / 500");
            Toggle("Filter",ref filter);
            var entries=pool.AuditLog.Entries;
            for(int i=entries.Count-1;i>=0;i--)
            {
                var e=entries[i];
                if (e==null || (filter && e.itemDefName!=selected.defName)) continue;
                if(y+31>=scroll.y && y<=scroll.y+520)
                {
                    var d=e.itemDefName.NullOrEmpty()?null:DefDatabase<ThingDef>.GetNamedSilentFail(e.itemDefName);
                    string op = e.kind==SMAuditKind.Withdraw ? T("Out") : e.kind==SMAuditKind.Deposit?T("In"):e.kind.ToString();
                    TextAt(6,y,135,"D"+(e.tick/60000+1)+"  "+(e.tick%60000/2500)+"h",Muted);
                    TextAt(139,y,126,op,Accent);
                    TextAt(268,y,206,(d?.label ?? e.itemDefName ?? "")+" x"+e.count);
                    TextAt(476,y,257,e.detail??"");
                }
                y+=30;
            }
        }
        private bool filter;
    }

    public sealed partial class MapComponent_StoragePool
    {
        internal bool ShowNetwork;
        internal IEnumerable<Building> Devices() => units.Cast<Building>().Concat(terminals.Select(t => t.AsBuilding))
            .Concat(hoppers).Where(b => b != null && b.Spawned && b.Faction==Faction.OfPlayer).Distinct();
        internal bool Online(Building b) => b is Building_SMStorageUnit u ? u.IsActive : b is Building_SMHopper h ?
            h.IsActive : terminals.Any(t => t.AsBuilding==b && t.IsActive && t.IsAccessUsable);
        public override void MapComponentUpdate()
        {
            if (!ShowNetwork || map != Find.CurrentMap || map.Disposed || WorldRendererUtility.WorldSelected) return;
            var core=units.FirstOrDefault(u => u.IsCore && u.IsActive);
            int rings=0;
            foreach (var b in Devices())
            {
                bool on=Online(b);
                if (!on) GenDraw.DrawRadiusRing(b.Position,1.5f,Color.red);
                if (core!=null && core!=b && on) GenDraw.DrawLineBetween(core.DrawPos,b.DrawPos);
                if (on && rings++<32)
                    GenDraw.DrawRadiusRing(b.Position,b is Building_SMHopper h ? Math.Max(1,h.EffectiveAbsorbRadius) : 30,
                        b is Building_SMHopper ? Color.yellow : Color.cyan);
            }
            foreach(var p in map.mapPawns.FreeColonistsSpawned)
                if (!NearNetwork(p.Position,30)) GenDraw.DrawRadiusRing(p.Position,1.7f,Color.red);
        }
    }
}
