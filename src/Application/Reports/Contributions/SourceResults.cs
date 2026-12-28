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
    internal readonly record struct Result(BattleReport Battle,int? Round,string Metric,string Kind,
        decimal Actual,decimal Credit,string Play)
    {
        internal decimal Value(bool credit)=>credit?Credit:Actual;
    }
    internal readonly List<Result> Lines=[];
    internal static bool Supports(string metric)=>metric is "damage" or "blockGained" or "blockAbsorbed"
        or "draw" or "energy" or "heal" or "stars" or "summon" or "summonLost" or "petHeal" or "damagePrevented"
        || EffectMetrics.IsGain(metric);
    internal decimal Amount(string metric,bool credit)=>Lines.Where(l=>l.Metric==metric).Sum(l=>l.Value(credit));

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
            var ids=new Dictionary<string,string>();
            string Canonical(string id)
            {
                if(!ids.TryGetValue(id,out var result))ids[id]=result=SourceIdentity.Relic(battle,player,id)??
                    SourceIdentity.CardSource(battle,player,id);
                return result;
            }
            void Add(PlayAttribution.Source source,int? round,string metric,string kind,decimal actual,decimal credit)
            {
                if(source.Owner!=player || actual==0 && credit==0)return;
                string id=Canonical(SourceIdentity.Known(source.Id)?source.Id:"UNKNOWN");
                var row=lookup?.Invoke(id,source.Play,source.Instance,null)??unknown.GetValueOrDefault((battle,id));
                var key=new Key(UtilitySource.For(player,id,row),row);
                if(!book.TryGetValue(key,out var results))book[key]=results=new();
                results.Lines.Add(new(battle,round,metric,kind,actual,credit,source.Play));
            }

            void Settle(PlayAttribution.Source source,int? round,string metric,decimal amount,decimal bonus,
                string kind="own",HitReport? hit=null)
            {
                // A marginal estimate can overlap another awarded modifier. Only
                // the remaining settlement may be reassigned to the upgrader.
                if(amount>bonus && upgrades.Share(source,metric,amount,hit) is {} upgrade)
                {
                    decimal share=Math.Min(upgrade.Amount,amount-bonus);
                    Add(upgrade.Provider,round,metric,"bonus",0,share);
                    bonus+=share;
                }
                var (target,reason)=PlayAttribution.Resolve(links,source,kind);
                if(target==source)Add(source,round,metric,reason,amount,amount-bonus);
                else
                {
                    Add(source,round,metric,kind,amount,0);
                    Add(target,round,metric,reason,0,amount-bonus);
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
                    decimal bonus=0;
                    if(part==null)
                        foreach(var modifier in hit.Contributions)
                        {
                            if(modifier.Amount<=0 || modifier.PlayerId.Length==0)continue;
                            decimal applied=Math.Min(amount-bonus,modifier.Amount);
                            Add(new(modifier.PlayerId,modifier.Source,modifier.PlayId),hit.Round,"damage","bonus",0,applied);
                            bonus+=applied;
                        }
                    Settle(new(origin.PlayerId,origin.Source,origin.PlayId),hit.Round,"damage",amount,bonus,
                        CardBreakdown.IsIndirect(hit,origin.Source)?"indirect":"own",part==null?hit:null);
                }
                if(hit.DamageOwners.Count==0)Hit(null);
                else foreach(var part in hit.DamageOwners)Hit(part);
            }
            foreach(var entry in battle.Entries.Where(e=>e.PlayerId==player && e.Metric=="damage"))
            {
                var key=(player,entry.Source);
                decimal used=Math.Min(entry.Amount,covered.GetValueOrDefault(key));
                covered[key]=covered.GetValueOrDefault(key)-used;
                if(EffectMetrics.Uncovered(entry.Amount,used)>0)
                    Settle(new(player,entry.Source,entry.PlayId),null,"damage",entry.Amount-used,0);
            }
            // Work from the ledger, never from generated/triggered follow-up totals.
            var resources=battle.Entries.Where(e=>e.Metric!="damage" && (Supports(EffectMetrics.ResultMetric(e.Metric)) ||
                e.Metric is "blockBonus" or "blockBonusAbsorbed")).SelectMany(e=>
                Split(new(battle,new(e.PlayerId,e.Source),e.Source,EffectMetrics.ResultMetric(e.Metric),e.Amount,e.Trigger,e.TriggerPlayerId,
                    e.PlayId,e.TriggerPlayId,Timing:e.Timing,SourceInstanceId:e.SourceInstanceId,
                    AppliedByRound:e.AppliedByRound,RecipientId:e.RecipientId))).ToList();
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
                        Add(new(part.Source.Owner,part.Original,part.PlayId),e.RecordedRound,e.Metric,"bonus",0,applied);
                        bonus+=applied;
                    }
                Settle(new(e.Source.Owner,e.Original,e.PlayId,e.SourceInstanceId??""),e.RecordedRound,e.Metric,e.Amount,bonus);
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
}
