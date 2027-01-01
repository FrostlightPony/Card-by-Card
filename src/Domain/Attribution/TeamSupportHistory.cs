using System;
using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Core;

internal static class TeamSupportHistory
{
    internal const int Version=5;

    // These are effects on monsters. Project the same settled card entries only
    // for the outgoing view, never as support delivered to a teammate.
    internal static IEnumerable<TeamSupportEvent> EnemyBenefits(BattleReport battle)
    {
        foreach(var e in battle.Entries.Where(e=>EffectMetrics.IsEnemyBenefit(e.Metric) &&
            e.Amount>0 && e.RecipientId is {Length:>0}))
        {
            TeamSupportEvent Row(int round,decimal amount)=>new() {GiverId=e.PlayerId,EnemyId=e.RecipientId!,
                Source=e.Source,Subject=e.Trigger,Kind=e.Metric,SourcePlayId=e.PlayId,Amount=amount,Round=round};
            if(e.AppliedByRound is {Count:>0} rounds && rounds.Values.Sum()==e.Amount)
                foreach(var item in rounds)yield return Row(item.Key,item.Value);
            else yield return Row(0,e.Amount);
        }
    }

    internal static bool Covers(BattleReport battle,string kind)
    {
        // Optional resource readers can be absent or disabled on any player.
        // An observed grant proves its amount, never a zero for an unobserved peer.
        if(EffectMetrics.IsGain(kind) || battle.JoinedMidCombat || battle.TeamSupportCaptureVersion<RequiredVersion(kind))return false;
        // A legacy record can prove a particular loss, not a missing mod reaction.
        if(kind==TeamSupportEvent.ExtraHpLoss && battle.TeamSupportCaptureVersion<5 &&
            battle.Sources.Any(s=>s.ExternalModel))return false;
        // Earlier records can prove direct grants, but not a missing Enrage payout.
        return kind!=TeamSupportEvent.ExtraHpLoss || battle.TeamSupportCaptureVersion>=4 ||
            !(battle.Enemies.Any(e=>e.ModelId==EnemyReport.TestSubject) ||
              battle.Balances.Any(b=>b.Effect=="POWER.ENRAGE_POWER"));
    }

    // Version 1 combined mitigation with absorbed Block. Separate totals start at version 2.
    internal static int RequiredVersion(string kind)=>kind switch
    {
        _ when EffectMetrics.IsEnemyBenefit(kind)=>5,
        TeamSupportEvent.ExtraHpLoss=>3,
        "equivalentBlock" or "prevented" or "totalBlock" or "actualProtection"=>2,
        _=>1
    };

    // Some native potions use the receiver as the power command's applier. Older
    // captures saved that player on the buff and replay, but the use and gift retain the giver.
    internal static void RestorePotionOwner(BattleReport battle)
    {
        if(battle.JoinedMidCombat || battle.PotionCaptureVersion==0)return;
        var uses=battle.PotionUses.ToLookup(u=>u.PotionId);
        foreach(var gifts in battle.TeamSupport.Where(e=>e.Kind=="buff" && e.Source.StartsWith("POTION.") && e.IsRecorded)
            .GroupBy(e=>(e.Source,e.Subject,e.RecipientId,e.GiverId)))
        {
            var (potion,status,recipient,giver)=gifts.Key;
            var name=battle.Players.Find(p=>p.Id==recipient)?.Name;
            var bottles=uses[potion];
            if(string.IsNullOrEmpty(name) || battle.Players.Count(p=>p.Name==name)!=1 || !bottles.Any() ||
                bottles.Any(u=>u.PlayerId!=giver || u.TargetName!=name) ||
                gifts.Any(g=>!bottles.Any(u=>u.Round==g.Round)))continue;
            var entries=battle.Entries.Where(e=>e.Source==potion && e.PlayerId==recipient && e.Metric=="buff:"+status).ToList();
            if(entries.Sum(e=>e.Amount)==gifts.Sum(e=>e.Amount))
                foreach(var entry in entries)entry.PlayerId=giver;
            foreach(var change in battle.CardChanges.Where(c=>c.Source==potion && c.Subject==status &&
                c.RecipientId==recipient && c.PlayerId==recipient && c.Metric is ("cardReplayed" or "cardAutoPlayed") &&
                gifts.Any(g=>g.Round<=c.Round)))
            {
                change.PlayerId=giver;
                if(change.ReplayOrigins!=null)
                    foreach(var origin in change.ReplayOrigins.Where(o=>o.Source==potion && o.PlayerId==recipient))
                        origin.PlayerId=giver;
            }
        }
    }

