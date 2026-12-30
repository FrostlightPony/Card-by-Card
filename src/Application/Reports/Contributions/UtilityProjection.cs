using static CombatStatistics.Core.EffectMetrics;
using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal readonly record struct UtilitySource(string Owner,string Id,CardIdentity.FaceKey? Variant=null)
{
    internal static UtilitySource For(string owner,string id,DeckCardSnapshot? face) =>
        new(owner,id,face is {ExternalModel:true} && face.CardId==id?CardIdentity.Definition(face):null);
}

internal sealed record UtilityEffect(BattleReport Battle, UtilitySource Source, string Original, string Metric,
    decimal Amount, string Trigger, string TriggerOwner, string PlayId, string TriggerPlayId,
    GeneratedCardReport? Generated=null, ExhaustReport? Exhausted=null,TeamSupportEvent? Delivery=null,CardChangeReport? Change=null,OrbEvidence? Orb=null, EffectTiming Timing=EffectTiming.Unspecified,string? SourceInstanceId=null,int? RecordedRound=null,IReadOnlyDictionary<int,decimal>? AppliedByRound=null,HitReport? OutcomeHit=null,Contribution? OutcomeShare=null,
    string? RecipientId=null,CardPlayReport? OutcomePlay=null,int OutcomeActivationId=0,DarkChargePart? ChargePart=null,
    BlockTrigger? OutcomeBlock=null);

internal static class UtilityProjection
{
    // Effect totals can include multiple activations. Only the triggering
    // card's recorded enchantment describes the number of stacks on the card.
    internal static decimal? EnchantmentAmount(IEnumerable<BattleReport> battles,UtilitySource source)
    {
        if(!source.Id.StartsWith("ENCHANTMENT.",StringComparison.Ordinal))return null;
        decimal? amount=null;
        foreach(var battle in battles)
        foreach(var (trigger,playId) in battle.Entries.Where(e=>e.PlayerId==source.Owner && e.Source==source.Id)
            .Select(e=>(e.Trigger,e.TriggerPlayId)).Distinct())
        {
            if(!trigger.StartsWith("CARD.",StringComparison.Ordinal))return null;
            var faces=battle.Plays.Where(p=>p.PlayerId==source.Owner && p.CardId==trigger &&
                (playId.Length==0 || p.Id==playId)).Select(p=>p.Card).OfType<DeckCardSnapshot>();
            var recorded=faces.Select(PermanentDeckIdentity.Enchantment).Where(e=>e.Id==source.Id).ToList();
            if(recorded.Count==0 && playId.Length==0)
                recorded=battle.Players.Where(p=>p.Id==source.Owner).SelectMany(p=>p.Deck??[])
                    .Where(c=>c.CardId==trigger).Select(PermanentDeckIdentity.Enchantment).Where(e=>e.Id==source.Id).ToList();
            if(recorded.Count==0)return null;
            foreach(var entry in recorded)
            {
                if(entry.Amount==null || amount!=null && amount!=entry.Amount)return null;
                amount=entry.Amount;
            }
        }
        return amount;
    }

    internal static IEnumerable<string> Metrics(IEnumerable<string> keys) =>
        StandardMetrics.Concat(OrbProjection.Metrics).Concat(keys.Where(k=>IsNamedMetric(k) || GeneratedOutcomes.OriginalMetric(k)!=null).OrderBy(k=>k,StringComparer.Ordinal));

    internal static List<UtilityEffect> For(IReadOnlyList<BattleReport> battles,string player)
    {
        var result=new List<UtilityEffect>();
        foreach(var battle in battles.Distinct())
        {
            var index=new BattleReportIndex(battle);
            var observed=new Dictionary<string,List<UtilityEffect>>();
            // Only direct observations can be followed. Never feed a derived outcome
            // into another link, even if the same play is both generated and replayed.
            List<UtilityEffect> Direct(string owner)
            {
                if(!observed.TryGetValue(owner,out var rows))
                    observed[owner]=rows=Observed(battle,owner,index);
                return rows;
            }
            var own=Direct(player);
            result.AddRange(own);
            if(battle.GeneratedCards.Exists(g=>g.PlayerId==player) ||
                battle.CardChanges.Exists(c=>c.PlayerId==player && c.Metric=="cardTransformed"))
                result.AddRange(GeneratedOutcomes.Read(battle,player,Direct,index));
            result.AddRange(AutoPlayOutcomes.Read(battle,player,Direct,index));
        }
        return result;
    }

