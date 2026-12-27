using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal static class RoundAverages
{
    internal readonly record struct Sample(int Count,decimal Total)
    {
        internal decimal? Mean=>Count>0?Total/Count:null;
    }

    internal static IEnumerable<(int Number,Sample Primary,Sample Secondary)> Read(
        IEnumerable<BattleReport> battles,Func<BattleReport,int,decimal?> primary,
        Func<BattleReport,int,decimal?>? secondary=null)
    {
        var seen=new HashSet<string>();
        var rounds=battles.Distinct().Where(b=>string.IsNullOrEmpty(b.Id) || seen.Add(b.Id))
            .SelectMany(b=>(b.Rounds??[]).Where(r=>r.Number>0).DistinctBy(r=>r.Number)
                .Select(r=>(Battle:b,Round:r)))
            .GroupBy(row=>row.Round.Number).OrderBy(group=>group.Key);
        int last=0;
        foreach(var group in rounds)
        {
            // One empty point breaks the line even if an archive skipped several rounds.
            if(group.Key-last>1)yield return (last+1,default,default);
            last=group.Key;
            Sample Collect(Func<BattleReport,int,decimal?> read)
            {
                int count=0;
                decimal total=0;
                foreach(var (battle,round) in group)
                    if(!round.Partial && read(battle,round.Number) is {} value)
                    {
                        count++;
                        total+=value;
                    }
                return new(count,total);
            }
            yield return (group.Key,Collect(primary),secondary==null?default:Collect(secondary));
        }
    }
}
