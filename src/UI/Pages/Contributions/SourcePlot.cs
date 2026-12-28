using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

internal sealed partial class ContributionPage
{
    // One picker and one set of samples per source, independent of the detail foldouts.
    internal sealed record SourcePlot(VBoxContainer Host,ReportChart.State State,Page? Category,
        List<ContributionTrend.Sample> Samples,List<ReportChart.Choice> Options,CardGroupTrend? Group=null);

    private static List<string> SourceMetrics(ContributionSource source,List<ContributionTrend.Sample> samples,
        Page? category,ISet<string>? delegated,IEnumerable<string>? extra=null)
    {
        var metrics=samples.Select(s=>s.Metric).Concat(source.Totals.Keys).Concat(extra??[])
            .Where(m=>(category==null || MetricPage(m)==category) && delegated?.Contains(m)!=true)
            .Distinct().OrderBy(m=>m=="relicFlashes").ToList();
        // Before execution a card can have a stack curve and no damage samples yet.
        if(category==Page.Damage && source.DoomStacks>0 && !metrics.Contains(ContributionTrend.TotalDamage))
            metrics.Add(ContributionTrend.TotalDamage);
        if(metrics.Contains(ContributionTrend.TotalDamage))
        {
            // Keep one choice if the only breakdown would repeat the whole curve.
            var indirect=ContributionTrend.IndirectDamage;
            bool direct=samples.Any(s=>s.Metric=="damage" && s.Amount>0);
            bool separate=samples.Any(s=>s.Metric==indirect && s.Amount>0);
            if(!direct || !separate)metrics.Remove("damage");
            if(!direct)metrics.Remove(indirect);
            if(!samples.Any(s=>s.Metric=="bonus"))metrics.Remove("bonus");
            var parts=metrics.Where(m=>GeneratedOutcomes.OriginalMetric(m)=="damage" ||
                m is "triggeredDamage" or OrbProjection.Damage).ToList();
            if(parts.Count==1 && samples.Where(s=>s.Metric==parts[0]).Sum(s=>s.Amount)==
                samples.Where(s=>s.Metric==indirect).Sum(s=>s.Amount))metrics.Remove(parts[0]);
        }
        if(category==Page.Block)
            metrics=metrics.OrderBy(m=>(GeneratedOutcomes.OriginalMetric(m)??m) switch
                {BlockContribution.Total=>0,"blockGained"=>1,"blockAbsorbed"=>2,_=>3}).ToList();
        return metrics;
    }

    private SourcePlot? PreparePlot(VBoxContainer? host,List<BattleReport> battles,ContributionSource row,
        Page preferred,bool first,Func<Page,bool> has,ISet<string> delegated,FollowUpReport follow)
    {
        if(host==null)return null;
        var samples=ContributionTrend.ReadSource(battles,row.Source,row.Card,row.Effects);
        if(row.Results!=null)row.Results.Project(samples,row.Credit);
        else if(row.Block.HasTotal)samples.AddRange(BlockContribution.Trend(row.Source,row.Effects));
        var icon=UtilityArt(battles,row.Source);
        var options=new List<ReportChart.Choice>();
        foreach(var page in new[]{Page.Damage,Page.Block,Page.Utility}.Where(has))
            foreach(string kind in SourceMetrics(row,samples,page,delegated))
                options.Add(SourceMetricChoice(kind,battles,row.Source,icon));

        var later=follow.Metrics.Where(SeparateFollowMetric).ToList();
        var linked=FollowChoices(later,battles,row.Source);
        if(later.Count>0)samples.AddRange(follow.Samples(later));
        string filter=RankedMetric(RankingKey(overlay.page));
        var state=TrendState($"plot:{row.Source}:{overlay.scope}:{overlay.page}:{filter}");
        var initial=options.Where(m=>MetricPage(m.Key)==preferred).ToList();
        var selected=initial.Find(m=>m.Key==filter && filter!="damage")??
            initial.Find(m=>m.Key==ContributionTrend.TotalDamage)??initial.FirstOrDefault();
        if(first || selected==null)
        {
            var requested=later.Find(m=>m.SourceMetric==filter);
            selected=linked.Find(m=>m.Key==requested?.Key)??linked.FirstOrDefault()??selected;
        }
        options.AddRange(linked);
        if(options.Count==0)return null;
        if(!options.Any(m=>m.Key==state.Metric))state.Metric=(selected??options[0]).Key;
        Page? category=linked.Any(m=>m.Key==state.Metric)?null:MetricPage(state.Metric);
        return new(host,state,category,samples,PlotOptions(options));
    }

    private static readonly string[] CommonPlotMetrics=[ContributionTrend.TotalDamage,BlockContribution.Total,"draw","energy"];

    private static List<ReportChart.Choice> PlotOptions(List<ReportChart.Choice> choices)
    {
        var common=CommonPlotMetrics;
        if(choices.Count==1 || !choices.Any(c=>common.Contains(c.Key)))return GroupContributionEffects(choices);
        var more=new ReportChart.MetricGroup("more",ModText.Get("contributions.more"),ReportIcons.Metric("statistics"));
        return choices.OrderBy(c=>common.Contains(c.Key)?Array.IndexOf(common,c.Key):common.Length)
            .Select(c=>common.Contains(c.Key)?c:c with {Group=more,MenuLabel=c.Name}).ToList();
    }
}
