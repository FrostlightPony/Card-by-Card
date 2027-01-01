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
    // Only rename figures projected from settlements. Raw hits, plays, costs
    // and the player's overall totals keep their own units and labels.
    private static string ResultName(ContributionSource row,string metric,string label,List<BattleReport> battles)
    {
        if(row.Results==null || !(SourceResults.Supports(metric) ||
            metric is ContributionTrend.TotalDamage or ContributionTrend.IndirectDamage or BlockContribution.Total))return label;
        string name=metric switch
        {
            ContributionTrend.TotalDamage=>GameLabels.Damage,
            "blockGained" when row.Credit=>GameLabels.Block,
            "blockAbsorbed"=>BlockMetricName(metric),
            "draw"=>ModText.Get("contributions.draw"),
            "energy" when row.Credit=>GameLabels.Energy,
            "stars" when row.Credit=>GameLabels.Stars,
            "heal"=>ModText.Get("source.healing"),
            "petHeal"=>ModText.Get("source.petHealing"),
            "forge"=>GameLabels.Forge,
            "summon"=>GameLabels.SummonAmount,
            "summonLost"=>ModText.Get("block.part.sacrificed"),
            _ when row.Credit && EffectMetrics.IsGain(metric)=>ResourceName(metric,battles),
            _=>label
        };
        return ModText.Get(row.Credit?"source.metricCredit":"source.actualMetric",name);
    }

    private static string DamageName(ContributionSource row,List<BattleReport> battles)=>
        ResultName(row,ContributionTrend.TotalDamage,ModText.Get("chart.totalDamage"),battles);

    private static ReportMetricFormula CompositionFormula(Container host,string name,List<Term> terms)
    {
        var formula=new ReportMetricFormula(host,name,compact:true);
        formula.Set(terms.ToArray());
        return formula;
    }

    private readonly record struct AmountPart(decimal Amount,int Count,string Caption,string Hint);
    private readonly record struct CountLabels(string Per,string Count,Texture2D? Icon=null);

    // Amount, count and result each get a column, including their own caption
    // and hover target. Width is measured from these same controls.
    private static ReportMetricFormula CompositionSum(Container host,string name,string metric,Texture2D? icon,
        string label,CountLabels unit,List<AmountPart> parts)
    {
        var terms=new List<Term>();
        string direction=UtilitySign(metric);
        bool single=parts.Count==1 && parts[0].Count==1;
        if(!single)
            foreach(var part in parts)
            {
                string sign=part.Amount<0 || direction=="−"?"−":terms.Count>0?"+":direction;
                terms.Add(new(icon,N(Math.Abs(part.Amount)),part.Count>1?unit.Per:part.Caption,sign,part.Hint));
                if(part.Count>1)terms.Add(new(unit.Icon??ReportIcons.Line("repeat",ReportPalette.Muted),
                    N(part.Count),unit.Count,"×",part.Hint));
            }
        bool exact=parts.All(p=>decimal.Round(p.Amount,2)==p.Amount);
        terms.Add(new(icon,UtilityAmount(metric,parts.Sum(p=>p.Amount*p.Count)),label,
            single?"":exact?"=":"≈",single?parts[0].Hint:null));
        return CompositionFormula(host,name,terms);
    }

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
        CompositionFormula(host,name,[..terms,Cell(total,exact?"=":"≈")]);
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
        terms.Add(result with {Sign=exact && decimal.Round(value,2)==value?"=":"≈"});
        CompositionFormula(host,name,terms);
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
            "energy"=>row.Results==null?GameLabels.Energy:MetricName(metric),
            ContributionTrend.IndirectDamage=>ModText.Get("damage.indirect"),
            _=>UtilityMetricName(metric,battles,row.Source)
        };
        string metricName=metric switch
        {
            "blockGained"=>GameLabels.Block,
            "energy"=>GameLabels.Energy,
            "stars"=>GameLabels.Stars,
            _=>label
        };
        label=ResultName(row,metric,label,battles);
        var entries=values.Where(s=>s.Amount!=0).ToList();
        bool canSum=(!rate || turns>0) && entries.Count>1 && entries.Sum(s=>s.Amount)==amount;
        Texture2D? Icon(string key)=>UtilityMetricIcon(key,battles,row.Source.Owner);
        if(metric=="summon" && row.ExtraHealing>0 && row.Results!=null && (!rate || turns>0))
        {
            decimal healed=row.Results.Lines.Where(l=>l.ExtraHealing && (fight==null || l.Battle==fight) &&
                (round==null || l.Round==round)).Sum(l=>l.Value(row.Credit));
            if(healed>0 && healed<=amount)
            {
                ReportColumns.Heading(host,ModText.Get("source.breakdown",GameLabels.SummonAmount),scope);
                DrawSum(host,"SummonCompositionFormula",[
                    (Icon("summon"),GameLabels.Summon,amount-healed),
                    (Icon("petHeal"),ModText.Get("source.extraHealing"),healed)
                ],(Icon("summon"),label,amount),turns,grouped:row.Family!=null);
                return;
            }
        }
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
                if(block.SingleGain && canSum)
                {
                    DrawMetricSum(host,entries,amount,Icon(metric),label,row);
                    if(rate && CardPerformance.Rate(amount,turns) is decimal perTurn)
                        DrawRatio(host,new(Icon(metric),N(amount),label),TurnTerm(turns!.Value),
                            new(Icon(metric),N(perTurn),ModText.Get("rates.perTurn")),perTurn);
                    return;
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
        ReportColumns.Heading(host,canSum?ModText.Get("source.breakdown",metricName):label,scope);
        if(canSum)DrawMetricSum(host,entries,amount,Icon(metric),label,row);
        if(round==null && (metric is "draw" or "energy" || rate && (row.Family!=null || canSum)))
        {
            int? count=rate?turns:row.Card is {} card?Plays(card.Row):
                row.Family?.Aggregate((int?)0,(sum,r)=>sum+Plays(r.Card!.Row));
            int? Plays(DeckCardRow item)=>fight==null || battles.Count==1?item.Plays:
                item.Played.Count==item.Plays?item.Played.Count(p=>p.Battle==fight):null;
            bool inverse=canSum && !rate && (count==1 || count==entries.Count && entries.All(s=>s.Amount==entries[0].Amount));
            if(!inverse && CardPerformance.Rate(amount,count) is decimal average)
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
            CompositionFormula(host,"DoomResult",[
                new(Icon(metric),FormatContributionAmount(metric,amount,rate,turns),label),
                new(Icon("effectiveDoom"),FormatContributionAmount("effectiveDoom",damage.Doom,rate,turns),
                    GameLabels.DoomExecution,"→")]);
            return;
        }
        if(canSum)return;
        var line=new HFlowContainer();
        host.AddChild(line);
        CardDetails.AddMetricBadges(line,[(metric,label,FormatContributionAmount(metric,amount,rate,turns))],
            battles,row.Source.Owner,explanation:rate?turns is >0?AverageHint(label,amount,turns.Value):RateHint(turns):null);
    }

    // Use the same settled samples as the chart. A play may pay out several
    // times, and a historical aggregate alone cannot tell us how often.
    private void DrawMetricSum(VBoxContainer host,List<ContributionTrend.Sample> values,decimal total,Texture2D? icon,
        string label,ContributionSource row)
    {
        string metric=values[0].Metric;
        bool settled=row.Results!=null && (SourceResults.Supports(metric) || metric==BlockContribution.Total);
        CountLabels unit=settled
            ?new(ModText.Get("source.perEffect"),ModText.Get("source.effects"))
            :new(ModText.Get("source.perEntry"),ModText.Get("source.entries"));
        string When(ContributionTrend.Sample s)=>s.Round is int r
            ?CardEventGroups.Join(GameLabels.Floor(s.Battle.Floor),GameLabels.Turn(r)):GameLabels.Floor(s.Battle.Floor);
        ReportMetricFormula Sum(VBoxContainer parent,List<ContributionTrend.Sample> entries,string title)
        {
            var parts=new List<AmountPart>();
            foreach(var group in entries.GroupBy(s=>s.Amount))
            {
                var first=group.First();
                string caption=first.Round is int r?GameLabels.Turn(r):GameLabels.Floor(first.Battle.Floor);
                string hint=string.Join("\n",group.GroupBy(s=>(s.Battle,s.Round))
                    .Select(g=>When(g.First())+"  "+UtilityAmount(metric,g.Sum(s=>s.Amount))));
                parts.Add(new(group.Key,group.Count(),caption,hint));
            }
            return CompositionSum(parent,"SourceMetricFormula",metric,icon,title,unit,parts);
        }
        var body=new VBoxContainer();
        host.AddChild(body);
        Sum(body,values,label).CollapseWhenWrapped(body,summary=>
        {
            var badge=new HBoxContainer();
            ReportMetricBadge.Add(badge,"SourceMetricTotal",icon,UtilityAmount(metric,total),20,emphasized:true);
            overlay.Section(summary,"calculation",label,list=>
            {
                var rows=values.GroupBy(s=>(s.Battle,s.Round)).ToList();
                ReportPages.Rows(list,rows,(page,part)=>Sum(page,part.ToList(),When(part.First())));
            },defaultOpen:false,viewState:new(),headerRight:badge,local:true).Name="SourceMetricCalculationFold";
        });
    }
}