    internal static DeckCardSnapshot? SourceFace(BattleReport battle,TeamSupportEvent gift) =>
        gift.SourceCard ?? (gift.SourcePlayId.Length>0 ? battle.Plays.Find(p=>p.Id==gift.SourcePlayId &&
            p.PlayerId==gift.GiverId && p.CardId==gift.Source)?.Card : null);

    internal static IEnumerable<TeamSupportEvent> Cards(BattleReport battle)
    {
        var gifts=battle.TeamSupport.Where(e=>BetweenTeammates(e.GiverId,e.RecipientId,e.Amount) &&
            e.Kind is "cardCreated" or "cardGiven").ToList();
        if(battle.TeamCardCaptureVersion>0)
        {
            foreach(var gift in gifts)yield return gift;
            yield break;
        }

        // Earlier reports can contain both a generated instance and an insertion
        // for it. Two different effects can produce the same card for the same ally.
        var generated=battle.GeneratedCards.Where(g=>BetweenTeammates(g.PlayerId,g.RecipientId,g.Amount)).ToList();
        var remaining=generated.ToDictionary(g=>g,g=>g.Amount);
        string Source(string owner,string id)=>SourceIdentity.Relic(battle,owner,id)??SourceIdentity.CardSource(battle,owner,id);
        var matching=generated.ToLookup(g=>(g.PlayerId,g.RecipientId,g.CardId,Source(g.PlayerId,g.Source)));
        foreach(var gift in gifts)
        {
            if(gift.Kind=="cardGiven"){yield return gift;continue;}
            decimal left=gift.Amount;
            foreach(var g in matching[(gift.GiverId,gift.RecipientId,gift.Subject,Source(gift.GiverId,gift.Source))])
            {
                decimal paired=Math.Min(left,remaining[g]);
                if(paired<=0)continue;
                yield return new TeamSupportEvent {Kind=gift.Kind,GiverId=gift.GiverId,RecipientId=gift.RecipientId,
                    Subject=gift.Subject,Source=gift.Source,Round=gift.Round,Amount=paired,Card=gift.Card??g.Card,
                    SourcePlayId=gift.SourcePlayId.Length>0?gift.SourcePlayId:g.PlayId,Pile=gift.Pile};
                remaining[g]-=paired;
                left-=paired;
                if(left==0)break;
            }
            if(left==gift.Amount)yield return gift;
            else if(left>0)yield return new TeamSupportEvent {Kind=gift.Kind,GiverId=gift.GiverId,RecipientId=gift.RecipientId,
                Subject=gift.Subject,Source=gift.Source,Round=gift.Round,Amount=left,Card=gift.Card,SourcePlayId=gift.SourcePlayId,Pile=gift.Pile};
        }
        foreach(var g in generated)
        {
            if(remaining[g]>0)yield return new TeamSupportEvent {Kind="cardCreated",GiverId=g.PlayerId,RecipientId=g.RecipientId,
                Subject=g.CardId,Source=g.Source,Amount=remaining[g],Card=g.Card,SourcePlayId=g.PlayId};
        }
    }

    public static IEnumerable<TeamSupportEvent> Read(BattleReport battle) => Read(battle,ExtraPlay.Confirmed(battle));

