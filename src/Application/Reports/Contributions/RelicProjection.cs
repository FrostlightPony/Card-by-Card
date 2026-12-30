using System;
using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Core;

public static class RelicProjection
{
    // A map result includes post-combat rewards. The inventory or an observed effect
    // can establish that the owner already had the relic during a fight on that floor.
    internal static (int Floor,int Room)? FirstCombatPosition(string owner,string relic,IEnumerable<RouteNodeReport> route,
        IEnumerable<BattleReport> battles,IEnumerable<BattleReport> observed)
    {
        var acquired=route.Where(n=>n.Players.Any(p=>p.PlayerId==owner && p.Results.Any(r=>
            r.Kind is ("RelicsGained" or "BoughtRelics") && r.Amount>0 && SourceIdentity.CanonicalRelic(r.ModelId)==relic)));
        var held=battles.Where(b=>b.Players.Any(p=>p.Id==owner && p.Relics.Any(r=>SourceIdentity.CanonicalRelic(r.ModelId)==relic)));
        return acquired.Select(n=>(n.Floor+1,0))
            .Concat(held.Concat(observed).Select(b=>(b.Floor,b.RouteRoomIndex??0)))
            .Select(position=>((int,int)?)position).Min();
    }

    public static string? Id(BattleReport battle,string player,string source)
        => SourceIdentity.Relic(battle,player,source);

    internal static string? RangeId(IReadOnlyList<BattleReport> battles,string owner,string source)
    {
        if(source.StartsWith("RELIC.",StringComparison.Ordinal) || source.StartsWith("RELIC:",StringComparison.Ordinal))
            return SourceIdentity.CanonicalRelic(source);
        var ids=battles.Select(b=>Id(b,owner,source)).OfType<string>().Distinct().Take(2).ToList();
        return ids.Count==1?ids[0]:null;
    }

    internal static RelicReport? Held(BattleReport battle,string owner,string relic) =>
        battle.Players.Find(p=>p.Id==owner)?.Relics.Find(r=>SourceIdentity.CanonicalRelic(r.ModelId)==relic);

    // Older battles have an inventory but no in-combat intervals. Include the
    // whole recorded fight only when that owner actually had this relic.
    internal static int? HeldTurns(IReadOnlyList<BattleReport> battles,string owner,string relic)
    {
        int count=0;
        foreach(var battle in battles)
        {
            if(Held(battle,owner,relic) is not {} item)
            {
                if(battle.Entries.Any(e=>e.PlayerId==owner && (e.RelicId==relic || e.Source==relic)))return null;
                continue;
            }
            if(TurnRates.Team([battle]) is not int turns)return null;
            count+=item.HeldTurns==null?turns:TurnSpan.Count(item.HeldTurns);
        }
        return count;
    }

    public static IEnumerable<StatEntry> RoomEntries(RouteRoomReport room,string player)
    {
        foreach(var e in RoomContributions.Offers(room,player).Where(e=>!RoomContributions.IsCard(e.Source)))yield return e;
        foreach(var effect in room.RelicEffects.Concat(room.MapEffects.Where(e=>e.SourceInstanceId==null)).Where(e=>e.PlayerId==player))yield return effect;
        foreach(var change in room.RelicCardChanges.Where(c=>c.PlayerId==player))
            yield return new() {Source=change.Source,PlayerId=player,RecipientId=change.RecipientId,
                Metric=change.Metric,Amount=Math.Abs(change.After-change.Before)};
    }

    public static Dictionary<string,List<StatEntry>> Entries(BattleReport battle,string player) =>
        Entries(battle,player,ExtraPlay.Confirmed(battle).ToList());

