using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using static CombatStatistics.Application.Reports.ContributionTrend;

namespace CombatStatistics.Application.Reports;

// Detail links may overlap. Ranking uses only disjoint settlements, keyed by the
// originating play (for the card variant) and the settlement round (for the graph).
internal sealed class SourceResults
{
    internal const string NaturalDraw="NATURAL_DRAW";
    internal readonly record struct Key(UtilitySource Source,DeckCardRow? Card);
    internal readonly record struct DamageShare(string Id,string Owner,decimal Amount);
    internal sealed record DamageSegment(string Id,decimal Amount,List<DamageShare> Shares);
    internal readonly record struct Result(BattleReport Battle,int? Round,string Metric,string Kind,
        decimal Actual,decimal Credit,string Play,(string Id,string Owner)? Beneficiary=null,
        IReadOnlyList<DamageShare>? Providers=null,string? Recipient=null,HitReport? Hit=null)
    {
        internal decimal Value(bool credit)=>credit?Credit:Actual;
    }
    internal readonly List<Result> Lines=[];
    internal static bool Supports(string metric)=>metric is "damage" or "blockGained" or "blockAbsorbed"
        or "draw" or "energy" or "heal" or "stars" or "summon" or "summonLost" or "petHeal" or "damagePrevented"
        || EffectMetrics.IsGain(metric);
    internal decimal Amount(string metric,bool credit)=>Lines.Where(l=>l.Metric==metric).Sum(l=>l.Value(credit));

    internal IEnumerable<Result> DamageAt(BattleReport? battle,int? round)=>Lines.Where(line=>line.Metric=="damage" &&
        (battle==null || line.Battle==battle) && (round==null || line.Round==round));

    internal sealed record DamageHit(BattleReport Battle,HitReport Hit,decimal Amount);
    internal sealed record DamageTerm(decimal Amount,List<DamageHit> Hits);
    internal sealed record DamageGroup(UtilitySource Effect,List<DamageHit> Hits)
    {
        internal decimal Total=>Hits.Sum(h=>h.Amount);
        internal List<DamageTerm> Terms=>Hits.GroupBy(h=>h.Amount).Select(g=>new DamageTerm(g.Key,g.ToList())).ToList();
        internal bool ByPlay=>Hits.All(x=>x.Hit.PlayId.Length>0 && x.Hit.Source==x.Hit.Trigger &&
            x.Battle.Plays.Any(p=>p.Id==x.Hit.PlayId && p.CardId==x.Hit.Source && p.PlayerId==x.Hit.PlayerId));
        internal bool SeparateTriggers=>Hits.All(x=>SourceIdentity.Known(x.Hit.Trigger) &&
            x.Hit.Trigger!=x.Hit.Source && x.Hit.TriggerPlayId.Length>0) &&
            Hits.Select(x=>(x.Battle,x.Hit.TriggerPlayerId,x.Hit.TriggerPlayId)).Distinct().Count()==Hits.Count;

        internal List<DamageGroup> Details(bool byPlay)=>Hits.GroupBy(x=>(x.Battle,x.Hit.Round,Play:byPlay?x.Hit.PlayId:""))
            .Select(g=>new DamageGroup(Effect,g.ToList())).ToList();
    }

    // Fold shares from the same physical hit before counting occurrences.
    // Unlocated amounts cannot be turned into hits or combined with other effects.
    internal List<DamageGroup> DamageGroups(bool credit,List<BattleReport> battles,BattleReport? battle,int? round)
    {
        var lines=DamageAt(battle,round).Where(l=>l.Value(credit)>0).ToList();
        if(lines.Any(l=>l.Hit==null))return [];
        var amounts=lines.GroupBy(l=>(l.Battle,Hit:l.Hit!)).ToDictionary(g=>g.Key,g=>g.Sum(l=>l.Value(credit)));
        // Family members are collected by card, not in the order of the run.
        return battles.Where(b=>battle==null || b==battle).SelectMany(b=>b.Hits.Select(h=>(Battle:b,Hit:h)))
            .Where(amounts.ContainsKey).Select(key=>new DamageHit(key.Battle,key.Hit,amounts[key]))
            .GroupBy(x=>new UtilitySource(x.Hit.PlayerId,x.Hit.Source))
            .Select(g=>new DamageGroup(g.Key,g.ToList())).ToList();
    }