    internal static IEnumerable<TeamSupportEvent> Read(BattleReport battle,IEnumerable<ExtraPlay> extra)
    {
        var missing=battle.TeamSupport.Where(e=>e.Kind=="bonusDamage" && e.HitNumber==0).ToLookup(BonusKey);
        var matches=missing.Count==0?null:HitBonuses(battle).GroupBy(BonusKey)
            .Where(g=>g.Count()==missing[g.Key].Count()).ToDictionary(g=>g.Key,g=>new Queue<TeamSupportEvent>(g));
        foreach(var e in battle.TeamSupport)
        {
            if(!e.IsRecorded) continue;
            if(e.Kind is "cardGiven" or "cardCreated")continue;
            // Version 1 put mitigation and block absorption in a single bucket.
            if(battle.TeamSupportCaptureVersion==1 && e.Kind=="prevented")
                yield return new TeamSupportEvent { GiverId=e.GiverId, RecipientId=e.RecipientId,
                    Source=e.Source, Subject=e.Subject, Amount=e.Amount, Round=e.Round, Kind="legacyPrevented" };
            else if(e.Kind=="bonusDamage" && e.HitNumber==0 && matches!=null &&
                matches.TryGetValue(BonusKey(e),out var candidates) && candidates.TryDequeue(out var linked))
            {
                linked.Round=e.Round;
                yield return linked;
            }
            else yield return e;
        }
        foreach(var card in Cards(battle))yield return card;
        foreach(var gain in battle.PotionGains.Where(g=>g.Source.StartsWith("POTION.") && BetweenTeammates(g.PlayerId,g.RecipientId,1)))
            yield return new TeamSupportEvent {Kind="potionGained",Source=gain.Source,Subject=gain.Potion.Id,
                GiverId=gain.PlayerId,RecipientId=gain.RecipientId,Round=gain.Round,Amount=1};
        foreach(var play in extra.Select(x=>x.Change).Where(c=>c.Source.StartsWith("POTION.") &&
            BetweenTeammates(c.PlayerId,c.RecipientId,c.After-c.Before)))
            yield return new TeamSupportEvent {GiverId=play.PlayerId,RecipientId=play.RecipientId,
                Source=play.Source,Kind=play.Metric,Subject=play.Card.CardId,Card=play.Card,
                Round=play.Round,Amount=1,SourcePlayId=play.SourcePlayId};
        if(battle.TeamSupportCaptureVersion!=1) yield break;
        // These archives recorded damage shares on each hit, without a round number.
        var recorded=battle.TeamSupport.Where(e=>e.Kind=="bonusDamage").GroupBy(BonusKey).ToDictionary(g=>g.Key,g=>g.Count());
        foreach(var bonus in HitBonuses(battle))
        {
            var key=BonusKey(bonus);
            if(recorded.TryGetValue(key,out int count) && count>0)recorded[key]=count-1;
            else yield return bonus;
        }
    }

    private static (string,string,string,string,decimal) BonusKey(TeamSupportEvent e) =>
        (e.GiverId,e.RecipientId,e.Source,e.Subject,e.Amount);

    private static IEnumerable<TeamSupportEvent> HitBonuses(BattleReport battle)
    {
        for(int i=0;i<battle.Hits.Count;i++)
        {
            var hit=battle.Hits[i];
            foreach(var part in hit.Contributions)
                if(BetweenTeammates(part.PlayerId,hit.PlayerId,part.Amount))
                    yield return new TeamSupportEvent { GiverId=part.PlayerId, RecipientId=hit.PlayerId,
                        Source=part.Source, Subject=part.EffectSource, Amount=part.Amount, Kind="bonusDamage",
                        HitNumber=i+1,EnemyId=hit.TargetId,SourcePlayId=part.PlayId };
        }
    }

    private static bool BetweenTeammates(string giver,string recipient,decimal amount) =>
        amount>0 && !string.IsNullOrEmpty(giver) && !string.IsNullOrEmpty(recipient) && CommandSource.Issuer(giver)!=recipient;
}
