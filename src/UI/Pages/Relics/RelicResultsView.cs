using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class RelicPage
{
    private void DrawRelicResults(VBoxContainer body,List<BattleReport> battles,string relic,string owner,
        List<StatEntry> entries,string selected,string activationHint)
    {
        var result=new RelicBreakdown(entries,owner,relic,selected);
        var source=new UtilitySource(owner,relic);
        (string Kind,string Name,string Value) Badge(string key,decimal amount)
        {
            string value=ContributionPage.RelicSummaryValue(key,amount,result.Totals.ContainsKey("maxHpGained") || result.Totals.ContainsKey("maxHpLost"),
                result.Totals.ContainsKey("petAdded"));
            return (key,UtilityMetricName(key,battles,source),value);
        }
        void Values(Container parent,IEnumerable<KeyValuePair<string,decimal>> metrics)
        {
            var line=new HFlowContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
            line.AddThemeConstantOverride("h_separation",12);
            foreach(var (key,value) in metrics.Where(p=>p.Value!=0).OrderBy(p=>p.Key=="relicFlashes"))
                CardDetails.AddMetricBadges(line,[Badge(key,value)],battles,owner,nodeName:"RelicMetric",
                    explanation:key=="relicFlashes"?activationHint:null);
            if(line.GetChildCount()>0)parent.AddChild(line);
            else line.Free();
        }
        var metric=result.Metric;
        if(result.Sources.Count==0)
        {
            Values(body,result.Totals);
            return;
        }
        bool hasSelector=selected.Length>0;
        string key=$"triggers:{owner}:{relic}";
        var total=result.Totals[metric];
        var header=overlay.Section(body,key,ModText.Get("common.triggerSource"),list=>
        {
            // Inline room summaries have no metric picker. Keep every source
            // reachable, even when it did not contribute to the leading metric.
            var sorted=hasSelector?result.Sources:result.Sources.Concat(result.AllSources.Except(result.Sources));
            bool expandable=sorted.Any(item=>item.Values.Count(p=>p.Value!=0)>1);
            foreach(var item in sorted)
            {
                string title=Display(battles,item.Owner,item.Source);
                if(item.Owner!=owner && battles.Find(b=>b.Players.Any(p=>p.Id==item.Owner)) is {} fight)
                    title=CardEventGroups.Join(CardEventGroups.Player(fight,item.Owner),title);
                var trigger=new UtilitySource(item.Owner,item.Source);
                var art=UtilityArt(battles,trigger);
                var faces=item.Source.StartsWith("CARD.",StringComparison.Ordinal)
                    ?UtilityFaces(battles,trigger).DistinctBy(CardIdentity.Definition).Take(2).ToList():[];
                var card=faces.Count==1?faces[0]:null;
                string main=item.Values.GetValueOrDefault(metric)!=0?metric:
                    item.Values.FirstOrDefault(p=>p.Value!=0).Key;
                if(main==null)continue;
                var badge=Badge(main,item.Values[main]);
                var other=item.Values.Where(p=>p.Key!=main && p.Value!=0).ToList();
                if(other.Count==0)
                {
                    var row=expandable?ReportDetailRow.Aligned(list,title,art):new ReportDetailRow(list,title,art);
                    CardDetails.AddMetricBadges(row.Metrics,[badge],battles,owner,nodeName:"RelicMetric");
                    ReportInspection.BindSourceInspection(row.Target,item.Source,card,art:art);
                    continue;
                }
                var fold=overlay.Section(list,$"{key}:{metric}:{item.Owner}:{item.Source}",title,rows=>Values(rows,other),
                    defaultOpen:false,viewState:relicFolds,headerRight:overlay.CardDetails.CardDetailSummary(0,[badge],battles,owner),
                    headerIcon:art,leadingToggle:true,local:true);
                fold.Name="RelicTrigger";
                ReportInspection.BindSourceInspection(fold,item.Source,card,art:art);
                fold.SetMeta("source",item.Source);
            }
        },defaultOpen:false,viewState:relicFolds,headerRight:overlay.CardDetails.CardDetailSummary(0,[Badge(metric,total)],battles,owner),local:true);
        header.Name="RelicTriggers";
        header.SetMeta("metric",metric);
        header.SetMeta("amount",(double)total);
        // Preserve effects without a triggering card, e.g. HP paid on pickup.
        Values(body,result.Totals.Where(pair=>pair.Key!=metric && !entries.Any(e=>e.Metric==pair.Key &&
            e.Trigger.Length>0 && e.Trigger!=relic)));
    }
}
