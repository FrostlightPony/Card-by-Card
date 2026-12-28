using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class GuideExamples
{
    internal bool Credit=true;
    private bool automatic=true;
    private readonly Input copied=new("copied",10,150,100,5),growth=new("forge",0,30,5),
        blades=new("blades",1,4,2),uses=new("plays",0,6,3),strikes=new("strikes",0,6,1),
        cards=new("cards",1,6,3),strength=new("strength",0,10,2);

    private void DrawOrigin(VBoxContainer body,HBoxContainer header,ReportMetricFormula formula,string key)
    {
        var fields=new HFlowContainer();
        fields.AddThemeConstantOverride("h_separation",18);
        body.AddChild(fields);
        var basis=new ReportMetricFormula(body,"GuideBasis");
        bool copy=key=="cardCopied",forge=key=="forge",auto=key=="cardAutoPlayed";
        header.AddChild(ContributionPage.CreditSwitch("GuideCreditSwitch",Credit,on=>{Credit=on;Update();}));
        if(forge || copy)
        {
            Add(copy?copied:blades);
            Add(growth);
            Add(copy?uses:strikes);
        }
        else if(auto)
        {
            var toggle=new ReportSwitch("GuideSwitch",automatic,on=>{automatic=on;Update();});
            toggle.Button.AccessibilityName=ModText.Get("guide.toggle.cardAutoPlayed");
            fields.AddChild(toggle.Button);
            fields.AddChild(new Label {Text=toggle.Button.AccessibilityName});
        }
        else {Add(cards);Add(strength);}
        Update();

        void Add(Input input)=>DrawInput(fields,input,Update);
        void Update()
        {
            fields.Visible=!auto || Credit;
            int count=auto?1:forge?blades.Value*strikes.Value:copy?uses.Value:cards.Value;
            int value=copy?copied.Value:auto?100:forge?10:4;
            int added=auto?0:forge || copy?growth.Value:strength.Value;
            // The interactive example goes through the very same play identity,
            // modifier and settlement projection as a report.
            var ledger=new BattleLedger();
            var b=ledger.Report;
            b.GeneratedCards.Add(new() {PlayerId="p",RecipientId="p",Source="maker",CardId="token",
                InstanceId="i",Amount=1,CreatedThroughForge=forge,CopiedFrom=copy || auto?"original":null,PlayId="p1"});
            if(!forge && !copy && !auto)
            {
                b.Plays.Add(new(){PlayerId="p",Id="p1",CardId="maker",InstanceId="m"});
                b.GeneratedCards.Add(new(){PlayerId="p",Source="parent",CardId="maker",InstanceId="m",Amount=1});
            }
            for(int i=0;i<count;i++)
            {
                string id="use"+i;
                b.Plays.Add(new(){PlayerId="p",Id=id,CardId="token",InstanceId="i"});
                if(auto && automatic)b.CardChanges.Add(new(){Metric="cardAutoPlayed",PlayerId="p",Source="automatic",
                    RecipientId="p",PlayId=id,Card=new(){CardId="token",InstanceId="i"},After=1});
                ledger.RecordHit("p","enemy","token","token",0,value+added,raw:value,modified:value+added,
                    modifiers:[new(){PlayerId="p",Source="growth",Additive=added}],playId:id);
            }
            var rows=SourceResults.Read([b],"p",[]);
            decimal Amount(string id)=>rows.GetValueOrDefault(new(new("p",id),null))?.Amount("damage",Credit)??0;
            bool sword=forge || copy || auto;
            string provider=!Credit || forge?"token":auto && automatic?"automatic":"maker";
            string label=provider=="token"?sword?"sword":"created":provider=="automatic"?"auto":
                sword?"copy":"creator";
            var main=Metric("damage",Amount(provider),caption:"guide.actor."+label);
            var total=Metric("totalDamage",rows.Values.Sum(r=>r.Amount("damage",Credit)));
            formula.Set(auto?[main,total]:[main,
                Metric("bonus",Amount("growth"),caption:sword?"guide.actor.forge":"guide.actor.strength"),total]);
            if(auto)return;
            basis.Set([Metric("damage",value+added,caption:"guide.inputValue"),
                Metric("plays",count,"×"),Metric("damage",(value+added)*count)]);
        }
    }
}
