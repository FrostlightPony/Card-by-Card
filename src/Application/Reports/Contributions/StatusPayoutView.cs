using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed class StatusPayoutView
{
    public required List<Contribution> Selected { get; init; }
    public decimal TotalDamage { get; init; }
    public decimal SelectedDamage => Selected.Sum(p => p.Amount);
    public decimal? TotalStacks { get; init; }
    public decimal? SelectedStacks => TotalStacks is > 0 && Selected.All(p => p.StatusStacks.HasValue)
        ? Selected.Sum(p => p.StatusStacks!.Value) : null;

    public static StatusPayoutView? For(BattleReport battle, HitReport hit, string player, string card,
        Func<Contribution,bool>? selectedPart=null)
    {
        var selected = Parts(hit).Where(selectedPart??(p=>Matches(battle,hit,p,player,card))).ToList();
        if(selected.Count==0)return null;
        // The trigger pool and the paid status have independent denominators.
        var stacks=hit.TotalStatusStacks;
        if(hit.TriggerShares is {} triggers && selected.All(triggers.Contains))
            stacks=triggers.All(t=>t.StatusStacks.HasValue)?triggers.Sum(t=>t.StatusStacks):null;
        return new StatusPayoutView
        {
            Selected = selected, TotalDamage = hit.Blocked + hit.HpLoss, TotalStacks = stacks
        };
    }

    internal static IEnumerable<Contribution> Parts(HitReport hit)=>
        hit.TriggerShares is {} triggers?hit.DamageOwners.Concat(triggers):hit.DamageOwners;

    internal static bool Matches(BattleReport battle,HitReport hit,Contribution part,string player,string card,DeckCardRow? focus=null)
        =>Origins(battle,hit,part,player).Any(o=>focus?.Matches(battle,o.Source,o.Play,o.Instance)??(o.Source==card));

    internal static IEnumerable<(string Source,string Play,string Instance)> Origins(BattleReport battle,HitReport hit,Contribution part,string player)
    {
        if(part.PlayerId==player)
            yield return (CardBreakdown.CardSource(battle,player,part.Source),part.PlayId,part.SourceInstanceId??"");
        if(hit.TriggerShares?.Contains(part)==true)yield break;
        var origin=EffectOrigin.FromHit(hit,part);
        if(origin.Trigger.Length>0 && origin.TriggerPlayerId==player)
            yield return (origin.Trigger,origin.TriggerPlayId,"");
    }
}
