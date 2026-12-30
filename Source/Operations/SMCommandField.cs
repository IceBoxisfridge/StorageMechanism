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
    public sealed partial class Dialog_SMCommand
    {
        private void Combat()
        {
            Head(T("Combat"));
            Toggle("Medic",ref O.medic); Toggle("Sweep",ref O.sweep); Toggle("Dress",ref O.dress);
            Toggle("Alert",ref pool.Logistics.autoDefense);
            if(Button(6,228,"SM_LogPrepare".Translate(),pool.AllowsAmmoAndCombatMed)) pool.Mobilize(false);
            if(Button(243,224,"SM_ReadinessNormal".Translate(),pool.ReadinessMode==SMReadinessMode.CombatDefense))
                pool.SetReadinessMode(SMReadinessMode.Normal);
            if(Button(477,246,T("SweepNow"))) {result=L("Moved",pool.SweepBatch());Refresh();}
            y+=34;Hint(T("WarHint"));
            Head(T("Assign"));
            if(Button(5,295,person?.LabelShort??T("Pick")))PickPawn(false);
            if(!SMKitIssue.Eligible(person,M)){y+=33;Hint(T("Pick"));return;}
            var m=O.Member(person.thingIDNumber);
            int index=m?.loadout??-1;
            if(Button(307,315,index>=0 && index<pool.Logistics.kits.Count?pool.Logistics.kits[index].name:T("ChooseKit")))
            {
                var pawn=person;
                var options=new List<FloatMenuOption>{new FloatMenuOption(T("Clear"),()=>O.Member(pawn.thingIDNumber,true).loadout=-1)};
                for(int i=0;i<pool.Logistics.kits.Count;i++)
                {
                    int k=i;
                    options.Add(new FloatMenuOption((k+1)+" / "+pool.Logistics.kits[i].name,()=>O.Member(pawn.thingIDNumber,true).loadout=k));
                }
                Choose(options);
            }
            if(Button(629,101,T("Edit"))){ if (EmbeddedMode) { Dialog_SMControlHub.Open(M, pool.GetFallbackDropCell(), SMHubSection.Defense, 2); return; } Leave();Find.WindowStack.Add(new Dialog_SMLogistics(M,2));return; }
            y+=35;
            if(m?.changed==true)
            {
                TextAt(5,y,480,T("Pending"),Coral);
                if(Button(491,233,T("CancelRestore"))) {m.changed=false;m.original.Clear();m.issued.Clear();}
                y+=35;
                var missingGear = pool.InspectMissingOriginals(person, m);
                foreach (var entry in missingGear)
                {
                    string reasonText = string.IsNullOrEmpty(entry.HolderName)
                        ? entry.ReasonKey.Translate().ToString()
                        : entry.ReasonKey.Translate(entry.HolderName).ToString();
                    TextAt(12, y, 566, entry.Label + "  —  " + reasonText, Muted);
                    if (entry.LocateTarget != null && Button(590, 140, T("Locate")))
                    {
                        Leave();
                        CameraJumper.TryJumpAndSelect(entry.LocateTarget);
                        return;
                    }
                    y += 30;
                }
            }
            Head(T("Scores"));
            Hint(T("ScoreHint"));
            if(rankings==null)
            {
                rankings=new List<(string,Thing)>();
                var scored=new List<(float value,Thing thing,float damage,float range)>();
                foreach(var pair in pool.GetIndexedStacks())
                {
                    if(!SMKitIssue.Weapon(pair.Key))continue;
                    foreach(var weapon in pair.Value)
                    {
                        if(!pool.IsStackUsable(weapon,person)||pool.AvailableToWithdraw(weapon)==0) continue;
                        float score=MapComponent_StoragePool.WeaponScore(weapon,person,out float dmg,out float range);
                        if(score>=0)scored.Add((score,weapon,dmg,range));
                    }
                }
                foreach(var a in scored.OrderByDescending(x=>x.value).Take(10))
                    rankings.Add((a.value.ToString("0.0")+"  /  "+a.thing.LabelCapNoCount+"    "+T("Damage")+" "+
                        a.damage.ToString("0.#")+"    "+T("Range")+" "+a.range.ToString("0.#"),a.thing));
            }
            foreach(var r in rankings)
            {
                Widgets.InfoCardButton(5,y+3,r.t);
                TextAt(39,y,541,r.text);
                if(Button(590,140,T("Select"))){SelectItem(r.t.def);return;}
                y+=32;
            }
        }

        private void Packs()
        {
            var grid=WorldComponent_SMGlobalGrid.Get();
            int tier=SMVoidPack.Tier(), cap=SMVoidPack.Slots(tier);
            Head(T("Bag")+"    /    T"+tier+"    "+cap+" "+T("Slots"));
            Toggle("EnableBag",ref O.packs);
            Hint(T("BagHint"));
            if(Button(5,248,SMVoidPack.Chip(person)?person.LabelShort:T("Pick")))PickPawn(true);
            if(SMVoidPack.Chip(person) && (person.Map==M || person.GetCaravan()?.IsPlayerControlled==true))
            {
                var b=grid.Pockets.FirstOrDefault(x=>x.id==person.thingIDNumber);
                if(Button(259,254,T("Link"),O.packs && cap>0 && (person.Map==M || tier>=6)))
                {
                    b=grid.Pocket(person,M);
                    if (b.Bag.Count==0 || b.CanReturn(pool)) { b.home=M.uniqueID; b.refill=false; }
                    else result=T("Home");
                }
                if(b==null) y+=35;
                else
                {
                    TextAt(526,y,205,b.Bag.Count+" / "+cap+"   "+T("Wait")+" "+Math.Max(0,b.next-pool.Clock));
                    y+=35;
                    bool local=b.home==M.uniqueID;
                    if(Button(5,237,T("Fill")+" x"+amount,O.packs && local && pool.Clock>=b.next))
                    { result=L("Moved",b.Fill(pool,person,selected,amount)); Refresh(); }
                    if(Button(249,242,T("SaveQuota"),local && tier>=4 && selected!=ThingDefOf.Silver))
                    {
                        var line=b.plan.Find(x=>x.item==selected.defName);
                        if(line==null && b.plan.Count<cap){line=new SMStockRule{item=selected.defName};b.plan.Add(line);}
                        if(line!=null)line.target=amount;
                    }
                    if(local && tier>=4)Widgets.CheckboxLabeled(new Rect(500,y,224,28),T("Refill"),ref b.refill);
                    y+=36;
                    foreach(var line in b.plan.ToList())
                    {
                        TextAt(7,y,495,(line.Def?.label??line.item)+"    "+T("Target")+" "+line.target);
                        if(Button(510,200,T("Clear")))b.plan.Remove(line);
                        y+=33;
                    }
                    foreach(var t in b.Bag.ToList())
                    {
                        Widgets.InfoCardButton(5,y+2,t);
                        TextAt(37,y,380,t.LabelCap);
                        if(Button(427,149,T("Take")+" x"+amount,O.packs))result=L("Moved",b.Withdraw(person,t,amount));
                        if(Button(582,141,T("Return"),local && pool.Operational))
                        { result=L("Moved",pool.TryStoreFromOwner(b.Bag,t,t.stackCount));Refresh(); }
                        y+=32;
                    }
                }
            }
            else y+=35;
            Head(T("Recovery"));
            Hint(T("RecoveryHint"));
            foreach(var bag in grid.Pockets.Where(x=>x.Bag.Count>0).ToList())
            {
                TextAt(7,y,449,bag.label+"   /   "+bag.Bag.Count+" "+T("Slots"));
                bool same=bag.CanReturn(pool);
                if(Button(464,260,T("ReturnAll"),same && pool.Operational))
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(T("ConfirmReturn"),()=>
                    { result=L("Moved",bag.ReturnAll(pool)); Refresh(); }));
                y+=33;
            }
            Head(T("Beacon"));
            Toggle("EnableBeacon",ref O.beacon);
            Hint(T("BeaconHint"));
            foreach(var car in Find.WorldObjects.Caravans.Where(MapComponent_StoragePool.HasBeacon))
            {
                TextAt(4,y,430,car.Label);
                if(Button(441,286,T("Beam")+" x"+amount,O.beacon && pool.Clock>=O.readyBeacon))
                    Notice(pool.Beam(car,selected,amount));
                y+=33;
            }
        }

        private void Technology()
        {
            Head(T("Energy"));
            if(Button(5,344,T("Power")+"  "+O.power+"%")) O.power=O.power>=300?50:O.power+50;
            if(Button(362,361,T("Cooldown")+"  "+O.cooldown)) O.cooldown=O.cooldown<2500?2500:O.cooldown==2500?5000:O.cooldown==5000?15000:600;
            y+=34;Hint(T("EnergyHint"));
            Head(T("Field")+"  /  "+SMEnergy.Cost(30,O.power)+" Wd");
            Toggle("EnableField",ref O.field);
            Hint(T("FieldHint"));
            if(Button(6,371,T("TargetCell")+" x"+amount,O.field && pool.Clock>=O.readyField))
            {
                var d=selected; int n=amount;
                Leave();
                Find.Targeter.BeginTargeting(new TargetingParameters{ canTargetLocations=true,canTargetPawns=false,
                    canTargetBuildings=false,canTargetItems=false, validator=t=>t.Cell.InBounds(M) && pool.NearNetwork(t.Cell,30) },
                    target=>Messages.Message(T(pool.ProjectAt(d,n,target.Cell)),MessageTypeDefOf.NeutralEvent,false),
                    caster:null,requiresCastedSelected:false);
                return;
            }
            TextAt(394,y,307,T("Wait")+"  "+Math.Max(0,O.readyField-pool.Clock)); y+=36;
            Head(T("Forge")+"   /   "+N(O.credits)+" "+"SM_OPointsShort".Translate()+"   /   "+SMEnergy.Cost(150,O.power)+" Wd");
            Toggle("EnableForge",ref O.forge);
            Hint(T("ForgeHint"));
            foreach(string name in new[]{"WoodLog","Steel","Plasteel","Uranium","ComponentIndustrial"})
            {
                var d=DefDatabase<ThingDef>.GetNamedSilentFail(name);
                if(d==null)continue;
                int n=Math.Min(d.stackLimit,amount);
                bool can=O.forge && pool.Tech>=6 && pool.Clock>=O.readyForge;
                long cost=(long)n*SMEnergy.Value(name);
                long gain=SMEnergy.Yield(name,n);
                TextAt(6,y,271,d.LabelCap+" x"+n);
                if(Button(284,212,T("Convert")+"  +"+gain,can && gain>0))
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(T("ConfirmConvert")+"\n"+d.LabelCap+" x"+n+" -> "+gain+" pt",
                        ()=>Notice(pool.Forge(d,n,true))));
                if(Button(507,221,T("Make")+"  -"+cost,can && O.credits>=cost))
                    Notice(pool.Forge(d,n,false));
                y+=33;
            }
            TextAt(6,y,680,T("Wait")+"  "+Math.Max(0,O.readyForge-pool.Clock));y+=33;
        }

        private void Evac()
        {
            Head(T("Evac"));
            Toggle("EnableEvac",ref O.evacuation);
            Hint(T("EvacHint"));
            if(Button(6,346,T("Essential")+"  "+selected.LabelCap+(O.Get(selected.defName)?.essential==true?" [x]":"")))
            {var r=O.Ensure(selected.defName);r.essential=!r.essential;}
            if(Button(365,355,T("Caravan")))
            {Leave();Find.WindowStack.Add(new Dialog_SMPodAndCaravanLoad(M,M.Center));return;}
            y+=35;
            if(O.planTarget>=0)
            {
                TextAt(6,y,467,"#"+O.planTarget+"   "+N(O.evacuated)+" / "+N(O.evacGoal),Accent);
                if(Button(485,239,T("StopEvac"))) {pool.StopEvac();Refresh();}
                y+=34;
                if(O.planTarget>=0)
                {
                    if (O.evacuation && O.EvacBlocked) Hint(T("EvacBlocked"));
                    for(int i=0;i<O.escape.Count;i++)
                    {
                        if(O.remaining[i]==0) continue;
                        var d=DefDatabase<ThingDef>.GetNamedSilentFail(O.escape[i]);
                        TextAt(7,y,710,(d?.label??O.escape[i])+"   x"+O.remaining[i],Coral);y+=29;
                    }
                    return;
                }
            }
            Head(T("Destination"));
            if(targets.Count==0)Hint(T("NoDest"));
            foreach(var dest in targets)
            {
                TextAt(5,y,432,dest.MapLabel+(dest.Facts.HasActiveShipCore?"   /   "+T("Ship"):""));
                if(Button(449,277,T("Start"),O.evacuation))
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(T("ConfirmEvac")+"\n"+dest.MapLabel,
                        ()=>Notice(pool.StartEvac(dest.Map.uniqueID)?"Done":"Blocked")));
                y+=35;
            }
        }
    }
}