    internal static List<UtilityEffect> Observed(BattleReport battle,string player,BattleReportIndex index)
    {
        var effects=new List<UtilityEffect>();
        var detailed=new Dictionary<(string Source,string Metric),decimal>();
        string SourceKey(string owner,string id)=>RelicProjection.Id(battle,owner,id)??id;
        UtilitySource Source(string owner,string id,DeckCardSnapshot? face=null,string play="") => UtilitySource.For(owner,
            string.IsNullOrEmpty(id)?"UNKNOWN":DeckProjection.CardSource(battle,owner,SourceKey(owner,id)),
            face??(play.Length>0?index.Face(owner,play,id):null));
        foreach(var e in OrbProjection.Read(battle,player,index))
        {
            effects.Add(e);
            if(e.Orb!.Settlement!=null)continue;
            var key=(SourceKey(player,e.Original),e.Metric);
            detailed[key]=detailed.GetValueOrDefault(key)+e.Amount;
        }
        foreach(var change in ExtraPlay.Changes(battle,index.ExtraPlays).Where(c=>c.After!=c.Before))
        {
            if(change.Metric=="cardTransformed" && change.RecipientId==player && change.BeforeCard is {} before)
                effects.Add(new(battle,Source(player,before.CardId,before),change.Source,"receivedTransform",1,
                    change.Trigger,change.TriggerPlayerId,"",change.PlayId,Change:change,
                    SourceInstanceId:before.InstanceId.Length>0?before.InstanceId:change.DeckInstanceId));
            if(change.PlayerId!=player && !(change.PlayerId.Length==0 && change.RecipientId==player &&
                change.Metric=="combatCardAdded" && SourceIdentity.ModId(change.Source)!=null))continue;
            decimal amount=ExtraPlay.IsMetric(change.Metric)?1:Math.Abs(change.After-change.Before);
            var key=(SourceKey(player,change.Source),change.Metric);
            detailed[key]=detailed.GetValueOrDefault(key)+amount;
            bool autoplay=change.Metric=="cardAutoPlayed";
            bool payment=change.Metric is "energySurcharge" or "starsSurcharge" or "energySaved" or "starsSaved";
            string providerPlay=autoplay || change.Metric=="cardReplayed" || payment && change.SourcePlayId.Length>0
                ?change.SourcePlayId:change.PlayId;
            // A power kept as the source of an autoplay has no proven applying play.
            bool keepPower=autoplay && change.Source.StartsWith("POWER.",StringComparison.OrdinalIgnoreCase);
            var provider=keepPower || change.Metric=="cardReplayed" && change.Source==change.Subject && change.ReplayOrigins is { Count:>1 }
                ?new UtilitySource(player,change.Source)
                :Source(player,change.Source,change.SourceCard,providerPlay);
            effects.Add(new(battle,provider,change.Source,change.Metric,
                amount,change.Trigger,change.TriggerPlayerId,autoplay || payment?providerPlay:change.PlayId,"",Change:change));
        }
        var gifts=TeamSupportHistory.Cards(battle).Where(e=>e.GiverId==player || e.RecipientId==player).ToList();
        var unlinked=gifts.Where(e=>e.Kind=="cardCreated" && e.GiverId==player)
            .GroupBy(e=>(e.Source,e.Subject)).ToDictionary(g=>g.Key,g=>g.Sum(e=>e.Amount));
        foreach(var g in battle.GeneratedCards.Where(g=>g.PlayerId==player && g.RecipientId.Length>0 && g.RecipientId!=player))
        {
            var key=(g.Source,g.CardId);
            if(unlinked.TryGetValue(key,out var amount))unlinked[key]=Math.Max(0,amount-g.Amount);
        }
        foreach(var g in battle.GeneratedCards.Where(g=>g.Amount>0 && (g.PlayerId==player ||
            g.RecipientId==player && GeneratedCardHistory.CreatorGroup(g)=="mechanism")))
        {
            if(g.CopiedFrom!=null)
                effects.Add(new(battle,Source(player,g.Source,play:g.PlayId),g.Source,"cardCopied",g.Amount,
                    g.Trigger,"",g.PlayId,"",Generated:g));
            var key=(SourceKey(player,g.Source),"generated");
            detailed[key]=detailed.GetValueOrDefault(key)+g.Amount;
            if(g.RecipientId.Length>0 && g.RecipientId!=player)continue;
            decimal amount=g.Amount;
            if(g.RecipientId.Length==0)
            {
                // Older creation rows lacked a recipient. An otherwise unlinked
                // delivery from this provider already accounts for that many copies.
                var card=(g.Source,g.CardId);
                decimal covered=Math.Min(amount,unlinked.GetValueOrDefault(card));
                unlinked[card]=unlinked.GetValueOrDefault(card)-covered;
                amount-=covered;
            }
            if(amount>0)effects.Add(new(battle,Source(player,g.Source,play:g.PlayId),g.Source,"generated",amount,
                g.Trigger,"",g.PlayId,"",Generated:g));
        }
        foreach(var gift in gifts)
        {
            if(gift.GiverId==player)
            {
                var metric=gift.Kind=="cardCreated"?"generated":"cardGiven";
                effects.Add(new(battle,Source(player,gift.Source,TeamSupportHistory.SourceFace(battle,gift)),gift.Source,metric,gift.Amount,
                    "","",gift.SourcePlayId,"",Delivery:gift));
            }
            else if(gift.RecipientId==player)
            {
                var metric=gift.Kind=="cardCreated"?"receivedGenerated":"receivedCard";
                effects.Add(new(battle,Source(player,gift.Subject,gift.Card),gift.Source,metric,gift.Amount,
                    "","",gift.SourcePlayId,"",Delivery:gift));
            }
        }
        // The archived generated/exhaust aggregates and relic projections can
        // already cover the individual delivery, including team-only archives.
        foreach(var g in effects.Where(e=>e.Metric is "generated" or "cardGiven")
            .GroupBy(e=>(SourceKey(player,e.Original),e.Metric)))
            detailed[g.Key]=Math.Max(detailed.GetValueOrDefault(g.Key),g.Sum(e=>e.Amount));
        foreach(var original in battle.Exhausts)
        {
            var e=original.Resolve(battle);
            bool owned=e.SourcePlayerId==player || e.SourcePlayerId.Length==0 && e.PlayerId==player;
            if(e.PlayerId==player)
                effects.Add(new(battle,Source(player,e.CardId,e.Card),e.Source,e.Self?"selfExhaust":"receivedExhaust",1,
                    e.Trigger,e.TriggerPlayerId,"",e.GrantedEthereal==true?"":index.ExhaustPlay(e),Exhausted:e,SourceInstanceId:e.InstanceId));
            if(owned && !e.Self)
                effects.Add(new(battle,Source(player,e.Source,play:e.PlayId),e.Source,"exhaust",1,
                    e.Trigger,e.TriggerPlayerId,e.PlayId,"",Exhausted:e));
            // The ledger of an older report still has the self-exhaust entry.
            if(original.SourcePlayerId==player || original.SourcePlayerId.Length==0 && original.PlayerId==player)
            {
                var key=(SourceKey(player,original.Source),"exhaust");
                detailed[key]=detailed.GetValueOrDefault(key)+1;
            }
            if(owned && original!=e && RelicProjection.Id(battle,player,e.Source) is {} relic)
                detailed[(relic,"exhaust")]=detailed.GetValueOrDefault((relic,"exhaust"))+1;
        }
        // Detailed instances and the aggregate entries describe the same actions.
        // Preserve a legacy total when only part of its card list was captured.
        var entries=battle.Entries.Where(e=>e.PlayerId==player && RelicProjection.Id(battle,player,e.Source)==null &&
            (e.TriggerPlayerId.Length>0 && e.TriggerPlayerId!=player || RelicProjection.Id(battle,player,e.Trigger)==null))
            .Concat(RelicProjection.Entries(battle,player,index.ExtraPlays).Values.SelectMany(rows=>rows));
        foreach(var e in entries.Where(e=>e.Amount>0 && !ExtraPlay.IsMetric(e.Metric) &&
            (StandardMetrics.Contains(e.Metric) || e.Metric is OrbProjection.SlotsGained or OrbProjection.SlotsLost or "weakPrevented" || IsNamedMetric(e.Metric))))
        {
            var key=(e.Source,e.Metric);
            decimal covered=Math.Min(e.Amount,detailed.GetValueOrDefault(key));
            if(covered>0)detailed[key]-=covered;
            string metric=ResultMetric(e.Metric);
            if(e.Amount>covered)effects.Add(new(battle,Source(player,e.Source,play:e.PlayId),e.Source,metric,e.Amount-covered,
                e.Trigger,e.TriggerPlayerId,e.PlayId,e.TriggerPlayId,Timing:e.Timing,SourceInstanceId:e.SourceInstanceId,
                AppliedByRound:covered==0?e.AppliedByRound:null,RecipientId:e.RecipientId));
        }
        return effects;
    }
}
