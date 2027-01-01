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
        PlayerMetricResults? results=null;
        PlayerMetricResults? Projection()=>solo?null:results??=PlayerMetricResults.Read(range,overviewMetric);
        if(solo && overlay.Accolades.PlayerBadge(players[0].Id,overlay.ReportWidth<1300?32:180) is {} award)
        {
            overlay.Accolades.soloAwardHost.Visible=true;
            overlay.Accolades.soloAwardHost.AddChild(award);
        }
        var (first,chart,sourceColumn)=ReportColumns.Statistics(overlay,"PlayerStatisticsColumns",
            solo?"OverviewMetrics":"OverviewPlayers","OverviewChart","OverviewRanking",solo?22:26,solo?43:38);
        Action? changeMetric=null;
        Action<HudMetric>? selectMetric=null;
        if(solo)DrawSoloMetrics(first,players[0].Id,entries,()=>changeMetric?.Invoke());
        else DrawScores(first);
        if(overlay.selectedPlayer is {} statsOwner)
        {
            var chartBody=new VBoxContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};
            chart.AddChild(chartBody);
            var details=new VBoxContainer {Name="OverviewSources_"+statsOwner};
            sourceColumn.AddChild(details);
            void UpdateSources(List<StatEntry> current)
            {
                entries=current;
                HudRankings.ClearHudRows(chartBody);
                HudRankings.ClearHudRows(details);
                if(solo && soloMetric==HudMetric.None)
                {
                    var list=SoloSources(details,false);
                    DrawLeadingSources(list,chartBody,range,statsOwner,current);
                }
                else DrawPlayerTrend(chartBody,details,range,players,statsOwner,current,solo?soloMetric:overviewMetric,Projection(),selectMetric);
            }
            changeMetric=()=>UpdateSources(entries);
            UpdateSources(entries);
            var updateScores=overlay.refreshPlayerStatistics;
            overlay.refreshPlayerStatistics=(scores,current)=>
            {
                results=null;
                updateScores?.Invoke(scores,current);
                UpdateSources(current);
            };
        }

        if(overlay.scope==Scope.Run && overlay.Contribution.RunEnd is {} end)
        {
            var result=new ReportDetailRow(first,ContributionPage.EndName(end),null);
            overlay.Contribution.CommandLink(result.Metrics,range.LastOrDefault(),end.Issuer,end.Command,showPlayer:true);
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
            picker.CustomMinimumSize=new(Math.Clamp(overlay.ReportWidth*.12f,132,218),0);
            picker.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
            picker.AddThemeConstantOverride("icon_max_width",20);
            picker.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            foreach(var metric in new[]{HudMetric.Contribution,HudMetric.Damage,HudMetric.EquivalentBlock})
                ReportSortPicker.AddChoice(picker,metric.ToString(),OverviewTitle(metric),OverviewIcon(metric),20);
            ReportHints.WhenClipped(picker);
            Action? redraw=null;
            var scope=new HBoxContainer {Name="OverviewScope"};
            var all=RoomPage.RoomMenuButton(scope,"OverviewAll",ModText.Get("hud.all"),false,
                ()=>selectMetric?.Invoke(MainMetric(overviewMetric)));
            var allies=RoomPage.RoomMenuButton(scope,"OverviewAllies",ModText.Get("overview.forAllies"),false,
                ()=>selectMetric?.Invoke(MainMetric(overviewMetric)==HudMetric.Contribution?HudMetric.Assist:HudMetric.Protection));
            all.SizeFlagsHorizontal=allies.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            void Sync()
            {
                var main=MainMetric(overviewMetric);
                for(int i=0;i<picker.ItemCount;i++)
                    if(picker.GetItemMetadata(i).AsString()==main.ToString())picker.Select(i);
                picker.Text=overviewMetric==HudMetric.Absorbed?ModText.Get("compare.effective"):OverviewTitle(main);
                picker.Icon=OverviewIcon(overviewMetric==HudMetric.Absorbed?overviewMetric:main);
                scope.Visible=main!=HudMetric.Damage;
                all.SetPressedNoSignal(!overviewMetric.TeamOnly());
                allies.SetPressedNoSignal(overviewMetric.TeamOnly());
            }
            void Select(HudMetric mode)
            {
                bool changed=mode!=overviewMetric;
                overviewMetric=mode;
                Sync();
                if(!changed)return;
                results=null;
                redraw?.Invoke();
                changeMetric?.Invoke();
            }
            selectMetric=Select;
            Sync();
            picker.ItemSelected+=index=>
            {
                if(Enum.TryParse<HudMetric>(picker.GetItemMetadata((int)index).AsString(),out var mode))Select(mode);
            };
            overlay.Section(scores,"players",ModText.Get("overview.playerRanking"),g=>
            {
                g.AddChild(scope);
                var list=new VBoxContainer();
                g.AddChild(list);
                redraw=Players(list,range,players,entries,
                    range.Count==1 && ReferenceEquals(range[0],ModRuntime.Current)?LivePlayerScores(range[0]):overlay.reports.PlayerScores(entries),Projection);
            },
                viewState:overviewFolds,headerRight:overlay.Settings.GuideLink(()=>overviewMetric switch
                {
                    HudMetric.Contribution=>"contribution",HudMetric.Absorbed=>"blockAbsorbed",
                    HudMetric.EquivalentBlock=>BlockContribution.Total,
                    _=>overviewMetric.ToString().ToLowerInvariant()
                },picker));
        }
    }

    private void DrawUnattributed(VBoxContainer host,List<BattleReport> range,List<PlayerReport> players)
    {
        var rows=range.SelectMany(b=>EnemyHealth.Unattributed(b,players)
            .Select(row=>(Battle:b,row.Source,row.Enemy,row.Amount,row.MissingApplier)));
        foreach(var group in rows.GroupBy(row=>row.Enemy))
        {
            string key=group.Key?"overview.enemyEffectDamage":"overview.unattributedDamage";
            var summary=new HBoxContainer();
            CardDetails.AddMetricBadges(summary,[("damage",GameLabels.Damage,N(group.Sum(row=>row.Amount)))],range,"");
            overlay.Section(host,key,ModText.Get(key),body=>
            {
                foreach(var (battle,source,_,amount,missingApplier) in group)
                {
                    string label=SourceIdentity.Known(source)?EnemyVitalsText.Provider(battle,"",source):"";
                    string title=label.Length==0 || label==source || label==source[(source.IndexOfAny(['.',':'])+1)..]
                        ?BattleLabel(battle):GameLabels.Floor(battle.Floor)+"  "+label;
                    if(missingApplier)title=CardEventGroups.Join(title,ModText.Get("damage.applierUnrecorded"));
                    var row=new ReportDetailRow(body,title,UtilityArt([battle],new("",source)));
                    CardDetails.AddMetricBadges(row.Metrics,[("damage",GameLabels.Damage,N(amount))],[battle],"");
                }
            },defaultOpen:false,headerRight:summary);
        }
    }

    internal void ResetReport()
    {
        overviewMetric=HudMetric.Contribution;
        soloMetric=HudMetric.Damage;
        plotPlayers.Clear();
        overviewFolds.Clear();
        showBattleRewards=!overlay.Route.AggregateRange;
    }

    internal readonly Dictionary<string,bool> overviewFolds=new();

    internal void ExpandOverviewStatistics()
    {
        overviewFolds["playerStatisticsOverview"]=true;
        overviewFolds["players"]=true;
    }

    internal static string ContributionBasis(PlayerScore score)=>score.Assist==0 && score.Received==0?"":
        ModText.Get("overview.contributionFormula",N(score.Dealt),N(score.Assist),N(score.Received));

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

    private HudMetric soloMetric=HudMetric.Damage;

    private VBoxContainer? SoloSources(VBoxContainer parent,bool block)
    {
        VBoxContainer? list=null;
        string key=block?"leadingBlockSources":"leadingDamageSources";
        overlay.Section(parent,key,ModText.Get("overview."+key),body=>list=body,
            headerRight:overlay.Settings.GuideLink(()=>block?"blockAbsorbed":"damage"));
        return list;
    }

    private void DrawSoloMetrics(VBoxContainer host,string owner,List<StatEntry> entries,Action changed)
    {
        overlay.soloBlock.Visible=true;
        ReportColumns.StatisticsHeading(host,overlay);
        var choices=new Dictionary<HudMetric,ReportSelectionRow>();
        void Select(HudMetric mode)
        {
            soloMetric=mode;
            foreach(var (key,row) in choices)
            {
                row.SetSelected(key==mode);
                row.RefreshStyle(key==mode);
            }
            changed();
        }
        foreach(var mode in new[]{HudMetric.Damage,HudMetric.Absorbed,HudMetric.None})
        {
            bool compare=mode==HudMetric.None;
            string title=compare?ModText.Get("overview.compareSources"):OverviewTitle(mode);
            var entry=new ReportSelectionRow(title,false,soloMetric==mode,()=>Select(mode),horizontalPadding:12,flat:true);
            entry.SetSelected(soloMetric==mode);
            entry.Action.Name=compare?"CompareSources":"Solo"+mode;
            if(compare)entry.AddTitle(title,ReportIcons.Line("bars",ReportPalette.Ink));
            else
            {
                entry.AddMetric(title,HudWorkspace.RankingIcon(mode),"","SoloValue"+mode);
                ReportHints.Set(entry.Action,ModText.Get(mode==HudMetric.Damage?"contributions.damageHint":"guide.blocked"),beside:true);
            }
            choices.Add(mode,entry);
            host.AddChild(entry.Root);
        }
        void Refresh(Dictionary<string,PlayerScore> scores,List<StatEntry> current)
        {
            string absorbed=N(Sum(current.Where(e=>e.PlayerId==owner),"blockAbsorbed"));
            choices[HudMetric.Damage].MetricValue!.Text=N(scores.GetValueOrDefault(owner).Dealt);
            choices[HudMetric.Absorbed].MetricValue!.Text=absorbed;
            ReportMetricBadge.SetValue(overlay.blockValue,absorbed,GameLabels.BlockAbsorbed+" "+absorbed);
        }
        Refresh(overlay.reports.PlayerScores(entries),entries);
        overlay.refreshPlayerStatistics=Refresh;
        overlay.FitPlayerHeader();
    }

    private HudMetric overviewMetric=HudMetric.Contribution;
    private static HudMetric MainMetric(HudMetric metric)=>metric switch
    {
        HudMetric.Assist=>HudMetric.Contribution,
        HudMetric.Protection or HudMetric.Absorbed=>HudMetric.EquivalentBlock,
        _=>metric
    };
    private static string OverviewTitle(HudMetric metric)=>metric switch
    {
        HudMetric.Absorbed=>ModText.Get("compare.providedBlock"),
        HudMetric.EquivalentBlock=>MetricName(BlockContribution.Total),
        _=>HudWorkspace.MetricTitle(metric)
    };

    private static Texture2D? OverviewIcon(HudMetric metric)=>metric switch
    {
        HudMetric.EquivalentBlock=>UtilityMetricIcon(BlockContribution.Total,[],""),
        _=>HudWorkspace.RankingIcon(metric)
    };

    private void OpenPlayerMetric(string id,PlayerMetricResults data)
    {
        if(data.Team)
        {
            overlay.Navigation.RememberReport();
            overlay.Navigation.SelectPlayer(id);
            overlay.Navigation.SetPage(Page.TeamSupport);
            overlay.Team.showReceivedSupport=false;
            overlay.Team.supportFocus=null;
            overlay.Team.selectedSupportKind=data.Key;
            return;
        }
        overlay.preferences.ShowSourceCredit=data.Key==BlockContribution.Total;
        overlay.Contribution.OpenMetricRanking(id,data.Key);
    }

    private Action Players(VBoxContainer host,List<BattleReport> range,List<PlayerReport> players,List<StatEntry> entries,
        Dictionary<string,PlayerScore> scores,Func<PlayerMetricResults?> projection)
    {
        var bars=overlay.PlayerBars(players);
        var rows=new Dictionary<string,(PanelContainer Line,Button? Award,Label Value,VBoxContainer Bar)>();
        foreach(var player in players)
        {
            string id=player.Id;
            string name=bars.Name(player);
            var entry=new ReportSelectionRow(name,false,overlay.selectedPlayer==id,()=>overlay.Navigation.SelectPlayer(id),
                horizontalPadding:10,flat:true);
            entry.Action.Name="StatisticsPlayer_"+id;
            host.AddChild(entry.Root);
            var award=overlay.Accolades.PlayerBadge(id,32,'O');
            var info=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
            entry.Content.AddChild(PlayerDamageBar.Marker(overlay.ReportPlayerColor(id)));
            entry.AddTitle(name,overlay.CharacterPortrait(player.CharacterId),iconSize:new(40,40),belowTitle:info);
            if(award!=null)entry.Content.AddChild(award);
            var value=ReportMetricBadge.Add(info,"PlayerValue",OverviewIcon(overviewMetric),"",22,open:()=>
            {
                if(projection() is {} data){OpenPlayerMetric(id,data);return;}
                bool block=overviewMetric==HudMetric.Absorbed;
                overlay.preferences.ShowSourceCredit=block || overviewMetric==HudMetric.Contribution;
                overlay.Contribution.OpenContributionRanking(id,block?Page.Block:Page.Damage);
                if(block)overlay.Contribution.SortByAbsorbedBlock();
                else overlay.Contribution.ResetDamageSort();
            });
            value.ThemeTypeVariation=ReportMetricBadge.PrimaryValue;
            value.AddThemeColorOverride("font_color",ReportPalette.Accent);
            var bar=SegmentedBar.Create(1,[]);
            host.AddChild(bar);
            rows.Add(id,(entry.Root,award,value,bar));
        }

        VBoxContainer? commands=null;
        void Draw()
        {
            var data=projection();
            bool outgoing=overviewMetric==HudMetric.Contribution;
            var shares=data!=null?[]:range.SelectMany(b=>BattleAssists.ByTeammate(b,forDamageBar:!outgoing))
                .GroupBy(pair=>pair.Key).ToDictionary(g=>g.Key,g=>g.Sum(p=>p.Value));
            var blocks=entries.Where(e=>e.Metric=="blockAbsorbed").GroupBy(e=>e.PlayerId)
                .ToDictionary(g=>g.Key,g=>g.Sum(e=>e.Amount));
            decimal Amount(string id)=>data!=null?data.Amount(id)??0:overviewMetric switch
            {
                HudMetric.Absorbed=>blocks.GetValueOrDefault(id),
                HudMetric.Contribution=>scores.GetValueOrDefault(id).Contribution,
                _=>scores.GetValueOrDefault(id).Dealt
            };
            decimal peak=Math.Max(1,players.Select(p=>Amount(p.Id)).DefaultIfEmpty().Max());
            int slot=0;
            foreach(var player in players.OrderByDescending(p=>data==null?Amount(p.Id):data.Amount(p.Id)))
            {
                string id=player.Id;
                var row=rows[id];
                var score=scores.GetValueOrDefault(id);
                var amount=Amount(id);
                if(row.Award!=null)row.Award.Visible=overviewMetric is HudMetric.Contribution or HudMetric.Damage;
                row.Value.Name=overviewMetric switch
                {
                    HudMetric.Absorbed=>"OverviewBlockRanking",HudMetric.Contribution=>"PersonalDamageContribution",
                    HudMetric.Damage=>"ActualDamageMetric",_=>"Overview"+overviewMetric+"Ranking"
                };
                var metricIcon=OverviewIcon(overviewMetric);
                ReportMetricBadge.SetIcon(row.Value,metricIcon);
                string text=data!=null && data.Amount(id)==null?ModText.Get("follow.unknown"):N(amount);
                ReportMetricBadge.SetValue(row.Value,text,OverviewTitle(overviewMetric)+"  "+text,
                    outgoing?ContributionBasis(score):"");
                List<SegmentedBar.Segment> segments=data?.Team==true && data.Amount(id)!=null
                    ?data.Rows[id].GroupBy(p=>p.Source.Owner).Select(g=>new SegmentedBar.Segment(overlay.ReportPlayerColor(g.Key),
                        g.Sum(p=>p.Amount),Hint:RoomPage.RoomPlayerName(players,g.Key))).ToList()
                    :data!=null || overviewMetric==HudMetric.Absorbed
                    ?[new(ReportPalette.BlockFill,Math.Max(0,amount),Icon:metricIcon,Hint:OverviewTitle(overviewMetric))]
                    :bars.Segments(id,outgoing,amount,BattleAssists.ForPlayer(shares,id,outgoing),score);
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
            // Only real players compete for position and determine the bar scale.
            var amounts=players.Select(p=>(Player:p,Value:Amount(CommandSource.Account(p.Id)))).Where(x=>x.Value>0).ToList();
            if(commands!=null)
            {
                host.RemoveChild(commands);
                commands.QueueFree();
                commands=null;
            }
            if(amounts.Count==0)return;
            commands=new VBoxContainer {Name="CommandTotals"};
            host.AddChild(commands);
            var summary=new HBoxContainer();
            var icon=OverviewIcon(overviewMetric);
            var metric=overviewMetric;
            ReportMetricBadge.Add(summary,"CommandTotal",icon,N(amounts.Sum(x=>x.Value)),20,OverviewTitle(metric));
            var title=overlay.Section(commands,"commandRanking",ModText.Get("origin.console"),body=>
            {
                foreach(var (person,amount) in amounts)
                {
                    var entry=new ReportDetailRow(body,MemberName(players,person),overlay.CharacterPortrait(person.CharacterId),
                        ()=>overlay.Contribution.OpenCommand(person.Id));
                    entry.Target.SetMeta("player_id",person.Id);
                    ReportMetricBadge.Add(entry.Metrics,"CommandValue",icon,N(amount),20,OverviewTitle(metric));
                }
            },defaultOpen:false,viewState:overviewFolds,headerIcon:ReportIcons.Metric("command"),headerRight:summary,
                headerTint:ReportPalette.Paper.Lerp(ReportPalette.TriggerSource(CommandSource.Id),.15f),local:true);
            title.Name="CommandRanking";
        }
        Draw();
        overlay.refreshPlayerStatistics=(current,latest)=>{scores=current;entries=latest;Draw();};
        return Draw;
    }

    private void DrawLeadingSources(VBoxContainer? host,VBoxContainer? chart,List<BattleReport> battles,string owner,List<StatEntry> entries,
        List<(string Id,decimal Amount)>? sources=null,bool block=false)
    {
        string key=block?"blockAbsorbed":"damage";
        var destination=block?Page.Block:Page.Damage;
        sources??=LeadingSources.Read(entries,owner,key);
        if(sources.Count==0)
        {
            if(host!=null)Text(host,ModText.Get(block?"team.noRecords":"common.noDamageRecorded"),true);
            return;
        }
        var leaders=sources.Take(LeadingSources.Limit).ToList();
        decimal totalOutput=sources.Sum(e=>e.Amount);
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
            if(id=="remainingSources"){overlay.Contribution.OpenContributionRanking(owner,destination);return;}
            if(!targets.TryGetValue(id,out var target))return;
            if(target.Relic!=null)overlay.Relic.OpenRelicDetails(owner,target.Relic);
            else overlay.Contribution.OpenContributionSource(target.Source,destination);
        }
        ChartCanvas? canvas=null;
        if(chart!=null)
        {
            var plays=battles.SelectMany(b=>b.Plays).Where(p=>p.PlayerId==owner).ToLookup(p=>p.CardId);
            var totals=entries.Where(e=>e.PlayerId==owner).GroupBy(e=>e.Source)
                .ToDictionary(g=>g.Key,g=>g.GroupBy(e=>e.Metric).ToDictionary(m=>m.Key,m=>m.Sum(e=>e.Amount)));
            decimal Amount((string Id,decimal Amount) source,string metric)=>metric switch
            {
                "damage"=>source.Amount,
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
                id=>targets.TryGetValue(id,out var item)?item.Color:ReportPalette.Muted,fitColumn:true);
            comparison.SizeFlagsVertical=Control.SizeFlags.ShrinkBegin;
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
            ReportHints.Set(row,ModText.Get(target.Relic!=null?"common.viewRelicDetails":block?"compare.effective":"deck.viewDamageBreakdown"));
            ReportNavigation.StyleRankingRow(row);
            row.Alignment=HorizontalAlignment.Left;
            var line=new HBoxContainer();
            row.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            line.AddChild(row);
            string amount=N(source.Amount)+"  ("+N(100*source.Amount/totalOutput)+"%)";
            var color=target.Color;
            bool compact=SplitOverview && overlay.ReportWidth<1050;
            var badge=ReportMetricBadge.Add(line,block?"LeadingSourceBlock":"LeadingSourceDamage",UtilityMetricIcon(key,battles,owner),
                compact?N(source.Amount):amount,22,compact?MetricName(key)+" "+amount:MetricName(key));
            badge.AddThemeColorOverride("font_color",color);
            host.AddChild(line);
            host.AddChild(SegmentedBar.Create(sources[0].Amount,[new(color,source.Amount,
                Hint:compact?CardEventGroups.Join(row.Text,MetricName(key)+" "+amount):null)]));
        }
    }
}
