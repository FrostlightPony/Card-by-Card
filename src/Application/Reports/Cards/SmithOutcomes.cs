using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed record SmithOutcome(bool Complete,List<(BattleReport Battle,CardPlayReport Play)> Plays,
    decimal? DamageBefore,decimal? DamageAfter);

internal static class SmithOutcomes
{
    internal static SmithOutcome For(IReadOnlyList<BattleReport> battles,string owner,int floor,RouteRestCard card,
        RoomEntryDeck? entry=null)
    {
        var plays=new List<(BattleReport Battle,CardPlayReport Play)>();
        if(owner.Length==0 || floor<=0 || card.After is not {} upgraded || upgraded.CardId.Length==0 ||
            upgraded.RunInstanceId.Length==0 || upgraded.RunInstanceId!=card.Before.RunInstanceId ||
            !PermanentDeckIdentity.SameTemplate(card.Before,upgraded) || upgraded.UpgradeLevel<=card.Before.UpgradeLevel ||
            upgraded.FloorAddedToDeck>floor || !PermanentDeckIdentity.SameAcquisition(card.Before,upgraded))
            return new(false,plays,null,null);

        bool complete=true,observed=false;
        foreach(var (battle,start,end,certain) in PermanentDeckIdentity.Follow(battles,owner,floor,upgraded,entry,card.Before))
        {
            if(!certain || !battle.Completed || battle.JoinedMidCombat || battle.Rounds?.Exists(r=>r.Partial)==true)complete=false;
            if(start==null || !StillUpgraded(start))break;
            observed=true;
            var byId=battle.Plays.ToLookup(p=>(p.PlayerId,p.Id));
            var transfers=new UpgradeTransfers(battle);
            string holder=owner,handedOff="";
            var reported=battle.Entries.Where(e=>e.PlayerId==owner && e.Metric=="plays" && e.Source==upgraded.CardId)
                .Sum(e=>e.Amount);
            if(reported>battle.Plays.Count(p=>p.PlayerId==owner && p.CardId==upgraded.CardId))complete=false;
            foreach(var play in battle.Plays)
            {
                if(play.PlayerId!=holder || play.CardId!=upgraded.CardId || play.UpgradeLevel!=upgraded.UpgradeLevel)continue;
                if(handedOff.Length>0 && play.InstanceId!=handedOff)continue;
                // The play snapshot is the deck version for permanent cards. Generated
                // copies can carry the very same model, grade and even a cloned run ID.
                if(play.InstanceId.Length>0 && battle.GeneratedCards.Exists(g=>g.RecipientId==holder &&
                    (g.InstanceId==play.InstanceId || g.Card?.InstanceId==play.InstanceId)))continue;
                if(handedOff.Length==0 && play.DeckInstanceId.Length==0)
                {
                    if(play.Card==null || play.Card.RunInstanceId.Length==0 || play.Card.RunInstanceId==start.RunInstanceId)
                        complete=false;
                    continue;
                }
                if(handedOff.Length==0 && play.DeckInstanceId!=start.InstanceId)
                {
                    if(start.InstanceId.Length==0 || play.Card?.RunInstanceId==start.RunInstanceId)complete=false;
                    continue;
                }
                if(play.Id.Length==0 || byId[(holder,play.Id)].Count()!=1 ||
                    handedOff.Length==0 && play.Card is {} face && (face.RunInstanceId.Length>0 && face.RunInstanceId!=start.RunInstanceId ||
                        !StillUpgraded(face)))
                {
                    complete=false;
                    continue;
                }
                plays.Add((battle,play));
                if(transfers.After(play) is not {} next){complete=false;break;}
                if(next!=holder)handedOff=play.InstanceId;
                holder=next;
            }

            if(end==null || !StillUpgraded(end))break;
        }
        return new(observed && complete,plays,card.DamageBefore,card.DamageAfter);

        bool StillUpgraded(DeckCardSnapshot face)=>PermanentDeckIdentity.SameTemplate(upgraded,face) &&
            face.UpgradeLevel==upgraded.UpgradeLevel && PermanentDeckIdentity.SameAcquisition(upgraded,face);
    }
}
