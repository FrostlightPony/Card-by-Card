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
    private static HBoxContainer OutcomeValues(IEnumerable<string> values,bool heading,int width=104)
    {
        var line=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
        line.AddThemeConstantOverride("separation",6);
        foreach(var text in values)
        {
            var item=HudRankings.HudText(text,heading?16:18);
            item.HorizontalAlignment=HorizontalAlignment.Right;
            item.CustomMinimumSize=new(width,0);
            item.AddThemeColorOverride("font_color",heading || text is "—" or "0"?ReportPalette.Muted:ReportPalette.Ink);
            line.AddChild(item);
        }
        return line;
    }

    private static HBoxContainer OutcomeRow(VBoxContainer body,string title,Control right)
    {
        var row=new HBoxContainer {CustomMinimumSize=new(0,28)};
        body.AddChild(row);
        var caption=ReportNote(title);
        caption.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        caption.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
        row.AddChild(caption);
        row.AddChild(right);
        return row;
    }

    private static string PlayCountKey(decimal count)=>count==1?"follow.oneUse":"follow.uses";

    private static (string,string,string) PlayCount(decimal count,bool complete)=>
        ("plays",ModText.Get("hud.plays"),!complete && count==0?ModText.Get("follow.unknown"):ModText.Get(PlayCountKey(count),N(count)));

    private static IEnumerable<(string,string,string)> SettledMetrics(FollowUpResult result,List<BattleReport> battles)
    {
        foreach(var metric in result.Amounts.Keys.Where(UpgradeExtra))
            yield return (metric,MetricName(FollowIcon(metric)),UtilityAmount(FollowIcon(metric),result.Amounts[metric]));
        foreach(var metric in EffectMetrics.DirectKeys(result.Amounts.Keys))
        {
            var name=metric=="damage"?ModText.Get("chart.directDamage"):
                EffectMetrics.IsResource(metric)?ResourceMetricName(metric,battles):MetricName(metric);
            yield return (metric,name,UtilityAmount(metric,result.Amounts[metric]));
        }
    }

    private static void DrawSettledResults(VBoxContainer body,FollowUpResult stats,List<BattleReport> battles,string owner,
        bool includePlays=false,bool complete=true,string skip="")
    {
        if(stats.EstimatedHits>0)
        {
            var gain=new ReportDetailRow(body,ModText.Get("follow.estimate",stats.EstimatedHits,stats.Hits),null);
            CardDetails.AddMetricBadges(gain.Metrics,[("cardDamageIncrease",ModText.Get("follow.gain"),"+"+N(stats.EstimatedDamage))],
                battles,owner,explanation:ModText.Get("follow.estimateHint"));
        }
        var metrics=SettledMetrics(stats,battles).Where(x=>x.Item1!=skip).ToList();
        if(includePlays)metrics.Insert(0,PlayCount(stats.Plays,complete));
        if(metrics.Count==0)return;
        DrawSettledMetrics(body,metrics,battles,owner);
    }

    private static void DrawSettledMetrics(VBoxContainer body,List<(string,string,string)> metrics,List<BattleReport> battles,string owner)
    {
        var line=OverviewPage.RewardShelf(body,"SettledResults");
        line.AddThemeConstantOverride("h_separation",18);
        foreach(var metric in metrics)
        {
            var cell=new VBoxContainer();
            line.AddChild(cell);
            string label=metric.Item1 switch
            {
                "summon"=>GameLabels.SummonAmount,
                "petHeal"=>ModText.Get("restDeck.petHeal"),
                _=>metric.Item2
            };
            cell.AddChild(ReportNote(label));
            var value=new HBoxContainer();
            cell.AddChild(value);
            CardDetails.AddMetricBadges(value,[(FollowIcon(metric.Item1),metric.Item2,metric.Item3)],battles,owner,
                explanation:UpgradeExtra(metric.Item1)?UpgradeHint(metric.Item1):ModText.Get("follow.resultHint"));
        }
    }

    private void DrawSettledPlays(VBoxContainer body,string key,List<FollowUpPlay> items,string owner,
        Dictionary<FollowUpPlay,FollowUpResult> indexed)
    {
        var fights=items.GroupBy(x=>x.Battle).ToList();
        var fields=items.SelectMany(x=>SettledMetrics(indexed[x],[x.Battle])).DistinctBy(x=>x.Item1).ToList();
        // Keep comparable columns in the same place across floors and rounds.
        // Wide sets of heterogeneous effects fall back to wrapping badges.
        var titles=new List<string>{ModText.Get("follow.playCount")};
        titles.AddRange(fields.Select(field=>field.Item1 switch
        {
            "damage"=>GameLabels.Damage,"summon"=>GameLabels.SummonAmount,
            "petHeal"=>ModText.Get("restDeck.petHeal"),_=>field.Item2
        }));
        var font=body.GetThemeFont("font");
        int width=Math.Max(62,(int)Math.Ceiling(titles.Max(t=>font.GetStringSize(t,fontSize:16).X))+6);
        bool table=fights.Count>1 && (width+6)*titles.Count+150<=
            (overlay.ReportWidth>=850?(overlay.ReportWidth-180)/2:overlay.ReportWidth-160);
        if(table)OutcomeRow(body,ModText.Get("follow.battle"),OutcomeValues(titles,true,width));
        Control Columns(IEnumerable<FollowUpPlay> rows)
        {
            var stats=FollowUpResult.Combine(rows.Select(x=>indexed[x]));
            var values=new List<string>{N(stats.Plays)};
            values.AddRange(fields.Select(f=>stats.Amounts.TryGetValue(f.Item1,out var value)
                ?UtilityAmount(FollowIcon(f.Item1),value):"—"));
            return OutcomeValues(values,false,width);
        }
        foreach(var fight in fights)
        {
            var battle=fight.Key;
            var rounds=fight.GroupBy(x=>x.Play.Round).ToList();
            string label=GameLabels.Floor(battle.Floor);
            if(rounds.Count==1 && rounds[0].Key is int round)label+="  "+GameLabels.Turn(round);
            List<(string,string,string)> Badges(IEnumerable<FollowUpPlay> rows)
            {
                var stats=FollowUpResult.Combine(rows.Select(x=>indexed[x]));
                return [PlayCount(stats.Plays,true),..SettledMetrics(stats,[battle]).Select(m=>(FollowIcon(m.Item1),m.Item2,m.Item3))];
            }
            void DrawRounds(VBoxContainer group)
            {
                foreach(var turn in rounds)
                {
                    string caption=turn.Key is int n?GameLabels.Turn(n):ModText.Get("follow.unknown");
                    if(table)OutcomeRow(group,caption,Columns(turn));
                    else DrawSettlementRow(group,caption,Badges(turn),battle,owner);
                }
            }
            if(fights.Count==1)
            {
                Text(body,label,true);
                if(rounds.Count>1)DrawRounds(body);
            }
            else if(rounds.Count==1)
            {
                if(table)ReportHints.Set(OutcomeRow(body,label,Columns(fight)),BattleLabel(battle));
                else DrawSettlementRow(body,label,Badges(fight),battle,owner);
            }
            else
            {
                var fold=overlay.Section(body,key+":battle:"+battle.Id,label,DrawRounds,false,sourceFolds,
                    table?Columns(fight):overlay.CardDetails.CardDetailSummary(0,Badges(fight),[battle],owner,wrap:true));
                fold.AddThemeFontSizeOverride("font_size",18);
                ReportHints.Set(fold,BattleLabel(battle));
            }
        }
    }

    private static void DrawSettlementRow(VBoxContainer body,string label,List<(string,string,string)> badges,
        BattleReport battle,string owner)
    {
        var row=new HBoxContainer();
        body.AddChild(row);
        row.AddChild(ReportNote(label));
        var metrics=new HFlowContainer {Alignment=FlowContainer.AlignmentMode.End,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        metrics.AddThemeConstantOverride("h_separation",10);
        row.AddChild(metrics);
        CardDetails.AddMetricBadges(metrics,badges,[battle],owner);
    }

    internal void DrawSmithOverview(VBoxContainer host,string owner)
    {
        IReadOnlyList<BattleReport> history=overlay.History.viewedArchive?.Battles??ModRuntime.History;
        if(history.Count==0)return;
        int last=history.Max(b=>b.Floor);
        var visits=overlay.Route.scopedStops.Where(s=>s.Node.Floor<last).DistinctBy(s=>s.Room).SelectMany(s=>
            (s.Room.RestActions.GetValueOrDefault(owner)??[]).SelectMany(a=>a.Cards)
                .Where(c=>c.After!=null).Select(c=>(s.Node.Floor,s.Room,Card:c))).ToList();
        if(visits.Count==0)return;
        overlay.Section(host,"smithList:"+owner,ModText.Get("follow.smith"),body=>
        {
            foreach(var visit in visits)DrawSmith(body,owner,visit.Floor,visit.Card,true,visit.Room);
        },false,overlay.Overview.overviewFolds,overlay.CardDetails.CardDetailSummary(visits.Count));
    }

    internal void DrawDeckUpgrades(VBoxContainer host,int floor,RouteRoomReport room,IEnumerable<CardChangeReport> changes)
    {
        foreach(var change in changes)
            if(change is {Metric:"cardUpgraded",BeforeCard:{} before} && change.Card.RunInstanceId.Length>0 &&
                change.Card.RunInstanceId==before.RunInstanceId)
                DrawSmith(host,change.RecipientId,floor,new(before,change.Card)
                {
                    DamageBefore=change.UpgradeDamage?.Before,DamageAfter=change.UpgradeDamage?.After,
                    UpgradeStats=change.UpgradeStats
                },true,room);
    }

    internal void DrawSmith(VBoxContainer host,string owner,int floor,RouteRestCard card,bool overview,RouteRoomReport room)
    {
        if(card.After is not {} face || face.UpgradeLevel<=card.Before.UpgradeLevel)return;
        if(!overview)
        {
            Text(host,ModText.Get("restDeck.upgrade")).AddThemeFontSizeOverride("font_size",22);
            var transition=OverviewPage.RewardShelf(host,"RestUpgradeResult");
            CardDetails.DrawCardTransition(transition,card.Before,face);
            if(card.DamageBefore is decimal before && card.DamageAfter is decimal after && before!=after)
            {
                var basis=new VBoxContainer {SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
                transition.AddChild(basis);
                basis.AddChild(ReportNote(ModText.Get("restDeck.base")));
                var values=new HBoxContainer();
                basis.AddChild(values);
                CardDetails.AddMetricBadges(values,[("damage",ModText.Get("restDeck.base"),N(before)+" → "+N(after))],[],owner);
            }
        }
        IReadOnlyList<BattleReport> history=overlay.History.viewedArchive?.Battles??ModRuntime.History;
        var later=history.Where(b=>b.Floor>floor).ToList();
        if(later.Count==0)return;
        var result=SmithOutcomes.For(history,owner,floor,card,room.EntryDecks?.GetValueOrDefault(owner));
        var plays=result.Plays.Select(x=>new FollowUpPlay(x.Battle,x.Play,1,result.DamageBefore,result.DamageAfter,card.UpgradeStats)).ToList();
        var indexed=FollowUpResult.Index(plays);
        var stats=FollowUpResult.Combine(indexed.Values);
        string key=$"smith:{overview}:{owner}:{floor}:{face.RunInstanceId}:{face.InstanceId}";
        plays=plays.Where(indexed.ContainsKey).Distinct().ToList();
        if(!overview)
        {
            var heading=Text(host,ModText.Get("restDeck.performance"));
            heading.AddThemeFontSizeOverride("font_size",22);
            heading.MouseFilter=Control.MouseFilterEnum.Pass;
            ReportHints.Set(heading,ModText.Get("follow.smithHint"));
            if(!result.Complete && plays.Count>0)Text(host,ModText.Get("follow.partial"),true);
            DrawSettledResults(host,stats,later,owner,includePlays:true,complete:result.Complete);
            if(plays.Count==0)return;
            int fights=plays.Select(p=>p.Battle).Distinct().Count();
            var log=overlay.Section(host,key,ModText.Get("restDeck.byBattle",fights),
                body=>DrawSettledPlays(body,key,plays,owner,indexed),false,sourceFolds);
            log.Name="FollowUpSmith";
            return;
        }
        string title=GameLabels.Floor(floor)+"  "+UtilityCardName(face,face.CardId,face.UpgradeLevel);
        var preview=new List<(string,string,string)>{PlayCount(stats.Plays,result.Complete)};
        var first=SettledMetrics(stats,later).FirstOrDefault();
        if(first.Item1!=null)preview.Add((FollowIcon(first.Item1),first.Item2,first.Item3));
        if(plays.Count==0)
        {
            CardDetails.AddMetricBadges(ReportDetailRow.Aligned(host,title,RecordedCardArt(face,face.CardId)).Metrics,preview,later,owner);
            return;
        }
        var button=overlay.Section(host,key,title,body=>
        {
            if(!result.Complete && plays.Count>0)Text(body,ModText.Get("follow.partial"),true);
            DrawSettledResults(body,stats,later,owner,skip:first.Item1??"");
            DrawSettledPlays(body,key,plays,owner,indexed);
        },false,sourceFolds,overlay.CardDetails.CardDetailSummary(0,preview,later,owner),RecordedCardArt(face,face.CardId),leadingToggle:true);
        button.Name="FollowUpSmith";
        ReportHints.Set(button,ModText.Get("follow.smithHint"));
        ReportInspection.BindSourceInspection(button,face.CardId,face,art:RecordedCardArt(face,face.CardId));
    }
}
