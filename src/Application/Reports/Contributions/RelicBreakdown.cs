using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed record RelicTrigger(string Owner,string Source,Dictionary<string,decimal> Values);

// Scope the entries before grouping. Two players may trigger the same relic
// with cards of the same name. A remainder from a hit ledger has no trigger.
internal sealed class RelicBreakdown
{
    internal Dictionary<string,decimal> Totals {get;}
    internal List<RelicTrigger> Sources {get;}
    internal List<RelicTrigger> AllSources {get;}
    internal string Metric {get;}

    internal RelicBreakdown(IEnumerable<StatEntry> entries,string owner,string relic,string metric)
    {
        static Dictionary<string,decimal> Sum(IEnumerable<StatEntry> list)=>list.GroupBy(e=>e.Metric)
            .ToDictionary(g=>g.Key,g=>g.Sum(e=>e.Amount));
        var all=entries.ToList();
        Totals=Sum(all);
        var triggers=all.Where(e=>e.Trigger.Length!=0 && e.Trigger!=relic)
            .GroupBy(e=>(Owner:e.TriggerPlayerId.Length==0?owner:e.TriggerPlayerId,e.Trigger))
            .Select(g=>new RelicTrigger(g.Key.Owner,g.Key.Trigger,Sum(g))).ToList();
        AllSources=triggers;
        bool Present(string key)=>triggers.Any(t=>t.Values.GetValueOrDefault(key)!=0);
        if(metric==ContributionTrend.TotalDamage && !Present(metric))metric="damage";
        Metric=Present(metric)?metric:Present("bonus")?"bonus":
            triggers.SelectMany(t=>t.Values.Keys).OrderBy(k=>k=="relicFlashes").FirstOrDefault(Present)??"";
        Sources=triggers.Where(t=>t.Values.GetValueOrDefault(Metric)!=0)
            .OrderByDescending(t=>Math.Abs(t.Values[Metric])).ThenBy(t=>t.Source,StringComparer.Ordinal).ToList();
    }
}
