using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class ContributionPage
{
    private sealed record OrbEnd(UtilitySource Source,string Name,DeckContributions? Card=null);

    private void DrawOrbDamage(VBoxContainer host,List<BattleReport> battles,ContributionSource row,
        BattleReport? selected,int? round,string metric)
    {
        if(row.Source.Id.StartsWith("ORB.",StringComparison.Ordinal))
        {
            var payouts=OrbProjection.DamageByOrb(selected==null?battles:[selected],row.Source,round).ToList();
            if(payouts.Count>0)DrawOrbPaths(host,battles,row.Source,payouts);
            return;
        }
        if(metric=="damage")return;
        var groups=OrbProjection.DamageByCause(row.Effects,selected,round,metric=="triggeredDamage")
            .GroupBy(p=>(p.Orb,p.Role)).ToList();
        if(groups.Count==0)return;
        if(metric==ContributionTrend.TotalDamage && row.Card is {} card)
        {
            decimal direct=card.Row.DamageDetails.Where(d=>(selected==null || d.Battle==selected) &&
                (round==null || d.Hit.Round==round) && d.Hit.DamageOwners.Count==0 && d.Hit.Source==row.Source.Id)
                .Sum(d=>d.Amount);
            if(direct>0)
            {
                var line=new ReportDetailRow(host,ModText.Get("chart.directDamage"),null);
                CardDetails.AddMetricBadges(line.Metrics,[("damage",GameLabels.Damage,N(direct))],battles,row.Source.Owner);
            }
        }
        foreach(var group in groups)
        {
            var (orb,role)=group.Key;
            string name=UtilityName(battles,orb);
            string title=role switch
            {
                OrbProjection.DamageRole.Channel=>ModText.Get("orbs.fromChannel",name,GameLabels.Channel),
                OrbProjection.DamageRole.Evoke=>ModText.Get("orbs.fromEvoke",name,GameLabels.Evoke),
                OrbProjection.DamageRole.Passive=>ModText.Get("orbs.fromPassive",name),
                OrbProjection.DamageRole.Charge=>ModText.Get("orbs.fromCharge",name),
                _=>name
            };
            var line=new ReportDetailRow(host,title,UtilityArt(battles,orb),
                ()=>OpenContributionSource(orb,Page.Damage,rememberSource:true));
            decimal amount=group.Sum(p=>p.Amount);
            if(role==OrbProjection.DamageRole.Charge)
                AddChargeDamage(line.Metrics,battles,orb.Owner,title,amount,"DarkChargeDamage");
            else
                CardDetails.AddMetricBadges(line.Metrics,[("damage",MetricName(OrbProjection.Damage),N(amount))],battles,orb.Owner);
        }
    }

    private static void AddChargeDamage(Container host,List<BattleReport> battles,string owner,string title,
        decimal amount,string? nodeName=null)
    {
        string hint=ModText.Get("orbs.fromChargeHint");
        CardDetails.AddMetricBadges(host,[("damage",title,N(amount))],battles,owner,nodeName:nodeName,
            explanation:hint,configureHint:target=>ReportHints.Set(target,hint));
    }

    private void DrawOrbPaths(VBoxContainer host,List<BattleReport> battles,UtilitySource orb,List<OrbProjection.Payout> payouts)
    {
        var cards=new Dictionary<string,List<DeckContributions>>();
        OrbEnd? End(BattleReport battle,OrbCause? cause)
        {
            if(cause==null || !SourceIdentity.Known(cause.Source))return null;
            string owner=cause.PlayerId;
            string id=RelicProjection.Id(battle,owner,cause.Source)??DeckProjection.CardSource(battle,owner,cause.Source);
            if(id.StartsWith("CARD.",StringComparison.Ordinal))
            {
                if(!cards.TryGetValue(owner,out var rows))
                    cards[owner]=rows=overlay.reports.Contributions(battles,owner,splitGeneratedBySource:true);
                var exact=rows.Find(c=>c.Row.CardId==id && c.Row.Matches(battle,id,cause.PlayId,
                    cause.Card?.InstanceId??"",cause.Card==null?null:CardIdentity.Definition(cause.Card)));
                if(exact!=null)
                    return new(UtilitySource.For(owner,id,exact.Row),UtilityCardName(exact.Row,id,exact.Row.UpgradeLevel),exact);
            }
            var source=UtilitySource.For(owner,id,cause.Card);
            return new(source,UtilityName(battles,source));
        }
        var paths=payouts.GroupBy(p=>(From:End(p.Battle,p.Settlement.Orb.Generator),
            To:End(p.Battle,p.Settlement.Activation.Trigger),p.Settlement.Activation.Kind,
            Reason:p.Settlement.Activation.Trigger==null?p.Settlement.Activation.Reason:"")).ToList();
        bool evoked=paths.All(g=>g.Key.Kind==OrbHistory.Evoke);
        var labels=new HBoxContainer();
        host.AddChild(labels);
        string trigger=evoked?ModText.Get("orbs.evokeSource",GameLabels.Evoke):ModText.Get("common.triggerSource");
        foreach(string title in new[]{GameLabels.ChannelSource,trigger})
        {
            var label=ReportNote(title);
            label.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            labels.AddChild(label);
        }
        labels.AddChild(ReportNote(GameLabels.Damage));
        foreach(var path in paths)
        {
            var (from,to,_,reason)=path.Key;
            var header=new HBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
            AddEnd(header,from,ModText.Get("follow.unknown"));
            header.AddChild(ReportNote("→"));
            AddEnd(header,to,reason is "turnStart" or "turnEnd" or "fullQueue"?
                OrbReason(reason):ModText.Get("follow.unknown"));
            var amount=new ReportSelectionRow(GameLabels.OrbDetails,false,false,null,
                style:ReportNavigation.StyleRankingRow,horizontalPadding:4);
            amount.Root.SizeFlagsHorizontal=Control.SizeFlags.ShrinkEnd;
            header.AddChild(amount.Root);
            string value=N(path.Sum(p=>p.Amount));
            CardDetails.AddMetricBadges(amount.Content,[("damage",GameLabels.Damage,value)],battles,orb.Owner,
                configureHint:target=>target.MouseFilter=Control.MouseFilterEnum.Ignore);
            var first=path.First();
            string key=$"orbDamage:{orb}:{first.Battle.Id}:{first.Settlement.Activation.Id}";
            var toggle=overlay.Section(host,key,GameLabels.OrbDetails,body=>
            {
                var fights=path.GroupBy(p=>p.Battle).ToList();
                if(fights.Count==1 || path.Count()<=6)
                {
                    foreach(var payout in path)DrawOrbPayout(body,payout,battles);
                    return;
                }
                foreach(var fight in fights)
                {
                    var summary=overlay.CardDetails.CardDetailSummary(0,[("damage",GameLabels.Damage,N(fight.Sum(p=>p.Amount)))],[fight.Key],orb.Owner);
                    overlay.Section(body,key+":"+fight.Key.Id,BattleLabel(fight.Key),items=>
                    {
                        foreach(var payout in fight)DrawOrbPayout(items,payout,[fight.Key]);
                    },defaultOpen:false,viewState:sourceFolds,headerRight:summary,local:true).Name="OrbDamageBattle";
                }
            },defaultOpen:paths.Count<=3 && payouts.Count<=6,viewState:sourceFolds,
                headerRight:header,headerAction:amount.Action,local:true);
            void UpdateAction(bool expanded)
            {
                amount.Action.AccessibilityName=GameLabels.Damage+" "+value+"  "+toggle.AccessibilityName;
                ReportHints.Set(amount.Action,ModText.Get(expanded?"common.collapse":"common.expand"));
            }
            UpdateAction(toggle.ButtonPressed);
            toggle.Toggled+=UpdateAction;
        }

        void AddEnd(HBoxContainer parent,OrbEnd? end,string fallback)
        {
            if(end==null){Text(parent,fallback,true);return;}
            var source=end.Source;
            bool relic=source.Id.StartsWith("RELIC.",StringComparison.Ordinal) &&
                battles.Any(b=>b.Players.Any(p=>p.Id==source.Owner));
            if(end.Card==null && !relic){Text(parent,end.Name,true);return;}
            void Visit()
            {
                if(relic)overlay.Relic.OpenRelicDetails(source.Owner,source.Id);
                else overlay.DeckLinks.FocusContributionCard(end.Card!,Page.Damage,owner:source.Owner);
            }
            var entry=new ReportSelectionRow(end.Name,false,false,Visit,style:ReportNavigation.StyleRankingRow,horizontalPadding:4);
            entry.Action.SetMeta("orb_source",source.Id);
            if(source.Owner!=orb.Owner && battles.SelectMany(b=>b.Players).FirstOrDefault(p=>p.Id==source.Owner) is {} ally)
            {
                if(overlay.CharacterPortrait(ally.CharacterId) is {} portrait)
                    entry.Content.AddChild(RoomPage.RoomImage("SourcePlayer",portrait,new Vector2(24,24)));
                entry.Action.AccessibilityName=PlayerLabel(ally)+"  "+end.Name;
            }
            var face=end.Card?.Row;
            entry.AddTitle(end.Name,face==null?UtilityArt(battles,source):RecordedCardArt(face,source.Id),
                iconSize:new Vector2(40,30));
            ReportHints.Set(entry.Action,ModText.Get(relic?"common.viewRelicDetails":"deck.viewDamageBreakdown"));
            ReportInspection.BindSourceInspection(entry.Action,source.Id,face,entry.Root);
            parent.AddChild(entry.Root);
        }
    }

    private static void DrawOrbPayout(VBoxContainer body,OrbProjection.Payout payout,List<BattleReport> battles)
    {
        var (battle,settlement,amount)=payout;
        var (orb,activation,_)=settlement;
        string When(int round,string action)=>round>0?ModText.Get("orbs.when",GameLabels.Turn(round),action):
            action+" "+ModText.Get("potions.roundUnknown");
        string generation=orb.ChannelObserved?When(orb.Round,GameLabels.Channel):ModText.Get("follow.unknown");
        string action=activation.Kind==OrbHistory.Evoke?GameLabels.Evoke:ModText.Get("orbs.passive");
        string title=generation+"  →  "+When(activation.Round,action);
        if(battles.Count>1)title=GameLabels.Floor(battle.Floor)+"  "+title;
        var line=new HBoxContainer {Name="OrbPayout_"+activation.Id};
        body.AddChild(line,true);
        var label=Text(line,title,true);
        if(activation.Reason=="fullQueue" && activation.Kind==OrbHistory.Evoke)
            ReportHints.Set(label,ModText.Get("orbs.autoEvoke",GameLabels.OrbSlot,GameLabels.Evoke));
        CardDetails.AddMetricBadges(line,[("damage",GameLabels.Damage,N(amount))],battles,orb.PlayerId);
    }
}
