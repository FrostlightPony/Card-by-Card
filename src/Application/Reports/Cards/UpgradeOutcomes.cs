using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed record UpgradeUse(BattleReport Battle,CardChangeReport Change,bool Complete,List<CardPlayReport> Plays,
    decimal? DamageBefore,decimal? DamageAfter)
{
    internal FollowUpPlay Follow(CardPlayReport play)=>new(Battle,play,1,DamageBefore,DamageAfter,Change.UpgradeStats,
        Battle.UtilityCaptureVersion>=UpgradeModifier.CaptureVersion);
}

// Only a delivered copy with the same instance and giving play can change the holder.
internal sealed class UpgradeTransfers(BattleReport battle)
{
    private readonly ILookup<(string,string,string,string),string> recipients=TeamSupportHistory.Cards(battle)
        .Where(e=>e.Kind=="cardGiven" && e.SourcePlayId.Length>0 && e.Card?.InstanceId.Length>0)
        .ToLookup(e=>(e.GiverId,e.SourcePlayId,e.Card!.InstanceId,e.Subject),e=>e.RecipientId);

    internal string? After(CardPlayReport play)
    {
        var ids=recipients[(play.PlayerId,play.Id,play.InstanceId,play.CardId)];
        string next=ids.FirstOrDefault()??play.PlayerId;
        return ids.All(id=>id==next)?next:null;
    }
}

internal static class UpgradeOutcomes
{
    // Only move a base change to the upgrade section if the same provider play
    // upgraded the same target. Independent growth remains visible on the main row.
    internal static Dictionary<string,decimal>? Basis(IReadOnlyDictionary<string,decimal> totals,IEnumerable<UtilityEffect> effects)
    {
        if(!totals.ContainsKey("cardUpgraded") ||
            !totals.ContainsKey("cardDamageIncrease") && !totals.ContainsKey("cardBlockIncrease"))return null;
        static (BattleReport,string,string,string,string,string,string) Key(BattleReport b,CardChangeReport c)=>
            (b,c.PlayerId,c.Source,c.PlayId,c.RecipientId,c.Card.CardId,c.Card.InstanceId);
        var upgrades=effects.Where(e=>e.Metric=="cardUpgraded" && e.Change is {} c && c.After>c.Before &&
            c.PlayId.Length>0 && c.RecipientId.Length>0 && c.Card.InstanceId.Length>0)
            .Select(e=>Key(e.Battle,e.Change!)).ToHashSet();
        return effects.Where(e=>e.Metric is "cardDamageIncrease" or "cardBlockIncrease" &&
                e.Change is {} c && c.After>c.Before && upgrades.Contains(Key(e.Battle,c)))
            .DistinctBy(e=>e.Change).GroupBy(e=>e.Metric).ToDictionary(g=>g.Key,g=>g.Sum(e=>e.Amount));
    }

    // Use the effects already resolved to this particular source row, including created cards and gifts.
    internal static List<UpgradeUse> For(IEnumerable<UtilityEffect> effects,BattleReport? current=null)=>Read(effects
        .Where(e=>e.Metric=="cardUpgraded" && e.Change!=null).Select(e=>(e.Battle,e.Change!)),current);

    internal static List<UpgradeUse> In(BattleReport battle)=>Read(battle.CardChanges.Select(c=>(battle,c)));

