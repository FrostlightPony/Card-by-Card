using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;
using Term=CombatStatistics.UI.ReportMetricFormula.Term;

namespace CombatStatistics.UI;

internal sealed partial class ContributionPage
{
    private string TrendScope(List<BattleReport> battles,BattleReport? fight,int? round)=>
        round is int turn?GameLabels.Turn(turn):fight==null?
            (overlay.scope==Scope.Run?ModText.Get("rates.fullRun"):overlay.floorValue.Text):
            battles.Count==1?ModText.Get("hud.battle"):GameLabels.Floor(fight.Floor);

    private static CardBreakdown? SegmentDamage(List<BattleReport> battles,ContributionSource source,BattleReport? fight,int? round,DoomTimeline? byApplication=null)=>
        fight==null || round==null && battles.Count==1?source.Damage:
            source.Card==null?null:CardBreakdown.ForSegment(source.Source.Owner,source.Card,fight,round,byApplication);

    private static void DrawSum(Container host,string name,(Texture2D? Icon,string Label,decimal Amount)[] parts,
        (Texture2D? Icon,string Label,decimal Amount) total,int? turns,bool grouped=false)
    {
        // The sources may cover different turns. Only the combined amount uses their union.
        int? partTurns=grouped?null:turns;
        decimal Value(decimal n)=>CardPerformance.Rate(n,partTurns)??n;
        decimal Rounded(decimal n)=>decimal.Round(Value(n),2,MidpointRounding.AwayFromZero);
        Term Cell((Texture2D? Icon,string Label,decimal Amount) part,string? sign)=>
            new(part.Icon,N(Value(sign=="−"?-part.Amount:part.Amount)),part.Label,sign,
                partTurns is int n?AverageHint(part.Label,part.Amount,n):null);
        var shown=parts.Where(p=>p.Amount!=0).ToList();
        if(shown.Count==0)return;
        var terms=shown.Select((p,i)=>Cell(p,i==0?"":p.Amount<0?"−":"+")).ToList();
        if(grouped && CardPerformance.Rate(total.Amount,turns) is decimal average)
        {
            DrawRatio(host,name,terms,TurnTerm(turns!.Value),new(total.Icon,N(average),total.Label),average,
                shown.All(p=>Rounded(p.Amount)==p.Amount));
            return;
        }
        bool exact=shown.All(p=>Rounded(p.Amount)!=0) && shown.Sum(p=>Rounded(p.Amount))==Rounded(total.Amount);
        ReportMetricFormula.Add(host,name,terms,Cell(total,exact?"=":"≈"));
    }

    private static Term TurnTerm(int turns)=>new(ReportIcons.Metric("rounds"),N(turns),ModText.Get("guide.turns"));

    private static void DrawRatio(Container host,Term numerator,Term denominator,Term result,decimal value)
        =>DrawRatio(host,"SourceRatio",[numerator],denominator,result,value);

    private static void DrawRatio(Container host,string name,List<Term> terms,Term denominator,Term result,decimal value,bool exact=true)
    {
        if(terms.Count>1)
        {
            terms[0]=terms[0] with {Sign="("};
            terms[^1]=terms[^1] with {Value=terms[^1].Value+")"};
        }
        terms.Add(denominator with {Sign="÷"});
        ReportMetricFormula.Add(host,name,terms,result with {Sign=exact && decimal.Round(value,2)==value?"=":"≈"});
    }

