using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed record UpgradeUse(BattleReport Battle,CardChangeReport Change,bool Complete,List<CardPlayReport> Plays,
    decimal? DamageBefore,decimal? DamageAfter);

internal static class UpgradeOutcomes
{
    // Use the effects already resolved to this particular source row, including created cards and gifts.
    internal static List<UpgradeUse> For(IEnumerable<UtilityEffect> effects)
    {
        var result=new List<UpgradeUse>();
        foreach(var group in effects.Where(e=>e.Metric=="cardUpgraded" && e.Change is {Metric:"cardUpgraded"} c &&
            c.After>c.Before).GroupBy(e=>e.Battle))
        {
            var battle=group.Key;
            var selected=group.Select(e=>e.Change!).Distinct();
            var order=battle.Plays.Select((p,i)=>(p,i)).ToLookup(x=>(x.p.PlayerId,x.p.Id));
            var plays=battle.Plays.Select((p,i)=>(p,i)).ToLookup(x=>(x.p.PlayerId,x.p.InstanceId));
            var changes=battle.CardChanges.ToLookup(c=>(c.RecipientId,c.Card.InstanceId));
            foreach(var change in selected.DistinctBy(c=>(c.RecipientId,c.Card.InstanceId,c.After,
                Missing:c.Card.InstanceId.Length==0?c:null)))
            {
                var key=(change.RecipientId,change.Card.InstanceId);
                var card=change.Card;
                var mutations=changes[key];
                var origins=order[(change.PlayerId,change.PlayId)];
                bool specific=key.RecipientId.Length>0 && card.InstanceId.Length>0 && card.CardId.Length>0 &&
                    card.UpgradeLevel==change.After && change.PlayId.Length>0 && origins.Count()==1 &&
                    origins.First().p.CardId==change.Source &&
                    !mutations.Any(c=>c.Metric=="cardUpgraded" && c.After==change.After &&
                        (c.Source!=change.Source || c.PlayerId!=change.PlayerId || c.PlayId!=change.PlayId ||
                         c.Card.CardId!=card.CardId || c.Before!=change.Before));
                bool complete=specific && battle.Completed && !battle.JoinedMidCombat &&
                    battle.Rounds?.Exists(r=>r.Partial)!=true;
                var matched=new List<CardPlayReport>();
                if(specific)
                {
                    int start=origins.First().i;
                    foreach(var (p,index) in plays[key])
                    {
                        if(index<=start || p.CardId!=card.CardId || p.UpgradeLevel!=change.After)continue;
                        if(p.Id.Length==0 || order[(p.PlayerId,p.Id)].Count()!=1 ||
                            p.Round>0 && change.Round>0 && p.Round<change.Round)
                        {
                            complete=false;
                            continue;
                        }
                        matched.Add(p);
                    }
                }
                // An unrelated buff on that card can change the base again. Never reuse its difference.
                var amounts=mutations.Where(c=>c.Metric is "cardDamageIncrease" or "cardDamageDecrease").ToList();
                var basis=amounts.Count==1 && amounts[0] is {} mod && mod.After>mod.Before &&
                    mod.PlayerId==change.PlayerId && mod.PlayId==change.PlayId && mod.Source==change.Source &&
                    mod.Card.CardId==card.CardId?mod:null;
                result.Add(new(battle,change,complete,matched,basis?.Before,basis?.After));
            }
        }
        return result;
    }
}

// This is a read-only view of the recipient's results. It never writes into a provider's totals.
internal sealed record FollowUpPlay(BattleReport Battle,CardPlayReport Play,decimal Share=1,
    decimal? DamageBefore=null,decimal? DamageAfter=null);

internal sealed class FollowUpResult
{
    internal readonly Dictionary<string,decimal> Amounts=new();
    internal decimal Plays;
    internal int Hits,EstimatedHits;
    internal decimal EstimatedDamage;
    private void Add(string metric,decimal value)
    {
        if(value!=0)Amounts[metric]=Amounts.GetValueOrDefault(metric)+value;
    }

