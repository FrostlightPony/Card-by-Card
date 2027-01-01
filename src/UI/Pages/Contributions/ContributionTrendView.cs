using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Charts;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class ContributionPage
{
    internal void ClearChartStates()=>chartStates.Clear();

    private readonly Dictionary<string,ReportChart.State> chartStates=new();
    internal ReportChart.State TrendState(string key,ChartKind? initial=null)
    {
        if(chartStates.TryGetValue(key,out var state))return state;
        state=(overlay.preferences.RememberChartPreferences?overlay.preferences.Charts.GetValueOrDefault(key):null)??new(){Kind=initial is {} kind?(int)kind:-1};
        state.Cumulative??=new();
        state.KindsByAxis??=new();
        chartStates[key]=state;
        state.Changed=()=>
        {
            if(!overlay.preferences.RememberChartPreferences)return;
            overlay.preferences.Charts[key]=state;
            ModRuntime.SavePreferences(overlay.preferences);
        };
        return state;
    }
    internal ReportChart.Choice SourceMetricChoice(string metric,List<BattleReport> battles,UtilitySource source,Texture2D? sourceIcon)
    {
        if(metric==ContributionTrend.TotalDamage)
            return new(metric,ModText.Get("chart.totalDamage"),UtilityMetricIcon("damage",battles,source.Owner));
        var icon=UtilityMetricIcon(metric,battles,source.Owner,source.Id);
        if(metric=="damage")return new(metric,ModText.Get("chart.directDamage"),icon);
        if(metric==ContributionTrend.IndirectDamage)return new(metric,ModText.Get("damage.indirect"),icon);
        string name=metric=="summon"?GameLabels.SummonAmount:UtilityMetricName(metric,battles,source);
        if(EffectMetrics.IsAppliedStacks(metric))
            return new(metric,name,icon,MenuLabel:Display(battles,source.Owner,metric[(metric.IndexOf(':')+1)..]));
        if(GeneratedOutcomes.OriginalMetric(metric) is not {} original)return new(metric,name,icon);
        string group=GeneratedOutcomes.IsCreatedOutcome(metric)?"generatedEffects":
            GeneratedOutcomes.IsTransformedOutcome(metric)?"transformedEffects":
            GeneratedOutcomes.IsReplayOutcome(metric)?"replayEffects":"autoPlayEffects";
        string label=original=="damage"?GameLabels.Damage:UtilityMetricName(original,battles,source);
        return new(metric,name,icon,Group:new(group,ModText.Get("chart."+group),sourceIcon??
            UtilityMetricIcon(group switch {"generatedEffects"=>"generated","transformedEffects"=>"cardTransformed",
                "replayEffects"=>"cardReplay",_=>"cardAutoPlayed"},battles,source.Owner)),MenuLabel:label);
    }

    internal void DrawSourceTrend(VBoxContainer host,List<BattleReport> battles,ContributionSource source,
        Page? category=null,SourceDetails.Selection? selection=null,ILookup<string,(RouteNavigation.RouteStop Stop,StatEntry Entry)>? roomEffects=null,
        FollowTrend? follow=null,ISet<string>? delegated=null,Action<string>? showSeries=null,
        Action<string,BattleReport?>? relicFocus=null,SourcePlot? plot=null,string? sectionKey=null,Action<DoomTimeline?>? attribution=null)
    {
        if(plot!=null && plot.Category!=category)return;
        var trends=plot?.Host;
        var samples=plot?.Samples??follow?.Report.Samples()??(source.ReceivedBy!=null?[]:
            ContributionTrend.ReadSource(battles,source.Source,source.Card,source.Effects));
        if(plot==null && follow==null && source.Results!=null)source.Results.Project(samples,source.Credit);
        else if(plot==null && category==Page.Block && follow==null && source.Block.HasTotal)
            samples.AddRange(BlockContribution.Trend(source.Source,source.Effects));
        (int Floor,int Room)? acquired=null;
        bool InRange(int floor,int room)=>acquired is not {} start || (floor,room).CompareTo(start)>=0;
        var relic=source.Card==null?RelicProjection.RangeId(battles,source.Source.Owner,source.Source.Id):null;
        if(relic!=null)
        {
            acquired=RelicProjection.FirstCombatPosition(source.Source.Owner,relic,overlay.History.viewedRoute??ModRuntime.Route,
                (overlay.History.viewedArchive?.Battles??ModRuntime.History).Concat(battles),samples.Select(s=>s.Battle));
            var observed=samples.Select(s=>s.Battle).ToHashSet();
            battles=battles.Where(b=>InRange(b.Floor,b.RouteRoomIndex??0) &&
                (RelicProjection.Held(b,source.Source.Owner,relic)!=null || observed.Contains(b))).ToList();
        }
        var preset=plot?.Options??follow?.Options;
        var metrics=preset?.Select(o=>o.Key).ToList()??SourceMetrics(source,samples,category,delegated,roomEffects?.Select(g=>g.Key));
        if(metrics.Count==0)return;
        string key=source.Source+":"+category+":"+overlay.scope;
        string filter=category==DetailCategory || trends!=null && overlay.page==Page.Contributions
            ?RankedMetric(RankingKey(overlay.page)):"";
        if(filter=="damage")filter="";
        if(filter=="blockGained" && !metrics.Contains(filter) && metrics.Contains("blockBonus"))filter="blockBonus";
        if(filter=="blockAbsorbed" && !metrics.Contains(filter) && metrics.Contains("blockBonusAbsorbed"))filter="blockBonusAbsorbed";
        bool filtered=filter.Length>0 && metrics.Contains(filter);
        var state=plot?.State??follow?.State??TrendState(filtered?key+":"+filter:key);
        if(filtered && state.Metric.Length==0)state.Metric=filter;
        if(relicFocus!=null && state.Metric.Length==0 && metrics.Contains("bonus") &&
            source.Totals.GetValueOrDefault("bonus")>0)state.Metric="bonus";
        if(trends!=null && battles.Count>1 && follow==null)
        {
            if(state.Axis!="rounds" && selection?.Battle is {} picked)state.SelectedFight=picked.Id;
            if(!battles.Any(b=>b.Id==state.SelectedFight))
            {
                var observed=samples.Where(s=>s.Round>0 && s.Amount!=0).Select(s=>s.Battle).ToHashSet();
                state.SelectedFight=battles.FirstOrDefault(observed.Contains)?.Id??"";
            }
        }
        var group=plot?.Group;
        var sourceIcon=group==null?UtilityArt(battles,source.Source):RecordedCardArt(group.Cards[0].Row,source.Source.Id);
        var options=preset??metrics.Select(m=>SourceMetricChoice(m,battles,source.Source,sourceIcon)).ToList();
        // Keep battle identity in the key: two encounters on the same floor are distinct.
        var dimensions=new List<ReportChart.Choice>();
        if(overlay.Route.AggregateRange || battles.Count>1 || (roomEffects!=null || follow!=null) && battles.Count>0)dimensions.Add(new("rooms",ModText.Get("chart.rooms"),ReportIcons.Metric("rooms")));
        foreach(var battle in battles)
            dimensions.Add(new(battle.Id,battles.Count==1?ModText.Get("chart.rounds"):
                trends==null?BattleLabel(battle):GameLabels.Floor(battle.Floor),
                ReportIcons.Metric("rounds"),IsRoundAxis:true,MenuLabel:ModText.Get("chart.rounds"),Hint:BattleLabel(battle)));
        if(!overlay.Route.AggregateRange && battles.Count==1 && dimensions[0].Key=="rooms")
        {
            var rooms=dimensions[0];
            dimensions.RemoveAt(0);
            dimensions.Add(rooms);
        }
        ReportChart.Choice floorAxis=new("floors",ModText.Get("chart.floors"),UiTexture(OverviewPage.FloorIcon));
        ReportChart.Choice[] justFloors=[floorAxis];
        var allAxes=justFloors.Concat(dimensions).ToList();
        var roomAxes=dimensions.Where(d=>d.Key=="rooms").ToList();
        IReadOnlyList<ReportChart.Choice> Axes(ReportChart.Choice metric)
        {
            if(roomEffects?.Contains(metric.Key)==true)
                return samples.Any(s=>s.Metric==metric.Key)?allAxes:justFloors;
            if(roomAxes.Count>0 && !samples.Any(s=>s.Metric==metric.Key && s.Round>0))
                return roomAxes;
            return dimensions;
        }
        var targets=new Dictionary<string,(BattleReport Battle,int? Round)>();
        string shown="",axis="";
        var doom=metrics.Contains(ContributionTrend.TotalDamage)?new DoomChart(state,()=>overlay.refreshRequested=true):null;
        DoomTimeline? timeline=null;
        string? saving=null;
        string FormatAmount(decimal value)=>saving!=null && value<0?UtilityAmount(saving,-value):N(value);
        int? FightTurns(BattleReport battle)=>source.Family is {} family?FamilyTurns(battles,family,battle):
            relic!=null?RelicProjection.HeldTurns([battle],source.Source.Owner,relic):
            overlay.ChartTurns(battle,source.Source.Owner,source.Card?.Row);
        ChartData Query(string metric,string dimension)
        {
            shown=metric;axis=dimension;
            var series=follow?.Report.Metrics.FirstOrDefault(s=>s.Key==metric);
            saving=series?.Metric is "upgradeEnergy" or "upgradeStars"?FollowIcon(series.Metric):null;
            targets.Clear();
            if(dimension=="floors" && roomEffects!=null)
            {
                var entries=roomEffects[metric].ToLookup(e=>e.Stop.Node.Floor);
                var combat=samples.Where(s=>s.Metric==metric).ToLookup(s=>s.Battle.Floor);
                return new(entries.Select(g=>g.Key).Union(combat.Select(g=>g.Key)).Order()
                    .Select(f=>new ChartPoint(f.ToString(),RouteNavigation.FloorText(f),entries[f].Sum(e=>e.Entry.Amount)+combat[f].Sum(s=>s.Amount),
                        string.Join("  ",entries[f].Select(e=>RouteNavigation.RoomTitle(e.Stop)).Distinct()))).ToList());
            }
            if(doom!=null && metric is ContributionTrend.TotalDamage or ContributionTrend.IndirectDamage)
            {
                timeline??=group!=null?DoomTimeline.ForSources(battles,source.Source,group.Cards,source.Effects):
                    DoomTimeline.ForSource(battles,source.Source,source.Card,source.Effects);
                doom.Select(timeline,battles.Where(b=>dimension=="rooms" || b.Id==dimension),dimension!="rooms");
            }
            bool paired=doom?.Active==true;
            bool rate=overlay.UseChartTurnRates(dimension,series?.Metric=="gain"?"damage":series?.Metric??metric);
            var points=new List<ChartPoint>();
            string note="";
            foreach(var battle in battles.Where(b=>dimension=="rooms" || b.Id==dimension))
            {
                var rows=samples.Where(s=>s.Battle==battle && s.Metric==metric).ToList();
                // Plot the signed payment change without changing the amount saved in the report.
                if(saving!=null)rows=rows.Select(s=>s with {Amount=-s.Amount}).ToList();
                var layers=paired?timeline![battle].Layers:[];
                bool unknown=rows.Any(s=>s.Round is null or <=0);
                if(dimension=="rooms")
                {
                    targets[battle.Id]=(battle,null);
                    var turns=rate?FightTurns(battle):null;
                    bool recorded=battle.Rounds is {Count:>0} && (paired || rate && turns>0 && !battle.JoinedMidCombat);
                    decimal? amount=rows.Count>0?rows.Sum(s=>s.Amount):series==null && recorded?0:null;
                    points.Add(new(battle.Id,trends==null?GameLabels.Floor(battle.Floor):N(battle.Floor),amount,BattleLabel(battle),
                        doom?.Value(battle,null),turns));
                    continue;
                }
                bool stacks=EffectMetrics.IsAppliedStacks(metric);
                if(stacks || doom?.Stacks==true)note=UnknownStackNote(paired?EffectMetrics.DoomStacks:metric,paired?layers:rows);
                if(unknown && !stacks)
                {
                    string omitted=ModText.Get("chart.unknownAmount",options.First(m=>m.Key==metric).Name,
                        FormatAmount(rows.Where(s=>s.Round is null or <=0).Sum(s=>s.Amount)));
                    note=note.Length==0?omitted:omitted+"\n"+note;
                }
                var rounds=(battle.Rounds?.Select(r=>r.Number)??[]).Concat(battle.Plays.Where(p=>p.Round>0).Select(p=>p.Round!.Value))
                    .Concat(doom?.ByApplication?[battle].Applied.Keys.AsEnumerable()??[])
                    .Concat(layers.Where(s=>s.Round>0).Select(s=>s.Round!.Value)).Concat(rows.Where(s=>s.Round>0).Select(s=>s.Round!.Value)).Where(r=>r>0).Distinct().Order().ToList();
                foreach(int round in rounds)
                {
                    string pointKey=battle.Id+":"+round;
                    targets[pointKey]=(battle,round);
                    bool recorded=battle.Rounds?.Any(r=>r.Number==round && !r.Partial)==true;
                    var delta=doom?.ByApplication?[battle].Shift(round)??0;
                    decimal? value=ContributionTrend.RoundAmount(rows,round,recorded && series==null,delta);
                    points.Add(new(pointKey,round.ToString(),value,GameLabels.Turn(round)+"  "+BattleLabel(battle),
                        doom?.Value(battle,round)));
                }
            }
            if(rate && overlay.rateRangeIncomplete)
            {
                var missing=overlay.Overview.MissingTrendRooms().Where(stop=>InRange(stop.Node.Floor,stop.Node.Rooms.IndexOf(stop.Room)))
                    .Select(stop=>(Floor:stop.Node.Floor,
                    Point:new ChartPoint(stop.Id,RouteNavigation.FloorText(stop.Node.Floor),null,RouteNavigation.RoomTitle(stop))));
                points=points.Zip(battles,(point,battle)=>(Floor:battle.Floor,Point:point))
                    .Concat(missing).OrderBy(row=>row.Floor).Select(row=>row.Point).ToList();
            }
            return new(points,doom?.Name,note,rate,FitLabels:trends!=null);
        }
        void AxisChanged()
        {
            selection?.Reset();
            if(trends!=null && selection!=null && battles.Count>1 && battles.Find(b=>b.Id==axis) is {} fight)
            {
                selection.Battle=fight;
                selection.Requested=true;
            }
            overlay.refreshRequested=true;
        }
        ChartPanel? relicChart=null;
        void ShowRelic()
        {
            if(relicFocus==null || relicChart==null)return;
            var selected=overlay.Relic.TrendBattle(key,axis,battles,targets);
            relicChart.Canvas.SelectedKey=axis=="rooms"?selected?.Id:null;
            relicChart.Canvas.QueueRedraw();
            relicFocus(shown,selected);
        }
        bool trackSelection=showSeries!=null || trends!=null;
        var chart=ReportChart.Create(options,dimensions.Count>0?dimensions:justFloors,Query,FormatAmount,state,
            roomEffects==null && follow==null?null:Axes,turnRates:overlay.preferences.ShowTurnRates,
            axesChanged:relicFocus!=null?ShowRelic:follow?.Changed ?? (trackSelection?AxisChanged:null),
            tabs:trends!=null && follow==null && dimensions.Count>1,metricInSidebar:trends!=null,fitColumn:trends!=null,doom:doom);
        if(trends!=null)
        {
            var heading=options.Count==1?options[0]:new ReportChart.Choice("",
                source.Family is {} family?FamilyHeading(battles,family):ContributionName(battles,source),
                source.Card==null?sourceIcon:RecordedCardArt(source.Card.Row,source.Source.Id));
            ReportChart.AddHeading(chart,"SourcePlot"+category,heading);
            chart.SizeFlagsVertical=Control.SizeFlags.ShrinkBegin;
        }
        (trends??host).AddChild(chart);
        if(follow!=null)
        {
            chart.Name="FollowUpTrend";
            chart.Canvas.SelectedKey=follow.Selected;
            chart.Canvas.PointSelected+=point=>
            {
                if(targets.TryGetValue(point.Key,out var target))follow.Select(target.Battle,target.Round);
            };
            return;
        }
        if(relicFocus!=null)
        {
            relicChart=chart;
            chart.Name="RelicTrend";
            chart.Canvas.PointSelected+=point=>
            {
                if(axis!="rooms" || !targets.ContainsKey(point.Key))return;
                overlay.Relic.ToggleTrendBattle(key,point.Key);
                ShowRelic();
            };
            ShowRelic();
            return;
        }
        if(selection==null || category==null)return;
        showSeries?.Invoke(shown);
        attribution?.Invoke(doom?.ByApplication);
        if(trends!=null)
        {
            var fight=axis=="rooms"?selection.Battle:battles.Find(b=>b.Id==axis);
            int? round=axis!="rooms" && selection.Battle==fight && !selection.AllRounds?selection.Round:null;
            bool rate=round==null && overlay.UseChartTurnRates("rooms",shown);
            int? turns=!rate?null:fight==null?ContributionRate(battles,source).Turns:FightTurns(fight);
            DrawSourceSummary(trends,battles,source,fight,round,samples,shown,turns,rate,doom?.ByApplication);
            if(group!=null)DrawFamilyRows(host,battles,source,group,fight,round,options.First(m=>m.Key==shown),
                turns,rate,doom?.ByApplication);
            if(fight!=null && round is int selected)doom?.ShowTrace(trends,fight,selected,source.Source.Owner);
        }
        chart.Canvas.PointSelected+=point=>
        {
            if(!targets.TryGetValue(point.Key,out var target))return;
            if(sectionKey!=null)sourceFolds[sectionKey]=true;
            if(group==null)playDetailFolds[PlayDetailKey(source,category.Value)]=true;
            if(trackSelection && selection.Battle==target.Battle && selection.Round==target.Round)
            {
                AxisChanged();
                return;
            }
            selection.Battle=target.Battle;selection.Round=target.Round;selection.AllRounds=target.Round==null;selection.Play=null;
            selection.Requested=true;
            overlay.refreshRequested=true;
        };
        chart.Canvas.SelectedKey=selection.Battle==null?null:state.Dimension=="rooms"?selection.Battle.Id:
            selection.AllRounds?null:selection.Battle.Id+":"+selection.Round;
    }
    internal static string UnknownStackNote(string metric,IEnumerable<ContributionTrend.Sample> samples)
    {
        decimal unknown=samples.Where(s=>s.Round is null or <=0).Sum(s=>s.Amount);
        return unknown>0?ModText.Get("chart.unknownStacks",N(unknown),EffectNameForChart(metric)):"";
    }
}
