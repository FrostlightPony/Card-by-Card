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

internal sealed class ActComparisonPage(CombatReportOverlay overlay)
{
    private readonly ReportPlayerSelector plotPlayers=new();
    private int? sortAct;
    internal void ResetReport()
    {
        comparisonCards=null;
        plotPlayers.Clear();
        sortAct=null;
        compareCardActs=showCardActChart=false;
    }

    internal bool compareCardActs,showCardActChart;
    internal List<DeckCardRow>? comparisonCards;

    internal void OpenActs(bool cards)
    {
        if(overlay.page==Page.Settings)overlay.page=overlay.Settings.beforeSettings;
        if(overlay.page==Page.Acts){overlay.refreshRequested=true;return;}
        var chosen=overlay.page==Page.Deck?overlay.deck?.SelectedComparison:comparisonCards;
        if(overlay.page==Page.History)overlay.History.ReturnFromHistory(Page.Acts);
        else
        {
            overlay.Navigation.RememberReport();
            overlay.page=Page.Acts;
        }
        compareCardActs=cards;
        comparisonCards=cards?chosen:null;
        overlay.resetScroll=overlay.refreshRequested=true;
    }

    internal List<ContributionPage.ContributionSource> ComparisonSources(List<BattleReport> battles,string owner,List<ContributionPage.ContributionSource>? sources=null,
        List<DeckCardRow>? picked=null)
    {
        if((picked??comparisonCards) is {} selection)
        {
            var selected=selection.Select(ContributionPage.DamageDefinition).ToHashSet();
            return overlay.reports.Contributions(battles,owner,visibleDeckOnly:true)
                .Where(card=>selected.Contains(ContributionPage.DamageDefinition(card.Row))).Select(card=>ContributionPage.CardSource(owner,card)).ToList();
        }
        sources??=overlay.reports.Contributions(battles,owner,splitGeneratedBySource:true).Select(card=>ContributionPage.CardSource(owner,card)).ToList();
        return sources.Where(row=>row.Card!=null && (row.Card.Row.Plays>0 || row.Dealt>0 ||
            row.Provided>0 || row.Totals.Any(m=>m.Value!=0))).ToList();
    }

    // This page reads the entire route without changing the room or filters to return to.
    internal void DrawActComparisonPage(List<BattleReport> battles)
    {
        var players=battles.SelectMany(b=>b.Players).GroupBy(p=>p.Id).Select(g=>g.Last()).ToList();
        if(players.Count>0 && players.All(p=>p.Id!=overlay.selectedPlayer))overlay.selectedPlayer=overlay.DefaultReportPlayer(players);
        overlay.viewingRoom=false;
        overlay.Route.encounterFilterRow.Visible=overlay.Route.routeStrip.Visible=overlay.headerTotals.Visible=false;
        overlay.RefreshRateSwitch(false);
        overlay.RoundHistory.UpdateRoundHistory(null);
        overlay.Overview.vitalsLine.Visible=overlay.floorValue.GetParent<Control>().Visible=false;
        overlay.Navigation.UpdatePageNavigation();
        overlay.UpdatePlayerHeader(compareCardActs?players:[]);
        overlay.Navigation.UpdateContext(battles,compareCardActs?players:[]);
        overlay.contextLabel.Text=ModText.Get("navigation.run")+ModText.Get(battles.Count==1?"common.battleCount.one":"common.battleCount.other",battles.Count);
        overlay.contextLabel.CustomMinimumSize=new(Math.Min(overlay.ReportWidth*.45f,overlay.contextLabel.GetThemeFont("font").GetStringSize(overlay.contextLabel.Text,fontSize:overlay.contextLabel.GetThemeFontSize("font_size")).X+6),0);
        overlay.Navigation.UpdateEncounterHeader(null);
        overlay.Sharing.exportRoster=players;
        overlay.Navigation.reportBack.Visible=overlay.Navigation.reportTrail.Count>0;
        overlay.Navigation.reportBack.AccessibilityName=ModText.Get("navigation.previous");
        ReportHints.Set(overlay.Navigation.reportBack,overlay.Navigation.reportBack.AccessibilityName);
        overlay.scroll.Visible=true;
        overlay.scroll.VerticalScrollMode=ScrollContainer.ScrollMode.Auto;
        overlay.deck!.Root.Visible=false;
        var menu=RoomPage.RoomMenu(overlay.content,"ActComparisonMenu");
        RoomPage.RoomMenuButton(menu,"ComparePlayerActs",ModText.Get("compare.players"),!compareCardActs,()=>Select(false));
        RoomPage.RoomMenuButton(menu,"CompareCardActs",ModText.Get("compare.cards"),compareCardActs,()=>Select(true));
        if(compareCardActs && comparisonCards!=null)
            RoomPage.RoomMenuButton(menu,"CompareAllCards",ModText.Get("compare.all"),false,()=>{comparisonCards=null;Select(true);});
        int count=overlay.Route.stops.Select(s=>s.Node.Act).Where(a=>a>0).Distinct().Count();
        if(count==0 || players.Count==0){Text(overlay.content,ModText.Get("compare.empty"),true);return;}
        if(count==1)Text(overlay.content,ModText.Get("compare.single"),true);
        if(!compareCardActs)DrawPlayerActs(overlay.content,battles,players);
        else if(overlay.selectedPlayer is {} owner)
        {
            var cards=ComparisonSources(battles,owner);
            if(cards.Count>0)DrawCardActs(overlay.content,battles,owner,cards);
            else Text(overlay.content,ModText.Get("utility.noPlaysOrUtilityEffectsRecorded"),true);
        }
        void Select(bool cards){compareCardActs=cards;overlay.resetScroll=overlay.refreshRequested=true;}
    }

