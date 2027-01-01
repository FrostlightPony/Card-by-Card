using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// A generator and a trigger can both lead to the same native settlement.
// Keep both links for browsing. Its numeric results enter each source summary once.
internal sealed record OrbEvidence(OrbInstanceReport? Orb,OrbSettlement? Settlement,
    OrbSlotChangeReport? Slot,OrbCause? Cause);

internal static class OrbProjection
{
    internal const string Passive="orbPassive",Evoke="orbEvoke",Damage="orbDamage",Gained="orbBlockGained",
        Absorbed="orbBlockAbsorbed",Energy="orbEnergy",Charge="orbCharge",SlotsGained="orbSlotsGained",SlotsLost="orbSlotsLost";
    internal static readonly string[] Metrics=[Passive,Evoke,Damage,Gained,Absorbed,Energy,Charge,SlotsGained,SlotsLost];

    internal sealed record Payout(BattleReport Battle,OrbSettlement Settlement,decimal Amount);

    // A single activation can hit several targets. The generator and the trigger
    // are links to that activation, never two damage events.
    internal static IEnumerable<Payout> DamageByOrb(IEnumerable<BattleReport> battles,UtilitySource source,int? round)
    {
        foreach(var battle in battles)
        foreach(var settlement in OrbHistory.Settlements(battle))
        {
            if(settlement.Orb.PlayerId!=source.Owner || settlement.Orb.ModelId!=source.Id)continue;
            var amount=settlement.Hits.Where(h=>h.PlayerId==source.Owner && h.Source==source.Id &&
                (round==null || (h.Round??settlement.Activation.Round)==round)).Sum(h=>h.Blocked+h.HpLoss);
            if(amount>0)yield return new(battle,settlement,amount);
        }
    }

    internal enum DamageRole { Channel, Evoke, Passive, Both, Charge }

    // Two card variants may show different roles in the very same hit. Keep
    // their individual amounts, but count the hit only once in a combined row.
    internal static decimal Overlap(IReadOnlyList<DeckContributions> cards,int round=0,
        Action<BattleReport,HitReport,decimal>? onOverlap=null)
    {
        if(cards.Count<2)return 0;
        Dictionary<HitReport,decimal>? credited=null;
        HashSet<(HitReport,DarkChargePart)>? parts=null;
        decimal duplicate=0;
        void Add(BattleReport battle,HitReport hit,decimal amount,DarkChargePart? part=null)
        {
            if(hit.OrbActivationId<=0 || round>0 && hit.Round!=round)return;
            if(part==null || (parts??=[]).Add((hit,part)))
            {
                credited??=new();
                decimal sum=credited.GetValueOrDefault(hit)+amount;
                credited[hit]=Math.Min(sum,hit.Blocked+hit.HpLoss);
                amount=sum-credited[hit];
            }
            if(amount<=0)return;
            duplicate+=amount;
            onOverlap?.Invoke(battle,hit,amount);
        }
        foreach(var card in cards)
        {
            foreach(var (battle,hit,amount) in card.Row.DamageDetails)Add(battle,hit,amount);
            foreach(var ((battle,hit),amount) in card.Triggered)Add(battle,hit,amount);
            foreach(var e in card.DamageOutcomes)
                if(e.OutcomeHit is {} hit)Add(e.Battle,hit,e.Amount,e.ChargePart);
        }
        return duplicate;
    }

    internal static IEnumerable<(BattleReport Battle,HitReport Hit)> SourceHits(IEnumerable<UtilityEffect> effects)
    {
        foreach(var e in effects)
        {
            if(e.Metric!=Damage || e.Orb?.Settlement is not {} settlement)continue;
            if(e.OutcomeHit is {} hit)yield return (e.Battle,hit);
            else foreach(var target in settlement.Hits)yield return (e.Battle,target);
        }
    }

    internal static IEnumerable<(UtilitySource Orb,DamageRole Role,decimal Amount)> DamageByCause(
        IEnumerable<UtilityEffect> effects,BattleReport? selected,int? round,bool triggersOnly=false)
    {
        var links=effects.Where(e=>e.Metric==Damage && e.Orb is {Settlement:not null,Cause:not null} &&
            (selected==null || e.Battle==selected)).GroupBy(e=>(e.Battle,e.Orb!.Settlement!.Activation.Id));
        foreach(var group in links)
        {
            var settlement=group.First().Orb!.Settlement!;
            var (orb,activation,hits)=settlement;
            if(group.All(e=>e.ChargePart!=null))
            {
                if(!triggersOnly)
                {
                    decimal extra=Unique(group).Where(e=>round==null || (e.OutcomeHit?.Round??activation.Round)==round)
                        .Sum(e=>e.Amount);
                    if(extra>0)yield return (new(orb.PlayerId,orb.ModelId),DamageRole.Charge,extra);
                }
                continue;
            }
            decimal damage=hits.Where(h=>round==null || (h.Round??activation.Round)==round).Sum(h=>h.Blocked+h.HpLoss);
            if(damage<=0)continue;
            bool channel=group.Any(e=>e.Orb!.Cause==orb.Generator);
            bool trigger=group.Any(e=>e.Orb!.Cause==activation.Trigger);
            if(triggersOnly && !trigger)continue;
            var role=channel && trigger?DamageRole.Both:channel?DamageRole.Channel:
                activation.Kind==OrbHistory.Evoke?DamageRole.Evoke:DamageRole.Passive;
            yield return (new(orb.PlayerId,orb.ModelId),role,damage);
        }
    }

