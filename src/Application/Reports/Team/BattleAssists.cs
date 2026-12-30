using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal static class BattleAssists
{
    internal static Dictionary<string,decimal> ForPlayer(
        IReadOnlyDictionary<(string Recipient,string Giver),decimal> shares,string id,bool outgoing)
    {
        var parts=new Dictionary<string,decimal>();
        foreach(var (pair,value) in shares)
        {
            if((outgoing?pair.Giver:pair.Recipient)!=id || value<=0 || pair.Giver==pair.Recipient)continue;
            parts[outgoing?pair.Recipient:pair.Giver]=value;
        }
        return parts;
    }

    // Sources and recipients coexist on the hit. The team-support log describes the same
    // bonuses again and must not be added to the hit ledger.
    internal static Dictionary<(string Recipient,string Giver),decimal> ByTeammate(BattleReport battle,int round=0,bool forDamageBar=true)
    {
        var peers=battle.Players.Select(p=>p.Id).ToHashSet();
        var shares=new Dictionary<(string,string),decimal>();
        foreach(var hit in battle.Hits)
        {
            if(round!=0 && hit.Round!=round)continue;
            if(!peers.Contains(hit.PlayerId) || hit.AttributionStatus is "limit" or "unresolved" ||
                hit.Contributions.Count==0)continue;
            var given=hit.Contributions.Where(c=>c.Amount>0 && c.PlayerId!=hit.PlayerId &&
                (peers.Contains(c.PlayerId) || !forDamageBar && CommandSource.IsAccount(c.PlayerId))).ToList();
            // Opposing modifiers can give a positive marginal larger than the entire hit.
            // That hit has no exact nonnegative split for a stacked bar.
            if(forDamageBar && given.Sum(c=>c.Amount)>hit.Blocked+hit.HpLoss)continue;
            foreach(var part in given)
            {
                var key=(hit.PlayerId,part.PlayerId);
                shares[key]=shares.GetValueOrDefault(key)+part.Amount;
            }
        }
        return shares;
    }
}
