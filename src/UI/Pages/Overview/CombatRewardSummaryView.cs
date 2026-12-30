using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

internal sealed partial class OverviewPage
{

    private static GridContainer SummaryGrid(VBoxContainer host,string name,int itemWidth,int maxColumns=3)
    {
        var grid=new GridContainer {Name=name,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        grid.AddThemeConstantOverride("h_separation",14);
        grid.AddThemeConstantOverride("v_separation",8);
        grid.Resized+=()=>
        {
            int columns=Math.Clamp((int)((grid.Size.X+14)/(itemWidth+14)),1,maxColumns);
            if(grid.Columns!=columns)grid.Columns=columns;
        };
        host.AddChild(grid);
        return grid;
    }

    private void DrawCombatRewardSummary(VBoxContainer host,IReadOnlyList<(RouteNavigation.RouteStop? Stop,BattleReport? Battle)> rooms)
    {
        string title=ModText.Get("rewards.combatRewards");
        if(overlay.selectedPlayer is not {} owner)
        {
            overlay.Section(host,"combatRewards",title,body=>Text(body,ModText.Get("rewards.noRewardsRecorded"),true),viewState:overlay.Navigation.RoomFolds());
            return;
        }
        var summary=new CombatRewardSummary();
        int missing=0,pending=0;
        // The route stores rewards per physical room, including rooms with more than one combat record.
        foreach(var visit in rooms.GroupBy(r=>(r.Stop?.Room,r.Stop==null?r.Battle?.Id:null)))
        {
            if(visit.All(r=>r.Battle is {Completed:false})){pending++;continue;}
            var stop=visit.First().Stop;
            var rewards=RouteRewards.ForCombat(stop?.Node,stop?.Room,owner,visit.Last().Battle);
            if(rewards==null){missing++;continue;}
            if(rewards.Count>0)summary.Add(stop!.Node.Floor,rewards.Where(r=>r.RecipientId.Length==0 || r.RecipientId==owner));
        }
        var gold=summary.Items.Values.Where(i=>i.Kind=="gold").ToList();
        int itemCount=summary.Items.Count-gold.Count;
        if(gold.Count>0 && itemCount==0 && summary.Skipped==0 && missing==0 && pending==0 && !summary.Pending)
        {
            AddGold(new ReportDetailRow(host,title,null).Metrics);
            return;
        }
        var money=gold.Count>0?new HBoxContainer():null;
        if(money!=null)
        {
            if(missing>0)money.AddChild(ReportNote(ModText.Get("overview.partialTotal")));
            AddGold(money);
        }
        overlay.Section(host,"combatRewards",title,body=>
        {
            string character=rooms.SelectMany(r=>r.Battle?.Players??[]).FirstOrDefault(p=>p.Id==owner)?.CharacterId??"";
            DrawRewardGroups(body,summary,character,missing,pending,itemCount);
        },viewState:overlay.Navigation.RoomFolds(),headerRight:money);

        void AddGold(Control parent)
        {
            string value=N(gold.Sum(i=>i.Amount));
            ReportMetricBadge.Add(parent,"RewardAmount",RoomPage.ShopGoldTexture(),value,22,
                GameLabels.Gold+"  "+value+"\n"+string.Join(", ",gold.SelectMany(i=>i.Floors).Distinct().Select(RouteNavigation.FloorText)));
        }
    }

    private void DrawRewardGroups(VBoxContainer host,CombatRewardSummary summary,string character,int missing,int pending,int itemCount)
    {
        foreach(var kind in new[]{"card","potion","relic","other"})
        {
            var items=summary.Items.Values.Where(i=>i.Kind==kind).OrderByDescending(i=>i.Amount).ThenBy(i=>i.Id).ToList();
            if(items.Count==0)continue;
            string category=ModText.Get("rewards.group."+kind);
            string metric=kind switch {"card"=>"generated","potion"=>"potionGained","relic"=>"relicGained",_=>"rewardClaimed"};
            var total=items.Sum(i=>i.Amount);
            overlay.Section(host,"rewardSummary:"+kind,category,body=>
            {
                var shelf=SummaryGrid(body,"CombatRewardSummary_"+kind,GameLabels.English?210:164);
                foreach(var item in items)
                {
                    string name=kind switch
                    {
                        "card"=>UtilityCardName(item.Card,item.Id,item.Card?.UpgradeLevel??0),
                        "other"=>GameLabels.Choice(item.Label),
                        _=>Name(item.Id)
                    };
                    var icon=kind switch
                    {
                        "card"=>RecordedCardArt(item.Card,item.Id),
                        "other"=>null,
                        _=>RoomPage.ItemTexture(kind,item.Id,character)
                    };
                    string hint=string.Join(", ",item.Floors.Distinct().Select(RouteNavigation.FloorText));
                    var row=new HBoxContainer {Name="RewardItem",AccessibilityName=name+"  ×"+N(item.Amount)+"\n"+hint,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
                    shelf.AddChild(row);
                    var label=ReportSelectionRow.AddTitle(row,name,icon,iconSize:new Vector2(32,28));
                    label.AddThemeFontSizeOverride("font_size",18);
                    ReportHints.Set(row,hint);
                    ReportHints.WhenClipped(row,label);
                    if(item.Amount!=1)ReportMetricBadge.Add(row,"RewardAmount",null,"×"+N(item.Amount),18,hint);
                }
            },defaultOpen:itemCount<=10 && items.Count<=6,viewState:overlay.Navigation.RoomFolds(),
                headerRight:overlay.CardDetails.CardDetailSummary(0,[(metric,category,N(total))]));
        }
        if(summary.Skipped>0)Text(host,ModText.Get("rewards.skippedChoices",summary.Skipped));
        if(summary.Items.Count==0 && summary.Skipped==0 && missing==0 && pending==0 && !summary.Pending)
            Text(host,ModText.Get("rewards.noCombatRewards"),true);
        if(missing>0)Text(host,ModText.Get("rewards.missingCombatCount",missing),true);
        if(pending>0)Text(host,ModText.Get("rewards.combatInProgress"),true);
        if(summary.Pending)Text(host,ModText.Get("rewards.pendingChoices"),true);
    }
}
