using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal enum PlayLink { Direct,Created,Extra }

// A linked play can appear under different providers. Keep evidence on the
// result so the source ranking can count a hit or an activation once.
internal readonly record struct PlayOutcome(CardPlayReport Play,string Metric,decimal Amount,int? Round,
    HitReport? Hit=null,Contribution? Share=null,int Activation=0,DarkChargePart? Charge=null,BlockTrigger? Block=null);

internal static class PlayOutcomes
{
    internal static IEnumerable<PlayOutcome> Read(BattleReport battle,IEnumerable<CardPlayReport> targets,
        Func<string,IEnumerable<UtilityEffect>> observed,PlayLink link)
    {
        var plays=targets.Where(p=>p.Id.Length>0 && p.PlayerId.Length>0).GroupBy(p=>(p.PlayerId,p.Id))
            .Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.First());
        if(plays.Count==0)yield break;
        bool direct=link==PlayLink.Direct;
        var bonuses=new Dictionary<CardPlayReport,decimal>();
        foreach(var hit in battle.Hits)
        {
            foreach(var part in hit.Contributions)
                if(part.Amount!=0 && plays.TryGetValue((part.PlayerId,part.PlayId),out var provider) &&
                    (!direct || part.Source==provider.CardId))
                {
                    bonuses[provider]=bonuses.GetValueOrDefault(provider)+part.Amount;
                    yield return new(provider,"bonus",part.Amount,hit.Round);
                }
            if(hit.DamageOwners.Count>0)
            {
                foreach(var part in hit.DamageOwners)
                {
                    if(part.Amount<=0)continue;
                    if(plays.TryGetValue((part.PlayerId,part.PlayId),out var owner) && (!direct || part.Source==owner.CardId))
                        yield return new(owner,"damage",part.Amount,hit.Round,hit,part);
                    // An attack made by a generated card can apply Doom through a persistent power.
                    if(link!=PlayLink.Created || !EffectMetrics.IsDoom(hit.Source))continue;
                    var origin=EffectOrigin.FromHit(hit,part);
                    if(plays.TryGetValue((origin.TriggerPlayerId,origin.TriggerPlayId),out var trigger) &&
                        trigger!=owner && trigger.CardId==origin.Trigger)
                        yield return new(trigger,"damage",part.Amount,hit.Round,hit,part);
                }
                continue;
            }
            var key=(hit.PlayerId,hit.PlayId);
            if(link==PlayLink.Created && hit.PlayId.Length==0)
                key=(hit.TriggerPlayerId.Length>0?hit.TriggerPlayerId:hit.PlayerId,hit.TriggerPlayId);
            if(plays.TryGetValue(key,out var play) && (direct?hit.Source==play.CardId:hit.Blocked+hit.HpLoss>0))
                yield return new(play,"damage",hit.Blocked+hit.HpLoss,hit.Round,hit);
        }
        // Some archives have bonus totals with no per-hit breakdown.
        foreach(var entry in battle.Entries.Where(e=>e.Metric=="bonus" && e.Amount>0))
        {
            if(!plays.TryGetValue((entry.PlayerId,entry.PlayId),out var play) || entry.Source!=play.CardId)continue;
            decimal covered=Math.Min(bonuses.GetValueOrDefault(play),entry.Amount);
            bonuses[play]=bonuses.GetValueOrDefault(play)-covered;
            if(EffectMetrics.Uncovered(entry.Amount,covered)>0)
                yield return new(play,"bonus",entry.Amount-covered,null);
        }
        foreach(string player in plays.Keys.Select(k=>k.PlayerId).Distinct())
        {
            var effects=observed(player).Where(e=>e.Battle==battle &&
                e.Metric is not ("receivedGenerated" or "receivedCard" or "receivedExhaust" or "selfExhaust" or "receivedTransform") &&
                (link!=PlayLink.Created || e.Metric!="generated"));
            foreach(var group in effects.GroupBy(e=>e.Change is {Metric:"cardReplayed"} c?c.SourcePlayId:e.PlayId))
            {
                if(!plays.TryGetValue((player,group.Key),out var play))continue;
                if(!direct)
                    foreach(var (hit,share,amount,charge) in OrbProjection.LinkedHits(group,play))
                        if(link!=PlayLink.Created || share!=null || hit.PlayId.Length>0 || hit.TriggerPlayId!=play.Id ||
                            (hit.TriggerPlayerId.Length>0?hit.TriggerPlayerId:hit.PlayerId)!=player)
                            yield return new(play,"damage",amount,hit.Round,hit,share,Charge:charge);
                // A trigger ID alone cannot turn a relic payout into the card's
                // own resource gain. Orb evidence has a separate activation link.
                var eligible=group.Where(e=>!DeckContributions.IsDamage(e.Metric) &&
                    (e.Source.Id==play.CardId || !direct && e.Orb!=null) &&
                    (!direct || EffectMetrics.IsDirectResult(e.Metric)));
                foreach(var round in ContributionTrend.ByRound(eligible))
                foreach(var (metric,amount,activation,block) in OrbProjection.Outcomes(round))
                    if(amount!=0)yield return new(play,metric,amount,round.Key,Activation:activation,Block:block);
            }
        }
    }
}
