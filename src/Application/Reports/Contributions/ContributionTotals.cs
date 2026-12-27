using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// Read the player's results once. Several source rows can refer to the same outcome.
internal static class ContributionTotals
{
    internal static Dictionary<string,decimal?> Read(IEnumerable<BattleReport> battles,string owner)
    {
        decimal? damage=0,block=0,draw=0,energy=0;
        bool any=false;
        foreach(var fight in battles)
        {
            if(!fight.Players.Any(p=>p.Id==owner))continue;
            if(fight.JoinedMidCombat)return [];
            any=true;
            var rounds=RoundTotals.Read(fight,owner,0);
            damage+=fight.Entries.Where(e=>e.PlayerId==owner && e.Metric=="damage").Sum(e=>e.Amount);
            block+=rounds?.Block;
            draw+=rounds?.Drawn;
            energy+=HudRanking.Received(fight,"energy",0)?.GetValueOrDefault(owner);
        }
        return any?new() {["damage"]=damage,["blockGained"]=block,["draw"]=draw,["energy"]=energy}:[];
    }
}
