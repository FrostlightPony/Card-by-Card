using CombatStatistics.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Application.Reports;

// A turn must reconcile with the ledger before it can replace the room's source list.
internal static class OverviewRounds
{
    internal static SortedDictionary<int,List<StatEntry>> Read(BattleReport fight,HudMetric metric,DoomTimeline? byApplication=null)
    {
        var result=new SortedDictionary<int,List<StatEntry>>();
        if(fight.JoinedMidCombat || fight.Rounds is not {Count:>0} rounds || rounds.Any(r=>r.Partial))return result;
        foreach(var round in rounds)result[round.Number]=[];
        var players=fight.Players.Select(p=>p.Id).ToHashSet();
        var remaining=new Dictionary<(string Player,string Kind,string Source),decimal>();
        bool block=metric==HudMetric.Absorbed;
        bool contribution=metric==HudMetric.Contribution;
        foreach(var e in fight.Entries)
        {
            if(!players.Contains(e.PlayerId))continue;
            if(block?e.Metric!="blockAbsorbed":e.Metric!="damage" && !(contribution && e.Metric is "assist" or "receivedAssist"))continue;
            var key=(e.PlayerId,e.Metric,e.Source);
            remaining[key]=remaining.GetValueOrDefault(key)+e.Amount;
            if(block && e.AppliedByRound!=null)
                foreach(var (number,amount) in e.AppliedByRound)Add(number,e.PlayerId,e.Metric,e.Source,amount);
        }
        if(!block)foreach(var hit in fight.Hits)
        {
            if(hit.Round is not {} number)continue;
            if(hit.DamageOwners.Count==0)Add(number,hit.PlayerId,"damage",hit.Source,hit.Blocked+hit.HpLoss);
            else foreach(var part in hit.DamageOwners)Add(byApplication?.Turn(hit,part)??number,part.PlayerId,"damage",part.Source,part.Amount);
            if(!contribution || !players.Contains(hit.PlayerId))continue;
            foreach(var part in hit.Contributions.Where(c=>c.PlayerId!=hit.PlayerId && players.Contains(c.PlayerId) && c.Amount>0))
            {
                Add(number,part.PlayerId,"assist",part.Source,part.Amount);
                Add(number,hit.PlayerId,"receivedAssist",hit.Source,part.Amount);
            }
        }
        return remaining.Values.Any(n=>Math.Abs(n)>.00001m)?new():result;

        void Add(int number,string player,string kind,string source,decimal amount)
        {
            if(amount==0 || !players.Contains(player) || !result.TryGetValue(number,out var list))return;
            var key=(player,kind,source);
            remaining[key]=remaining.GetValueOrDefault(key)-amount;
            list.Add(new() {PlayerId=player,Metric=kind,Source=source,Amount=amount});
        }
    }
}