    internal static IEnumerable<UtilityEffect> Read(BattleReport battle,string player,BattleReportIndex? index=null)
    {
        if(battle.Orbs.Count==0 && battle.OrbSlotChanges.Count==0)yield break;
        index??=new BattleReportIndex(battle);
        UtilityEffect? Effect(OrbEvidence proof,string metric,decimal amount,string owner,string fallback,Contribution? share=null)
        {
            var cause=proof.Cause;
            string giver=cause?.PlayerId is {Length:>0} who?who:owner;
            string direct=cause?.Source is {Length:>0} model?model:fallback;
            string play=cause?.PlayId??"";
            var face=cause?.Card;
            bool mixed=false;
            if(share!=null)
            {
                giver=share.PlayerId.Length>0?share.PlayerId:owner;
                direct=share.Source.Length>0?share.Source:"UNKNOWN";
                play=share.PlayId;
                face=null;
            }
            else if(cause?.Origins is {Count:>0} origins)
            {
                var sources=origins.Where(o=>o.Amount>0).Select(o=>(o.PlayerId,o.Source,o.PlayId)).Distinct().ToList();
                mixed=sources.Count>1;
                if(sources.Count==1 && sources[0].PlayerId.Length>0 && sources[0].Source.Length>0)
                {
                    (giver,direct,play)=sources[0];
                    face=index.Face(giver,play,direct);
                }
            }
            if(giver!=player || amount==0)return null;
            string resolved=mixed?direct:DeckProjection.CardSource(battle,giver,RelicProjection.Id(battle,giver,direct)??direct);
            face??=play.Length>0?index.Face(giver,play,resolved):null;
            return new(battle,UtilitySource.For(giver,resolved,face),direct,metric,amount,
                cause?.Trigger??"",cause?.TriggerPlayerId??"",play,cause?.TriggerPlayId??"",Orb:proof,
                AppliedByRound:metric==Absorbed?proof.Settlement?.Activation.AbsorbedByRound:null,
                RecipientId:proof.Settlement==null?owner:null);
        }
        // The resource ledger splits channels and slot changes by the contributing power stacks.
        // Resolve those same shares here so the rich event can replace its legacy amount exactly.
        IEnumerable<UtilityEffect> Resource(OrbEvidence proof,string metric,decimal amount,string owner)
        {
            if(proof.Cause?.Origins is {Count:>0} origins && origins.Sum(s=>s.Amount)>0)
            {
                foreach(var share in BattleLedger.Allocate(origins,amount))
                    if(Effect(proof,metric,share.Amount,owner,"UNKNOWN",share) is {} part)yield return part;
            }
            else if(Effect(proof,metric,amount,owner,"UNKNOWN") is {} item)yield return item;
        }
        foreach(var orb in battle.Orbs.Where(o=>o.ChannelObserved))
        {
            var proof=new OrbEvidence(orb,null,null,orb.Generator);
            foreach(var created in Resource(proof,OrbChannels.Metric(orb.ModelId),1,orb.PlayerId))yield return created;
        }
        Dictionary<int,DarkOrbDamage>? dark=null;
        foreach(var settlement in OrbHistory.Settlements(battle))
        {
            var orb=settlement.Orb;
            var activation=settlement.Activation;
            var causes=new[]{orb.Generator,activation.Trigger}.OfType<OrbCause>().Distinct().Cast<OrbCause?>().ToList();
            if(causes.Count==0)causes.Add(null);
            var values=new (string Metric,decimal Amount)[]{
                (activation.Kind==OrbHistory.Evoke?Evoke:Passive,activation.Completed && activation.Kind is OrbHistory.Evoke or OrbHistory.Passive?1:0),
                (Damage,settlement.Hits.Sum(h=>h.Blocked+h.HpLoss)),(Gained,activation.BlockGained),
                (Absorbed,activation.BlockAbsorbed),(Energy,activation.Energy),(Charge,activation.Charge)};
            foreach(var cause in causes)
            {
                var proof=new OrbEvidence(orb,settlement,null,cause);
                foreach(var (metric,value) in values)
                    if(Effect(proof,metric,value,orb.PlayerId,orb.ModelId) is {} item)yield return item;
            }
            if(orb.ModelId!="ORB.DARK_ORB")continue;
            if(activation.Kind==OrbHistory.Passive)
            {
                dark??=new();
                if(!dark.TryGetValue(orb.Id,out var pool))dark[orb.Id]=pool=new();
                pool.Observe(activation);
            }
            else if(activation.Kind==OrbHistory.Evoke && dark!=null && dark.TryGetValue(orb.Id,out var pool))
            {
                foreach(var (hit,part,amount,owner) in pool.Payouts(settlement))
                {
                    var proof=new OrbEvidence(orb,settlement,null,part.Passive.Trigger);
                    if(Effect(proof,Damage,amount,orb.PlayerId,orb.ModelId,owner) is {} effect)
                        yield return effect with {OutcomeHit=hit,ChargePart=part};
                }
                if(activation.RemovedFromQueue==true)dark.Remove(orb.Id);
            }
        }
        foreach(var slot in battle.OrbSlotChanges)
        {
            var proof=new OrbEvidence(null,null,slot,slot.Cause);
            foreach(var item in Resource(proof,slot.After>slot.Before?SlotsGained:SlotsLost,Math.Abs(slot.After-slot.Before),slot.PlayerId))yield return item;
        }
    }

