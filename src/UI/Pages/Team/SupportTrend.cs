using CombatStatistics.Application.Reports;
using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using CombatStatistics.Charts;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class TeamPage
{
    private ChartPanel SupportTrend(List<BattleReport> battles,List<PlayerReport> players,
        List<(BattleReport Battle,TeamSupportEvent Event)> selected,List<(BattleReport Battle,TeamSupportEvent Event)> other,
        string owner,string kind,Action<List<(BattleReport Battle,TeamSupportEvent Event)>,string,Action> show)
    {
        var members=players.Select(p=>p.Id).Where(id=>id!=owner).Concat(selected.Select(r=>Peer(r.Event))).Distinct().ToList();
        var missing=overlay.Route.AggregateRange?overlay.Overview.MissingTrendRooms().ToList():[];
        bool complete=missing.Count==0 && battles.All(b=>TeamSupportHistory.Covers(b,kind));
        bool enemy=EffectMetrics.IsEnemyBenefit(kind);
        bool rate=overlay.preferences.ShowTurnRates;
        string? paired=other.Count==0?null:kind=="block"?"prevented":"block";
        var byMember=selected.ToLookup(r=>Peer(r.Event));
        var bySource=selected.ToLookup(r=>r.Event.Source);
        var byRoom=selected.ToLookup(r=>r.Battle,r=>r.Event);
        var comparisons=other.ToLookup(r=>r.Battle,r=>r.Event);
        var icons=players.ToDictionary(p=>p.Id,p=>overlay.CharacterPortrait(p.CharacterId));
        foreach(var id in members.Where(CommandSource.IsAccount))icons[id]=ReportIcons.Metric("command");
        var axes=new List<ReportChart.Choice>();
        if(battles.Count>1 || missing.Count>0)axes.Add(new("rooms",ModText.Get("chart.rooms"),ReportIcons.Metric("rooms")));
        foreach(var battle in battles.Where(b=>byRoom[b].Any(e=>Round(b,e)>0) || comparisons[b].Any(e=>Round(b,e)>0)))
            axes.Add(new(battle.Id,battles.Count==1?ModText.Get("chart.rounds"):GameLabels.Floor(battle.Floor)+"  "+ModText.Get("chart.rounds"),
                ReportIcons.Metric("rounds"),IsRoundAxis:true,Hint:BattleLabel(battle),MenuLabel:ModText.Get("chart.rounds")));
        if(!enemy)axes.Add(new("members",ModText.Get(showReceivedSupport?"chart.givers":"team.recipient"),
            ReportIcons.Metric(showReceivedSupport?"assist":"receivedAssist"),Categorical:true,DefaultKind:ChartKind.Horizontal,MenuLabel:ModText.Get("team.teammate")));
        axes.Add(new("sources",ModText.Get("team.source"),ReportIcons.Metric("plays"),Categorical:true,DefaultKind:ChartKind.Horizontal));

        var state=overlay.Contribution.TrendState("team:"+showReceivedSupport+":"+owner+":"+kind,ChartKind.Bars);
        if(battles.Count==1 && missing.Count==0 && bySource.Count>1)
            axes=axes.OrderByDescending(a=>a.Key=="sources").ToList();
        string Member(string id)=>RoomPage.RoomPlayerName(players,id);
        static int Round(BattleReport b,TeamSupportEvent e)=>e.Round>0?e.Round:SupportBreakdown.Hit(b,e)?.Round??0;
        ChartPoint TimePoint(BattleReport battle,int? round,IEnumerable<TeamSupportEvent> events,
            IEnumerable<TeamSupportEvent> comparison,bool recorded)
        {
            decimal? Sum(IEnumerable<TeamSupportEvent> list,string metric)=>list.Any() ||
                recorded && TeamSupportHistory.Covers(battle,metric)?list.Sum(e=>e.Amount):null;
            var parts=paired==null && byMember.Count>1
                ?members.Select(p=>new ChartPart(p,Member(p),events.Where(e=>Peer(e)==p).Sum(e=>e.Amount))).ToList():null;
            return new(round?.ToString()??battle.Id,round?.ToString()??battle.Floor.ToString(),
                Sum(events,kind),round is {} n?GameLabels.Turn(n)+"  "+BattleLabel(battle):BattleLabel(battle),
                paired==null?null:Sum(comparison,paired),round==null && rate?overlay.ChartTurns(battle,owner):null,Parts:parts);
        }
        ChartData current=new([]);
        ChartData Query(string metric,string axis)
        {
            if(axis=="members")
                return current=new(members.Select(id=>new ChartPoint(id,Member(id),byMember.Contains(id) || complete
                    ?byMember[id].Sum(r=>r.Event.Amount):null)).ToList(),Complete:complete);
            if(axis=="sources")
            {
                var points=new List<ChartPoint>();
                foreach(var group in bySource)
                {
                    var (b,e)=group.First();
                    string label=ContributionPage.DeliverySourceName(b,e);
                    icons[group.Key]=UtilityArt([b],UtilitySource.For(e.GiverId,e.Source,TeamSupportHistory.SourceFace(b,e)));
                    points.Add(new(group.Key,label,group.Sum(r=>r.Event.Amount)));
                }
                return current=new(points.OrderByDescending(p=>p.Value).ToList(),Complete:complete);
            }
            string? comparison=paired==null?null:SupportName(paired);
            if(axis=="rooms")
            {
                var points=battles.Select(b=>(b.Floor,Point:TimePoint(b,null,byRoom[b],comparisons[b],true)))
                    .Concat(missing.Select(s=>(s.Node.Floor,Point:new ChartPoint(s.Id,s.Node.Floor.ToString(),null,RouteNavigation.RoomTitle(s)))));
                return current=new(points.OrderBy(p=>p.Floor).Select(p=>p.Point).ToList(),comparison,Weighted:rate,Complete:complete);
            }
            var fight=battles.First(b=>b.Id==axis);
            var primary=byRoom[fight].ToLookup(e=>Round(fight,e));
            var secondary=comparisons[fight].ToLookup(e=>Round(fight,e));
            var rounds=(fight.Rounds?.Select(r=>r.Number)??[]).Concat(primary.Select(g=>g.Key)).Concat(secondary.Select(g=>g.Key))
                .Where(r=>r>0).Distinct().Order();
            var unknown=primary[0].Sum(e=>e.Amount);
            return current=new(rounds.Select(r=>TimePoint(fight,r,primary[r],secondary[r],
                fight.Rounds?.Any(turn=>turn.Number==r && !turn.Partial)==true && unknown==0)).ToList(),comparison,
                unknown>0?ModText.Get("chart.unknownAmount",SupportName(kind,battles),N(unknown)):"",Complete:unknown==0 && complete);
        }
        var metric=new ReportChart.Choice(kind,SupportName(kind,battles),UtilityMetricIcon(SupportIconKey(kind,showReceivedSupport),battles,owner));
        var chart=ReportChart.Create([metric],
            axes,Query,N,state,sharedKinds:overlay.Contribution.TrendState("teamChartKinds"),turnRates:rate,
            categoryIcon:id=>icons.GetValueOrDefault(id),categoryColor:id=>bySource.Contains(id)?ReportPalette.Accent:overlay.ReportPlayerColor(id),metricInSidebar:true,tabs:overlay.ReportWidth>=(GameLabels.English?1400:1080));
        ReportChart.AddHeading(chart,"SupportPlot",metric);
        var summary=new HBoxContainer {Alignment=BoxContainer.AlignmentMode.Center,CustomMinimumSize=new(0,46)};
        summary.AddThemeConstantOverride("separation",14);
        chart.AddPlotSummary(summary);
        void Refresh()
        {
            string axis=state.Dimension;
            var fight=battles.FirstOrDefault(b=>b.Id==axis);
            var rows=fight==null?selected:selected.Where(r=>r.Battle==fight).ToList();
            string filter="";
            if(supportFocus is {} pick && pick.Axis==axis && current.Points.FirstOrDefault(p=>p.Key==pick.Key) is {} point)
            {
                var keys=chart.Cumulative?current.Points.TakeWhile(p=>p.Key!=point.Key).Select(p=>p.Key).Append(point.Key).ToHashSet():[point.Key];
                rows=rows.Where(r=>axis switch
                {
                    "members"=>Peer(r.Event)==point.Key,
                    "sources"=>r.Event.Source==point.Key,
                    "rooms"=>keys.Contains(r.Battle.Id),
                    _=>keys.Contains(Round(r.Battle,r.Event).ToString())
                }).ToList();
                filter=fight!=null?GameLabels.Turn(int.Parse(point.Key)):axis=="rooms" && int.TryParse(point.Label,out int floor)
                    ?GameLabels.Floor(floor):point.Label;
                if(chart.Cumulative)filter=ModText.Get("team.through",filter);
            }
            else if(supportFocus!=null)supportFocus=null;
            chart.Canvas.SelectedKey=supportFocus?.Key;
            chart.Canvas.QueueRedraw();
            HudRankings.ClearHudRows(summary);
            if(filter.Length>0)summary.AddChild(HudRankings.HudText(filter,18));
            else if(fight!=null)summary.AddChild(HudRankings.HudText(GameLabels.Floor(fight.Floor),18));
            else if(overlay.scope==Scope.Run)summary.AddChild(HudRankings.HudText(ModText.Get("compare.whole"),18));
            AddSupportAmount(summary,battles,owner,kind,rows.Sum(r=>r.Event.Amount),received:showReceivedSupport,nodeName:"SupportChartTotal");
            if(kind=="bonusDamage" && SupportBreakdown.HitCount(rows) is {} count)HitCount(summary,battles,owner,count);
            show(rows,filter,()=>{supportFocus=null;Refresh();});
        }
        chart.RangeChanged=()=>{supportFocus=null;Refresh();};
        chart.Canvas.PointSelected+=point=>
        {
            supportFocus=supportFocus==(state.Dimension,point.Key)?null:(state.Dimension,point.Key);
            if(supportFocus is {Axis:"members"})supportEffectSections[PeerKey(owner,point.Key,kind)]=true;
            Refresh();
        };
        Refresh();
        return chart;
    }
}
