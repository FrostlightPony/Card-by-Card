using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Contracts;
using CombatStatistics.Core;
using Row=CombatStatistics.Application.Reports.HudRanking.Row;

namespace CombatStatistics.Application.Reports;

// Cache settled fights only. A rewind can replace a fight without changing
// its room ID or the number of fights, so compare the actual reports.
internal sealed class HudRunRanking
{
    private List<BattleReport> settled=[];
    private readonly Dictionary<HudMetric,List<Row>> totals=[];

    internal void Clear()
    {
        settled.Clear();
        totals.Clear();
    }

    internal List<Row> Players(IReadOnlyList<BattleReport> history,BattleReport? current,HudMetric metric,
        IReportQuery query,IReadOnlyDictionary<string,PlayerScore>? liveScores=null)
    {
        if(!metric.SupportsRun())throw new ArgumentOutOfRangeException(nameof(metric));
        var ids=new HashSet<string>();
        if(current?.Id.Length>0)ids.Add(current.Id);
        var completed=history.Where(b=>b.Completed && b!=current && (b.Id.Length==0 || ids.Add(b.Id))).ToList();
        if(!settled.SequenceEqual(completed))
        {
            settled=completed;
            totals.Clear();
        }
        if(!totals.TryGetValue(metric,out var prior))
            totals[metric]=prior=Combine(settled.SelectMany(b=>HudRanking.Players(b,metric,0,query.PlayerScores(b.Entries))));
        if(current==null)return prior;
        var active=HudRanking.Players(current,metric,0,liveScores??query.PlayerScores(current.Entries));
        return Combine(prior.Concat(active));
    }

    private static List<Row> Combine(IEnumerable<Row> rows)
    {
        var result=new Dictionary<string,Row>();
        foreach(var row in rows)
        {
            string id=row.Player.Id;
            if(!result.TryGetValue(id,out var old))
            {
                result[id]=row with {Shares=new(row.Shares)};
                continue;
            }
            if(old.Score is not {} a || row.Score is not {} b)
            {
                result[id]=new(row.Player,null,null,[]);
                continue;
            }
            foreach(var (peer,amount) in row.Shares)
                old.Shares[peer]=old.Shares.GetValueOrDefault(peer)+amount;
            result[id]=new(row.Player,old.Amount+row.Amount,
                new(a.Dealt+b.Dealt,a.Assist+b.Assist,a.Received+b.Received),old.Shares);
        }
        return result.Values.ToList();
    }
}
