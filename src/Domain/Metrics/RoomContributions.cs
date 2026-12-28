using System;
using System.Linq;
using System.Collections.Generic;

namespace CombatStatistics.Core;

internal static class RoomContributions
{
    internal static bool IsCard(string source)=>source.StartsWith("CARD.",StringComparison.OrdinalIgnoreCase) ||
        source.StartsWith("CARD:",StringComparison.OrdinalIgnoreCase);
    internal static IEnumerable<StatEntry> CardEffects(RouteRoomReport room,string owner)=>
        room.CardEffects.Concat(room.MapEffects.Where(e=>e.SourceInstanceId!=null)).Where(e=>e.PlayerId==owner)
            .Concat(Offers(room,owner).Where(e=>IsCard(e.Source)));
    internal static IEnumerable<StatEntry> Offers(RouteRoomReport room,string player)
    {
        foreach(var (recipient,rewards) in room.Rewards)
        {
            foreach(var reward in rewards)
                if(reward.RerollProvider is {} reroll && reroll.Player==player)
                    yield return new() {Source=reroll.Source,PlayerId=player,RecipientId=recipient,Metric=reroll.Metric,Amount=1};
            foreach(var action in rewards.SelectMany(r=>r.Rounds).SelectMany(r=>r.Actions))
                if(action.Provider is {} option && option.Player==player)
                {
                    if(option.Metric!="rewardReroll")
                        yield return new() {Source=option.Source,PlayerId=player,RecipientId=recipient,Metric=option.Metric,Amount=1};
                    if(action.Selected)yield return new() {Source=option.Source,PlayerId=player,RecipientId=recipient,
                        Metric=option.Metric=="rewardReroll"?"rewardRerolled":"rewardOptionUsed",Amount=1};
                }
            foreach(var card in rewards.SelectMany(r=>r.Rounds).SelectMany(r=>r.Cards))
                foreach(var provider in card.Generation.Append(card.Provider).OfType<OfferProvider>().Where(p=>p.Player==player))
                    yield return new() {Source=provider.Source,PlayerId=player,RecipientId=recipient,Metric=provider.Metric,Amount=1};
        }
        foreach(var (recipient,rewards) in room.Rewards)
            foreach(var reward in rewards.Where(r=>r.SourcePlayer==player))
            {
                string source=reward.SourceCard?.CardId??reward.SourceRelic;
                if(source.Length==0)continue;
                StatEntry Entry(string metric)=>new() {Source=source,SourceInstanceId=reward.SourceCard?.InstanceId,
                    PlayerId=player,RecipientId=recipient,Metric=metric,Amount=1};
                yield return Entry(reward.SourceMetric);
                if(reward.Status==RouteRewardStatus.Claimed)
                    yield return Entry("rewardClaimed");
            }
        foreach(var (visitor,options) in room.RestOptions)
            foreach(var option in options.Where(o=>o.SourcePlayer==player && o.SourceRelic.Length>0))
            {
                yield return new() {Source=option.SourceRelic,PlayerId=player,RecipientId=visitor,Metric="restOption",Amount=1};
                foreach(var action in room.RestActions.GetValueOrDefault(visitor)??[])
                    if(action.OptionId==option.OptionId)
                        yield return new() {Source=option.SourceRelic,PlayerId=player,RecipientId=visitor,Metric="restUsed",Amount=1};
            }
        foreach(var (visitor,pages) in room.EventPages)
            foreach(var option in pages.SelectMany(p=>p.Options).Where(o=>o.SourcePlayer==player && o.SourceRelic.Length>0))
            {
                yield return new() {Source=option.SourceRelic,PlayerId=player,RecipientId=visitor,Metric="eventOption",Amount=1};
                if(option.Selected)yield return new() {Source=option.SourceRelic,PlayerId=player,RecipientId=visitor,Metric="eventOptionUsed",Amount=1};
            }
        foreach(var visit in room.Shop?.Visitors??[])
        {
            foreach(var offer in visit.Shelves.SelectMany(s=>s.Offers).Where(o=>o.RestockPlayer==player && o.RestockSource.Length>0)
                .DistinctBy(o=>(o.Slot,o.Generation)))
                yield return new() {Source=offer.RestockSource,PlayerId=player,RecipientId=visit.PlayerId,Metric="restock",Amount=1};
            foreach(var sale in visit.Purchases.Where(o=>o.RestockPlayer==player && o.RestockSource.Length>0))
                yield return new() {Source=sale.RestockSource,PlayerId=player,RecipientId=visit.PlayerId,Metric="restockBought",Amount=1};
            foreach(var step in visit.Purchases.SelectMany(p=>p.PriceChanges).Where(s=>s.PlayerId==player && s.Before!=s.After))
                yield return new() {Source=step.Source,PlayerId=player,RecipientId=visit.PlayerId,Metric=step.Before>step.After?"shopSaved":"shopSurcharge",Amount=Math.Abs(step.Before-step.After)};
        }
    }
}