    internal static FollowUpResult For(IEnumerable<FollowUpPlay> records)=>Combine(Index(records).Values);

    internal static FollowUpResult Combine(IEnumerable<FollowUpResult> results)
    {
        var total=new FollowUpResult();
        foreach(var result in results)
        {
            total.Plays+=result.Plays;
            total.Hits+=result.Hits;
            total.EstimatedHits+=result.EstimatedHits;
            total.EstimatedDamage+=result.EstimatedDamage;
            foreach(var (key,value) in result.Amounts)total.Add(key,value);
        }
        return total;
    }

    // One pass over a battle's hits and entries serves every expanded target and turn.
    internal static Dictionary<FollowUpPlay,FollowUpResult> Index(IEnumerable<FollowUpPlay> records,
        Action<FollowUpPlay,int?,string,decimal>? settled=null)
    {
        var indexed=new Dictionary<FollowUpPlay,FollowUpResult>();
        foreach(var group in records.GroupBy(v=>v.Battle))
        {
            var battle=group.Key;
            var byId=battle.Plays.ToLookup(p=>(p.PlayerId,p.Id));
            var selected=new Dictionary<(string,string),FollowUpPlay>();
            foreach(var row in group)
            {
                var play=row.Play;
                var key=(play.PlayerId,play.Id);
                if(play.Id.Length==0 || play.PlayerId.Length==0 || byId[key].Count()!=1 ||
                    byId[key].First()!=play || row.Share is <=0 or >1 || !selected.TryAdd(key,row))continue;
                indexed.Add(row,new() {Plays=row.Share});
            }
            var index=new BattleReportIndex(battle);
            foreach(var outcome in PlayOutcomes.Read(battle,selected.Values.Select(x=>x.Play),
                player=>UtilityProjection.Observed(battle,player,index),PlayLink.Direct))
            {
                var v=selected[(outcome.Play.PlayerId,outcome.Play.Id)];
                var result=indexed[v];
                decimal amount=outcome.Amount*v.Share;
                result.Add(outcome.Metric,amount);
                settled?.Invoke(v,outcome.Round,outcome.Metric,amount);
                if(outcome.Hit is not {} hit || outcome.Share!=null)continue;
                result.Hits++;
                settled?.Invoke(v,hit.Round,"hits",1);
                if(Estimate(hit,v) is {} gain)
                {
                    settled?.Invoke(v,hit.Round,"gain",gain*v.Share);
                    result.EstimatedHits++;
                    result.EstimatedDamage+=gain*v.Share;
                }
            }
        }
        return indexed;
    }

    // Hold the recorded modifiers fixed, replay the unupgraded base and cap at actual settled damage.
    private static decimal? Estimate(HitReport hit,FollowUpPlay row)
    {
        if(row.DamageBefore is not decimal before || row.DamageAfter is not decimal after || before<0 || after<=before ||
            hit.AttributionStatus!="complete" || hit.OrbActivationId!=0 || hit.Raw!=after || hit.Modified==null)return null;
        return HitIncrement.FromBase(hit,before,after);
    }
}

internal static class HitIncrement
{
    // Replay only recorded, monotone operations. The actual hit is also an
    // upper bound, covering overkill and any limit on the target's HP loss.
    internal static decimal? FromBase(HitReport hit,decimal before,decimal after,bool allowCap=false)
    {
        try
        {
            foreach(var step in hit.Steps)
            {
                if(step.Operation=="+"){before+=step.Value;after+=step.Value;}
                else if(step.Operation=="×" && step.Value>=0){before*=step.Value;after*=step.Value;}
                else if(allowCap && step.Operation=="min")
                {
                    before=Math.Min(before,step.Value);
                    after=Math.Min(after,step.Value);
                }
                else return null;
            }
            decimal actual=hit.HpLoss+hit.Blocked;
            if(after!=hit.Modified || actual<0 || actual>Math.Floor(after))return null;
            return Math.Max(0,actual-Math.Max(0,Math.Floor(before)));
        }
        catch(OverflowException){return null;}
    }
}
