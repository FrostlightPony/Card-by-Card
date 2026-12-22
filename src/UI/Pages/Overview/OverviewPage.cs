using CombatStatistics.Charts;
using CombatStatistics.Application.Reports;
using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class OverviewPage(CombatReportOverlay overlay)
{
    internal void DrawStatistics(List<BattleReport> range,List<PlayerReport> players,List<StatEntry> entries,
        List<RouteNavigation.RouteStop> activities,decimal unknown)
    {
        bool solo=players.Count==1;
        if(solo)
        {
            DrawSoloScore(players[0],entries);
            if(overlay.Accolades.PlayerBadge(players[0].Id,overlay.ReportWidth<1300?32:180) is {} award)
            {
                overlay.Accolades.soloAwardHost.Visible=true;
                overlay.Accolades.soloAwardHost.AddChild(award);
            }
        }
        var (first,second,chart)=OverviewColumns(overlay.content,"PlayerStatisticsColumns",
            solo?"OverviewRanking":"OverviewPlayers",solo?"OverviewChart":"OverviewRanking","OverviewChart",true,solo);
        var sourceColumn=solo?first:second;
        if(!solo)DrawScores(first);
        if(overlay.selectedPlayer is {} statsOwner && chart!=null)
        {
            VBoxContainer? sourceBody=null;
            overlay.Section(sourceColumn,"leadingDamageSources",ModText.Get("overview.leadingDamageSources"),g=>
            {
                sourceBody=g;
                g.Name="OverviewSources_"+statsOwner;
            });
            var chartBody=new VBoxContainer();
            chart.AddChild(chartBody);
            void UpdateSources(List<StatEntry> current)
            {
                if(sourceBody!=null)HudRankings.ClearHudRows(sourceBody);
                HudRankings.ClearHudRows(chartBody);
                DrawLeadingSources(sourceBody,chartBody,range,statsOwner,current);
            }
            UpdateSources(entries);
            var updateScores=overlay.refreshPlayerStatistics;
            overlay.refreshPlayerStatistics=(scores,current)=>
            {
                updateScores?.Invoke(scores,current);
                UpdateSources(current);
            };
        }

        if(overlay.Potion.HasPotionUsage(range))
            overlay.Section(first,"potionUsage",ModText.Get("potions.usage"),g=>overlay.Potion.DrawPotionPlayers(g,range,players),defaultOpen:false).Name="PotionUsage";
        if(overlay.scope==Scope.Run && overlay.selectedPlayer is {} smithOwner)overlay.Contribution.DrawSmithOverview(first,smithOwner);
        if(unknown>0)DrawUnattributed(first,range,players);
        if(range.Any(b=>b.JoinedMidCombat))Text(first,ModText.Get("overview.includesBattlesRecordedFromMidCombat"),true);
        overlay.Route.DrawActActivities(first,activities);
        void DrawScores(VBoxContainer column)
        {
            var scores=new VBoxContainer {Name="OverviewRoster",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
            column.AddChild(scores);
            var picker=ReportSortPicker.Create("OverviewMetric");
            picker.FitToLongestItem=true;
            picker.AddThemeConstantOverride("icon_max_width",20);
            picker.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            foreach(var metric in OverviewMetrics)
            {
                ReportSortPicker.AddChoice(picker,metric.ToString(),OverviewTitle(metric),HudWorkspace.RankingIcon(metric),20);
                if(overviewMetric==metric)picker.Select(picker.ItemCount-1);
            }
            Action? redraw=null;
            picker.ItemSelected+=index=>
            {
                overviewMetric=OverviewMetrics[(int)index];
                redraw?.Invoke();
            };
            overlay.Section(scores,"players",ModText.Get("overview.playerRanking"),g=>redraw=Players(g,range,players,entries,
                range.Count==1 && ReferenceEquals(range[0],ModRuntime.Current)?LivePlayerScores(range[0]):overlay.reports.PlayerScores(entries)),
                viewState:overviewFolds,headerRight:picker);
        }
    }

    private void DrawUnattributed(VBoxContainer host,List<BattleReport> range,List<PlayerReport> players)
    {
        var rows=range.SelectMany(b=>EnemyHealth.Unattributed(b,players)
            .Select(row=>(Battle:b,row.Source,row.Enemy,row.Amount)));
        foreach(var group in rows.GroupBy(row=>row.Enemy))
        {
            string key=group.Key?"overview.enemyEffectDamage":"overview.unattributedDamage";
            var summary=new HBoxContainer();
            CardDetails.AddMetricBadges(summary,[("damage",GameLabels.Damage,N(group.Sum(row=>row.Amount)))],range,"");
            overlay.Section(host,key,ModText.Get(key),body=>
            {
                foreach(var (battle,source,_,amount) in group)
                {
                    string label=SourceIdentity.Known(source)?Display([battle],"",source):"";
                    string title=label.Length==0 || label==source || label==source[(source.IndexOfAny(['.',':'])+1)..]
                        ?BattleLabel(battle):GameLabels.Floor(battle.Floor)+"  "+label;
                    var row=new ReportDetailRow(body,title,UtilityArt([battle],new("",source)));
                    CardDetails.AddMetricBadges(row.Metrics,[("damage",GameLabels.Damage,N(amount))],[battle],"");
                }
            },defaultOpen:false,headerRight:summary);
        }
    }

    internal void ResetReport()
    {
        overviewMetric=HudMetric.Contribution;
        overviewFolds.Clear();
        showBattleRewards=!overlay.Route.AggregateRange;
    }

    internal readonly Dictionary<string,bool> overviewFolds=new();

    internal void ExpandOverviewStatistics()
    {
        overviewFolds["playerStatisticsOverview"]=true;
        overviewFolds["players"]=true;
    }

    internal static (string Name, decimal Value)[] ScoreLabels(PlayerScore score) =>
        [(MetricName("damage"), score.Dealt), (MetricName("assist"), score.Assist),
         (MetricName("receivedAssist"), score.Received)];

    internal static string PersonalContributionName=>ModText.Get("overview.personalDamageContribution");

    private BattleReport? scoreBattle;
    private long scoreRevision=-1;
    private Dictionary<string,PlayerScore> liveScores=new();

    internal Dictionary<string,PlayerScore> LivePlayerScores(BattleReport battle)
    {
        if(!ReferenceEquals(battle,scoreBattle) || scoreRevision!=ModRuntime.Revision)
        {
            liveScores=overlay.reports.PlayerScores(battle.Entries);
            scoreBattle=battle;
            scoreRevision=ModRuntime.Revision;
        }
        return liveScores;
    }

    private void DrawSoloScore(PlayerReport player,List<StatEntry> entries)
    {
        overlay.soloBlock.Visible=true;
        void Refresh(List<StatEntry> current)
        {
            string absorbed=N(Sum(current.Where(e=>e.PlayerId==player.Id),"blockAbsorbed"));
            ReportMetricBadge.SetValue(overlay.blockValue,absorbed,GameLabels.BlockAbsorbed+" "+absorbed);
        }
        Refresh(entries);
        overlay.refreshPlayerStatistics=(_,current)=>Refresh(current);
        overlay.FitPlayerHeader();
    }

    private static readonly HudMetric[] OverviewMetrics=[HudMetric.Contribution,HudMetric.Damage,HudMetric.Absorbed];
    private HudMetric overviewMetric=HudMetric.Contribution;
    private static string OverviewTitle(HudMetric metric)=>metric==HudMetric.Absorbed?
        ModText.Get("compare.effective"):HudWorkspace.MetricTitle(metric);

    private Action Players(VBoxContainer host,List<BattleReport> range,List<PlayerReport> players,List<StatEntry> entries,Dictionary<string,PlayerScore> scores)
    {
        var rows=new Dictionary<string,(HBoxContainer Line,Button? Award,Label Value,VBoxContainer Bar)>();
        foreach(var player in players)
        {
            string id=player.Id;
            var line=new HBoxContainer();
            host.AddChild(line);
            var name=ActionButton(MemberName(players,player),()=>overlay.Navigation.SelectPlayer(id));
            name.Name="StatisticsPlayer_"+id;
            name.Alignment=HorizontalAlignment.Left;
            name.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            ReportNavigation.StyleRankingRow(name);
            name.Icon=overlay.CharacterPortrait(player.CharacterId);
            name.ExpandIcon=name.Icon!=null;
            name.AddThemeConstantOverride("icon_max_width",34);
            name.ClipText=true;
            ReportHints.Set(name,name.Text);
            line.AddChild(name);
            var award=overlay.Accolades.PlayerBadge(id,overlay.ReportWidth<1450?32:138,'O');
            if(award!=null)line.AddChild(award);
            var value=ReportMetricBadge.Add(line,"PlayerValue",HudWorkspace.RankingIcon(overviewMetric),"",22,open:()=>
            {
                bool block=overviewMetric==HudMetric.Absorbed;
                overlay.Contribution.OpenContributionRanking(id,block?Page.Block:Page.Damage);
                if(block)overlay.Contribution.SortByAbsorbedBlock();
                else overlay.Contribution.ResetDamageSort();
            },emphasized:true);
            value.AddThemeColorOverride("font_color",ReportPalette.Ink);
            value.GetParent<Control>().GetParent<Control>().SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            var bar=SegmentedBar.Create(1,[]);
            host.AddChild(bar);
            rows.Add(id,(line,award,value,bar));
        }

        void Draw()
        {
            var shares=range.SelectMany(b=>BattleAssists.ByTeammate(b,forDamageBar:false))
                .GroupBy(pair=>pair.Key).ToDictionary(g=>g.Key,g=>g.Sum(p=>p.Value));
            var blocks=entries.Where(e=>e.Metric=="blockAbsorbed").GroupBy(e=>e.PlayerId)
                .ToDictionary(g=>g.Key,g=>g.Sum(e=>e.Amount));
            decimal Amount(string id)=>overviewMetric switch
            {
                HudMetric.Absorbed=>blocks.GetValueOrDefault(id),
                HudMetric.Contribution=>scores.GetValueOrDefault(id).Contribution,
                _=>scores.GetValueOrDefault(id).Dealt
            };
            decimal peak=Math.Max(1,players.Select(p=>Amount(p.Id)).DefaultIfEmpty().Max());
            int slot=0;
            foreach(var player in players.OrderByDescending(p=>Amount(p.Id)))
            {
                string id=player.Id;
                var row=rows[id];
                var score=scores.GetValueOrDefault(id);
                var amount=Amount(id);
                if(row.Award!=null)row.Award.Visible=overviewMetric!=HudMetric.Absorbed;
                row.Value.Name=overviewMetric switch
                {
                    HudMetric.Absorbed=>"OverviewBlockRanking",HudMetric.Contribution=>"PersonalDamageContribution",
                    _=>"ActualDamageMetric"
                };
                var tip=OverviewTitle(overviewMetric)+"  "+N(amount);
                if(overviewMetric==HudMetric.Contribution)
                    tip+="\n"+ModText.Get("overview.contributionFormula",N(score.Dealt),N(score.Assist),N(score.Received));
                ReportMetricBadge.SetIcon(row.Value,HudWorkspace.RankingIcon(overviewMetric));
                ReportMetricBadge.SetValue(row.Value,N(amount),tip);
                var segments=PlayerSegments(overviewMetric,score,amount,id,players,shares);
                if(!SegmentedBar.Update(row.Bar,peak,segments))
                {
                    host.RemoveChild(row.Bar);
                    row.Bar.QueueFree();
                    row.Bar=SegmentedBar.Create(peak,segments);
                    host.AddChild(row.Bar);
                    rows[id]=row;
                }
                if(row.Line.GetIndex()!=slot)host.MoveChild(row.Line,slot);
                slot++;
                if(row.Bar.GetIndex()!=slot)host.MoveChild(row.Bar,slot);
                slot++;
            }
        }
        Draw();
        overlay.refreshPlayerStatistics=(current,latest)=>{scores=current;entries=latest;Draw();};
        return Draw;
    }

    private SegmentedBar.Segment[] PlayerSegments(HudMetric metric,PlayerScore score,decimal amount,string id,
        List<PlayerReport> players,Dictionary<(string Recipient,string Giver),decimal> shares)
    {
        if(metric==HudMetric.Absorbed)return [new(ReportPalette.BlockFill,amount,
            Icon:UtilityMetricIcon("blockAbsorbed",[],""),Hint:OverviewTitle(metric))];
        bool given=metric==HudMetric.Contribution;
        decimal assisted=Math.Clamp(given?score.Assist:score.Received,0,Math.Max(0,amount));
        string kind=given?"assist":"receivedAssist";
        SegmentedBar.Segment Part(decimal value,Color color,string icon,string label)=>
            new(color,value,Icon:UtilityMetricIcon(icon,[],""),Hint:label,
                BadgeValue:N(value)+(amount>0?"  ("+N(100*value/amount)+"%)":""));
        if(assisted==0)return [Part(amount,ReportPalette.BaseDamage,"damage",ModText.Get("overview.ownDamage"))];
        var peers=players.Where(p=>p.Id!=id)
            .Select(p=>(Player:p,Value:shares.GetValueOrDefault(given?(p.Id,id):(id,p.Id))))
            .Where(p=>p.Value>0).OrderByDescending(p=>p.Value).ToList();
        var help=Part(assisted,given?ReportPalette.DamageAssist:ReportPalette.TeammateAssist,kind,MetricName(kind));
        // Only list peers if the split explains the entire segment.
        if(Math.Abs(peers.Sum(p=>p.Value)-assisted)<.00001m)
            help=help with {Shares=peers.Select(p=>new ReportHints.Share(MemberName(players,p.Player),
                overlay.CharacterPortrait(p.Player.CharacterId),N(p.Value))).ToList()};
        return [Part(amount-assisted,ReportPalette.BaseDamage,"damage",ModText.Get("overview.ownDamage")),help];
    }

    private void DrawLeadingSources(VBoxContainer? host,VBoxContainer? chart,List<BattleReport> battles,string owner,List<StatEntry> entries,
        List<(string Id,decimal Damage)>? sources=null)
    {
        sources??=LeadingDamage.Read(entries,owner);
        if(sources.Count==0)
        {
            if(host!=null)Text(host,ModText.Get("common.noDamageRecorded"),true);
            return;
        }
        var leaders=sources.Take(LeadingDamage.Limit).ToList();
        decimal totalOutput=sources.Sum(e=>e.Damage);
        var targets=leaders.ToDictionary(source=>source.Id,source=>
        {
            string? relic=battles.Select(b=>RelicProjection.Id(b,owner,source.Id)).FirstOrDefault(id=>id!=null);
            var card=battles.Select(b=>CardBreakdown.CardSource(b,owner,source.Id))
                .FirstOrDefault(id=>id.StartsWith("CARD."))??source.Id;
            var target=new UtilitySource(owner,relic??card);
            return (Relic:relic,Source:target,Icon:UtilityArt(battles,target),Color:ReportPalette.TriggerSource(target.Id));
        });
        void Open(string id)
        {
            if(id=="remainingSources"){overlay.Contribution.OpenContributionRanking(owner,Page.Damage);return;}
            if(!targets.TryGetValue(id,out var target))return;
            if(target.Relic!=null)overlay.Relic.OpenRelicDetails(owner,target.Relic);
            else overlay.Contribution.OpenContributionSource(target.Source,Page.Damage);
        }
        ChartCanvas? canvas=null;
        if(chart!=null)
        {
            var plays=battles.SelectMany(b=>b.Plays).Where(p=>p.PlayerId==owner).ToLookup(p=>p.CardId);
            var totals=entries.Where(e=>e.PlayerId==owner).GroupBy(e=>e.Source)
                .ToDictionary(g=>g.Key,g=>g.GroupBy(e=>e.Metric).ToDictionary(m=>m.Key,m=>m.Sum(e=>e.Amount)));
            decimal Amount((string Id,decimal Damage) source,string metric)=>metric switch
            {
                "damage"=>source.Damage,
                "plays"=>plays[source.Id].Count(),
                BlockContribution.Total=>BlockContribution.Read(source.Id,totals[source.Id]).Equivalent,
                "blockGained"=>BlockContribution.Read(source.Id,totals[source.Id]).Gained,
                "blockAbsorbed"=>BlockContribution.Read(source.Id,totals[source.Id]).Absorbed,
                _=>totals[source.Id].GetValueOrDefault(metric)
            };
            ChartData Query(string metric,string axis)
            {
                var points=leaders.Select(s=>new ChartPoint(s.Id,Display(battles,owner,s.Id),Amount(s,metric))).ToList();
                var remaining=sources.Skip(leaders.Count).ToList();
                if(remaining.Count>0)
                    points.Add(new("remainingSources",ModText.Get("contributions.other"),remaining.Sum(s=>Amount(s,metric)),
                        string.Join("\n",remaining.Select(s=>Display(battles,owner,s.Id)+"  "+N(Amount(s,metric))))));
                return new(points);
            }
            var comparison=overlay.Contribution.ComparisonChart(battles,owner,"leadingSources","team.source",Query,
                id=>targets.TryGetValue(id,out var item)?item.Color:ReportPalette.Muted);
            chart.AddChild(comparison);
            canvas=comparison.Canvas;
            canvas.PointSelected+=point=>Open(point.Key);
        }
        if(host==null)return;
        foreach(var source in leaders)
        {
            var target=targets[source.Id];
            var row=ActionButton(Display(battles,owner,source.Id),()=>Open(source.Id));
            row.SetMeta("leading_source",source.Id);
            if(target.Icon!=null)SetRowIcon(row,target.Icon);
            if(canvas!=null)
            {
                row.MouseEntered+=()=>canvas.Highlight(source.Id);
                row.MouseExited+=()=>canvas.Highlight(null);
                canvas.PointHovered+=id=>row.AddThemeColorOverride("font_color",id==source.Id?target.Color:ReportPalette.Ink);
            }
            ReportHints.Set(row,ModText.Get(target.Relic!=null?"common.viewRelicDetails":"deck.viewDamageBreakdown"));
            ReportNavigation.StyleRankingRow(row);
            row.Alignment=HorizontalAlignment.Left;
            var line=new HBoxContainer();
            row.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            line.AddChild(row);
            string amount=N(source.Damage)+"  ("+N(100*source.Damage/totalOutput)+"%)";
            var color=target.Color;
            var badge=ReportMetricBadge.Add(line,"LeadingSourceDamage",UtilityMetricIcon("damage",battles,owner),
                SplitOverview && overlay.ReportWidth<1050?N(source.Damage):amount,22,MetricName("damage")+" "+amount);
            badge.AddThemeColorOverride("font_color",color);
            host.AddChild(line);
            host.AddChild(SegmentedBar.Create(sources[0].Damage,[new(color,source.Damage,
                Hint:CardEventGroups.Join(row.Text,MetricName("damage")+" "+amount))]));
        }
    }
}
