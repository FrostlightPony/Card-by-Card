using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal static class ContributionTrend
{
    internal sealed record Sample(BattleReport Battle,int? Round,string Metric,decimal Amount);
    internal const string TotalDamage="totalDamage",IndirectDamage="indirectDamage";
    private static bool ShowsDoom(string metric)=>(GeneratedOutcomes.OriginalMetric(metric)??metric)
        is "damage" or TotalDamage or IndirectDamage or "triggeredDamage" or OrbProjection.Damage;

    internal static string? DoomSeries(string metric,IEnumerable<string> keys)
    {
        if(!ShowsDoom(metric))return null;
        var layers=keys.Where(k=>(GeneratedOutcomes.OriginalMetric(k)??k)==EffectMetrics.DoomStacks).Distinct().ToList();
        if(GeneratedOutcomes.OriginalMetric(metric) is {} original)
        {
            string corresponding=metric[..^original.Length]+EffectMetrics.DoomStacks;
            return layers.Contains(corresponding)?corresponding:null;
        }
        if(layers.Contains(EffectMetrics.DoomStacks))return EffectMetrics.DoomStacks;
        return metric==TotalDamage && layers.Count==1?layers[0]:null;
    }

    internal static List<Sample> PlayerIndirectDamage(BattleReport battle,string owner)
    {
        var providers=battle.GeneratedCards.Where(g=>g.RecipientId==owner).Select(g=>g.PlayerId)
            .Concat(battle.CardChanges.Where(c=>c.RecipientId==owner).Select(c=>c.PlayerId))
            .Append(owner).Where(id=>id.Length>0).Distinct();
        var outcomes=providers.SelectMany(id=>UtilityProjection.For([battle],id))
            .Where(e=>e.OutcomeHit!=null).Select(e=>(e.OutcomeHit,e.OutcomeShare)).ToHashSet();
        var samples=new List<Sample>();
        foreach(var hit in battle.Hits.Where(h=>!EffectMetrics.IsDoom(h.Source)))
        {
            bool Indirect(Contribution? share)
            {
                var origin=EffectOrigin.FromHit(hit,share);
                return origin.PlayerId==owner && (hit.OrbActivationId>0 || outcomes.Contains((hit,share)) ||
                    origin.HasSeparateTrigger());
            }
            decimal amount=hit.DamageOwners.Count>0?hit.DamageOwners.Where(Indirect).Sum(c=>c.Amount):
                Indirect(null)?hit.Blocked+hit.HpLoss:0;
            if(amount>0)samples.Add(new(battle,hit.Round,IndirectDamage,amount));
        }
        return samples;
    }
    internal static List<Sample> ReadSource(IReadOnlyList<BattleReport> battles,UtilitySource source,
        DeckContributions? card,IReadOnlyList<UtilityEffect> effects)
    {
        var samples=Read(card,effects);
        if(card==null)AddSourceEntries(samples,battles,source);
        var additional=card?.DamageOutcomes??AdditionalDamage(source,null,effects).ToList();
        samples.AddRange(additional.Select(e=>new Sample(e.Battle,e.RecordedRound,IndirectDamage,e.Amount)));
        samples.AddRange(samples.Where(s=>s.Metric is "damage" or IndirectDamage)
            .Select(s=>s with {Metric=TotalDamage}).ToList());
        return samples;
    }

    private static void AddSourceEntries(List<Sample> samples,IReadOnlyList<BattleReport> battles,UtilitySource source)
    {
        foreach(var battle in battles)
        {
            bool relic=RelicProjection.Id(battle,source.Owner,source.Id)!=null;
            IEnumerable<StatEntry> entries=relic
                ?RelicProjection.Entries(battle,source.Owner).GetValueOrDefault(source.Id)??[]
                :battle.Entries.Where(e=>e.PlayerId==source.Owner && e.Source==source.Id && DeckContributions.IsDamage(e.Metric));
            var amounts=entries.GroupBy(e=>e.Metric).ToDictionary(g=>g.Key,g=>g.Sum(e=>e.Amount));
            bool Matches(string id)=>id==source.Id || relic && RelicProjection.Id(battle,source.Owner,id)==source.Id;
            foreach(var (metric,total) in amounts)
            {
                if(samples.Any(s=>s.Battle==battle && s.Metric==metric))continue;
                if(metric is not ("damage" or "bonus"))
                {
                    decimal left=total;
                    foreach(var entry in entries.Where(e=>e.Metric==metric && e.AppliedByRound!=null))
                        foreach(var (round,amount) in entry.AppliedByRound!)
                        {
                            samples.Add(new(battle,round,metric,amount));
                            left-=amount;
                        }
                    if(left!=0)samples.Add(new(battle,null,metric,left));
                    continue;
                }
                decimal settled=0,located=0;
                foreach(var hit in battle.Hits)
                {
                    decimal share=metric=="bonus"?hit.Contributions.Where(c=>c.PlayerId==source.Owner && Matches(c.Source)).Sum(c=>c.Amount):
                        hit.DamageOwners.Count>0?hit.DamageOwners.Where(c=>c.PlayerId==source.Owner && Matches(c.Source)).Sum(c=>c.Amount):
                        hit.PlayerId==source.Owner && Matches(hit.Source)?hit.HpLoss+hit.Blocked:0;
                    if(share<=0)continue;
                    if(metric=="damage" && EffectMetrics.IsDoom(hit.Source)){settled+=share;continue;}
                    samples.Add(new(battle,hit.Round,metric,share));
                    located+=share;
                }
                decimal booked=metric!="damage"?0:relic?amounts.GetValueOrDefault("effectiveDoom"):
                    battle.Entries.Where(e=>e.PlayerId==source.Owner && e.Source==source.Id && e.Metric=="effectiveDoom").Sum(e=>e.Amount);
                decimal remainder=EffectMetrics.Uncovered(total,located+Math.Max(settled,booked));
                if(remainder>0)samples.Add(new(battle,null,metric,remainder));
            }
        }
    }

    // A damage owner share is the smallest settled unit. A channel, generation
    // and extra play may all refer to it. Never sum the relation totals.
    internal static IEnumerable<UtilityEffect> AdditionalDamage(UtilitySource source,DeckContributions? card,
        IReadOnlyList<UtilityEffect> effects)
    {
        var seen=new HashSet<(BattleReport,HitReport,Contribution?)>();
        List<UtilityEffect>? charges=null;
        foreach(var e in effects)
        {
            if(e.ChargePart!=null){(charges??=[]).Add(e);continue;}
            if(e.OutcomeHit is {} hit)
            {
                if(Include(e.Battle,hit,e.OutcomeShare))yield return e;
            }
            else if(e.Metric==OrbProjection.Damage && e.Orb?.Settlement is {} settlement)
                foreach(var orbHit in settlement.Hits)
                {
                    if(orbHit.DamageOwners.Count==0)
                    {
                        if(Include(e.Battle,orbHit,null))
                            yield return e with {OutcomeHit=orbHit,RecordedRound=orbHit.Round,Amount=orbHit.Blocked+orbHit.HpLoss};
                    }
                    else foreach(var share in orbHit.DamageOwners)
                        if(Include(e.Battle,orbHit,share))
                            yield return e with {OutcomeHit=orbHit,OutcomeShare=share,RecordedRound=orbHit.Round,Amount=share.Amount};
                }
        }
        // A generator, evoker or replay may already own the entire hit. Only
        // then suppress the charge parts, regardless of the order of the links.
        if(charges!=null)
        {
            var parts=new HashSet<(HitReport,DarkChargePart)>();
            foreach(var e in charges)
                if(e.OutcomeHit is {} hit && !seen.Contains((e.Battle,hit,null)) &&
                    parts.Add((hit,e.ChargePart!)) && Include(e.Battle,hit,null,partial:true))
                    yield return e with {RecordedRound=hit.Round??e.Orb?.Settlement?.Activation.Round};
        }
        bool Include(BattleReport battle,HitReport hit,Contribution? share,bool partial=false)
        {
            if(EffectMetrics.IsDoom(hit.Source) || !partial && !seen.Add((battle,hit,share)))return false;
            var origin=EffectOrigin.FromHit(hit,share);
            bool Matches(string player,string id,string play)=>player==source.Owner && (card!=null
                ?card.Row.Matches(battle,DeckProjection.CardSource(battle,player,id),play)
                :id==source.Id || RelicProjection.Id(battle,player,id)==source.Id);
            if(Matches(origin.PlayerId,origin.Source,origin.PlayId))return false;
            if(card?.Triggered.ContainsKey((battle,hit))!=true)return true;
            return !Matches(origin.TriggerPlayerId,origin.Trigger,origin.TriggerPlayId);
        }
    }
    internal static List<Sample> Read(DeckContributions? card,IEnumerable<UtilityEffect> effects)
    {
        var result=new List<Sample>();
        if(card!=null)
        {
            foreach(var (battle,hit,amount) in card.Row.DamageDetails)
            {
                if(EffectMetrics.IsDoom(hit.Source))continue;
                bool indirect=hit.DamageOwners.Count>0 || hit.Source!=card.Row.CardId && CardBreakdown.AutonomousEffect(hit.Source);
                result.Add(new(battle,hit.Round,indirect?IndirectDamage:"damage",amount));
            }
            result.AddRange(card.Row.UnlocatedDamage.Select(d=>new Sample(d.Battle,null,"damage",d.Amount)));
            result.AddRange(card.Bonuses.Where(d=>!card.Includes(d.Key.Item1,d.Key.Item2))
                .Select(d=>new Sample(d.Key.Item1,d.Key.Item2.Round,"bonus",d.Value)));
            result.AddRange(card.Triggered.Where(d=>!EffectMetrics.IsDoom(d.Key.Item2.Source))
                .Select(d=>new Sample(d.Key.Item1,d.Key.Item2.Round,"triggeredDamage",d.Value)));
            result.AddRange(card.Unlocated);
            result.AddRange(result.Where(s=>s.Metric=="triggeredDamage").Select(s=>s with {Metric=IndirectDamage}).ToList());
        }
        foreach(var battle in effects.GroupBy(e=>e.Battle))
        foreach(var round in ByRound(battle))
            foreach(var (metric,value) in OrbProjection.Totals(round))
                result.Add(new(battle.Key,round.Key,metric,value));
        return result;
    }
    internal static IEnumerable<Sample> Applications(BattleReport battle,EffectOrigin origin,EffectTiming timing,
        string metric,decimal amount,IReadOnlyDictionary<int,decimal>? recorded)
    {
        if(recorded!=null)
            foreach(var (round,stacks) in recorded)
            {
                amount-=stacks;
                yield return new(battle,round,metric,stacks);
            }
        if(amount<=0)yield break;
        yield return new(battle,SettlementPlayRound(battle,origin,timing),metric,amount);
    }

    private static int? SettlementPlayRound(BattleReport battle,EffectOrigin origin,EffectTiming timing)
    {
        if(timing is EffectTiming.Unspecified or EffectTiming.OnPlay)
        {
            // A persistent power keeps the original provider's play ID across later triggers.
            if(origin.Trigger.Length>0 || origin.TriggerPlayId.Length>0)
                return FindRound(origin.TriggerPlayerId.Length>0?origin.TriggerPlayerId:origin.PlayerId,origin.Trigger,origin.TriggerPlayId);
            else if(timing==EffectTiming.OnPlay)
                return FindRound(origin.PlayerId,origin.Source,origin.PlayId);
        }
        return null;

        int? FindRound(string player,string card,string play)
        {
            if(play.Length==0 || card.Length==0)return null;
            var action=battle.Plays.Find(p=>p.PlayerId==player && p.CardId==card && p.Id==play && p.Round>0);
            // In older ledgers a persistent power can carry its applying play as both source and trigger.
            if(timing==EffectTiming.Unspecified && action?.Card?.Type=="Power" &&
                player==origin.PlayerId && play==origin.PlayId)return null;
            return action?.Round;
        }
    }
    internal static decimal? RoundAmount(IEnumerable<Sample> rows,int round,bool complete)
    {
        decimal? total=null;
        bool hasKnown=false,hasUnknown=false;
        foreach(var row in rows)
        {
            if(row.Round==round)total=(total??0)+row.Amount;
            if(row.Round>0)hasKnown=true;
            else hasUnknown=true;
        }
        return total??(complete && (hasKnown || !hasUnknown)?0m:null);
    }
    internal static decimal? WithoutDoom(BattleReport battle,string owner,int round,decimal damage)
    {
        decimal recorded=0,settled=0;
        bool unknown=false;
        foreach(var hit in battle.Hits.Where(h=>EffectMetrics.IsDoom(h.Source)))
        {
            decimal share=hit.DamageOwners.Count==0?(hit.PlayerId==owner?hit.HpLoss+hit.Blocked:0):
                hit.DamageOwners.Where(p=>p.PlayerId==owner).Sum(p=>p.Amount);
            recorded+=share;
            if(hit.Round==round)settled+=share;
            if(share>0 && hit.Round is not >0)unknown=true;
        }
        decimal booked=battle.Entries.Where(e=>e.PlayerId==owner && e.Metric=="effectiveDoom").Sum(e=>e.Amount);
        if(round!=0 && (unknown || booked>recorded))return null;
        return Math.Max(0,damage-(round==0?Math.Max(booked,recorded):settled));
    }
    internal static IEnumerable<IGrouping<int?,UtilityEffect>> ByRound(IEnumerable<UtilityEffect> effects)
        =>effects.SelectMany(Split).GroupBy(e=>e.RecordedRound);

    private static IEnumerable<UtilityEffect> Split(UtilityEffect e)
    {
        decimal remainder=e.Amount;
        if(e.AppliedByRound!=null)
            foreach(var (round,amount) in e.AppliedByRound)
            {
                remainder-=amount;
                yield return e with {Amount=amount,RecordedRound=round,AppliedByRound=null};
            }
        if(remainder==0)yield break;
        int? moment=e.RecordedRound;
        if(GeneratedOutcomes.OriginalMetric(e.Metric)==null &&
            e.Metric is not ("blockAbsorbed" or "blockBonusAbsorbed" or "retainedAbsorbed" or OrbProjection.Absorbed))
        {
            moment??=e.Change?.Round??e.Exhausted?.Round??e.Delivery?.Round??e.Generated?.Round??
                e.Orb?.Settlement?.Activation.Round??e.Orb?.Slot?.Round??e.Orb?.Orb?.Round??
                SettlementPlayRound(e.Battle,new(e.Source.Owner,e.Original,e.PlayId,e.TriggerOwner,e.Trigger,e.TriggerPlayId),e.Timing);
            if(moment==null && e.Generated is {PlayId.Length:>0} created)
            {
                var matches=e.Battle.Plays.Where(p=>p.Id==created.PlayId && p.CardId==created.Trigger).Take(2).ToList();
                if(matches.Count==1)moment=matches[0].Round;
            }
        }
        yield return e with {Amount=remainder,RecordedRound=moment is >0?moment:null,AppliedByRound=null};
    }
}
