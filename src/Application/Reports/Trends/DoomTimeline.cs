using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// A payout already has a settled amount for every surviving share. Only its position on the chart can change.
internal sealed class DoomTimeline
{
    internal sealed record Slice(HitReport Hit,Contribution? Share,int? Applied,decimal Amount)
    {
        internal int? Turn=>Applied??Hit.Round;
    }
    internal sealed class Fight
    {
        internal readonly List<Slice> Slices=[];
        internal readonly List<ContributionTrend.Sample> Layers=[];
        internal readonly Dictionary<int,decimal> Applied=[],Settled=[],Stacks=[];
        internal decimal Unlocated;
        internal bool HasData=>Slices.Count>0 || Layers.Count>0 || Unlocated>0;
        internal bool Moved=>Slices.Any(s=>s.Turn!=s.Hit.Round);
        internal bool Unknown=>Slices.Any(s=>s.Applied==null);
        internal decimal Shift(int turn)=>Applied.GetValueOrDefault(turn)-Settled.GetValueOrDefault(turn);
        internal decimal? Value(int? turn,bool stacks,bool settlement)
        {
            if(stacks && Layers.Count==0 && HasData)return null;
            if(turn==null)return stacks?Layers.Sum(s=>s.Amount):Slices.Sum(s=>s.Amount)+Unlocated;
            var values=stacks?Stacks:settlement?Settled:Applied;
            if(values.Count==0 && (stacks?Layers.Count>0:Slices.Count>0 || Unlocated>0))return null;
            return values.GetValueOrDefault(turn.Value);
        }
    }

    private readonly Dictionary<BattleReport,Fight> fights=[];
    private readonly Dictionary<Contribution,int> turns=[];
    internal Fight this[BattleReport battle]=>fights[battle];
    internal int? Turn(HitReport hit,Contribution? share)=>
        share!=null && turns.TryGetValue(share,out int round)?round:hit.Round;

    internal static DoomTimeline ForPlayers(IEnumerable<BattleReport> battles,Func<string,bool> include)
    {
        var result=new DoomTimeline();
        foreach(var battle in battles)result.Read(battle,o=>include(o.PlayerId),(o,_)=>include(o.PlayerId));
        return result;
    }

    internal static DoomTimeline ForSource(IEnumerable<BattleReport> battles,UtilitySource source,DeckContributions? card,
        IReadOnlyList<UtilityEffect> effects)=>ForSources(battles,source,card==null?[]:[card],effects);

    internal static DoomTimeline ForSources(IEnumerable<BattleReport> battles,UtilitySource source,
        IReadOnlyList<DeckContributions> cards,IReadOnlyList<UtilityEffect> effects)
    {
        var result=new DoomTimeline();
        var outcomes=cards.Count>0?cards.SelectMany(c=>c.DamageOutcomes):ContributionTrend.AdditionalDamage(source,null,effects);
        var linked=outcomes.Where(e=>e.OutcomeHit!=null && EffectMetrics.IsDoom(e.OutcomeHit.Source))
            .Select(e=>e.OutcomeShare).OfType<Contribution>().ToHashSet();
        foreach(var battle in battles)
        {
            bool Matches(string owner,string id,string play)
            {
                if(owner!=source.Owner || id.Length==0)return false;
                if(cards.Count==0)return id==source.Id || RelicProjection.Id(battle,owner,id)==source.Id;
                string model=DeckProjection.CardSource(battle,owner,id);
                return cards.Any(c=>c.Row.Matches(battle,model,play));
            }
            bool Own(EffectOrigin o)=>Matches(o.PlayerId,o.Source,o.PlayId) ||
                cards.Count>0 && Matches(o.TriggerPlayerId,o.Trigger,o.TriggerPlayId);
            // A generated attack can apply a power's stacks even if nothing has executed yet.
            var generated=new HashSet<(string Player,string Play)>();
            if(battle.Entries.Any(e=>e.Metric==EffectMetrics.DoomStacks) && battle.GeneratedCards.Count>0)
                foreach(var (key,link) in GeneratedOutcomes.LinkedPlays(battle,source.Owner))
                    if(link.Created is {} g && Matches(g.PlayerId,g.Source,g.PlayId))generated.Add(key);
            result.Read(battle,o=>Own(o) || generated.Contains((o.PlayerId,o.PlayId)) ||
                generated.Contains((o.TriggerPlayerId,o.TriggerPlayId)),(o,share)=>Own(o) || share!=null && linked.Contains(share));
        }
        return result;
    }

    private void Read(BattleReport battle,Func<EffectOrigin,bool> countsLayer,Func<EffectOrigin,Contribution?,bool> countsHit)
    {
        var fight=fights[battle]=new();
        var known=new Dictionary<EffectOrigin,int?>();
        var rounds=battle.Rounds?.Select(r=>r.Number).ToHashSet();
        decimal booked=0;
        foreach(var e in battle.Entries.Where(e=>e.Metric is EffectMetrics.DoomStacks or "effectiveDoom"))
        {
            var origin=new EffectOrigin(e.PlayerId,e.Source,e.PlayId,e.TriggerPlayerId,e.Trigger,e.TriggerPlayId);
            if(e.Metric=="effectiveDoom")
            {
                if(countsHit(origin,null))booked+=e.Amount;
                continue;
            }
            bool include=countsLayer(origin);
            foreach(var row in ContributionTrend.Applications(battle,origin,e.Timing,e.Metric,e.Amount,e.AppliedByRound))
            {
                // Old saves can combine several applications into a single balance.
                if(!known.TryAdd(origin,row.Round) && known[origin]!=row.Round)known[origin]=null;
                if(!include)continue;
                fight.Layers.Add(row);
                Add(fight.Stacks,row.Round,row.Amount);
            }
        }
        foreach(var hit in battle.Hits.Where(h=>EffectMetrics.IsDoom(h.Source)))
        {
            if(hit.DamageOwners.Count==0)Record(hit,null);
            else foreach(var part in hit.DamageOwners)Record(hit,part);
        }

        // A generated card's payout belongs to the generator's chart, but only the
        // actual provider has a ledger entry. A missing entry cannot cancel a paid share.
        fight.Unlocated=Math.Max(0,EffectMetrics.Uncovered(booked,fight.Slices.Sum(s=>s.Amount)));

        void Record(HitReport hit,Contribution? part)
        {
            var origin=EffectOrigin.FromHit(hit,part);
            if(!countsHit(origin,part))return;
            int? applied=part?.AppliedRound??known.GetValueOrDefault(origin);
            if(part==null || applied is not >0 || hit.Round is not >0 || applied>hit.Round ||
                rounds is {Count:>0} && !rounds.Contains(applied.Value))applied=null;
            if(applied is int turn && part!=null)turns[part]=turn;
            var slice=new Slice(hit,part,applied,part?.Amount??hit.Blocked+hit.HpLoss);
            fight.Slices.Add(slice);
            Add(fight.Applied,slice.Turn,slice.Amount);
            Add(fight.Settled,hit.Round,slice.Amount);
        }
        static void Add(Dictionary<int,decimal> values,int? round,decimal amount)
        {
            if(round is >0)values[round.Value]=values.GetValueOrDefault(round.Value)+amount;
        }
    }
}