    internal static Dictionary<string,List<StatEntry>> Entries(BattleReport battle,string player,List<ExtraPlay> extra)
    {
        var result=new Dictionary<string,List<StatEntry>>(StringComparer.Ordinal);
        foreach(var r in battle.Players.Find(p=>p.Id==player)?.Relics??[])
            if(r.ModelId.Length>0)result.TryAdd(SourceIdentity.CanonicalRelic(r.ModelId),[]);
        var cache=new Dictionary<string,string?>(StringComparer.Ordinal);
        string? Resolve(string source)
        {
            if(!cache.TryGetValue(source,out var id))cache[source]=id=Id(battle,player,source);
            return id;
        }
        var totals=new Dictionary<(string Id,string Metric),decimal>();
        void Add(string id,string metric,decimal amount,string trigger="",string triggerOwner="",string play="",string triggerPlay="",
            EffectTiming timing=EffectTiming.Unspecified, string? recipient=null,Dictionary<int,decimal>? applied=null)
        {
            if(amount==0)return;
            if(!result.TryGetValue(id,out var rows))result[id]=rows=[];
            rows.Add(new() {PlayerId=player,Source=id,Metric=metric,Amount=amount,Trigger=trigger,
                TriggerPlayerId=triggerOwner,PlayId=play,TriggerPlayId=triggerPlay,Timing=timing,RecipientId=recipient,AppliedByRound=applied});
            totals[(id,metric)]=totals.GetValueOrDefault((id,metric))+amount;
        }
        foreach(var e in battle.Entries.Where(e=>e.PlayerId==player && !ExtraPlay.IsMetric(e.Metric)))
        {
            var id=Resolve(e.Source);
            if(id==null && (e.TriggerPlayerId.Length==0 || e.TriggerPlayerId==player))id=Resolve(e.Trigger);
            if(id!=null)Add(id,EffectMetrics.ResultMetric(e.Metric),e.Amount,e.Trigger,e.TriggerPlayerId,e.PlayId,e.TriggerPlayId,e.Timing,e.RecipientId,e.AppliedByRound);
        }

        var evidence=new Dictionary<(string Id,string Metric),decimal>();
        void Count(string source,string metric,decimal value)
        {
            if(value<=0 || Resolve(source) is not {} id)return;
            evidence[(id,metric)]=evidence.GetValueOrDefault((id,metric))+value;
        }
        // Hit ledgers, individual card events and team-support records often describe
        // an action already in Entries. Each independent representation sets a lower bound.
        void FillGaps(bool fromTeam=false)
        {
            foreach(var (key,value) in evidence)
            {
                decimal covered=totals.GetValueOrDefault(key);
                if(fromTeam && key.Metric=="blockGained")covered+=totals.GetValueOrDefault((key.Id,"blockBonus"));
                if(fromTeam && key.Metric=="blockAbsorbed")covered+=totals.GetValueOrDefault((key.Id,"blockBonusAbsorbed"));
                decimal difference=EffectMetrics.Uncovered(value,covered);
                if(difference>0)Add(key.Id,key.Metric,difference);
            }
            evidence.Clear();
        }
        foreach(var hit in battle.Hits)
        {
            if(hit.DamageOwners.Count==0 && hit.PlayerId==player)Count(hit.Source,"damage",hit.Blocked+hit.HpLoss);
            foreach(var share in hit.DamageOwners.Where(c=>c.PlayerId==player))Count(share.Source,"damage",share.Amount);
            foreach(var c in hit.Contributions.Where(c=>c.PlayerId==player))
            {
                Count(c.Source,"bonus",c.Amount);
                if(hit.PlayerId.Length>0 && hit.PlayerId!=player)Count(c.Source,"assist",c.Amount);
            }
        }
        foreach(var g in battle.GeneratedCards.Where(g=>g.PlayerId==player))Count(g.Source,"generated",g.Amount);
        foreach(var c in ExtraPlay.Changes(battle,extra).Where(c=>c.PlayerId==player))
            Count(c.Source,c.Metric,ExtraPlay.IsMetric(c.Metric)?1:Math.Abs(c.After-c.Before));
        foreach(var e in battle.Exhausts.Select(e=>e.Resolve(battle)).Where(e=>e.SourcePlayerId==player || e.SourcePlayerId.Length==0 && e.PlayerId==player))
            Count(e.Source,"exhaust",1);
        FillGaps();
        // A legacy record may retain only a realized payout. Triggered damage and
        // effective Doom describe overlapping portions of the same damage total.
        foreach(var (id,rows) in result)
        {
            decimal payout=Math.Max(totals.GetValueOrDefault((id,"effectiveDoom")),totals.GetValueOrDefault((id,"triggeredDamage")));
            if(payout>0)Count(id,"damage",payout);
        }
        FillGaps();
        foreach(var e in TeamSupportHistory.Read(battle,extra).Where(e=>e.GiverId==player))
        {
            if(Resolve(e.Source) is {} relicId && !result.ContainsKey(relicId))result.Add(relicId,[]);
            if(e.ContributionMetric is {} metric)Count(e.Source,metric,e.Amount);
            if(e.Kind=="bonusDamage")Count(e.Source,"assist",e.Amount);
        }
        FillGaps(fromTeam:true);
        return result;
    }
}