    private void DrawPlayerActs(VBoxContainer host,List<BattleReport> battles,List<PlayerReport> players)
    {
        var acts=ActComparison.Read(overlay.History.viewedRoute??ModRuntime.Route,battles);
        var values=acts.ToDictionary(a=>a.Number,a=>a.Members(overlay.reports));
        var members=players.Select(p=>new ComparisonSeries(p.Id,MemberName(players,p),overlay.CharacterPortrait(p.CharacterId))).ToList();
        var metrics=new List<ReportChart.Choice>();
        bool multiplayer=players.Count>1;
        string? section=null;
        foreach(var (heading,metric) in HudWorkspace.Choices(false,multiplayer))
        {
            section=heading??section;
            if(metric==HudMetric.Block)
            {
                // The HUD can show a pair. Each chart series needs one direction and unit.
                metrics.Add(new(nameof(HudMetric.Absorbed),HudWorkspace.MetricTitle(HudMetric.Absorbed),
                    HudWorkspace.RankingIcon(HudMetric.Absorbed),Section:section,Hint:ModText.Get("compare.absorbedHint")));
                metrics.Add(new(nameof(HudMetric.Block),ModText.Get("hud.metric.Block"),UtilityMetricIcon("blockGained",battles,""),
                    Section:section,Hint:ModText.Get("compare.gainedHint")));
                metrics.Add(new("effective",ModText.Get("compare.providedBlock"),HudWorkspace.RankingIcon(HudMetric.Absorbed),
                    Section:section,Hint:ModText.Get("compare.effectiveHint")));
                continue;
            }
            var (key,hint)=metric switch
            {
                HudMetric.Assist=>("out/bonusDamage",ModText.Get("compare.bonusDamageHint")),
                HudMetric.Protection=>("out/protection",ModText.Get("compare.protectionHint",GameLabels.Weak,GameLabels.Strength)),
                _=>(metric.ToString(),HudWorkspace.RankingHint(metric))
            };
            var icon=HudWorkspace.RankingIcon(metric);
            metrics.Add(new(key,HudWorkspace.MetricTitle(metric),icon,Section:section,Hint:hint));
            if(metric==HudMetric.Damage)
            {
                if(multiplayer)metrics.Add(new("share",ModText.Get("compare.share"),icon,Section:section));
                metrics.Add(new("mean",ModText.Get("compare.mean"),icon,Section:section));
            }
        }
        DrawActs(host,"PlayerActs",metrics,acts,members,(act,i,metric)=>
        {
            if(!values[act.Number].TryGetValue(members[i].Key,out var value))return (null,"","");
            string detail=ModText.Get(value.Fights==1?"common.battleCount.one":"common.battleCount.other",value.Fights);
            if(metric==nameof(HudMetric.Contribution) && value.Score is {} score)
                detail+="\n"+ModText.Get("overview.contributionFormula",N(score.Dealt),N(score.Assist),N(score.Received));
            if(metric=="out/protection" && value.Defense!=null)detail+="\n"+HudRankings.ProtectionDetails(value.Defense);
            return (value.Value(metric),"",detail);
        },players:players);
    }