    // Read the opposite end of each settled transfer. The source ID determines
    // the segment. Each owner appears once, even across multiple kinds of help.
    internal IEnumerable<DamageSegment> DamageSegments(UtilitySource source,bool credit)
    {
        var amounts=new Dictionary<(string Id,string Owner),decimal>();
        void Include(string id,string owner,decimal value)
        {
            if(value<=0)return;
            var key=(id,owner);
            amounts[key]=amounts.GetValueOrDefault(key)+value;
        }
        foreach(var line in DamageAt(null,null))
        {
            if(credit)
            {
                var target=line.Beneficiary??(source.Id,source.Owner);
                Include(target.Id,target.Owner,line.Credit);
                continue;
            }
            decimal remaining=line.Actual;
            if(line.Providers!=null)
                foreach(var part in line.Providers)
                {
                    Include(part.Id,part.Owner,part.Amount);
                    remaining-=part.Amount;
                }
            Include(source.Id,source.Owner,remaining);
        }
        return amounts.GroupBy(p=>p.Key.Id,StringComparer.Ordinal)
            .Select(g=>new DamageSegment(g.Key,g.Sum(p=>p.Value),
                g.Select(p=>new DamageShare(g.Key,p.Key.Owner,p.Value)).OrderByDescending(p=>p.Amount).ToList()))
            .OrderByDescending(s=>s.Id==source.Id).ThenByDescending(s=>s.Amount).ThenBy(s=>s.Id,StringComparer.Ordinal);
    }

    internal Dictionary<string,decimal> Totals(IReadOnlyDictionary<string,decimal> raw,bool credit)
    {
        var totals=raw.Where(p=>!Supports(p.Key)).ToDictionary();
        foreach(var line in Lines)
            if(line.Value(credit)!=0)totals[line.Metric]=totals.GetValueOrDefault(line.Metric)+line.Value(credit);
        return totals;
    }

    internal void Project(List<Sample> samples,bool credit)
    {
        samples.RemoveAll(s=>Supports(s.Metric) || s.Metric is TotalDamage or IndirectDamage or BlockContribution.Total);
        foreach(var l in Lines)
        {
            decimal value=l.Value(credit);
            // A measured zero in one view still has a time and a counterpart in the other.
            if(value==0)
            {
                if(l.Metric=="damage")samples.Add(new(l.Battle,l.Round,TotalDamage,0));
                continue;
            }
            string metric=l.Metric=="damage" && l.Kind!="own"?IndirectDamage:l.Metric;
            samples.Add(new(l.Battle,l.Round,metric,value));
            if(l.Metric=="damage")samples.Add(new(l.Battle,l.Round,TotalDamage,value));
            if(l.Metric=="blockGained")samples.Add(new(l.Battle,l.Round,BlockContribution.Total,value));
        }
        foreach(var s in samples.Where(s=>s.Metric is "summon" or "summonLost" or "damagePrevented").ToArray())
            samples.Add(s with {Metric=BlockContribution.Total,Amount=s.Metric=="summonLost"?-s.Amount:s.Amount});
    }

