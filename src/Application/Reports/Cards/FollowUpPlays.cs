using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed record RetainedUse(BattleReport Battle,string RecipientId,DeckCardSnapshot Card,int Episode,
    int StartRound,int LastRound,int Turns,decimal Credit,decimal Share,bool Intrinsic,CardPlayReport? Play,bool Resolved);

internal static class FollowUpPlays
{
    // A live report describes the plays observed so far. An unfinished archive
    // can have a missing tail, even when it has the same ID as the current fight.
    internal static bool TrackedThroughNow(BattleReport battle,BattleReport? current)=>
        (battle.Completed || ReferenceEquals(battle,current)) &&
        !battle.JoinedMidCombat && battle.Rounds?.Exists(r=>r.Partial)!=true;

    internal static bool ReplayComplete(BattleReport battle,BattleReport? current=null)=>
        battle.ReplayCaptureVersion>0 && TrackedThroughNow(battle,current);

    internal static bool RetentionComplete(BattleReport battle,BattleReport? current=null)=>
        battle.RetentionCaptureVersion>0 && TrackedThroughNow(battle,current);

    // Credit counts held card-turns. Share apportions one interval's subsequent use;
    // holding a single card over three turns cannot credit three plays to its providers.
    internal static List<RetainedUse> Retentions(IEnumerable<BattleReport> battles,string owner,string source,DeckCardRow? row=null,
        BattleReport? current=null)
    {
        var result=new List<RetainedUse>();
        foreach(var battle in battles.Distinct())
        {
            if(battle.Retentions is not {Count:>0} intervals)continue;
            bool completeBattle=RetentionComplete(battle,current);
            var plays=battle.Plays.ToLookup(p=>(p.PlayerId,p.Id));
            var claimed=intervals.Where(r=>r.PlayId.Length>0).ToLookup(r=>(r.RecipientId,r.PlayId));
            for(int i=0;i<intervals.Count;i++)
            {
                var episode=intervals[i];
                if(episode.Turns<=0 || episode.Card.InstanceId.Length==0 || episode.RecipientId.Length==0)continue;
                var key=(episode.RecipientId,episode.PlayId);
                CardPlayReport? play=null;
                if(episode.PlayId.Length>0 && claimed[key].Count()==1 && plays[key].Count()==1)
                {
                    var match=plays[key].First();
                    if(match.InstanceId==episode.Card.InstanceId && match.CardId==episode.Card.CardId &&
                        match.Round>=episode.LastRound)play=match;
                }
                bool complete=completeBattle && episode.StartRound>0 && episode.LastRound>=episode.StartRound &&
                    (play!=null || episode.PlayId.Length==0) && episode.Credits.All(c=>c.Amount>0) &&
                    Math.Abs(episode.Credits.Sum(c=>c.Amount)-episode.Turns)<0.000000000001m;
                var providers=episode.Credits.Where(c=>c.PlayerId==owner && c.Amount>0 &&
                    Matches(battle,owner,source,row,c.Source,c.Intrinsic?episode.PlayId:c.PlayId,
                        c.Intrinsic && episode.DeckInstanceId.Length>0?episode.DeckInstanceId:c.InstanceId,
                        c.Intrinsic?episode.Card:null));
                foreach(var group in providers.GroupBy(c=>c.Intrinsic))
                {
                    decimal credit=group.Sum(c=>c.Amount);
                    result.Add(new(battle,episode.RecipientId,episode.Card,i+1,episode.StartRound,episode.LastRound,
                        episode.Turns,credit,Math.Min(1,credit/episode.Turns),group.Key,play,complete));
                }
            }
        }
        return result;
    }

    private static bool Matches(BattleReport battle,string owner,string source,DeckCardRow? row,
        string recorded,string play,string instance,DeckCardSnapshot? face)
    {
        if(recorded.Length==0 || recorded=="UNKNOWN")return false;
        string provider=RelicProjection.Id(battle,owner,recorded)??DeckProjection.CardSource(battle,owner,recorded);
        if(source!=provider)return false;
        return row==null || row.Matches(battle,provider,play,instance,UtilitySource.For(owner,provider,face).Variant);
    }
}