    private static List<UpgradeUse> Read(IEnumerable<(BattleReport Battle,CardChangeReport Change)> changesByBattle,
        BattleReport? current=null)
    {
        var result=new List<UpgradeUse>();
        foreach(var group in changesByBattle.Where(e=>e.Change.Metric=="cardUpgraded" && e.Change.After>e.Change.Before)
            .GroupBy(e=>e.Battle))
        {
            var battle=group.Key;
            var transformed=battle.CardChanges.Where(c=>c.Metric=="cardTransformed" && c.PlayId.Length>0 &&
                c.Card.InstanceId.Length>0).Select(c=>(c.PlayId,c.RecipientId,c.Card.InstanceId)).ToHashSet();
            var selected=group.Select(e=>e.Change).Where(c=>!transformed.Contains((c.PlayId,c.RecipientId,c.Card.InstanceId)));
            var order=battle.Plays.Select((p,i)=>(p,i)).ToLookup(x=>(x.p.PlayerId,x.p.Id));
            var plays=battle.Plays.Select((p,i)=>(p,i)).ToLookup(x=>x.p.InstanceId);
            var transfers=new UpgradeTransfers(battle);
            var changes=battle.CardChanges.ToLookup(c=>(c.RecipientId,c.Card.InstanceId));
            foreach(var change in selected.DistinctBy(c=>(c.RecipientId,c.Card.InstanceId,c.After,
                Missing:c.Card.InstanceId.Length==0?c:null)))
            {
                var key=(change.RecipientId,change.Card.InstanceId);
                var card=change.Card;
                var mutations=changes[key];
                var origins=order[(change.PlayerId,change.PlayId)];
                // A potion or relic can upgrade cards without playing one. New reports
                // record the exact boundary in the play log, even before the first play.
                int? start=change.PlaysAtUpgrade;
                if(start==null && change.PlayId.Length>0 && origins.Count()==1 && origins.First().p.CardId==change.Source)
                    start=origins.First().i+1;
                bool specific=key.RecipientId.Length>0 && card.InstanceId.Length>0 && card.CardId.Length>0 &&
                    card.UpgradeLevel==change.After && start>=0 && start<=battle.Plays.Count &&
                    change.PlayerId.Length>0 && SourceIdentity.Known(change.Source) &&
                    !mutations.Any(c=>c.Metric=="cardUpgraded" && c.After==change.After &&
                        (c.Source!=change.Source || c.PlayerId!=change.PlayerId || c.PlayId!=change.PlayId ||
                         c.Card.CardId!=card.CardId || c.Before!=change.Before || c.PlaysAtUpgrade!=change.PlaysAtUpgrade));
                bool complete=specific && !battle.JoinedMidCombat &&
                    battle.Rounds?.Exists(r=>r.Partial)!=true;
                var matched=new List<CardPlayReport>();
                if(specific)
                {
                    string holder=change.RecipientId;
                    foreach(var (p,index) in plays[card.InstanceId])
                    {
                        if(index<start || p.PlayerId!=holder || p.CardId!=card.CardId || p.UpgradeLevel!=change.After)continue;
                        if(p.Id.Length==0 || order[(p.PlayerId,p.Id)].Count()!=1 ||
                            p.Round>0 && change.Round>0 && p.Round<change.Round)
                        {
                            complete=false;
                            continue;
                        }
                        matched.Add(p);
                        if(transfers.After(p) is not {} next){complete=false;break;}
                        holder=next;
                    }
                }
                // An interrupted archive can still prove that a card was used.
                complete&=battle.Completed || ReferenceEquals(battle,current) || matched.Count>0;
                if(battle.TracksCardDamage)
                {
                    result.Add(new(battle,change,complete,matched,change.UpgradeDamage?.Before,change.UpgradeDamage?.After));
                    continue;
                }
                // Legacy reports prove a change only with a single matching base write.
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
    decimal? DamageBefore=null,decimal? DamageAfter=null,List<UpgradeStat>? Stats=null,bool UseSettledUpgrade=false)
{
    internal UpgradeStat? Stat(string key)=>Stats?.Find(s=>s.Field==key) is {} stat &&
        Stats.TrueForAll(s=>s.Field!=key || s==stat)?stat:null;
}

internal sealed class FollowUpResult
{
    internal readonly Dictionary<string,decimal> Amounts=new();
    internal decimal Plays;
    internal int Hits,EstimatedHits;
    internal decimal EstimatedDamage;
    private void Add(string metric,decimal value)
    {
        Amounts[metric]=Amounts.GetValueOrDefault(metric)+value;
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
            var absorbed=new Dictionary<FollowUpPlay,List<(int? Round,decimal Amount)>>();
            foreach(var outcome in PlayOutcomes.Read(battle,selected.Values.Select(x=>x.Play),
                player=>UtilityProjection.Observed(battle,player,index),PlayLink.Direct))
            {
                var v=selected[(outcome.Play.PlayerId,outcome.Play.Id)];
                var result=indexed[v];
                decimal amount=outcome.Amount*v.Share;
                result.Add(outcome.Metric,amount);
                settled?.Invoke(v,outcome.Round,outcome.Metric,amount);
                if(outcome.Metric=="blockAbsorbed" && v.Stats!=null)
                {
                    if(!absorbed.TryGetValue(v,out var turns))absorbed[v]=turns=[];
                    turns.Add((outcome.Round,amount));
                }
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
            foreach(var row in selected.Values.Where(v=>v.Stats!=null))
            {
                var result=indexed[row];
                void Credit(string metric,decimal value,int? round)
                {
                    result.Add(metric,value);
                    settled?.Invoke(row,round,metric,value);
                }
                void Savings(string field,int? paid,string metric)
                {
                    if(paid>=0 && row.Stat(field) is {} cost && cost.After==paid && cost.Before>cost.After)
                        Credit(metric,(cost.Before-cost.After)*row.Share,row.Play.Round);
                }
                Savings("$energy",row.Play.PaidEnergy,"upgradeEnergy");
                Savings("$stars",row.Play.PaidStars,"upgradeStars");
                if(row.Stat("$allEnemies") is {Before:0,After:1} && row.Play.ExpandedHits is {} expanded)
                    foreach(var hit in expanded.Where(h=>h.Count>0))
                    {
                        Credit("extraTargets",hit.Count*row.Share,row.Play.Round);
                        if(hit.Damage is >=0 and {} damage)Credit("extraTargetDamage",damage*row.Share,row.Play.Round);
                    }
                if(BlockGain(row,result.Amounts.GetValueOrDefault("blockGained")) is not {} block)continue;
                Credit("upgradeBlock",block.Extra,row.Play.Round);
                if(!block.Uniform || !absorbed.TryGetValue(row,out var used) || used.Sum(t=>t.Amount)>block.Gained)continue;
                foreach(var part in used)
                    Credit("upgradeAbsorbed",part.Amount*block.Extra/block.Gained,part.Round);
            }
        }
        return indexed;
    }

    // Absorption belongs to the play. Split it only if every grant has the same upgrade share.
    internal static (decimal Extra,decimal Gained,bool Uniform)? BlockGain(FollowUpPlay row,decimal gained)
    {
        if(gained<=0 || row.Stat("Block") is not {} stat || stat.Before<0 || stat.After<=stat.Before ||
            row.Play.BlockGrants is not {Count:>0} grants)return null;
        decimal total=0,extra=0;
        bool uniform=true;
        foreach(var g in grants)
        {
            if(g.Base!=stat.After || g.Gained<=0 || g.Multiplier<0 || g.Gained>Math.Floor(g.Modified))return null;
            if(row.UseSettledUpgrade && g.UpgradeCredit==null)return null;
            decimal increase=row.UseSettledUpgrade?g.UpgradeCredit!.Value:
                Math.Max(0,g.Gained-Math.Max(0,Math.Floor(g.Modified-(stat.After-stat.Before)*g.Multiplier)));
            if(increase<0 || increase>g.Gained)return null;
            uniform&=increase*total==extra*g.Gained;
            total+=g.Gained;
            extra+=increase;
        }
        return total*row.Share==gained?(extra*row.Share,gained,uniform):null;
    }

    // Hold the recorded modifiers fixed, replay the unupgraded base and cap at actual settled damage.
    internal static decimal? Estimate(HitReport hit,FollowUpPlay row)
    {
        if(row.UseSettledUpgrade)return hit.UpgradeCredit;
        if(hit.AttributionStatus!="complete" || hit.OrbActivationId!=0 || hit.Raw is not {} raw || hit.Modified==null ||
            (row.Battle.TracksCardDamage?hit.CardDamageBase:raw) is not {} basis || raw<basis)return null;
        decimal delta=0;
        if(row.DamageBefore is decimal before && row.DamageAfter is decimal after)
        {
            if(before<0 || after<before || basis!=after)return null;
            delta=after-before;
        }
        if(row.Stats!=null && hit.GrowthSteps is {} steps)
        {
            decimal remaining=raw-basis;
            foreach(var step in steps)
            {
                if(step.Count<=0 || step.Amount<=0 || step.Amount>remaining/step.Count)return null;
                remaining-=step.Amount*step.Count;
                if(row.Stat(step.Field) is {} stat && stat.After==step.Amount && stat.Before>=0 && stat.After>stat.Before)
                    delta+=(stat.After-stat.Before)*step.Count;
            }
        }
        return delta>0?HitIncrement.FromBase(hit,raw-delta,raw,allowCap:true):null;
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
