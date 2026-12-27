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
    internal sealed class Dialog_SMNumber : Window
    {
        private readonly int max;
        private readonly bool zero;
        private readonly Action<int> accept;
        private readonly Func<int,string> preview;
        private string input;
        private bool submitted;
        public override Vector2 InitialSize => new Vector2(400f,preview == null ? 166f : 206f);
        internal Dialog_SMNumber(int original,int max,bool zero,Action<int> accept, Func<int,string> preview = null)
        {
            this.max=max; this.zero=zero; this.accept=accept; this.preview=preview;
            input=original.ToString(); forcePause=closeOnClickedOutside=absorbInputAroundWindow=true;
        }
        private bool Valid(out int n) => SMInventoryInput.TryAmount(input,max,out n) || (zero && input.Trim()=="0");
        private void Confirm()
        {
            if (!submitted && Valid(out int n)) { submitted=true; Close(); accept(n); }
        }
        public override void OnAcceptKeyPressed() { Event.current.Use();Confirm(); }
        public override void DoWindowContents(Rect r)
        {
            Widgets.Label(new Rect(0,0,r.width,26),"SM_LogTarget".Translate()+"  "+(zero?0:1)+" - "+max);
            input=Widgets.TextField(new Rect(0,34,r.width,31),input);
            float row = preview == null ? 76 : 113;
            if (preview != null && Valid(out int proposed))
                Widgets.Label(new Rect(0,68,r.width,38),preview(proposed));
            if (Widgets.ButtonText(new Rect(0,row,152,32),"CancelButton".Translate())) Close();
            if (Widgets.ButtonText(new Rect(166,row,r.width-166,32),"SM_LogApply".Translate(),active:Valid(out _))) Confirm();
        }
    }
    internal sealed class Dialog_SMChooseDef : SMScrollableWindow
    {
        private readonly Action<ThingDef> select;
        private readonly MapComponent_StoragePool pool;
        private string search="", previous;
        private bool inStock;
        private Vector2 scroll;
        private List<ThingDef> rows;
        public override Vector2 InitialSize => new Vector2(560,595);
        internal Dialog_SMChooseDef(MapComponent_StoragePool p,Action<ThingDef> select)
        {
            this.select=select;pool=p;doCloseX=forcePause=closeOnClickedOutside=absorbInputAroundWindow=true;
        }
        protected override void DrawContents(Rect r)
        {
            search=SMDialogControls.Search(new Rect(0,0,r.width-200,29),search,ref scroll);
            bool last=inStock;
            Widgets.CheckboxLabeled(new Rect(r.width-193,0,145,28),"SM_OStockOnly".Translate(),ref inStock);
            if (rows==null || previous!=search || last!=inStock)
            {
                previous=search;scroll=Vector2.zero;
                rows=DefDatabase<ThingDef>.AllDefsListForReading.Where(d=>d.category==ThingCategory.Item && !d.IsCorpse &&
                    !d.IsBlueprint && !d.IsFrame && !d.label.NullOrEmpty() && (!inStock || pool.GetTotalCount(d)>0) &&
                    SMInventoryInput.Matches(d.label,d.defName,search.Trim())).OrderByDescending(d=>pool.Ops.Get(d.defName)!=null)
                    .ThenByDescending(d=>pool.GetTotalCount(d)>0).ThenBy(d=>d.label).ToList();
            }
            Rect box=new Rect(0,40,r.width,r.height-45);
            Rect view=new Rect(0,0,box.width-18,rows.Count*35f);
            Widgets.BeginScrollView(box,ref scroll,view);
            try
            {
                int first=Math.Max(0,(int)scroll.y/35);
                for(int i=first;i<Math.Min(rows.Count,first+18);i++)
                {
                    var d=rows[i];
                    Rect line=new Rect(0,i*35,view.width,34);
                    Widgets.DrawHighlightIfMouseover(line);
                    Widgets.ThingIcon(new Rect(4,line.y+3,27,27),d);
                    Widgets.Label(new Rect(38,line.y+5,view.width-141,26),d.LabelCap.ToString().Truncate(view.width-144));
                    Widgets.Label(new Rect(view.width-97,line.y+5,94,24),SMFormat.Exact(pool.GetTotalCount(d)));
                    TooltipHandler.TipRegion(line,d.defName);
                    if(Widgets.ButtonInvisible(line)) { Close();select(d);break; }
                }
            }
            finally { Widgets.EndScrollView(); }
        }
    }

    public sealed partial class Dialog_SMCommand
    {
        private void Factory()
        {
            var rule=O.Get(selected.defName);
            Head(T("Produce")+"  /  "+selected.LabelCap);
            Hint(T("FactoryHint"));
            if(Button(5,214,T("SetTarget")))
            {
                ThingDef d=selected;
                var opts=pool.Recipes(d).Select(recipe=>new FloatMenuOption(recipe.LabelCap,()=>
                    Number(Math.Max(1,rule?.make>0?rule.make:amount),999999,n=>
                    Notice(pool.SetBill(O.Ensure(d.defName),recipe,n,0))))).ToList();
                if(opts.Count==0) result=T("NoRecipe"); else Choose(opts);
            }
            if(Button(228,216,T("StopBill"),rule!=null && rule.billID!=null))
            { pool.StopBill(rule); Notice("Done"); }
            TextAt(456,y,280,T("Target")+"  "+(rule?.make??0));
            y+=35;
            if(selected.IsApparel || selected.IsWeapon)
            {
                Head(T("Recycle")); Hint(T("RecycleHint"));
                for(int k=1;k<=2;k++)
                {
                    int mode=k;
                    if(Button(k==1?6:365,351,T(k==1?"LowHP":"LowQ")+(rule?.recycle==k?"  [x]":"")))
                    {
                        var d=selected;
                        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(d.LabelCap+" / "+T(mode==1?"LowHP":"LowQ")+"\n"+T("RecycleHint"),
                        ()=>Notice(pool.SetBill(O.Ensure(d.defName),
                        DefDatabase<RecipeDef>.GetNamedSilentFail(d.IsApparel?"SmeltApparel":"SmeltWeapon"),1,mode))));
                    }
                }
                y+=35;
            }
            foreach(var r in O.rules.Where(x=>x.make>0 || x.recycle>0).ToList())
            {
                TextAt(6,y,320,r.Def?.label ?? r.item);
                TextAt(332,y,196,r.recycle>0?T(r.recycle==1?"LowHP":"LowQ"):T("Target")+" "+r.make,Accent);
                if(Button(538,190,T("Select"))) { SelectItem(r.Def??selected);return; }
                y+=32;
            }
            Head(T("Projects"));
            Toggle("BuildToggle",ref O.projects);
            Hint(T("BuildHint"));
            if(Button(6,218,T("BuildNow"))) result=L("Moved",pool.StageBuild());
            y+=35;
            foreach (var pair in pool.needs)
            {
                TextAt(6,y,300,pair.Key.LabelCap);
                TextAt(309,y,170,T("Need")+" "+N(pair.Value),pair.Value>0?Coral:Muted);
                TextAt(490,y,239,T("Stored")+" "+N(pool.GetTotalCount(pair.Key)));
                y+=30;
            }
        }

        private void Wallet()
        {
            int keep=O.Get("Silver")?.keep??0;
            Head(T("Wallet")+"   /   "+T("Stored")+" "+N(pool.GetTotalCount(ThingDefOf.Silver))+
                "   /   "+T("Spend")+" "+N(cashFree));
            if(Button(6,235,T("Cash")+"  "+N(keep)))
                Find.WindowStack.Add(new Dialog_SMNumber(keep,99999999,true,
                    n=>{ O.Ensure("Silver").keep=n;pool.MarkDirty();Refresh(); },
                    n=>T("Spend")+"  "+N(cashFree)+"  ->  "+N(Math.Max(0L,cashBase-n))));
            if(Button(253,224,"SM_BlackMarketGizmoLabel".Translate()))
            {
                if (EmbeddedMode) { Dialog_SMControlHub.Open(M, pool.GetFallbackDropCell(), SMHubSection.Economy, 1); return; }
                Find.WindowStack.Add(new Dialog_SMBlackMarket(M));
            }
            if(Button(487,242,T("Audit")))
            {
                if (EmbeddedMode) { Dialog_SMControlHub.Open(M, pool.GetFallbackDropCell(), SMHubSection.System, 1); return; }
                Page(7);
            }
            y+=36;
            TextAt(6,y,355,T("Held")+"  "+N(cashBase-cashFree));
            TextAt(367,y,363,T("Unavailable")+"  "+N(Math.Max(0L,pool.GetTotalCount(ThingDefOf.Silver)-cashBase)),Muted);
            y+=30;Hint(T("WalletHint"));
            Head(selected.LabelCap+"   /   "+T("Rules"));
            var rule=O.Get(selected.defName);
            if(Button(6,170,T(rule?.locked==true?"Unlock":"Lock")))
            {
                rule=O.Ensure(selected.defName);rule.locked=!rule.locked;pool.MarkDirty();Refresh();
            }
            if(Button(185,164,T("Essential")+(rule?.essential==true?" [x]":"")))
            {rule=O.Ensure(selected.defName); rule.essential=!rule.essential;}
            if(selected!=ThingDefOf.Silver && Button(360,174,T("Keep")+" "+N(rule?.keep??0)))
                Number(rule?.keep??0,99999999,n=>{O.Ensure(selected.defName).keep=n;pool.MarkDirty();},true);
            if(selected!=ThingDefOf.Silver && Button(545,183,T("Sell")+(rule?.sell==true?" [x]":""),selected!=ThingDefOf.Silver && selected.stackLimit>1))
            {rule=O.Ensure(selected.defName);rule.sell=!rule.sell;sales=null;}
            y+=35;
            if(selected!=ThingDefOf.Silver && Button(6,260,T("Price")+"  "+N(rule?.minimum??1),selected.stackLimit>1 && selected!=ThingDefOf.Silver))
                Number(rule?.minimum??1,999999,n=>O.Ensure(selected.defName).minimum=n);
            TextAt(283,y,443,T("Free")+"  "+N(canShip),Accent);
            y+=35;Hint(T("SaleHint"));
            Head(T("Sales"));
            if(sales==null)
            {
                sales=new List<(SMDirective,int,int,Thing)>();
                foreach(var r in O.rules)
                {
                    int n=pool.Quote(r,out var s,out int price);
                    if(n>0) sales.Add((r,n,price,s));
                }
            }
            if(sales.Count==0) Hint(T("Empty"));
            foreach(var row in sales)
            {
                TextAt(6,y,354,row.stack.LabelCapNoCount+" x"+row.n);
                TextAt(365,y,154,"SM_OSilverShort".Translate()+" "+N((long)row.price*row.n),Accent);
                if(Button(530,195,T("Offer")))
                {
                    var r=row.r;
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(T("ConfirmSale")+"\n"+row.stack.LabelCapNoCount+
                        " x"+row.n+"  ->  "+"SM_OSilverShort".Translate()+" "+N((long)row.price*row.n),()=>
                    {
                        int n=pool.Quote(r,out var s,out int price);
                        if(n<row.n || s!=row.stack || price!=row.price || !SMBlackMarketEngine.CheckAccess(M,true).Allowed)
                        {Notice("Session");return;}
                        Notice(SMBlackMarketEngine.TrySellStack(M,s,row.n).Success?"Done":"Blocked");
                    }));
                }
                y+=31;
            }
            Head(T("Rules"));
            foreach(var entry in O.rules.ToList())
            {
                TextAt(6,y,236,entry.Def?.label??entry.item);
                TextAt(245,y,335,(entry.locked?T("Lock")+"  ":"")+(entry.essential?T("Essential")+"  ":"")+
                    (entry.sell?T("Sell")+"  ":"")+T("Keep")+" "+entry.keep);
                if(Button(588,142,T("Select"),entry.Def!=null)){SelectItem(entry.Def);return;}
                y+=32;
            }
            if(selected.stackLimit!=1)return;
            Head(T("Specific"));
            foreach(var t in items)
            {
                bool pin=O.pins.Contains(t.thingIDNumber);
                if(y+32>=scroll.y && y<scroll.y+500)
                {
                    Widgets.InfoCardButton(5,y+3,t);
                    TextAt(40,y,471,t.LabelCapNoCount+"   #"+t.thingIDNumber);
                    if(Button(520,206,T(pin?"Unlock":"Lock")))
                    {
                        if(pin)O.pins.Remove(t.thingIDNumber);else O.pins.Add(t.thingIDNumber);
                        pool.MarkDirty();sales=null;
                    }
                }
                y+=32;
            }
        }
    }
}
