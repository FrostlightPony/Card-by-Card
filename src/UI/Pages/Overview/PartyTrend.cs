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

internal sealed partial class OverviewPage
{
    private readonly ReportPlayerSelector plotPlayers=new();

    private void DrawPlayerTrend(VBoxContainer host,VBoxContainer details,List<BattleReport> battles,
        List<PlayerReport> players,string owner,List<StatEntry> entries,HudMetric mode,PlayerMetricResults? projection,
        Action<HudMetric>? selectMetric)
    {
        bool solo=players.Count==1;
        bool block=mode==HudMetric.Absorbed;
        bool rate=overlay.preferences.ShowTurnRates;
        string PlayerName(string id)=>RoomPage.RoomPlayerName(players,id);
        var missing=overlay.Route.AggregateRange?MissingTrendRooms().ToList():[];
        var axes=new List<ReportChart.Choice>();
        if(battles.Count>1 || missing.Count>0)
            axes.Add(new("rooms",ModText.Get("chart.rooms"),ReportIcons.Metric("rooms")));
        foreach(var battle in battles.Where(b=>b.Rounds is {Count:>0} && !b.JoinedMidCombat))
            axes.Add(new(battle.Id,GameLabels.Floor(battle.Floor)+"  "+ModText.Get("chart.rounds"),
                ReportIcons.Metric("rounds"),IsRoundAxis:true,MenuLabel:ModText.Get("chart.rounds")));
        if(!solo)axes.Add(new("players",ModText.Get("overview.playerRanking"),ReportIcons.Metric("plays"),Categorical:true,DefaultKind:ChartKind.Horizontal));

        if(axes.Count==0)axes.Add(new("rooms",ModText.Get("chart.rooms"),ReportIcons.Metric("rooms")));
        string group=solo?"solo":"party";
        string metricKey=solo?(block?"blockAbsorbed":ContributionTrend.TotalDamage):mode.ToString();
        var metric=new ReportChart.Choice(metricKey,solo && block?ModText.Get("compare.effective"):OverviewTitle(mode),OverviewIcon(mode));
        var state=overlay.Contribution.TrendState(group+":"+mode);
        var doom=mode==HudMetric.Damage?new DoomChart(state,()=>overlay.refreshRequested=true):null;
        DoomTimeline? timeline=null;
        var slices=new List<(BattleReport Battle,string Key,string Label,List<StatEntry> Entries)>();
        List<ChartPart> Parts(List<StatEntry> rows)
        {
            var scores=overlay.reports.PlayerScores(rows);
            var blocks=block?rows.Where(e=>e.Metric=="blockAbsorbed").ToLookup(e=>e.PlayerId):null;
            return players.Where(p=>plotPlayers.Includes(p.Id))
                .Select(p=>new ChartPart(p.Id,PlayerName(p.Id),mode switch
            {
                HudMetric.Absorbed=>blocks![p.Id].Sum(e=>e.Amount),
                HudMetric.Contribution=>scores.GetValueOrDefault(p.Id).Contribution,
                _=>scores.GetValueOrDefault(p.Id).Dealt
            })).ToList();
        }
        ChartData Query(string _,string axis)
        {
            slices.Clear();
            if(axis=="players")return new(projection==null?Parts(entries).Select(p=>new ChartPoint(p.Key,p.Label,p.Amount)).ToList():
                players.Where(p=>plotPlayers.Includes(p.Id)).Select(p=>new ChartPoint(p.Id,PlayerName(p.Id),projection.Amount(p.Id))).ToList());
            bool rooms=axis=="rooms";
            if(doom!=null)
            {
                timeline??=DoomTimeline.ForPlayers(battles,id=>solo?id==owner:plotPlayers.Includes(id));
                doom.Select(timeline,battles.Where(b=>rooms || b.Id==axis),!rooms);
            }
            string note="";
            var points=new List<(int Order,ChartPoint Point)>();
            void Add(BattleReport fight,int number,List<StatEntry> rows)
            {
                var parts=solo || projection!=null?null:Parts(rows);
                decimal? amount=parts?.Sum(p=>p.Amount)??Sum(rows.Where(e=>e.PlayerId==owner),block?"blockAbsorbed":"damage");
                if(projection!=null)
                {
                    var selected=players.Where(p=>plotPlayers.Includes(p.Id) && fight.Players.Exists(x=>x.Id==p.Id)).ToList();
                    parts=[];
                    foreach(var p in selected)
                        if(projection.Amount(p.Id,fight,rooms?null:number) is {} value)
                            parts.Add(new(p.Id,PlayerName(p.Id),value));
                    amount=parts.Count==selected.Count?parts.Sum(p=>p.Amount):null;
                }
                var comparison=doom?.Value(fight,rooms?null:number);
                string key=rooms?fight.Id:number.ToString();
                string label=rooms?GameLabels.Floor(number):GameLabels.Turn(number);
                slices.Add((fight,key,label,rows));
                points.Add((number,new(key,number.ToString(),amount,BattleLabel(fight),comparison,
                    Weight:rooms && rate?overlay.ChartTurns(fight,owner):null,Parts:parts)));
            }
            if(rooms)
            {
                foreach(var battle in battles)Add(battle,battle.Floor,battle.Entries);
                foreach(var stop in missing)points.Add((stop.Node.Floor,new(stop.Id,stop.Node.Floor.ToString(),null,RouteNavigation.RoomTitle(stop))));
            }
            else
            {
                var fight=battles.First(b=>b.Id==axis);
                var rounds=projection==null?OverviewRounds.Read(fight,mode,doom?.ByApplication):
                    new SortedDictionary<int,List<StatEntry>>((fight.Rounds??[]).Where(t=>!t.Partial)
                        .ToDictionary(t=>t.Number,_=>new List<StatEntry>()));
                if(rounds.Count==0)note=ModText.Get("overview.includesBattlesRecordedFromMidCombat");
                else if(doom?.Stacks==true)note=ContributionPage.UnknownStackNote(EffectMetrics.DoomStacks,timeline![fight].Layers);
                foreach(var (number,rows) in rounds)Add(fight,number,rows);
            }
            return new(points.OrderBy(p=>p.Order).Select(p=>p.Point).ToList(),doom?.Name,
                note,Weighted:rooms && rate,Complete:!rooms || missing.Count==0,FitLabels:solo);
        }

        var chart=ReportChart.Create([metric],axes,Query,N,state,sharedKinds:overlay.Contribution.TrendState(group+"Kinds"),
            turnRates:rate,categoryColor:solo?null:overlay.ReportPlayerColor,metricInSidebar:true,
            tabs:axes.Count>1 && overlay.ReportWidth>=(GameLabels.English?1400:1080),
            partSelector:solo?null:refresh=>plotPlayers.Draw(overlay,players,()=>{timeline=null;refresh();}),fitColumn:solo,doom:doom);
        ReportChart.AddHeading(chart,solo?"SoloPlot":"PartyPlot",metric);
        if(solo)chart.SizeFlagsVertical=Control.SizeFlags.ShrinkBegin;
        host.AddChild(chart);
        void Show(string? key=null)
        {
            int index=key==null?-1:slices.FindIndex(s=>s.Key==key);
            if(key!=null && index<0)return;
            HudRankings.ClearHudRows(details);
            chart.Canvas.SelectedKey=key;
            chart.Canvas.QueueRedraw();
            var rows=entries;
            var range=battles;
            if(key==null && state.Dimension is not ("rooms" or "players"))
            {
                var fight=battles.First(b=>b.Id==state.Dimension);
                range=[fight];
                rows=fight.Entries;
            }
            else if(key!=null)
            {
                var selected=chart.Cumulative?slices.Take(index+1).ToList():[slices[index]];
                rows=selected.SelectMany(s=>s.Entries).ToList();
                range=selected.Select(s=>s.Battle).Distinct().ToList();
                string label=slices[index].Label;
                ReportChart.AddSelection(details,"ClearOverviewPoint",chart.Cumulative?ModText.Get("team.through",label):label,()=>Show());
            }
            if(projection!=null)
            {
                var values=projection.Rows.GetValueOrDefault(owner)??[];
                var selected=values.Where(r=>range.Contains(r.Battle));
                int? turn=key!=null && state.Dimension!="rooms" && int.TryParse(key,out int n)?n:null;
                if(turn!=null)selected=selected.Where(r=>r.Round==turn || chart.Cumulative && r.Round<turn);
                var parts=selected.ToList();
                bool known=range.Where(b=>b.Players.Exists(p=>p.Id==owner)).All(b=>projection.Amount(owner,b,turn)!=null);
                var member=new ReportDetailRow(details,PlayerName(owner),overlay.CharacterPortrait(players.Find(p=>p.Id==owner)?.CharacterId??""),
                    ()=>OpenPlayerMetric(owner,projection));
                if(mode==HudMetric.EquivalentBlock && known && selectMetric!=null && key==null)
                {
                    var absorbed=Sum(rows.Where(e=>e.PlayerId==owner),"blockAbsorbed");
                    ReportMetricBadge.Add(member.Metrics,"OverviewEffective",OverviewIcon(HudMetric.Absorbed),N(absorbed),18,
                        ModText.Get("overview.rankAbsorbed"),()=>selectMetric(HudMetric.Absorbed));
                }
                ReportMetricBadge.Add(member.Metrics,"OverviewSelectedValue",metric.Icon,
                    known?N(parts.Sum(r=>r.Amount)):ModText.Get("follow.unknown"),22,metric.Name);
                if(!known)return;
                ReportColumns.Heading(details,ModText.Get(projection.Team?"team.recipient":"team.source"));
                foreach(var group in parts.GroupBy(p=>projection.Team?new UtilitySource(p.Source.Owner,""):p.Source)
                    .OrderByDescending(g=>g.Sum(p=>p.Amount)))
                {
                    var source=group.Key;
                    if(projection.Team)
                    {
                        overlay.Team.DrawSupportMember(details,players,range,source.Owner,owner,projection.Key,group.Sum(p=>p.Amount));
                        continue;
                    }
                    var name=Display(range,source.Owner,source.Id);
                    var line=new ReportDetailRow(details,name,UtilityArt(range,source));
                    ReportMetricBadge.Add(line.Metrics,"OverviewSourceAmount",metric.Icon,N(group.Sum(p=>p.Amount)),18,metric.Name);
                }
                return;
            }
            var score=overlay.reports.PlayerScores(rows).GetValueOrDefault(owner);
            decimal amount=block?rows.Where(e=>e.PlayerId==owner && e.Metric=="blockAbsorbed").Sum(e=>e.Amount):
                mode==HudMetric.Contribution?score.Contribution:score.Dealt;
            if(solo)
            {
                if(key!=null)
                    ReportMetricBadge.Add(details,"OverviewSelectedValue",metric.Icon,N(amount),22,metric.Name);
                if(index>=0 && state.Dimension!="rooms" && int.TryParse(key,out int round))
                    doom?.ShowTrace(details,slices[index].Battle,round,owner);
                if(SoloSources(details,block) is {} list)DrawLeadingSources(list,null,range,owner,rows,block:block);
                return;
            }
            var player=new ReportDetailRow(details,PlayerName(owner),overlay.CharacterPortrait(players.Find(p=>p.Id==owner)?.CharacterId??""));
            if(block && selectMetric!=null && key==null)
            {
                var total=PlayerMetricResults.Read(range,HudMetric.EquivalentBlock)!.Amount(owner);
                ReportMetricBadge.Add(player.Metrics,"OverviewEquivalent",OverviewIcon(HudMetric.EquivalentBlock),
                    total==null?ModText.Get("follow.unknown"):N(total.Value),18,
                    ModText.Get("overview.rankEquivalent"),()=>selectMetric(HudMetric.EquivalentBlock));
            }
            ReportMetricBadge.Add(player.Metrics,"OverviewSelectedValue",metric.Icon,N(amount),22,metric.Name);
            if(mode==HudMetric.Contribution)
            {
                ReportMetricFormula.Term Term(string kind,decimal value,string? sign=null)=>
                    new(UtilityMetricIcon(kind,range,owner),N(value),MetricName(kind),sign);
                ReportMetricFormula.Add(details,"ContributionFormula",
                    [Term("damage",score.Dealt),Term("assist",score.Assist),Term("receivedAssist",score.Received,"−")],
                    new(metric.Icon,N(score.Contribution),metric.Name));
            }
            ReportColumns.Heading(details,ModText.Get(block?"overview.leadingBlockSources":"overview.leadingDamageSources"));
            DrawLeadingSources(details,null,range,owner,rows,block:block);
        }
        chart.Canvas.PointSelected+=point=>
        {
            if(state.Dimension=="players")overlay.Navigation.SelectPlayer(point.Key);
            else Show(chart.Canvas.SelectedKey==point.Key?null:point.Key);
        };
        chart.RangeChanged=()=>Show();
        Show();
    }
}
