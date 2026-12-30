using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// Index the run once per view. Physical receipts take precedence over the
// floor history, which can also contain declined offers and duplicate cards.
internal sealed class DeckOrigins
{
    internal readonly record struct Acquisition(string Kind,int Floor=0,string Source="",string Place="");
    internal readonly record struct EnchantmentGrant(int Floor,string Source,string Owner);
    private readonly Dictionary<(string Card,string Instance),Acquisition> grants=new();
    private readonly Dictionary<(string Card,int Floor),HashSet<Acquisition>> history=new();
    private readonly HashSet<string> starters=[];
    private readonly List<(DeckCardSnapshot Face,string Id,decimal? After,EnchantmentGrant Grant)> enchants=[];
    private readonly Lazy<Dictionary<string,string>> copies;

    internal DeckOrigins(IReadOnlyList<RouteNodeReport> route,IReadOnlyList<BattleReport> battles,string owner,int through=int.MaxValue)
    {
        // Reloading a run can replace every instance ID. Use the same verified
        // cross-battle matches as the deck, never a card name as a copy ID.
        copies=new(()=>
        {
            var players=battles.Where(b=>b.Floor<=through).SelectMany(b=>b.Players).Where(p=>p.Id==owner).ToList();
            return PermanentDeckIdentity.Resolve(players,true)
                .Where(pair=>pair.Key.RunInstanceId.Length>0 && pair.Value.Individual)
                .GroupBy(pair=>pair.Key.RunInstanceId)
                .Where(g=>g.Select(pair=>pair.Value.Face.RunInstanceId).Distinct().Count()==1)
                .ToDictionary(g=>g.Key,g=>g.First().Value.Face.RunInstanceId);
        });
        void Record(string card,Acquisition origin)
        {
            if(card.Length==0)return;
            var key=(card,origin.Floor);
            if(!history.TryGetValue(key,out var set))history[key]=set=[];
            set.Add(origin);
        }
        void Changes(int floor,IEnumerable<CardChangeReport> changes)
        {
            foreach(var c in changes)
            {
                if(c.RecipientId!=owner || c.Origin!="deck" || c.Before==c.After)continue;
                var face=c.Card;
                if(c.Metric=="cardEnchanted" && face.RunInstanceId.Length>0)
                    enchants.Add((face,c.Subject,c.After,new(floor,c.Source,c.PlayerId)));
                if(c.Metric is not ("deckAdded" or "cardTransformed"))continue;
                var origin=new Acquisition(c.Metric=="cardTransformed"?"transform":"grant",floor,c.Source);
                if(face.RunInstanceId.Length>0)grants[(face.CardId,face.RunInstanceId)]=origin;
                Record(face.CardId,origin);
            }
        }
        foreach(var b in battles)
            if(b.Floor<=through)Changes(b.Floor,b.CardChanges);
        foreach(var node in route)
        {
            int floor=node.Floor;
            if(floor==1 && node.Rooms.FirstOrDefault()?.EntryDecks?.GetValueOrDefault(owner) is {} entry)
                foreach(var card in entry.Cards)starters.Add(card.Face.CardId);
            if(floor>through)continue;
            var results=node.Players.Find(p=>p.PlayerId==owner)?.Results??[];
            foreach(var result in results.Where(r=>r.Kind=="CardsTransformed"))
                Record(result.RelatedId,new("transform",floor,result.ModelId));
            foreach(var room in node.Rooms)
            {
                Changes(floor,room.RelicCardChanges);
                Changes(floor,room.CardChanges);
                foreach(var visit in room.Shop?.Visitors??[])
                    if(visit.PlayerId==owner)
                        foreach(var item in visit.Purchases.Where(i=>i.Kind=="card"))Record(item.ModelId,new("shop",floor));
                var claimed=new List<RouteResultReport>();
                foreach(var reward in room.Rewards.GetValueOrDefault(owner)??[])
                    if(!reward.Recovered && reward.Status==RouteRewardStatus.Claimed)
                        foreach(var card in reward.Rounds.SelectMany(r=>r.Cards).Where(c=>c.Selected))
                        {
                            var origin=new Acquisition("reward",floor,reward.SourceCard?.CardId??reward.SourceRelic,
                                room.RoomType=="Event"?room.ModelId:"");
                            claimed.Add(new(){Kind="CardsGained",ModelId=card.Face.CardId,UpgradeLevel=card.Face.UpgradeLevel,Amount=1});
                            if(card.Face.RunInstanceId.Length>0)grants.TryAdd((card.Face.CardId,card.Face.RunInstanceId),origin);
                            Record(card.Face.CardId,origin);
                        }
                if(room.RoomType!="Event")continue;
                var pages=room.EventPages.GetValueOrDefault(owner);
                var events=pages is {Count:>0}?pages.SelectMany(p=>p.Results):node.Rooms.Count==1?results:[];
                foreach(var result in RouteResultReport.Remaining(events,claimed))
                {
                    if(result.Kind=="CardsGained")Record(result.ModelId,new("event",floor,room.ModelId));
                    if(result.Kind!="CardsEnchanted" || result.RelatedId.Length==0 || room.ModelId.Length==0)continue;
                    // Old events name a model only. A grouped entry with several copies is ambiguous.
                    var targets=room.EntryDecks?.GetValueOrDefault(owner)?.Cards.Where(c=>c.Face.CardId==result.ModelId).ToList();
                    if(targets is [{Count:1} target] && !enchants.Any(x=>x.Grant.Floor==floor && x.Id==result.RelatedId &&
                        x.Face.CardId==result.ModelId))
                        enchants.Add((target.Face,result.RelatedId,null,new(floor,room.ModelId,owner)));
                }
            }
        }
    }

    internal Acquisition For(DeckCardSnapshot face)
    {
        int floor=face.FloorAddedToDeck??0;
        if(face.FromConsole)return new("console",floor);
        if(grants.TryGetValue((face.CardId,face.RunInstanceId),out var exact))return exact;
        if(history.TryGetValue((face.CardId,floor),out var set))
        {
            if(set.Count==1 && set.First().Kind!="grant" && !(floor==1 && starters.Contains(face.CardId)))return set.First();
            return new("unknown",floor);
        }
        return floor==1 && starters.Contains(face.CardId)?new("initial"):new("unknown",floor);
    }

    internal static List<DeckCardSnapshot> Copies(DeckCardRow row)
    {
        if(row.Count<=1)return [row];
        var copies=row.Visits.Select(v=>v.Copy).OfType<DeckCardSnapshot>().Distinct().ToList();
        return copies.Count==row.Count?copies:[];
    }

    internal string CopyId(DeckCardSnapshot face)=>face.RunInstanceId.Length==0?"":
        copies.Value.GetValueOrDefault(face.RunInstanceId,face.RunInstanceId);

    internal EnchantmentGrant? Enchantment(DeckCardSnapshot face,string id,decimal? amount)
    {
        var matches=enchants.Where(x=>x.Id==id && x.Face.CardId==face.CardId &&
            (x.After!=null?x.After==amount && CopyId(x.Face)==CopyId(face):
                face.FloorAddedToDeck<=x.Grant.Floor && PermanentDeckIdentity.SameAcquisition(x.Face,face) &&
                PermanentDeckIdentity.SameTemplate(x.Face,face)))
            .Select(x=>x.Grant).Distinct().Take(2).ToList();
        return matches.Count==1?matches[0]:null;
    }
}
