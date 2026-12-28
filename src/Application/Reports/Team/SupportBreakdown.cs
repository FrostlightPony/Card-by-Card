using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// TeamSupport is the ledger. Hits and plays only supply evidence about those amounts.
internal static class SupportBreakdown
{
    internal sealed record Source(UtilitySource Provider,string Subject,CardIdentity.FaceKey? Delivery);
    internal sealed record Group(Source Key,List<(BattleReport Battle,TeamSupportEvent Event)> Rows)
    {
        internal decimal Total {get;}=Rows.Sum(r=>r.Event.Amount);
    }

    internal static int? HitCount(IEnumerable<(BattleReport Battle,TeamSupportEvent Event)> rows)
    {
        var hits=new HashSet<(BattleReport,int)>();
        foreach(var (battle,e) in rows)
        {
            if(Hit(battle,e)==null)return null;
            hits.Add((battle,e.HitNumber));
        }
        return hits.Count;
    }

    internal static List<Group> Sources(List<(BattleReport Battle,TeamSupportEvent Event)> rows)
    {
        var grouped=new Dictionary<Source,List<(BattleReport,TeamSupportEvent)>>();
        foreach(var fight in rows.GroupBy(r=>r.Battle))
        {
            var cards=PlayCards(fight.Key);
            var origins=new Dictionary<(string Owner,string Id),string>();
            foreach(var (battle,e) in fight)
            {
                var origin=(e.GiverId,e.Source);
                if(!origins.TryGetValue(origin,out var id))
                    origins[origin]=id=SourceIdentity.Relic(battle,e.GiverId,e.Source)??e.Source;
                var card=e.SourceCard??cards.GetValueOrDefault((e.GiverId,e.SourcePlayId,e.Source));
                var key=new Source(UtilitySource.For(e.GiverId,id,card),e.Subject,e.Card==null?null:CardIdentity.Face(e.Card));
                if(!grouped.TryGetValue(key,out var list))grouped.Add(key,list=[]);
                list.Add((battle,e));
            }
        }
        return grouped.Select(g=>new Group(g.Key,g.Value)).OrderByDescending(g=>g.Total).ToList();
    }

    internal sealed record Settlement(BattleReport Battle,TeamSupportEvent Event,HitReport? Hit,decimal Amount)
    {
        internal int Round=>Hit?.Round is >0?Hit.Round.Value:Event.Round;
        internal decimal? Damage=>Hit==null?null:Hit.Blocked+Hit.HpLoss;
    }

    internal sealed record Target(UtilitySource Source,DeckCardSnapshot? Card,List<Settlement> Items)
    {
        internal decimal Total {get;}=Items.Sum(item=>item.Amount);
    }

    // A source can own several modifiers on one hit. Keep every share, but show the
    // attack and its damage once. Unlinked history has no reliable hit count.
    internal static List<Target> Targets(IEnumerable<(BattleReport Battle,TeamSupportEvent Event)> rows)
    {
        var targets=new Dictionary<UtilitySource,(DeckCardSnapshot? Card,List<Settlement> Items)>();
        foreach(var fight in rows.GroupBy(r=>r.Battle))
        {
            var battle=fight.Key;
            var cards=PlayCards(battle);
            var hits=new Dictionary<int,(List<Settlement> Items,int Index)>();
            foreach(var (_,e) in fight)
            {
                var hit=Hit(battle,e);
                if(hit!=null && hits.TryGetValue(e.HitNumber,out var previous))
                {
                    var item=previous.Items[previous.Index];
                    previous.Items[previous.Index]=item with {Amount=item.Amount+e.Amount};
                    continue;
                }
                string id=hit?.Source??"";
                var card=hit==null?null:cards.GetValueOrDefault((hit.PlayerId,hit.PlayId,id));
                var key=new UtilitySource(e.RecipientId,id,card==null?null:CardIdentity.Definition(card));
                if(!targets.TryGetValue(key,out var group))
                    targets.Add(key,group=(card,[]));
                if(hit!=null)hits.Add(e.HitNumber,(group.Items,group.Items.Count));
                group.Items.Add(new(battle,e,hit,e.Amount));
            }
        }
        return targets.Select(t=>new Target(t.Key,t.Value.Card,t.Value.Items)).OrderByDescending(t=>t.Total).ToList();
    }

    internal static HitReport? Hit(BattleReport battle,TeamSupportEvent e)
    {
        if(e.Kind!="bonusDamage" || e.HitNumber<=0 || e.HitNumber>battle.Hits.Count)return null;
        var hit=battle.Hits[e.HitNumber-1];
        return hit.PlayerId==e.RecipientId && (e.EnemyId.Length==0 || hit.TargetId==e.EnemyId) &&
            (e.Round<=0 || hit.Round is null or <=0 || hit.Round==e.Round)?hit:null;
    }

    internal static Dictionary<(string Player,string Play,string Source),DeckCardSnapshot> PlayCards(BattleReport battle)
    {
        var result=new Dictionary<(string,string,string),DeckCardSnapshot>();
        foreach(var play in battle.Plays)
            if(play.Card!=null && play.Id.Length>0 && play.CardId==play.Card.CardId)
                result.TryAdd((play.PlayerId,play.Id,play.CardId),play.Card);
        return result;
    }
}