    private void DrawCardActs(VBoxContainer host,List<BattleReport> battles,string owner,List<ContributionPage.ContributionSource> cards)
    {
        var acts=ActComparison.Read(overlay.History.viewedRoute??ModRuntime.Route,battles);
        var sources=cards.Select(c=>c.Card!).ToList();
        var faces=sources.Select(c=>c.Row).ToList();
        var values=acts.ToDictionary(a=>a.Number,a=>a.Cards(overlay.reports,owner,sources,comparisonCards!=null));
        // The deck is the explicit multi-select surface. A full run can have hundreds of different sources.
        bool smallSelection=comparisonCards!=null && faces.Count is >=2 and <=5;
        bool table=!smallSelection || !showCardActChart;
        var members=cards.Select((c,i)=>
        {
            var face=faces[i];
            string title=overlay.Contribution.ContributionName(battles,c,withBadges:table);
            string source=face.GenerationSource.Length>0?"  ← "+Display(battles,owner,face.GenerationSource):
                face.Origin=="generated"?"  ("+GameLabels.CardsGenerated+")":"";
            return new ComparisonSeries(N(i),title+source,RecordedCardArt(face,face.CardId),title);
        }).ToList();
        var metrics=new List<ReportChart.Choice> {
            new("perDamage",ModText.Get("compare.damage"),HudWorkspace.RankingIcon(HudMetric.CardDamage)),
            new("perBlock",ModText.Get("compare.block"),HudWorkspace.RankingIcon(HudMetric.CardAbsorbed))
        };
        foreach(var (_,metric) in HudWorkspace.Choices(true,false))
        {
            string key=metric switch
            {
                HudMetric.CardDamage=>"cardTotal",HudMetric.CardAbsorbed=>"totalBlock",_=>metric.ToString()
            };
            metrics.Add(new(key,HudWorkspace.MetricTitle(metric),HudWorkspace.RankingIcon(metric)));
        }
        metrics.Add(new("plays",ModText.Get("sort.plays"),UtilityMetricIcon("plays",battles,owner)));
        var menu=RoomPage.RoomMenu(host,"CardActsDisplay");
        if(smallSelection)
            RoomPage.RoomMenuButton(menu,"CardActsBars",ModText.Get("compare.bars"),showCardActChart,()=>
            {
                showCardActChart=!showCardActChart;
                overlay.resetScroll=overlay.refreshRequested=true;
            });
        if(table)
        {
            DrawCardActTable(host,menu,acts,values,faces,members,metrics,owner);
            return;
        }
        DrawActs(host,"CardActs",metrics,acts,members,(act,i,metric)=>
        {
            if(values[act.Number][i] is not {} card)return (null,"","");
            return (card.Value(metric),metric=="plays"?"":"×"+N(card.Plays),ModText.Get("compare.usage",card.Plays));
        },faces);
    }

