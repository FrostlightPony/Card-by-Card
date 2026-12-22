using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed partial class DeckContributions(DeckCardRow row)
{
    internal DeckCardRow Row {get;}=row;
    internal string[] Range=[];
    internal readonly List<UtilityEffect> Effects=new();
    internal IReadOnlyList<UtilityEffect> RangeEffects=[];
    internal readonly Dictionary<string,decimal> Totals=new();
    internal readonly Dictionary<(BattleReport,HitReport),decimal> Bonuses=new();
    internal readonly Dictionary<(BattleReport,HitReport),decimal> Triggered=new();
    internal int ExtraTriggerCount {get;private set;}
    internal decimal? AllyTriggerDamage {get;private set;}=0;
    internal string? ExtraTriggerEffect {get;private set;}
    internal readonly List<(BattleReport Battle,HitReport Hit)> Hits=new();
    internal decimal AllyBonus;
    internal readonly List<ContributionTrend.Sample> Unlocated=new();
    internal readonly List<UtilityEffect> DamageOutcomes=new();
    internal decimal TotalDamage=>Row.Damage+Totals.GetValueOrDefault("triggeredDamage")
        -Row.DamageDetails.Where(d=>EffectMetrics.IsDoom(d.Hit.Source)).Sum(d=>d.Amount)
        -Triggered.Where(t=>EffectMetrics.IsDoom(t.Key.Item2.Source)).Sum(t=>t.Value)
        +DamageOutcomes.Sum(e=>e.Amount);
    internal decimal Provided=>Math.Max(0,Totals.GetValueOrDefault("bonus")-
        Bonuses.Where(b=>Includes(b.Key.Item1,b.Key.Item2)).Sum(b=>b.Value));
    internal bool Includes(BattleReport battle,HitReport hit)=>Triggered.ContainsKey((battle,hit)) ||
        Row.DamageDetails.Any(d=>d.Battle==battle && d.Hit==hit);
    internal static bool IsDamage(string metric)=>metric is "damage" or "bonus" or "triggeredDamage" or OrbProjection.Damage;
    private void Add(string metric,decimal amount)
    {
        if(amount!=0)Totals[metric]=Totals.GetValueOrDefault(metric)+amount;
    }

    private static (string Play,string Instance) EffectSource(UtilityEffect e,string owner)
    {
        var play=e.Change is {Metric:"cardReplayed"} change?change.SourcePlayId:e.PlayId;
        var face=e.Orb?.Cause?.Card ?? e.Change?.SourceCard ?? (e.Delivery is {} gift ?
            (gift.GiverId==owner?TeamSupportHistory.SourceFace(e.Battle,gift):gift.Card):null);
        string instance=e.SourceInstanceId??(face?.CardId==e.Source.Id?face.InstanceId:"");
        // A card received from another player can share the provider's model ID;
        // the destination instance identifies it independently of the giver's play.
        if(e.Delivery is {} delivery && delivery.GiverId!=owner)play="";
        return (play,instance);
    }

    private void AddCredit(DeckCardRow.DamageCredit credit)
    {
        var (battle,hit,_,metric,amount,ally,extra)=credit;
        Add(metric,amount);
        if(hit==null)
        {
            Unlocated.Add(new(battle,null,metric,amount));
            return;
        }
        var records=metric=="bonus"?Bonuses:Triggered;
        bool first=!records.TryGetValue((battle,hit),out decimal previous);
        records[(battle,hit)]=previous+amount;
        if(extra is {} trigger)
        {
            if(first)ExtraTriggerCount++;
            AllyTriggerDamage+=trigger.AllyDamage;
            ExtraTriggerEffect=ExtraTriggerEffect==null || ExtraTriggerEffect==hit.Source?hit.Source:"";
        }
        if(ally)AllyBonus+=amount;
    }

    internal static bool IsVisibleDeckCard(DeckContributions card) =>
        card.Row.Count>0 && card.Row.Origin is "deck" or "generated";

    internal static List<DeckContributions> For(IReadOnlyList<BattleReport> battles,string owner,bool splitGeneratedByCreator=false,bool splitGeneratedBySource=false)
    {
        var cards=DeckProjection.For(battles,owner,exactDefinitions:true,splitGeneratedByCreator:splitGeneratedByCreator,splitGeneratedBySource:splitGeneratedBySource).ToDictionary(r=>r,r=>new DeckContributions(r));
        var range=battles.Select(b=>b.Id).ToArray();
        var effects=UtilityProjection.For(battles,owner);
        var indices=new Dictionary<BattleReport,DeckCardRow.SourceLookup>();
        foreach(var item in cards.Values)
        {
            item.Range=range;
            item.RangeEffects=effects;
            item.Add("damage",item.Row.Damage);
            foreach(var credit in item.Row.DamageCredits??[])item.AddCredit(credit);
            foreach(var (battle,resolve) in item.Row.SourceIndices)indices.TryAdd(battle,resolve);
        }
        foreach(var e in effects)
        {
            if(!indices.TryGetValue(e.Battle,out var resolve))continue;
            var (play,instance)=EffectSource(e,owner);
            if(resolve(e.Source.Id,play,instance,e.Source.Variant) is not {} source || !cards.TryGetValue(source,out var item))continue;
            item.Effects.Add(e);
        }
        foreach(var item in cards.Values)
            foreach(var (metric,amount) in OrbProjection.Totals(item.Effects))item.Add(metric,amount);
        var order=battles.SelectMany(b=>b.Hits.Select(h=>(b,h))).Select((hit,i)=>(hit,i)).ToDictionary(x=>x.hit,x=>x.i);
        foreach(var item in cards.Values)
        {
            item.DamageOutcomes.AddRange(ContributionTrend.AdditionalDamage(new(owner,item.Row.CardId),item,item.Effects));
            item.Hits.AddRange(item.Row.DamageDetails.Select(x=>(x.Battle,x.Hit)).Concat(item.Bonuses.Keys)
                .Concat(item.Triggered.Keys).Concat(OrbProjection.SourceHits(item.Effects)).Distinct().OrderBy(hit=>order[hit]));
        }
        return cards.Values.ToList();
    }
}

