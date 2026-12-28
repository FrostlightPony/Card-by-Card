using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal static class EnchantmentOutcomes
{
    // Follow only the permanent card that received the enchantment. The linked
    // effects already belong to the enchantment and never enter the ledger again.
    internal static List<UtilityEffect> For(IReadOnlyList<BattleReport> history,int floor,CardChangeReport grant,
        List<UtilityEffect> effects,RoomEntryDeck? entry=null)
    {
        var owner=grant.RecipientId;
        var tracked=grant.Card;
        if(grant.Metric!="cardEnchanted" || grant.Origin!="deck" || grant.Before!=0 || grant.After<=0 ||
            floor<=0 || owner.Length==0 || grant.PlayerId!=owner || grant.Subject.Length==0 ||
            tracked.CardId.Length==0 || tracked.RunInstanceId.Length==0 || tracked.FloorAddedToDeck>floor)return [];

        var confirmed=new HashSet<(BattleReport,CardChangeReport)>();
        foreach(var (battle,start,end,_) in PermanentDeckIdentity.Follow(history,owner,floor,tracked,entry,grant.BeforeCard))
        {
            if(start==null || battle.Players.Find(p=>p.Id==owner)?.StartingDeck==null || start.InstanceId.Length==0 || !StillEnchanted(start))break;
            foreach(var (change,play) in ExtraPlay.Confirmed(battle))
            {
                if(change.RecipientId!=owner || change.Metric!="cardAutoPlayed" || change.PlayerId!=owner ||
                    change.Source!=grant.Subject || change.Origin!="deck" || change.DeckInstanceId!=start.InstanceId ||
                    change.Card.RunInstanceId!=start.RunInstanceId)continue;
                if(play.CardId!=start.CardId || play.DeckInstanceId!=start.InstanceId || play.InstanceId.Length==0 ||
                    play.InstanceId!=change.Card.InstanceId || play.Card?.RunInstanceId!=start.RunInstanceId ||
                    battle.GeneratedCards.Exists(g=>g.RecipientId==owner &&
                        (g.InstanceId==play.InstanceId || g.Card?.InstanceId==play.InstanceId)))continue;
                confirmed.Add((battle,change));
            }
            if(end==null || !StillEnchanted(end))break;
        }
        return effects.Where(e=>e.Change!=null && confirmed.Contains((e.Battle,e.Change)) &&
            e.Source.Owner==owner && e.Source.Id==grant.Subject).Distinct().ToList();

        bool StillEnchanted(DeckCardSnapshot face)=>face.VariantKey.Length==0 && face.NativeCardJson.Length==0 ||
            PermanentDeckIdentity.Enchantment(face).Id==grant.Subject;
    }
}