    private void DrawCardActTable(VBoxContainer host,HFlowContainer menu,List<ActComparison> acts,
        Dictionary<int,ActComparison.Card?[]> values,List<DeckCardRow> faces,List<ComparisonSeries> members,
        List<ReportChart.Choice> metrics,string owner)
    {
        if(acts.Count==0)return;
        var state=overlay.Contribution.TrendState("CardActs",ChartKind.Bars);
        var selected=metrics.Find(m=>m.Key==state.Metric)??metrics[0];
        var picker=ReportSortPicker.Create("CardActMetric");
        picker.FitToLongestItem=true;
        picker.ExpandIcon=true;
        picker.AddThemeConstantOverride("icon_max_width",24);
        foreach(var m in metrics)ReportSortPicker.AddChoice(picker,m.Key,m.Name,m.Icon,24);
        picker.Select(metrics.IndexOf(selected));
        picker.ItemSelected+=i=>
        {
            state.Metric=metrics[(int)i].Key;
            state.Changed?.Invoke();
            overlay.resetScroll=overlay.refreshRequested=true;
        };
        menu.AddChild(picker);
        var scrollTable=new ScrollContainer {Name="CardActs",HorizontalScrollMode=ScrollContainer.ScrollMode.Auto,
            VerticalScrollMode=ScrollContainer.ScrollMode.Disabled,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        host.AddChild(scrollTable);
        var table=new GridContainer {Columns=acts.Count+1,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        table.AddThemeConstantOverride("h_separation",12);
        table.AddThemeConstantOverride("v_separation",5);
        scrollTable.AddChild(table);
        var title=HudRankings.HudText(ModText.Get("compare.cards"),20,true);
        title.CustomMinimumSize=new(176,0);
        title.SizeFlagsStretchRatio=1.8f;
        table.AddChild(title);
        bool Missing(ActComparison act)=>!act.Complete || act.Battles.Count>0 &&
            !act.Battles.Any(b=>b.Players.Exists(p=>p.Id==owner));
        int sortColumn=acts.FindIndex(a=>a.Number==sortAct);
        if(sortColumn<0)sortColumn=acts.Count-1;
        foreach(var act in acts)
        {
            bool active=act.Number==acts[sortColumn].Number;
            var header=RoomPage.RoomMenuButton(table,"SortAct_"+act.Number,ActLabel(act)+(active?"  ↓":""),active,()=>
            {
                sortAct=act.Number;
                overlay.resetScroll=overlay.refreshRequested=true;
            });
            header.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            header.AddThemeFontSizeOverride("font_size",18);
        }

        var rows=Enumerable.Range(0,faces.Count).Select(i=>
            (Index:i,Values:acts.Select(a=>values[a.Number][i]?.Value(selected.Key)).ToArray()))
            .OrderByDescending(row=>row.Values[sortColumn]).ThenBy(row=>row.Index).ToList();
        decimal max=rows.SelectMany(row=>row.Values).OfType<decimal>().DefaultIfEmpty().Max();
        var battles=acts.SelectMany(a=>a.Battles).ToList();
        var idle=new StyleBoxEmpty();
        var hover=Plate(ReportPalette.Hover,Colors.Transparent,5);
        float valueWidth=Math.Max(66,title.GetThemeFont("font").GetStringSize(N(max)+"  ×1",fontSize:18).X);
        foreach(var row in rows)
        {
            var member=members[row.Index];
            var name=new HBoxContainer();
            name.AddThemeConstantOverride("separation",9);
            if(member.Icon!=null)name.AddChild(RoomPage.RoomImage("CardArt",member.Icon,new(44,34)));
            if(CardDetails.FaceBadges(faces[row.Index],battles,owner) is {} badges)name.AddChild(badges);
            var caption=Text(name,member.Caption);
            if(member.Name!=member.Caption)ReportHints.Set(caption,member.Name);
            caption.AddThemeFontSizeOverride("font_size",19);
            table.AddChild(name);
            var cells=new List<Button>();
            void Highlight(bool on)
            {
                caption.AddThemeColorOverride("font_color",on?ReportPalette.Accent:ReportPalette.Ink);
                foreach(var button in cells)button.AddThemeStyleboxOverride("normal",on?hover:idle);
            }
            for(int col=0;col<acts.Count;col++)
            {
                var act=acts[col];
                var card=values[act.Number][row.Index];
                if(card==null || row.Values[col] is not decimal value)
                {
                    var empty=ReportNote(Missing(act)?ModText.Get("compare.missing"):
                        card==null?"—":ModText.Get("compare.notPlayed"));
                    empty.HorizontalAlignment=HorizontalAlignment.Center;
                    empty.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
                    if(!Missing(act))ReportHints.Set(empty,ModText.Get(card==null?"compare.absent":"compare.unplayed"));
                    table.AddChild(empty);
                    continue;
                }
                string hint="";
                if(selected.Key is "perDamage" or "perBlock")
                {
                    decimal total=selected.Key=="perDamage"?card.Damage:card.Block;
                    string relation=decimal.Round(value,2)==value?" = ":" ≈ ";
                    hint=N(total)+" ÷ "+card.Plays+relation+N(value);
                }
                else if(selected.Key!="plays" && card.Plays!=1)hint=ModText.Get("compare.usage",card.Plays);
                var cell=ActionButton("",()=>OpenActCard(act.Number,faces[row.Index]));
                cell.Name="ActCard_"+act.Number+"_"+row.Index;
                cell.AccessibilityName=member.Name+"  "+ActLabel(act)+"\n"+selected.Name+"  "+N(value);
                cell.MouseDefaultCursorShape=Control.CursorShape.PointingHand;
                cell.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
                cell.AddThemeStyleboxOverride("normal",idle);
                cell.AddThemeStyleboxOverride("hover",hover);
                cells.Add(cell);
                cell.MouseEntered+=()=>Highlight(true);
                cell.MouseExited+=()=>Highlight(false);
                table.AddChild(cell);
                var line=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
                cell.AddChild(line);
                line.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                line.OffsetLeft=8;
                line.OffsetRight=-8;
                line.AddThemeConstantOverride("separation",10);
                var track=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
                    SizeFlagsVertical=Control.SizeFlags.ShrinkCenter,MouseFilter=Control.MouseFilterEnum.Ignore,
                    CustomMinimumSize=new(55,0)};
                line.AddChild(track);
                ReportMeter.Add(track,"ActValue",value,max,ReportPalette.Accent);
                string suffix=selected.Key!="plays" && card.Plays==1?"  ×1":"";
                var number=HudRankings.HudText(N(value)+suffix,18);
                number.MouseFilter=Control.MouseFilterEnum.Ignore;
                number.CustomMinimumSize=new(valueWidth,0);
                number.HorizontalAlignment=HorizontalAlignment.Right;
                line.AddChild(number);
                cell.CustomMinimumSize=line.GetCombinedMinimumSize()+new Vector2(16,12);
                ReportHints.Set(cell,hint);
            }
        }
    }

    private void OpenActCard(int act,DeckCardRow face)
    {
        overlay.Navigation.RememberReport();
        overlay.Route.selectedEncounterGroup=null;
        overlay.page=Page.Contributions;
        overlay.Navigation.pendingActCard=(face,comparisonCards!=null);
        overlay.Route.SelectRouteAct(act);
    }

    private static string ActLabel(ActComparison act)
    {
        string count=act.Complete?ModText.Get(act.Battles.Count==1?"common.battleCount.one":"common.battleCount.other",act.Battles.Count):
            ModText.Get("compare.missing");
        return ModText.Get("route.actName",act.Number)+"  "+count;
    }

    private sealed record ComparisonSeries(string Key,string Name,Texture2D? Icon,string Caption="");

    private void DrawActs(VBoxContainer host,string key,List<ReportChart.Choice> metrics,List<ActComparison> acts,
        List<ComparisonSeries> members,Func<ActComparison,int,string,(decimal? Value,string Caption,string Detail)> read,
        List<DeckCardRow>? faces=null,List<PlayerReport>? players=null)
    {
        if(members.Count==0 || acts.Count==0)return;
        var lookup=members.Select((s,i)=>(s.Key,s.Icon,Index:i)).ToDictionary(s=>s.Key);
        var labels=acts.ToDictionary(a=>a.Number,ActLabel);
        ChartData Query(string metric,string axis)
        {
            var points=new List<ChartPoint>();
            foreach(var act in acts)
            for(int i=0;i<members.Count;i++)
            {
                var member=members[i];
                if(players!=null && !plotPlayers.Includes(member.Key))continue;
                var (value,caption,detail)=read(act,i,metric);
                points.Add(new ChartPoint(member.Key,member.Name,value,detail,Group:labels[act.Number],Caption:caption));
            }
            return new(points,ValueSuffix:metric=="share"?"%":"",ShowBarIcons:faces==null);
        }
        var state=overlay.Contribution.TrendState(key,ChartKind.Bars);
        if(key=="PlayerActs" && state.Metric=="out/equivalentBlock")state.Metric="out/protection";
        var chart=ReportChart.Create(metrics,[new("acts",ModText.Get("compare.acts"),Categorical:true)],
            Query,v=>v.ToString("0.##"),state,allowBoxplot:false,
            categoryColor:id=>faces==null?overlay.ReportPlayerColor(id):ReportPalette.Series(lookup[id].Index),
            categoryIcon:id=>lookup[id].Icon,inlineLegend:players!=null,
            partSelector:players is {Count:>1}?refresh=>plotPlayers.Draw(overlay,players,refresh):null);
        if(players!=null)
            ReportChart.AddMetricTabs(chart,(nameof(HudMetric.Damage),ModText.Get("rates.total")),("mean",ModText.Get("compare.perFight")));
        chart.Name=key;
        chart.SizeFlagsVertical=Control.SizeFlags.ExpandFill;
        chart.Canvas.PointSelected+=point=>
        {
            int act=labels.First(pair=>pair.Value==point.Group).Key;
            if(faces!=null)
            {
                if(int.TryParse(point.Key,out int index) && index>=0 && index<faces.Count)
                    OpenActCard(act,faces[index]);
                return;
            }
            overlay.Navigation.RememberReport();
            overlay.Route.selectedEncounterGroup=null;
            overlay.Navigation.SelectPlayer(point.Key);
            overlay.page=Page.Overview;
            overlay.Navigation.openPlayerStatistics=true;

            overlay.Route.SelectRouteAct(act);
        };
        host.AddChild(chart);
    }
}
