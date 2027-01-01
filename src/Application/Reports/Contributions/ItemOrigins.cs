using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// Inventory snapshots identify a particular bottle. A floor receipt only
// identifies a model, and can describe an earlier bottle that was discarded.
internal static class ItemOrigins
{
    internal readonly record struct Origin(int Floor,string Kind,string Source="",string Provider="",int Round=0);

    internal static List<Origin> Acquisitions(IEnumerable<RouteNodeReport> route,UtilitySource item,bool relic,int through)
    {
        var found=new List<Origin>();
        string owner=item.Owner;
        bool Matches(string id)=>relic?SourceIdentity.CanonicalRelic(id)==item.Id:id==item.Id;
        foreach(var node in route)
        {
            if(node.Floor>through)continue;
            var results=node.Players.Find(p=>p.PlayerId==owner)?.Results.Where(r=>r.Amount>0 && Matches(r.ModelId)).ToList()??[];
            bool bought=results.Any(r=>r.Kind==(relic?"BoughtRelics":"BoughtPotions"));
            bool gained=results.Any(r=>r.Kind==(relic?"RelicsGained":"PotionsGained"));
            var rooms=node.Rooms;
            if(bought || rooms.Any(room=>room.Shop?.Visitors.Any(v=>v.PlayerId==owner &&
                v.Purchases.Any(p=>p.Kind==(relic?"relic":"potion") && Matches(p.ModelId)))==true))
            {
                // A purchase also appears in the native list of gains.
                found.Add(new(node.Floor,"Shop"));
                continue;
            }
            foreach(var room in rooms)
            {
                bool chest=room.RoomType=="Treasure";
                var receipts=chest?RouteRewards.ForTreasure(node,room).Where(r=>r.RecipientId==owner):
                    room.Rewards.GetValueOrDefault(owner)??[];
                var claimed=receipts.FirstOrDefault(r=>r.Status==RouteRewardStatus.Claimed &&
                    r.Kind==(relic?"RelicReward":"PotionReward") && Matches(r.ModelId));
                if(claimed==null && !(gained && rooms.Count==1 && !chest))continue;
                string provider=claimed?.SourceCard?.CardId??claimed?.SourceRelic??"";
                string kind=room.RoomType switch
                {
                    "Monster" or "Elite" or "Boss"=>"combat",
                    "Event" or "Treasure"=>room.RoomType,
                    _=>""
                };
                found.Add(new(node.Floor,kind,provider,claimed?.SourcePlayer??""));
            }
        }
        return found;
    }

    internal static Origin? Potion(IReadOnlyList<RouteNodeReport> route,IEnumerable<BattleReport> history,
        IReadOnlyList<Origin> acquired,BattleReport battle,PotionUseReport use)
    {
        string owner=use.PlayerId,id=use.PotionId;
        if(use.Potion?.CommandIssuer!=null)return new(0,"console");
        bool Same(PotionSnapshot? p)=>p?.Id==id && p.InstanceId.Length>0 && p.InstanceId==use.Potion?.InstanceId;
        if(use.Potion?.InstanceId is {Length:>0})
        {
            foreach(var b in history.Where(b=>b.Floor<=battle.Floor))
                foreach(var gain in b.PotionGains)
                    if(gain.RecipientId==owner && Same(gain.Potion))
                        return new(b.Floor,"created",gain.Source,gain.PlayerId,gain.Round);
            foreach(var node in route.Where(n=>n.Floor<=battle.Floor))
            foreach(var room in node.Rooms)
                foreach(var e in room.PotionEffects.Concat(room.RelicEffects).Concat(room.CardEffects))
                    if(e.Metric=="potionGained" && (e.RecipientId??e.PlayerId)==owner && Same(e.Potion))
                        return new(node.Floor,"created",e.Source,e.PlayerId);
        }
        // A reward from this fight cannot have been used during the fight.
        var candidates=acquired.Where(a=>a.Floor<battle.Floor).ToList();
        if(candidates.Count==0)return null;
        var held=route.Where(n=>n.Floor<battle.Floor && n.Rooms.Any(r=>
            r.PlayerPotions.GetValueOrDefault(owner)?.Any(Same)==true)).Min(n=>(int?)n.Floor);
        if(held!=null)
        {
            var exact=candidates.Where(a=>a.Floor==held).ToList();
            if(exact.Count==1)return exact[0];
        }
        if(candidates.Count!=1 || route.Any(n=>n.Floor<battle.Floor && n.Players.Any(p=>p.PlayerId==owner &&
            p.Results.Any(r=>r.ModelId==id && r.Kind is "PotionDiscarded" or "PotionUsed" && r.Amount>0))))return null;
        return candidates[0];
    }
}
