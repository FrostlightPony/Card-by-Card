using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed partial class DeckContributions(DeckCardRow row)
{
    internal DeckCardRow Row {get;}=row;

    // Costs distinguish displayed copies, not the source of an effect. Keep one
    // contribution row even when its generated copies have different costs.
    internal List<(DeckCardSnapshot Face,int Count)>? GeneratedCostVariants(bool merged)
    {
        if(Row is not {Origin:"generated",ExternalModel:true,CountKnown:true,Count:>1,CreationDetails.Count:>1} ||
            !Row.CreationDetails.Any(c=>c.Face.RecordedEnergyCost!=Row.RecordedEnergyCost) ||
            Row.CreationDetails.Any(c=>c.Count<1 || c.Count!=decimal.Truncate(c.Count)))return null;
        if(!merged)return Row.CreationDetails.SelectMany(c=>Enumerable.Repeat((c.Face,1),(int)c.Count)).ToList();
        return Row.CreationDetails.GroupBy(c=>c.Face.RecordedEnergyCost)
            .Select(g=>(g.First().Face,g.Sum(c=>(int)c.Count))).ToList();
    }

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
    internal decimal TotalDamage=>Row.Damage+Totals.GetValueOrDefault("triggeredDamage")+DamageOutcomes.Sum(e=>e.Amount);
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
        string instance=e.SourceInstanceId??e.Generated?.SourceInstanceId??(face?.CardId==e.Source.Id?face.InstanceId:"");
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
        if(ally && metric=="bonus")AllyBonus+=amount;
    }

    internal static bool IsVisibleDeckCard(DeckContributions card) =>
        card.Row.Count>0 && card.Row.Origin is "deck" or "generated";

    // All metrics share the same denominator. Count the originating plays, not
    // hits, targets, or subsequent plays of a card that this one created.
    internal IEnumerable<string> PreviewOrder(IEnumerable<string> priority)
    {
        var keys=priority.ToList();
        if(UpgradeOutcomes.Basis(Totals,Effects) is {} basis)
            keys.RemoveAll(k=>basis.TryGetValue(k,out var part) && part==Totals[k]);
        if(keys.Count<2 || Row.Played.Count==0 || Row.Played.Count!=Row.Plays)return keys;
        var plays=Row.Played.Where(p=>p.Play.Id.Length>0).Select(p=>(p.Battle,p.Play.Id)).ToHashSet();
        if(plays.Count!=Row.Plays)return keys;
        var covered=new Dictionary<string,HashSet<(BattleReport,string)>>();
        void Count(string kind,BattleReport battle,string id)
        {
            if(!plays.Contains((battle,id)))return;
            if(!covered.TryGetValue(kind,out var seen))covered[kind]=seen=[];
            seen.Add((battle,id));
        }
        for(int i=0;i<Row.DamageDetails.Count;i++)
        {
            var (battle,hit,amount)=Row.DamageDetails[i];
            if(amount>0)Count("damage",battle,Row.SharePlays?.GetValueOrDefault(i)??hit.PlayId);
        }
        foreach(var credit in Row.DamageCredits??[])
            if(credit.Amount!=0 && (credit.Metric!="bonus" || credit.Hit==null || !Includes(credit.Battle,credit.Hit)))
                Count(credit.Metric=="triggeredDamage"?"damage":credit.Metric,credit.Battle,credit.Play);
        foreach(var e in Effects.Where(e=>e.Amount!=0 && !IsDamage(e.Metric)))
            Count(e.Metric,e.Battle,EffectSource(e,e.Source.Owner).Play);
        foreach(var e in DamageOutcomes)Count("damage",e.Battle,EffectSource(e,e.Source.Owner).Play);
        return keys.OrderByDescending(k=>covered.GetValueOrDefault(k)?.Count)
            .ThenBy(k=>covered.ContainsKey(k) && GeneratedOutcomes.OriginalMetric(k)!=null);
    }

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
        var row=ForSegment(player,card,null,null);
        row.Bonus=card.Totals.GetValueOrDefault("bonus");
        row.Assist=card.AllyBonus;
        row.Provided=card.Provided;
        return row;
    }

    // Select settled shares. Damage charts may group realized Doom by its application turn.
    internal static CardBreakdown ForSegment(string player,DeckContributions card,BattleReport? fight,int? round,
        DoomTimeline? byApplication=null)
    {
        var shifted=fight!=null && round!=null && byApplication?[fight].Moved==true?byApplication[fight]:null;
        bool Reassigned(HitReport? hit)=>shifted!=null && hit!=null && EffectMetrics.IsDoom(hit.Source);
        bool Includes(BattleReport battle,int? turn)=>(fight==null || battle==fight) && (round==null || round==turn);
        var row=new CardBreakdown {Id=card.Row.CardId};
        if(fight==null)
        {
            row.Direct=card.Row.Damage;
            row.Triggered=card.Totals.GetValueOrDefault("triggeredDamage");
        }
        foreach(var (battle,hit,amount) in card.Row.DamageDetails)
        {
            if(Reassigned(hit) || !Includes(battle,hit.Round))continue;
            if(fight!=null)row.Direct+=amount;
            if(IsIndirect(hit,row.Id))
            {
                row.IndirectOwned+=amount;
                row.AddTriggerPart(hit,amount,owned:true);
            }
            else if(hit.AttributionStatus is "unresolved" or "limit" || hit.Contributions.Sum(c=>c.Amount)>amount)row.Unsplit+=amount;
            else row.AddModifiers(player,hit);
        }
        foreach(var ((battle,hit),amount) in card.Triggered)
        {
            if(Reassigned(hit) || !Includes(battle,hit.Round))continue;
            if(fight!=null)row.Triggered+=amount;
            row.AddTriggerPart(hit,amount);
        }
        if(fight!=null && round==null)
        {
            row.Direct+=card.Row.UnlocatedDamage.Where(d=>d.Battle==fight).Sum(d=>d.Amount);
            row.Triggered+=card.Unlocated.Where(d=>d.Battle==fight && d.Metric=="triggeredDamage").Sum(d=>d.Amount);
        }
        row.AddOutcomes(fight==null?card.DamageOutcomes:card.DamageOutcomes.Where(e=>!Reassigned(e.OutcomeHit) && Includes(e.Battle,e.RecordedRound)));
        if(shifted!=null)
            foreach(var slice in shifted.Slices.Where(s=>s.Turn==round))
            {
                row.Triggered+=slice.Amount;
                row.AddTriggerPart(slice.Hit,slice.Amount);
            }
        return row;
    }
}