    // Carry the activation through replay, autoplay and generation. Two different
    // plays can channel and evoke the very same orb for a single provider.
    internal static IEnumerable<(string Metric,decimal Amount,int Activation,BlockTrigger? Block)> Outcomes(IEnumerable<UtilityEffect> round)
    {
        foreach(var group in round.GroupBy(e=>(e.Metric,Id:e.Orb?.Settlement?.Activation.Id??0,Block:BlockTrigger.For(e))))
            yield return (group.Key.Metric,group.Key.Id==0?group.Sum(e=>e.Amount):group.First().Amount,group.Key.Id,group.Key.Block);
    }

    // Orb hits generally carry the orb's identity, not the originating card's
    // play number. Keep individual hits so multi-target evocations stay intact.
    internal static IEnumerable<(HitReport Hit,Contribution? Share,decimal Amount,DarkChargePart? Charge)> LinkedHits(
        IEnumerable<UtilityEffect> effects,CardPlayReport play)
    {
        foreach(var e in Unique(effects))
        {
            if(e.Metric!=Damage || e.Orb?.Settlement is not {} settlement ||
                e.Source.Owner!=play.PlayerId || e.PlayId!=play.Id)continue;
            if(e.ChargePart!=null && e.OutcomeHit is {} charged)
            {
                yield return (charged,null,e.Amount,e.ChargePart);
                continue;
            }
            foreach(var hit in settlement.Hits)
            {
                if(hit.DamageOwners.Count==0)
                {
                    decimal amount=hit.HpLoss+hit.Blocked;
                    if(amount>0 && (hit.PlayerId!=play.PlayerId || hit.PlayId!=play.Id))
                        yield return (hit,null,amount,null);
                }
                else foreach(var part in hit.DamageOwners)
                    if(part.Amount>0 && (part.PlayerId!=play.PlayerId || part.PlayId!=play.Id))
                        yield return (hit,part,part.Amount,null);
            }
        }
    }

    internal static IEnumerable<UtilityEffect> Unique(IEnumerable<UtilityEffect> effects,bool combineOutcomes=false)
    {
        var seen=new HashSet<(BattleReport,int,string,int?)>();
        HashSet<(HitReport,Contribution?,string)>? hits=null;
        List<UtilityEffect>? charges=null;
        foreach(var e in effects)
        {
            if(e.ChargePart!=null){(charges??=[]).Add(e);continue;}
            if(e.OutcomeHit is {OrbActivationId:>0} hit && !(hits??=[]).Add((hit,e.OutcomeShare,e.Metric)))continue;
            int id=e.Orb?.Settlement?.Activation.Id??e.OutcomeActivationId;
            if(id==0){yield return e;continue;}
            var metric=combineOutcomes?GeneratedOutcomes.OriginalMetric(e.Metric)??e.Metric:e.Metric;
            if(seen.Add((e.Battle,id,metric,e.RecordedRound)))yield return e;
        }
        if(charges==null)yield break;
        var parts=new HashSet<(HitReport,DarkChargePart,string)>();
        foreach(var e in charges)
        {
            var hit=e.OutcomeHit!;
            if(hits?.Contains((hit,null,e.Metric))==true ||
                seen.Contains((e.Battle,hit.OrbActivationId,e.Metric,e.RecordedRound)))continue;
            if(parts.Add((hit,e.ChargePart!,e.Metric)))yield return e;
        }
    }

    internal static Dictionary<string,decimal> Totals(IEnumerable<UtilityEffect> effects)=>
        Unique(effects).GroupBy(e=>e.Metric).ToDictionary(g=>g.Key,g=>g.Sum(e=>e.Amount));
}
