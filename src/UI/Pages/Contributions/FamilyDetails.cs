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
    private void DrawFamilyDetails(VBoxContainer parent,List<BattleReport> battles,ContributionSource source,
        List<ContributionSource> family,VBoxContainer? trends)
    {
        var cards=family.Select(r=>r.Card!).OrderBy(c=>c.Row.UpgradeLevel).ToList();
        var art=RecordedCardArt(cards[0].Row,source.Source.Id);
        var body=DetailBody(parent,"sourceDetails",FamilyTitle(battles,family),art);
        string ranking=RankedMetric(RankingKey(overlay.page));
        DrawResultPair(body,source);
        var group=new CardGroupTrend(battles,source.Source.Owner,cards,ranking,
            family.Where(r=>r.Results!=null).ToDictionary(r=>r.Card!,r=>r.Results!),source.Credit);
        string preferred=ranking is "damage" or "" or "name"?ContributionTrend.TotalDamage:ranking;
        var available=group.Samples.Select(s=>s.Metric).ToHashSet();
        if(preferred==ContributionTrend.TotalDamage && family.Any(r=>r.DoomStacks>0))available.Add(preferred);
        var options=CommonPlotMetrics.Append(preferred).Append("plays").Distinct().Where(available.Contains)
            .Select(key=>SourceMetricChoice(key,battles,source.Source,art)).ToList();
        if(options.Count==0 && available.FirstOrDefault() is {} fallback)
            options.Add(SourceMetricChoice(fallback,battles,source.Source,art));
        if(available.All(key=>key=="plays") && source.Effects.Count==0 && source.Results?.Lines.Count is not >0)
            DrawEmptyCardResult(body,family);
        if(options.Count==0)return;
        var state=TrendState($"family:{source.Source}:{overlay.scope}:{overlay.page}:{ranking}");
        if(!options.Any(o=>o.Key==state.Metric))state.Metric=available.Contains(preferred)?preferred:options[0].Key;
        var category=MetricPage(state.Metric);
        var plot=new SourcePlot(trends??body,state,category,group.Samples,PlotOptions(options),group);
        DrawSourceTrend(body,battles,source,category,familyDetailSelection,plot:plot);
    }

    private void DrawFamilyRows(VBoxContainer body,List<BattleReport> battles,ContributionSource source,
        CardGroupTrend group,BattleReport? fight,int? round,ReportChart.Choice selected,int? turns,bool rate,DoomTimeline? byApplication)
    {
        string metric=selected.Key==ContributionTrend.TotalDamage?"damage":selected.Key;
        var members=source.Family!;
        string owner=source.Source.Owner;
        bool sameFace=members.Select(r=>r.Card!.Row.UpgradeLevel).Distinct().Count()==1;
        bool deckOnly=members.All(r=>r.Card!.Row.Origin=="deck");
        bool oneCreator=members.Where(r=>r.Card!.Row.Origin=="generated")
            .Select(r=>r.Card!.Row.GenerationSource).Distinct().Take(2).Count()<2;
        ReportColumns.Heading(body,ModText.Get("contributions.sources"),TrendScope(battles,fight,round));
        AddResult(new ReportDetailRow(body,ModText.Get("origin.groupTotal"),null),members,turns);
        ReportPages.Rows(body,FamilyChildren(members),(list,items)=>
        {
            var member=items[0];
            var face=member.Card!.Row;
            bool branch=items.Count>1;
            string name=Caption(items,face);
            var row=new ReportDetailRow(list,name,RecordedCardArt(face,face.CardId),()=>
            {
                OpenSourceList();
                SelectContributionSource(member,family:branch?FamilyChoice.For(member,nested:true):null);
                overlay.DeckLinks.revealDeckSource=true;
            },hint:branch?null:SourceHint(battles,member,"",showPlays:true));
            AddResult(row,items,rate?FamilyTurns(battles,items,fight):null);
        });

        string Caption(List<ContributionSource> items,DeckCardRow face)
        {
            if(!sameFace || face.HistoricalOnly || face.FamilyOnly || face.IsFallback)
                return items.Count>1?FamilyTitle(battles,items).Text:SourceCaption(battles,items[0]);
            if(deckOnly && !face.FromConsole && items.Count==1 && face.Count==1 && face.FloorAddedToDeck is >0 and var floor)
                return ModText.Get("origin.acquired",floor);
            string origin=CaptionOrigin(face,owner);
            string name=(!oneCreator || face.Origin is "combatTransform" or "combatAdded") && face.GenerationSource.Length>0
                ?ProviderName(battles,owner,face)
                :ModText.Get("origin."+(origin=="created"?"generated":origin));
            int count=items.Sum(i=>i.Card!.Row.Count);
            return count>0 && items.All(i=>i.Card!.Row.CountKnown)?name+" ×"+count:name;
        }

        void AddResult(ReportDetailRow line,List<ContributionSource> items,int? eligible)
        {
            bool total=items==members;
            var subset=total || fight==null?null:items.Select(i=>i.Card!).ToList();
            decimal? Value(string key)=>fight==null?RankedValue(items,key):
                group.Amount(subset,key=="damage"?ContributionTrend.TotalDamage:key,fight,round,byApplication);
            if(rate)
                CardDetails.AddMetricBadges(line.Metrics,[("rounds",ModText.Get("guide.turns"),eligible?.ToString()??"—")],battles,owner);
            else if(metric!="plays" && Value("plays") is >0 and var plays)
                CardDetails.AddMetricBadges(line.Metrics,[("plays",ModText.Get("sort.plays"),N(plays))],battles,owner);
            var amount=Value(metric);
            string valueText=amount is {} n?FormatContributionAmount(metric,n,rate,eligible):"—";
            // The chart shows the group ratio. Each source has its own denominator.
            string? basis=!rate || amount==null?null:eligible is not >0?RateHint(eligible):
                total?null:AverageHint(selected.Name,amount.Value,eligible.Value);
            CardDetails.AddMetricBadges(line.Metrics,[(metric,selected.Name,valueText)],battles,owner,emphasized:total,
                configureHint:basis==null?null:target=>ReportHints.Set(target,basis));
        }
    }
}