    private void DrawSourceSummary(VBoxContainer host,List<BattleReport> battles,ContributionSource row,
        BattleReport? fight,int? round,List<ContributionTrend.Sample> samples,string metric,int? turns,bool rate,DoomTimeline? byApplication)
    {
        if(metric==ContributionTrend.TotalDamage)
        {
            DrawDamageComposition(host,battles,row,fight,round,samples,rate,turns,byApplication);
            return;
        }
        var values=samples.Where(s=>s.Metric==metric && (fight==null || s.Battle==fight) &&
            (round==null || s.Round==round)).ToList();
        decimal amount=values.Sum(s=>s.Amount);
        if(metric==ContributionTrend.IndirectDamage && byApplication!=null && fight!=null && round is int n)
            amount+=byApplication[fight].Shift(n);
        if(values.Count==0 && amount==0)return;
        string scope=TrendScope(battles,fight,round);
        string label=metric switch
        {
            "draw"=>ModText.Get("contributions.draw"),
            "energy"=>GameLabels.Energy,
            ContributionTrend.IndirectDamage=>ModText.Get("damage.indirect"),
            _=>UtilityMetricName(metric,battles,row.Source)
        };
        Texture2D? Icon(string key)=>UtilityMetricIcon(key,battles,row.Source.Owner);
        if(metric==BlockContribution.Total && (!rate || turns>0))
        {
            BlockContribution BlockOf(ContributionSource item)=>fight==null || round==null && battles.Count==1?item.Block:
                BlockContribution.ForSegment(item.Source,item.Effects,fight,round);
            var block=BlockOf(row);
            if(block.HasTotal && block.Equivalent==amount)
            {
                ReportColumns.Heading(host,ModText.Get("navigation.blockBreakdown"),scope);
                var total=(Icon(metric),label+(rate?" "+ModText.Get("rates.turn"):""),block.Equivalent);
                if(block.SingleGain && row.Family is {} family)
                {
                    var parts=family.GroupBy(OriginOf).OrderBy(g=>g.Key=="deck"?0:1)
                        .Select(g=>(Icon(metric),ModText.Get("origin."+g.Key),Amount:g.Sum(r=>BlockOf(r).Equivalent)))
                        .Where(p=>p.Amount!=0).ToArray();
                    if(parts.Length>1 && parts.Sum(p=>p.Amount)==amount)
                    {
                        DrawSum(host,"BlockCompositionFormula",parts,total,turns,grouped:true);
                        return;
                    }
                }
                DrawSum(host,"BlockCompositionFormula",[
                    (Icon("blockGained"),GameLabels.BlockGained,block.Gained),
                    (Icon("summon"),GameLabels.SummonAmount,block.Summoned),
                    (Icon("damagePrevented"),ModText.Get("metric.damagePrevented"),block.Prevented),
                    (Icon("summonLost"),ModText.Get("block.part.sacrificed"),-block.Sacrificed)
                ],total,turns,grouped:row.Family!=null);
                return;
            }
        }
        ReportColumns.Heading(host,label,scope);
        if(round==null && (metric is "draw" or "energy" || rate && row.Family!=null))
        {
            int? count=rate?turns:row.Card is {} card?Plays(card.Row):
                row.Family?.Aggregate((int?)0,(sum,r)=>sum+Plays(r.Card!.Row));
            int? Plays(DeckCardRow item)=>fight==null || battles.Count==1?item.Plays:
                item.Played.Count==item.Plays?item.Played.Count(p=>p.Battle==fight):null;
            if(CardPerformance.Rate(amount,count) is decimal average)
            {
                DrawRatio(host,new(Icon(metric),N(amount),label),
                    rate?TurnTerm(count!.Value):new(ReportIcons.Metric("plays"),N(count!.Value),ModText.Get("hud.plays")),
                    new(Icon(metric),N(average),ModText.Get(rate?"rates.perTurn":"hud.perPlay")),average);
                return;
            }
        }
        // A provider can also own Doom payouts from generated cards or other triggers.
        if(metric==EffectMetrics.DoomStacks && (!rate || turns>0) &&
            !samples.Any(s=>GeneratedOutcomes.OriginalMetric(s.Metric)==metric) &&
            SegmentDamage(battles,row,fight,round) is {Doom:>0} damage)
        {
            ReportMetricFormula.Add(host,"DoomResult",
                [new(Icon(metric),FormatContributionAmount(metric,amount,rate,turns),label)],
                new(Icon("effectiveDoom"),FormatContributionAmount("effectiveDoom",damage.Doom,rate,turns),
                    GameLabels.DoomExecution,"→"));
            return;
        }
        var line=new HFlowContainer();
        host.AddChild(line);
        CardDetails.AddMetricBadges(line,[(metric,label,FormatContributionAmount(metric,amount,rate,turns))],
            battles,row.Source.Owner,explanation:rate?turns is >0?AverageHint(label,amount,turns.Value):RateHint(turns):null);
    }
}
