using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal static class RoundStateProjection
{
    internal static List<int> Rounds(BattleReport battle)=>(battle.Rounds??[]).Select(r=>r.Number)
        .Concat(battle.Plays.Select(p=>p.Round??0)).Concat(battle.Hits.Select(h=>h.Round??0))
        .Concat(battle.PotionUses.Select(u=>u.Round)).Where(n=>n>0).Append(1).Distinct().OrderBy(n=>n).ToList();

    // Positive selections are frozen starts; zero follows live, -1 is the final state.
    internal static int Number(BattleReport battle,int selection)=>selection>0?selection:Rounds(battle).Last();

    internal static PlayerVitals? Vitals(BattleReport battle,string owner,int selection)
    {
        var round=battle.Rounds?.Find(r=>r.Number==Number(battle,selection));
        if(selection>0)return round?.StartingVitals.GetValueOrDefault(owner);
        return round?.Vitals.GetValueOrDefault(owner)??battle.Players.Find(p=>p.Id==owner)?.Vitals;
    }

    internal static int? HealthLoss(BattleReport battle,string owner,int number)
    {
        if(battle.Rounds is not {Count:>0} rounds || number==0 && battle.JoinedMidCombat)return null;
        var first=rounds.Find(r=>r.Number==(number==0?1:number));
        if(first==null || first.Partial || !first.StartingVitals.TryGetValue(owner,out var start))return null;
        var last=number==0?rounds.MaxBy(r=>r.Number):first;
        var end=last?.Vitals.GetValueOrDefault(owner);
        if(end==null && number==0 && battle.Completed)end=battle.Players.Find(p=>p.Id==owner)?.Vitals;
        return end==null?null:System.Math.Max(0,start.Hp-end.Hp);
    }
}
