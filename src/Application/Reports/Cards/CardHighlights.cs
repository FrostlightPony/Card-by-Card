using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// The overview and the highlights must agree on which damage facts are already visible.
internal static class LeadingSources
{
    internal const int Limit=4;

    internal static List<(string Id,decimal Amount)> Read(IEnumerable<StatEntry> entries,string owner,string metric="damage")
    {
        var totals=new Dictionary<string,decimal>();
        foreach(var entry in entries)
        {
            if(entry.PlayerId!=owner)continue;
            // Preserve first appearance as the tie breaker, even for entries for another metric.
            totals.TryAdd(entry.Source,0);
            if(entry.Metric==metric && entry.Amount>0)totals[entry.Source]+=entry.Amount;
        }
        return totals.Select(pair=>(Id:pair.Key,Amount:pair.Value))
            .Where(e=>e.Amount>0).OrderByDescending(e=>e.Amount).ToList();
    }
}

// Only compare amounts within a metric. A card may explain several outcomes,
// but its contribution never becomes an additional entry in the combat ledger.
internal sealed record CardHighlight(DeckContributions Card,string Metric,decimal Amount,decimal Total,
    string? Detail=null,bool InRanking=false)
{
    internal const string Linked="linked",Protection="protection";
    // Splitting a hit three ways can leave a tiny decimal remainder at a threshold.
    internal decimal Percent=>decimal.Round(100*Amount/Total,8);

    internal static bool Available(BattleReport fight)=>fight.Completed && !fight.JoinedMidCombat &&
        fight.Rounds?.Exists(r=>r.Partial)!=true;

    internal static (int Minimum,int Percent) Threshold(string metric)=>metric switch
    {
        "damage"=>(15,30),
        "blockAbsorbed" or Protection=>(8,30),
        "bonus"=>(8,15),
        Linked=>(10,10),
        "draw"=>(4,40),
        "energy"=>(2,40),
        _=>throw new System.ArgumentOutOfRangeException(nameof(metric))
    };

    internal static IEnumerable<CardHighlight> Select(IEnumerable<CardHighlight> results)
    {
        var best=new Dictionary<string,CardHighlight>();
        foreach(var item in results)
        {
            var (minimum,percent)=Threshold(item.Metric);
            if(item.InRanking || item.Total<=0 || decimal.Round(item.Amount,8)<minimum || item.Percent<percent)continue;
            if(!best.TryGetValue(item.Metric,out var current) || decimal.Round(item.Amount-current.Amount,8)>0)
                best[item.Metric]=item;
        }
        // A more specific explanation takes precedence over its enclosing total.
        if(best.TryGetValue("damage",out var damage) && best.TryGetValue(Linked,out var linked) &&
            SharesHit(damage.Card,linked.Card))best.Remove("damage");
        if(best.TryGetValue("blockAbsorbed",out var block) && best.TryGetValue(Protection,out var team) &&
            block.Card==team.Card)best.Remove("blockAbsorbed");
        return best.Values
            .OrderByDescending(h=>h.Percent).ThenBy(h=>h.Metric,System.StringComparer.Ordinal)
            .GroupBy(h=>h.Card).Take(3).SelectMany(g=>g);
    }

    // A generated card or an orb may be both the leading damage and the
    // evidence for a link. Show the link once, even across upgrade levels.
    private static bool SharesHit(DeckContributions dealer,DeckContributions provider)
    {
        if(dealer==provider)return true;
        var hits=provider.DamageOutcomes.Where(e=>LinkKind(e)!=null && e.OutcomeHit!=null)
            .Select(e=>e.OutcomeHit!).ToHashSet();
        return dealer.Row.DamageDetails.Any(d=>hits.Contains(d.Hit)) ||
            dealer.Triggered.Keys.Any(k=>hits.Contains(k.Item2)) ||
            dealer.DamageOutcomes.Any(e=>e.OutcomeHit!=null && hits.Contains(e.OutcomeHit));
    }

    internal static IEnumerable<CardHighlight> Candidates(BattleReport fight,string owner,
        IReadOnlyList<DeckContributions> cards,IEnumerable<(string Id,decimal Damage)> leaders)
    {
        if(!Available(fight))yield break;
        // Physical results only. Summing cards here would count generators and
        // replays again, and would miss relics, potions and unassigned sources.
        var damage=new Dictionary<string,decimal>();
        decimal absorbed=0,draw=0,energy=0;
        foreach(var entry in fight.Entries)
        {
            if(entry.Metric=="damage")damage[entry.PlayerId]=damage.GetValueOrDefault(entry.PlayerId)+entry.Amount;
            if(entry.PlayerId!=owner)continue;
            switch(entry.Metric)
            {
                case "blockAbsorbed":absorbed+=entry.Amount;break;
                case "draw":draw+=entry.Amount;break;
                case "energy":energy+=entry.Amount;break;
            }
        }
        var visible=leaders.Take(LeadingSources.Limit)
            .Select(l=>(DeckProjection.CardSource(fight,owner,l.Id),l.Damage)).ToHashSet();
        var dealt=damage.GetValueOrDefault(owner);
        var defense=TeamProtection.For([fight],owner)?.Total??0;
        var protection=new Dictionary<DeckCardRow,(decimal Blocked,decimal Mitigated)>();
        if(defense>0 && cards.Select(c=>c.Row.SourceIndices.GetValueOrDefault(fight)).FirstOrDefault(r=>r!=null) is {} resolve)
        {
            foreach(var e in fight.TeamSupport)
            {
                if(!e.IsRecorded || e.GiverId!=owner || e.Kind is not ("prevented" or "equivalentBlock"))continue;
                string source=DeckProjection.CardSource(fight,owner,e.Source);
                var face=TeamSupportHistory.SourceFace(fight,e);
                if(resolve(source,e.SourcePlayId,face?.InstanceId??"",UtilitySource.For(owner,source,face).Variant) is {} row)
                {
                    var prior=protection.GetValueOrDefault(row);
                    if(e.Kind=="prevented")prior.Blocked+=e.Amount;
                    else prior.Mitigated+=e.Amount;
                    protection[row]=prior;
                }
            }
        }
        foreach(var card in cards)
        {
            string id=card.Row.CardId;
            if(id.Length==0)continue;
            var src=UtilitySource.For(owner,id,card.Row);
            decimal total=card.TotalDamage;
            decimal linked=0;
            string? detail=null;
            foreach(var result in card.DamageOutcomes)
            {
                // A card generated for a teammate may deal more than the giver's
                // entire personal damage. Only include hits owned by this player.
                if((result.OutcomeShare?.PlayerId??result.OutcomeHit?.PlayerId)!=owner)
                {
                    total-=result.Amount;
                    continue;
                }
                var kind=LinkKind(result);
                if(kind==null)continue;
                linked+=result.Amount;
                detail=detail==null || detail==kind?kind:Linked;
            }
            // A status hit may have several owners. Only remove the teammate's share.
            foreach(var credit in card.Row.DamageCredits??[])
            {
                if(credit.Metric!="triggeredDamage")continue;
                if(credit.Extra is {} trigger)total-=trigger.AllyDamage??credit.Amount;
                else if(credit.Ally)total-=credit.Amount;
            }
            if(Valid(linked,dealt))yield return new(card,Linked,linked,dealt,detail);
            if(Valid(total,dealt))yield return new(card,"damage",total,dealt,InRanking:visible.Contains((id,total)));

            var effects=card.Effects;
            bool shared=effects.Exists(e=>e.OutcomePlay is {} p && p.PlayerId!=owner);
            if(shared)effects=effects.Where(e=>e.OutcomePlay==null || e.OutcomePlay.PlayerId==owner).ToList();
            var block=BlockContribution.For(src,effects,shared?OrbProjection.Totals(effects):card.Totals);
            if(Valid(block.Absorbed,absorbed))yield return new(card,"blockAbsorbed",block.Absorbed,absorbed);
            var (blocked,mitigated)=protection.GetValueOrDefault(card.Row);
            if(Valid(blocked+mitigated,defense))
                yield return new(card,Protection,blocked+mitigated,defense,blocked>=mitigated?"prevented":"equivalentBlock");

            decimal provided=card.Provided;
            if(provided>0)
            {
                var recipients=card.Bonuses.Where(k=>!card.Includes(fight,k.Key.Item2))
                    .Select(k=>k.Key.Item2.PlayerId).Distinct().ToList();
                // Old multiplayer totals without their hits cannot identify beneficiaries.
                decimal basis=fight.Players.Count==1?dealt:
                    card.Unlocated.Exists(e=>e.Metric=="bonus") || recipients.Any(p=>!damage.ContainsKey(p))
                    ?0:recipients.Sum(p=>damage[p]);
                if(Valid(provided,basis))yield return new(card,"bonus",provided,basis);
            }
            if(card.Totals.TryGetValue("draw",out var drawn) && Valid(drawn,draw))yield return new(card,"draw",drawn,draw);
            if(card.Totals.TryGetValue("energy",out var gained) && Valid(gained,energy))yield return new(card,"energy",gained,energy);
        }
    }

    private static bool Valid(decimal value,decimal total)=>value>0 && total>0 && decimal.Round(value-total,8)<=0;

    private static string? LinkKind(UtilityEffect e)
    {
        if(e.Metric==OrbProjection.Damage && e.ChargePart!=null)return "charge";
        if(GeneratedOutcomes.OriginalMetric(e.Metric)!="damage")return null;
        if(GeneratedOutcomes.IsCreatedOutcome(e.Metric))return "generated";
        if(GeneratedOutcomes.IsTransformedOutcome(e.Metric))return "transformed";
        return GeneratedOutcomes.IsReplayOutcome(e.Metric)?"replay":"auto";
    }
}