internal sealed partial class CardBreakdown
{
    public static CardBreakdown ForDeck(string player,DeckContributions card)
    {
        var row=new CardBreakdown {Id=card.Row.CardId,Direct=card.Row.Damage,
            Bonus=card.Totals.GetValueOrDefault("bonus"),Assist=card.AllyBonus,
            Triggered=card.Totals.GetValueOrDefault("triggeredDamage")};
        foreach(var (battle,hit,amount) in card.Row.DamageDetails)
        {
            if(hit.DamageOwners.Count>0 || hit.Source!=row.Id && AutonomousEffect(hit.Source))
            {
                row.IndirectOwned+=amount;
                bool doom=hit.Source is "DOOM" or "POWER.DOOM" or "POWER.DOOM_POWER";
                if(doom)row.Doom+=amount;
                var key=new TriggerOrigin(hit.PlayerId,hit.Source,doom);
                row.TriggerParts[key]=row.TriggerParts.GetValueOrDefault(key)+amount;
            }
            else if(hit.AttributionStatus is "unresolved" or "limit" || hit.Contributions.Sum(c=>c.Amount)>amount)row.Unsplit+=amount;
            else foreach(var c in hit.Contributions.Where(c=>c.Amount!=0))
            {
                if(c.PlayerId.Length==0){row.UnownedBonus+=c.Amount;continue;}
                var key=new BonusOrigin(c.PlayerId,c.EffectSource.Length==0?c.Source:c.EffectSource,c.Source);
                row.Bonuses[key]=row.Bonuses.GetValueOrDefault(key)+c.Amount;
                if(c.PlayerId==player)row.Own+=c.Amount;else row.Ally+=c.Amount;
            }
        }
        foreach(var (where,amount) in card.Triggered)row.AddTriggerPart(where.Item2,amount);
        foreach(var e in card.DamageOutcomes)
            row.OutcomeDamage[e.Metric]=row.OutcomeDamage.GetValueOrDefault(e.Metric)+e.Amount;
        row.Provided=card.Provided;
        return row;
    }
}