    internal static Dictionary<Key,SourceResults> Read(IReadOnlyList<BattleReport> battles,string player,
        IEnumerable<DeckContributions> cards)
    {
        var book=new Dictionary<Key,SourceResults>();
        var indices=new Dictionary<BattleReport,DeckCardRow.SourceLookup>();
        var unknown=new Dictionary<(BattleReport,string),DeckCardRow>();
        foreach(var card in cards)
            foreach(var (b,lookup) in card.Row.SourceIndices)
            {
                indices.TryAdd(b,lookup);
                if(card.Row is {Origin:"observed",UpgradeLevel:<0})unknown.TryAdd((b,card.Row.CardId),card.Row);
            }
        foreach(var battle in battles.Distinct())
        {
            var lookup=indices.GetValueOrDefault(battle);
            var links=PlayAttribution.Index(battle);
            var upgrades=new UpgradeAttribution(battle);
            var ids=new Dictionary<(string Owner,string Id),string>();
            string Canonical(PlayAttribution.Source source)
            {
                if(CommandSource.IsAccount(source.Owner))return CommandSource.Id;
                if(!SourceIdentity.Known(source.Id))return "UNKNOWN";
                var key=(source.Owner,source.Id);
                if(!ids.TryGetValue(key,out var result))ids[key]=result=SourceIdentity.Relic(battle,source.Owner,source.Id)??
                    SourceIdentity.CardSource(battle,source.Owner,source.Id);
                return result;
            }
            void Add(PlayAttribution.Source source,int? round,string metric,string kind,decimal actual,decimal credit,
                (string Id,string Owner)? beneficiary=null,List<DamageShare>? providers=null,string? recipient=null,HitReport? hit=null)
            {
                // A reference has the provider's identity, but never a card from the
                // recipient's deck, even if both players played the same definition.
                string issuer=CommandSource.Issuer(source.Owner);
                if((recipient??issuer)!=player)actual=0;
                if(issuer!=player)credit=0;
                if(actual==0 && credit==0)return;
                string id=Canonical(source);
                var row=source.Owner==player?lookup?.Invoke(id,source.Play,source.Instance,null)??unknown.GetValueOrDefault((battle,id)):null;
                var key=new Key(UtilitySource.For(issuer,id,row),row);
                if(!book.TryGetValue(key,out var results))book[key]=results=new();
                results.Lines.Add(new(battle,round,metric,kind,actual,credit,source.Play,beneficiary,providers,recipient,hit));
            }

            void Settle(PlayAttribution.Source source,int? round,string metric,decimal amount,decimal bonus,
                string kind="own",HitReport? settlement=null,string? recipient=null)
            {
                // Split ownership already includes modifiers. Keep the hit reference
                // for display while leaving its original allocation untouched.
                var hit=settlement?.DamageOwners.Count==0?settlement:null;
                List<DamageShare>? providers=null;
                void Transfer(PlayAttribution.Source provider,string reason,decimal value)
                {
                    if(metric=="damage" && CommandSource.Issuer(source.Owner)==player && value>0)
                        (providers??=[]).Add(new(Canonical(provider),CommandSource.Issuer(provider.Owner),value));
                    if(CommandSource.Issuer(provider.Owner)==player)
                        Add(provider,round,metric,reason,0,value,metric=="damage"?(Canonical(source),CommandSource.Issuer(source.Owner)):null,recipient:recipient,hit:settlement);
                }
                void Award(PlayAttribution.Source provider,decimal extra)
                {
                    decimal applied=Math.Min(amount-bonus,extra);
                    if(applied<=0)return;
                    Transfer(provider,"bonus",applied);
                    bonus+=applied;
                }
                if(hit!=null)
                    foreach(var modifier in hit.Contributions)
                        if(modifier.Amount>0 && modifier.PlayerId.Length>0)
                            Award(new(modifier.PlayerId,modifier.Source,modifier.PlayId,modifier.SourceInstanceId??""),modifier.Amount);
                // A marginal estimate can overlap another awarded modifier. Only
                // the remaining settlement may be reassigned to the upgrader.
                if(amount>bonus && upgrades.Share(source,metric,amount,hit) is {} upgrade)
                    Award(upgrade.Provider,upgrade.Amount);
                var (target,reason)=PlayAttribution.Resolve(links,source,kind);
                if(target==source)Add(source,round,metric,reason,amount,amount-bonus,providers:providers,recipient:recipient,hit:settlement);
                else
                {
                    Transfer(target,reason,amount-bonus);
                    Add(source,round,metric,kind,amount,0,providers:providers,recipient:recipient,hit:settlement);
                }
            }

            var covered=new Dictionary<(string,string),decimal>();
            foreach(var hit in battle.Hits)
            {
                decimal damage=hit.Blocked+hit.HpLoss;
                if(damage<=0 || hit.EnemyEffect)continue;
                void Hit(Contribution? part)
                {
                    var origin=EffectOrigin.FromHit(hit,part);
                    var key=(origin.PlayerId,origin.Source);
                    decimal amount=part?.Amount??damage;
                    covered[key]=covered.GetValueOrDefault(key)+amount;
                    Settle(new(origin.PlayerId,origin.Source,origin.PlayId,origin.SourceInstanceId??""),hit.Round,"damage",amount,0,
                        CardBreakdown.IsIndirect(hit,origin.Source)?"indirect":"own",hit);
                }
                if(hit.DamageOwners.Count==0)Hit(null);
                else foreach(var part in hit.DamageOwners)Hit(part);
            }
            foreach(var entry in battle.Entries.Where(e=>e.Metric=="damage" && CommandSource.Issuer(e.PlayerId)==player))
            {
                var key=(entry.PlayerId,entry.Source);
                decimal used=Math.Min(entry.Amount,covered.GetValueOrDefault(key));
                covered[key]=covered.GetValueOrDefault(key)-used;
                if(EffectMetrics.Uncovered(entry.Amount,used)>0)
                    Settle(new(entry.PlayerId,entry.Source,entry.PlayId,entry.SourceInstanceId??""),null,"damage",entry.Amount-used,0);
            }
            // Work from the ledger, never from generated/triggered follow-up totals.
            var resources=battle.Entries.Where(e=>e.Metric!="damage" && (Supports(EffectMetrics.ResultMetric(e.Metric)) ||
                e.Metric is "blockBonus" or "blockBonusAbsorbed")).SelectMany(e=>
                Split(new(battle,new(e.PlayerId,e.Source),e.Source,EffectMetrics.ResultMetric(e.Metric),e.Amount,e.Trigger,e.TriggerPlayerId,
                    e.PlayId,e.TriggerPlayId,Timing:e.Timing,SourceInstanceId:e.SourceInstanceId,
                    AppliedByRound:e.AppliedByRound,RecipientId:e.RecipientId))).ToList();
            RestoreRecipients(battle,resources);
            upgrades.MatchBlock(resources);
            var modifiers=resources.Where(e=>e.Metric is "blockBonus" or "blockBonusAbsorbed" && BlockTrigger.For(e)!=null)
                .ToLookup(e=>(BlockTrigger.For(e)!,e.RecordedRound,e.Metric=="blockBonus"?"blockGained":"blockAbsorbed"));
            var consumed=new Dictionary<UtilityEffect,decimal>(ReferenceEqualityComparer.Instance);
            foreach(var e in resources.Where(e=>Supports(e.Metric)))
            {
                decimal bonus=0;
                if(BlockTrigger.For(e) is {} trigger && trigger.Grants(e))
                    foreach(var part in modifiers[(trigger,e.RecordedRound,e.Metric)])
                    {
                        decimal used=consumed.GetValueOrDefault(part);
                        decimal applied=Math.Min(e.Amount-bonus,part.Amount-used);
                        if(applied<=0)continue;
                        consumed[part]=used+applied;
                        Add(new(part.Source.Owner,part.Original,part.PlayId),e.RecordedRound,e.Metric,"bonus",0,applied,recipient:e.RecipientId);
                        bonus+=applied;
                    }
                var recipient=e.Metric is "blockGained" or "blockAbsorbed" or "draw" or "energy" or "heal" or "stars" or "summon" ||
                    EffectMetrics.IsGain(e.Metric)?e.RecipientId:null;
                Settle(new(e.Source.Owner,e.Original,e.PlayId,e.SourceInstanceId??""),e.RecordedRound,e.Metric,e.Amount,bonus,
                    recipient:recipient is {Length:>0} && battle.Players.Exists(p=>p.Id==recipient)?recipient:null);
            }
            if(battle.Rounds==null)continue;
            var drawn=resources.Where(e=>e.Metric=="draw" && (e.RecipientId??e.Source.Owner)==player).ToList();
            decimal missing=drawn.Where(e=>e.RecordedRound==null).Sum(e=>e.Amount);
            var counts=drawn.ToLookup(e=>e.RecordedRound);
            foreach(var turn in battle.Rounds.Where(t=>!t.Partial))
            {
                if(!turn.Players.TryGetValue(player,out var totals))continue;
                decimal remaining=Math.Max(0,totals.Drawn-counts[turn.Number].Sum(e=>e.Amount));
                decimal used=Math.Min(missing,remaining);
                missing-=used;
                remaining-=used;
                if(remaining>0)Add(new(player,NaturalDraw,""),turn.Number,"draw","own",remaining,remaining);
            }
        }
        return book;
    }

