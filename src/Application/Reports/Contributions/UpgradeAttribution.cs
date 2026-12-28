using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// Match the exact upgraded instance and play once. The detail panel and the
// ranking replay the same recorded modifiers, even after a transfer.
internal sealed class UpgradeAttribution
{
    private readonly Dictionary<(string,string,string),(PlayAttribution.Source Provider,FollowUpPlay Row)> uses=new();
    private readonly Dictionary<(string,string,string),(decimal Extra,decimal Total,bool Used)> block=new();

    internal UpgradeAttribution(BattleReport battle)
    {
        // Current reports already include upgrade shares in the ordinary
        // modifier ledger. Reconstruct only unambiguous older settlements.
        if(battle.UtilityCaptureVersion>=UpgradeModifier.CaptureVersion)return;
        foreach(var use in UpgradeOutcomes.In(battle))
        {
            var c=use.Change;
            var source=new PlayAttribution.Source(c.PlayerId,c.Source,c.PlayId,c.SourceCard?.InstanceId??"");
            foreach(var p in use.Plays)
                uses.TryAdd((p.PlayerId,p.Id,p.CardId),(source,use.Follow(p)));
        }
    }

    internal void MatchBlock(List<UtilityEffect> resources)
    {
        if(uses.Count==0)return;
        var modified=resources.Where(e=>e.Metric=="blockBonus").Select(BlockTrigger.For)
            .OfType<BlockTrigger>().Select(t=>(t.Owner,t.Play,t.Card)).ToHashSet();
        foreach(var group in resources.Where(e=>e.Metric is "blockGained" or "blockAbsorbed")
            .GroupBy(e=>(e.Source.Owner,e.PlayId,e.Original)))
        {
            if(modified.Contains(group.Key) || !uses.TryGetValue(group.Key,out var use))continue;
            decimal gained=group.Where(e=>e.Metric=="blockGained").Sum(e=>e.Amount);
            if(FollowUpResult.BlockGain(use.Row,gained) is not {Extra:>0} gain)continue;
            bool used=gain.Uniform && group.Where(e=>e.Metric=="blockAbsorbed").Sum(e=>e.Amount)<=gained;
            block[group.Key]=(gain.Extra,gained,used);
        }
    }

    internal (PlayAttribution.Source Provider,decimal Amount)? Share(PlayAttribution.Source source,
        string metric,decimal amount,HitReport? hit)
    {
        var key=(source.Owner,source.Play,source.Id);
        if(!uses.TryGetValue(key,out var use))return null;
        if(hit!=null && hit.Contributions.Count==0 && FollowUpResult.Estimate(hit,use.Row) is >0 and {} extra)
            return (use.Provider,extra);
        if(block.TryGetValue(key,out var gain) && (metric=="blockGained" || metric=="blockAbsorbed" && gain.Used))
            return (use.Provider,amount*gain.Extra/gain.Total);
        return null;
    }
}
