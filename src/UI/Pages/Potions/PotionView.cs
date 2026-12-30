using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using CombatStatistics.Charts;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed class PotionPage(CombatReportOverlay overlay)
{
    internal void DrawPotionPlayers(VBoxContainer host,List<BattleReport> range,List<PlayerReport> players)
    {
        foreach(var player in players)
        {
            var rows=PotionRows(range,player.Id);
            if(rows.Count==0)continue;
            overlay.Section(host,"potionPlayer:"+player.Id,MemberName(players,player),
                body=>DrawPotions(body,range,players,player.Id,rows:rows),defaultOpen:true,headerIcon:overlay.CharacterPortrait(player.CharacterId));
        }
    }

    internal UtilitySource? selectedPotion;

    internal void OpenPotionDetails(string viewer,UtilitySource source)
    {
        overlay.Navigation.RememberReport();
        if(overlay.selectedPlayer!=viewer)overlay.Navigation.SelectPlayer(viewer);
        selectedPotion=source;
        overlay.Navigation.SetPage(Page.Potions);
    }

    // Both the overview fold and the dedicated tab use exactly the same projection and rows.
    private IEnumerable<RouteNodeReport> WholePotionFloors()=>overlay.Route.scopedStops.GroupBy(s=>s.Node).Where(g=>g.Count()==
        Math.Max(1,g.Key.Rooms.Sum(r=>Math.Max(1,r.BattleIds.Count)))).Select(g=>g.Key);

    internal bool HasPotionUsage(List<BattleReport> range)=>range.Any(b=>b.PotionUses.Count>0 ||
        b.Entries.Any(e=>e.Source.StartsWith("POTION.",StringComparison.Ordinal)) ||
        b.TeamSupport.Any(e=>e.Source.StartsWith("POTION.",StringComparison.Ordinal)) ||
        b.CardChoices.Any(e=>e.Source.StartsWith("POTION.",StringComparison.Ordinal)) ||
        b.CardChanges.Any(e=>e.Source.StartsWith("POTION.",StringComparison.Ordinal)) ||
        b.GeneratedCards.Any(e=>e.Source.StartsWith("POTION.",StringComparison.Ordinal)) ||
        b.PotionGains.Any(e=>e.Source.StartsWith("POTION.",StringComparison.Ordinal))) ||
        overlay.Route.scopedStops.Any(s=>s.Room.PotionUses.Count>0 || s.Room.PotionEffects.Count>0) ||
        WholePotionFloors().Any(f=>f.Players.Any(p=>p.Results.Any(r=>r.Kind=="PotionUsed" && r.Amount>0)));

    private List<PotionProjection.Row> PotionRows(List<BattleReport> range,string owner)=>
        PotionProjection.Read(range,WholePotionFloors(),owner,overlay.Route.scopedStops.Select(s=>(s.Node.Floor,s.Room)));

    internal void DrawPotions(VBoxContainer host,List<BattleReport> range,List<PlayerReport> players,string owner,
        bool dedicated=false,List<PotionProjection.Row>? rows=null)
    {
        rows??=PotionRows(range,owner);
        if(rows.Count==0)
        {
            Text(host,ModText.Get(range.Count==0 || range.Any(b=>b.PotionCaptureVersion==0 || b.JoinedMidCombat)
                ?"potions.noRecords":"potions.none"),true);
            return;
        }
        VBoxContainer? right=null;
        Action? showDetails=null;
        if(dedicated)
        {
            (host,right)=overlay.CreateColumns();
            if(!rows.Any(r=>r.Source==selectedPotion))selectedPotion=rows[0].Source;
        }
        foreach(var row in rows)
        {
            var source=row.Source;
            string name=Display(range,source.Owner,row.Id);
            Control? GiverBadge()=>source.Owner==owner?null:ReportPlayerBadge.Caption(RoomPage.RoomPlayerName(players,source.Owner),
                overlay.CharacterPortrait(players.Find(p=>p.Id==source.Owner)?.CharacterId??""));
            string count=row.Count>0?ModText.Get("potions.usedCount",row.Count):ModText.Get("potions.countUnknown");
            var totals=row.Effects.GroupBy(e=>e.Metric).Where(g=>g.Sum(e=>e.Amount)!=0)
                .OrderBy(g=>CardStatsVo.RelicSummaryOrder(g.Key))
                .Select(g=>(Kind:g.Key,Name:UtilityMetricName(g.Key,range,source),Value:UtilityAmount(g.Key,g.Sum(e=>e.Amount))))
                .ToList();
            var preview=totals.Where(metric=>CardStatsVo.IsPreviewMetric(metric.Kind))
                .OrderByDescending(metric=>GeneratedOutcomes.OriginalMetric(metric.Kind)!=null).Take(2).ToList();
            var summary=overlay.CardDetails.CardDetailSummary(0,preview,range,source.Owner);
            var potionIcon=RoomPage.ItemTexture("potion",row.Id);
            ReportMetricBadge.Add(summary,"PotionUses",potionIcon,row.Count>0?"×"+N(row.Count):"—",20,count);
            Button pick;
            if(right!=null)
            {
                pick=ItemChoice(host,name,potionIcon,summary,source==selectedPotion,()=>{selectedPotion=source;overlay.refreshRequested=true;},GiverBadge());
                if(source==selectedPotion)showDetails=()=>
                {
                    var body=DetailBody(right,"potionDetails",name,potionIcon,GiverBadge(),row.Id);
                    DrawPotionTrend(body,row,owner);
                    DrawDetails(body);
                };
            }
            else pick=ItemChoice(host,name,potionIcon,summary,false,()=>OpenPotionDetails(owner,source),GiverBadge());

            ReportInspection.BindSourceInspection(pick,row.Id,tile:pick.GetParent<Control>(),art:potionIcon,title:name);

            void DrawDetails(VBoxContainer body)
            {
                if(totals.Count>0)
                {
                    var badges=new HFlowContainer();body.AddChild(badges);
                    CardDetails.AddMetricBadges(badges,totals,range,source.Owner,row.Id,nodeName:"PotionMetric");
                }
                else if(row.Details.Count==0 && row.Choices.Count==0 && row.Gains.Count==0)
                    Text(body,ModText.Get("potions.noEffects"),true);
                void DrawUses(VBoxContainer list)
                {
                    foreach(var use in row.Uses)
                    {
                        string moment=CardEventGroups.Join(RouteNavigation.FloorText(use.Floor),use.Round is {} round
                            ?ModText.Get("navigation.currentTurn",round):use.Battle==null && !use.Recovered?"":ModText.Get("potions.roundUnknown"));
                        var entry=new ReportDetailRow(list,moment,null,compact:true);
                        if(use.CommandIssuer is {} issuer)
                            overlay.Contribution.CommandLink(entry.Metrics,use.Battle,issuer,use.Command,instance:use.InstanceId);
                        if(use.TargetId!=null || use.Target.Length>0)
                        {
                            var targets=players.Where(p=>use.TargetId!=null?p.Id==use.TargetId:p.Name==use.Target)
                                .DistinctBy(p=>p.Id).ToList();
                            string target=use.TargetId!=null?RoomPage.RoomPlayerName(players,use.TargetId):use.Target;
                            var badge=ReportPlayerBadge.Caption(target,targets.Count==1?overlay.CharacterPortrait(targets[0].CharacterId):null);
                            badge.Name="PotionTarget";
                            badge.AccessibilityName=ModText.Get("potions.target",target);
                            entry.Metrics.AddChild(badge);
                        }
                        string hint=ModText.Get("potions.usedCount",use.Count);
                        if(use.Count!=1)ReportMetricBadge.Add(entry.Metrics,"PotionUseCount",potionIcon,"×"+N(use.Count),20,hint);
                        else ReportHints.Set(entry.Metrics.GetParent<Control>(),hint);
                        foreach(var choice in row.Choices.Where(c=>ReferenceEquals(c.Battle,use.Battle) &&
                            use.InstanceId.Length>0 && c.Choice.SourceInstanceId==use.InstanceId))
                            ShowChoice(choice.Battle,choice.Choice);
                    }
                    // Unmatched choices stay visible without guessing which legacy use they belong to.
                    foreach(var choice in row.Choices.Where(c=>!row.Uses.Any(u=>ReferenceEquals(u.Battle,c.Battle) &&
                        u.InstanceId.Length>0 && u.InstanceId==c.Choice.SourceInstanceId)))
                    {
                        Text(list,CardEventGroups.Join(RouteNavigation.FloorText(choice.Battle.Floor),ModText.Get("navigation.currentTurn",choice.Choice.Round)),true);
                        ShowChoice(choice.Battle,choice.Choice);
                    }
                    void ShowChoice(BattleReport battle,CardChoiceReport choice) =>
                        CardDetails.DrawCardChoice(list,choice,(tile,selected)=>overlay.Contribution.DrawOutcomeBadges(tile,battle,source,
                            row.Details.Where(e=>ReferenceEquals(e.Battle,battle) && GeneratedOutcomes.IsCreatedOutcome(e.Metric) &&
                                selected.InstanceId.Length>0 && selected.InstanceId==e.Generated?.InstanceId)));
                }
                if(row.Uses.Count>3)
                    overlay.Section(body,$"potionUses:{owner}:{source}",ModText.Get("potions.usage"),DrawUses,false,
                        overlay.Contribution.utilityActionFolds,headerRight:overlay.CardDetails.CardDetailSummary(0,[("uses",ModText.Get("chart.potionUses"),N(row.Count))],range,owner),
                        local:true).Name="PotionUsesDetail";
                else DrawUses(body);

                // Choices show their selected result; only legacy/unmatched creations need a second card list.
                var creations=row.Details.Where(e=>e.Generated==null || !row.Choices.Any(c=>ReferenceEquals(c.Battle,e.Battle) &&
                    c.Choice.SelectedIndex is {} i && i>=0 && i<c.Choice.Candidates.Count &&
                    c.Choice.Candidates[i].InstanceId.Length>0 && c.Choice.Candidates[i].InstanceId==e.Generated.InstanceId)).ToList();
                var amounts=row.Details.GroupBy(e=>e.Metric).ToDictionary(g=>g.Key,g=>g.Sum(e=>e.Amount));
                var follow=FollowUpReport.Read(range,source,null,row.Details,amounts.GetValueOrDefault("cardRetained"),ModRuntime.Current);
                overlay.Contribution.DrawFollowUp(body,range,new(source,null,row.Details,amounts),follow,false);
                if(creations.Any(e=>e.Metric=="generated") && !follow.Groups.Any(g=>g.Kind=="created"))
                    overlay.Contribution.GeneratedDetails(body,creations,source);
                foreach(var battle in range)
                {
                    var changes=row.Details.Where(e=>ReferenceEquals(e.Battle,battle) && e.Change!=null).ToLookup(e=>e.Change!);
                    overlay.CardDetails.DrawCardChanges(body,battle,changes.Select(group=>group.Key),(tile,change)=>
                        overlay.Contribution.DrawOutcomeBadges(tile,battle,source,changes[change].Where(e=>GeneratedOutcomes.OriginalMetric(e.Metric)!=null)));
                }
                foreach(var group in row.Gains.GroupBy(g=>(g.Floor,g.Round,g.Giver,g.Receiver)))
                {
                    string receiver=RoomPage.RoomPlayerName(players,group.Key.Receiver);
                    string delivery=group.Key.Giver==group.Key.Receiver?receiver:RoomPage.RoomPlayerName(players,group.Key.Giver)+" → "+receiver;
                    Text(body,CardEventGroups.Join(RouteNavigation.FloorText(group.Key.Floor),
                        group.Key.Round is {} round?ModText.Get("navigation.currentTurn",round):"",delivery),true);
                    var known=group.Select(g=>g.Potion).OfType<PotionSnapshot>().ToList();
                    if(known.Count>0)
                    {
                        var shelf=OverviewPage.RewardShelf(body,"PotionGains");
                        foreach(var potion in known)
                            RoomPage.DrawOffer(shelf,new ShopOffer {Slot=shelf.GetChildCount().ToString(),Kind="potion",
                                ModelId=potion.Id,Name=potion.Name},64,true,showPrice:false);
                    }
                    decimal unknown=group.Where(g=>g.Potion==null).Sum(g=>g.Amount);
                    if(unknown>0)Text(body,MetricName("potionGained")+" ×"+N(unknown));
                }
            }
        }
        showDetails?.Invoke();
    }

    private void DrawPotionTrend(VBoxContainer host,PotionProjection.Row potion,string owner)
    {
        var source=potion.Source;
        var icon=RoomPage.ItemTexture("potion",potion.Id);
        var battles=potion.Uses.Select(u=>u.Battle).OfType<BattleReport>().Concat(potion.Details.Select(e=>e.Battle))
            .Distinct().OrderBy(b=>b.Floor).ToList();
        var effects=ContributionTrend.ReadSource(source.Owner==owner?battles:[],source,null,potion.Details)
            .Where(s=>GeneratedOutcomes.OriginalMetric(s.Metric)!=null || s.Metric is "damage" or ContributionTrend.TotalDamage or ContributionTrend.IndirectDamage or EffectMetrics.DoomStacks).ToList();
        var values=potion.Uses.Select(u=>(Metric:"uses",u.Floor,u.Battle,u.Round,Amount:(decimal)u.Count))
            .Concat(effects.Select(s=>(s.Metric,s.Battle.Floor,Battle:(BattleReport?)s.Battle,s.Round,s.Amount)))
            .ToLookup(s=>s.Metric);
        if(!values.Any())return;

        var metrics=new List<ReportChart.Choice>();
        var axes=new Dictionary<string,List<ReportChart.Choice>>();
        foreach(var group in values)
        {
            var choices=new List<ReportChart.Choice>();
            bool multipleFloors=group.Select(s=>s.Floor).Distinct().Skip(1).Any();
            if(multipleFloors || effects.Count>0 && group.Any(s=>s.Battle==null || s.Round is null or <=0))
                choices.Add(new("floors",ModText.Get("chart.floors"),UiTexture(OverviewPage.FloorIcon)));
            var fights=group.Where(s=>s.Battle!=null).GroupBy(s=>s.Battle!)
                .Where(g=>g.All(s=>s.Round>0) && (effects.Count>0 || g.Sum(s=>s.Amount)>1)).ToList();
            foreach(var fight in fights)
                choices.Add(new(fight.Key.Id,fights.Count==1 && choices.Count==0?ModText.Get("chart.rounds"):BattleLabel(fight.Key),IsRoundAxis:true));
            if(choices.Count==0)continue;
            axes[group.Key]=choices;
            metrics.Add(group.Key=="uses"?new("uses",ModText.Get("chart.potionUses"),icon):
                overlay.Contribution.SourceMetricChoice(group.Key,battles,source,icon));
        }
        if(metrics.Count==0)return;
        ChartData Query(string metric,string axis)
        {
            var rows=values[metric];
            string? doom=ContributionTrend.DoomSeries(metric,values.Select(g=>g.Key));
            var layers=effects.Where(s=>s.Metric==doom && (axis=="floors" || s.Battle.Id==axis)).ToList();
            bool paired=layers.Count>0;
            string? comparison=paired?UtilityMetricName(doom!,battles,source):null;
            if(axis=="floors")
            {
                var amounts=rows.ToLookup(s=>s.Floor);
                return new(amounts.Select(g=>g.Key).Union(paired?layers.Select(s=>s.Battle.Floor):[]).Order()
                    .Select(f=>new ChartPoint(f.ToString(),RouteNavigation.FloorText(f),amounts[f].Sum(s=>s.Amount),
                        Comparison:paired?layers.Where(s=>s.Battle.Floor==f).Sum(s=>s.Amount):null)).ToList(),comparison);
            }
            var rounds=rows.Where(s=>s.Battle?.Id==axis && s.Round>0).ToLookup(s=>s.Round!.Value);
            return new(rounds.Select(g=>g.Key).Union(paired?layers.Where(s=>s.Round>0).Select(s=>s.Round!.Value):[]).Order()
                .Select(r=>new ChartPoint(r.ToString(),GameLabels.Turn(r),rounds[r].Sum(s=>s.Amount),
                    Comparison:paired?ContributionTrend.RoundAmount(layers,r,true):null)).ToList(),comparison,
                paired?ContributionPage.UnknownStackNote(EffectMetrics.DoomStacks,layers):"");
        }
        host.AddChild(ReportChart.Create(metrics,axes[metrics[0].Key],Query,N,
            overlay.Contribution.TrendState("potion:"+owner+":"+potion.Id),choice=>axes[choice.Key],turnRates:overlay.preferences.ShowTurnRates));
    }
}