    // Earlier ledgers only saved the recipient in team support. A support
    // share can describe a modifier, so require an exact, unambiguous match.
    private static void RestoreRecipients(BattleReport battle,List<UtilityEffect> effects)
    {
        if(battle.TeamSupport.Count==0 || !effects.Exists(e=>e.RecipientId==null && e.Metric is "blockGained" or "blockAbsorbed"))return;
        var support=battle.TeamSupport.Where(s=>s.IsRecorded && s.Kind is "block" or "prevented")
            .ToLookup(s=>(s.GiverId,s.Source,s.SourcePlayId,s.Round,s.ContributionMetric));
        var groups=effects.Select((e,i)=>(e,i)).Where(x=>x.e.RecordedRound!=null &&
            x.e.Metric is "blockGained" or "blockAbsorbed" or "blockBonus" or "blockBonusAbsorbed")
            .GroupBy(x=>(x.e.Source.Owner,x.e.Original,x.e.PlayId,x.e.RecordedRound!.Value,
                Metric:(string?)(x.e.Metric switch {"blockBonus"=>"blockGained","blockBonusAbsorbed"=>"blockAbsorbed",_=>x.e.Metric})));
        foreach(var group in groups)
        {
            if(group.Count()!=1)continue;
            var (effect,index)=group.First();
            if(effect.RecipientId!=null || effect.Metric!=group.Key.Metric)continue;
            if(BlockTrigger.For(effect) is {} trigger && effects.Exists(e=>e.Metric is "blockBonus" or "blockBonusAbsorbed" &&
                BlockTrigger.For(e)==trigger))continue;
            var matches=support[group.Key].ToList();
            if(matches.Count==0 || matches.Sum(s=>s.Amount)!=effect.Amount ||
                matches.Any(s=>s.RecipientId!=matches[0].RecipientId))continue;
            effects[index]=effect with {RecipientId=matches[0].RecipientId};
        }
    }
}
