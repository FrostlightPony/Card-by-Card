using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Core;

internal static class RouteRewards
{
    // Recover rewards only from the residual floor balance. A captured offer
    // already has its own amount and must never be reduced a second time.
    internal static IEnumerable<StatEntry> CommandItems(RouteRoomReport? room,BattleReport? battle,string player)=>
        (room?.CommandEffects??Enumerable.Empty<StatEntry>()).Concat(battle?.Entries??Enumerable.Empty<StatEntry>())
            .Where(e=>CommandSource.IsAccount(e.PlayerId) && e.RecipientId==player &&
                (e.Metric is "goldGained" or "goldLost" or "relicGained" or "relicRemoved" or "potionGained" ||
                    e.Metric=="heal" && room?.CommandEffects?.Contains(e)==true));

    // A relic's on-pickup proceeds belong to that relic. They can be part of
    // the native floor total, but are neither an offer nor extra command gold.
    internal static List<RouteResultReport> NonRewards(RouteRoomReport? room,BattleReport? battle,string player)
    {
        var items=CommandItems(room,battle,player).ToList();
        var relics=items.Where(e=>e.Metric=="relicGained").Select(e=>e.RelicId).OfType<string>().ToHashSet();
        if(relics.Count>0)
            items.AddRange((room?.RelicEffects??Enumerable.Empty<StatEntry>()).Concat(battle?.Entries??Enumerable.Empty<StatEntry>())
                .Where(e=>e.PlayerId==player && (e.RecipientId??player)==player &&
                    e.Metric=="goldGained" && relics.Contains(e.Source)));
        var rows=ItemResults(items).ToList();
        foreach(var c in (room?.CardChanges??Enumerable.Empty<CardChangeReport>()).Concat(battle?.CardChanges??Enumerable.Empty<CardChangeReport>()))
            if((CommandSource.IsAccount(c.PlayerId) || SourceIdentity.ModId(c.Source)!=null) &&
                c.RecipientId==player && c.Metric is "deckAdded" or "deckRemoved")
                rows.Add(new(){Kind=c.Metric=="deckAdded"?"CardsGained":"CardsRemoved",Amount=1,ModelId=c.Card.CardId,
                    UpgradeLevel=c.Card.UpgradeLevel});
        return rows;
    }

    private static IEnumerable<RouteResultReport> ItemResults(IEnumerable<StatEntry> items)=>items.Select(e=>new RouteResultReport
        {
            Kind=e.Metric switch {"goldGained"=>"GoldGained","goldLost"=>"GoldLost","relicGained"=>"RelicsGained",
                "relicRemoved"=>"RelicsRemoved","potionGained"=>"PotionsGained","heal"=>"HpHealed",_=>""},
            Amount=(int)e.Amount,ModelId=e.RelicId??e.Potion?.Id??""
        });

    internal static List<RouteRewardReport>? ForCombat(RouteNodeReport? node,RouteRoomReport? room,string player,BattleReport? battle)
    {
        var separate=NonRewards(room,battle,player);
        if(room?.Rewards.TryGetValue(player,out var saved)==true)
        {
            if(separate.Count==0 || saved.All(r=>!r.Recovered))return saved;
            var recovered=saved.Where(r=>r.Recovered).ToList();
            TakePageRewards(recovered,separate);
            return saved.Where(r=>!r.Recovered).Concat(recovered).ToList();
        }
        if(battle is {Completed:true,Players.Count:>0} &&
            battle.Players.All(p=>p.Vitals is {Hp:<=0,MaxHp:>0}))return [];
        if(node?.Rooms.Count==1 && node.Players.Find(p=>p.PlayerId==player) is {} actor)
        {
            var recovered=FromFloorResults(RouteResultReport.Remaining(actor.Results,separate));
            if(recovered.Count>0)return recovered;
        }
        return null;
    }

    internal static List<RouteRewardReport> ForTreasure(RouteNodeReport node,RouteRoomReport room)
    {
        var rewards=room.TreasureRewards.ToList();
        var visitors=node.Players.Select(p=>p.PlayerId).Concat(room.Rewards.Keys).Distinct();
        foreach(string visitor in visitors)
        {
            var direct=room.Rewards.GetValueOrDefault(visitor)??[];
            var claimed=rewards.Where(r=>r.RecipientId==visitor).Concat(direct).ToList();
            rewards.AddRange(direct.Select(r=>r.Status==RouteRewardStatus.Claimed?r with {RecipientId=visitor}:r));
            if(node.Rooms.Count!=1 || node.Players.Find(p=>p.PlayerId==visitor) is not {} player)continue;
            rewards.AddRange(FromFloorResults(RouteResultReport.Remaining(player.Results,NonRewards(room,null,visitor)),claimed)
                .Select(r=>r.Status==RouteRewardStatus.Claimed?r with {RecipientId=visitor}:r));
        }
        // A report saved while picking can still contain the offer when native
        // floor history already knows which player later received that copy.
        var claimedRelics=rewards.Where(r=>r.Kind=="RelicReward" && r.Status==RouteRewardStatus.Claimed)
            .GroupBy(r=>r.ModelId).ToDictionary(group=>group.Key,group=>group.Count());
        rewards.RemoveAll(r=>
        {
            if(r.Kind!="RelicReward" || r.Status!=RouteRewardStatus.Offered ||
                claimedRelics.GetValueOrDefault(r.ModelId)==0)return false;
            claimedRelics[r.ModelId]--;
            return true;
        });
        return rewards;
    }

    internal static List<RouteRewardReport> FromFloorResults(IEnumerable<RouteResultReport> results,
        IReadOnlyList<RouteRewardReport>? observed=null)
    {
        var rewards=new List<RouteRewardReport>();
        var cards=new List<RouteRewardCard>();
        foreach(var result in UnmatchedFloorResults(results,observed??[]))
        {
            string kind=RewardKind(result.Kind);
            if(kind=="CardReward")
                for(int i=0;i<result.Amount;i++)cards.Add(new(result.Card??new DeckCardSnapshot {CardId=result.ModelId,
                    UpgradeLevel=result.UpgradeLevel},result.Kind=="CardsGained"));
            else if(kind.Length>0)
                for(int i=0;i<(kind=="GoldReward"?1:result.Amount);i++)
                    rewards.Add(Item(kind,result.ModelId,kind=="GoldReward"?result.Amount:1,!SkippedItem(result.Kind)));
        }
        if(cards.Count>0)rewards.Add(Cards(cards));
        return rewards;
    }

    internal static List<RouteRewardReport> TakePageRewards(List<RouteRewardReport> remaining,List<RouteResultReport> results)
    {
        var page=new List<RouteRewardReport>();
        var cards=new List<RouteRewardCard>();
        foreach(var result in results)
        {
            string kind=RewardKind(result.Kind);
            if(kind.Length==0)continue;
            bool selected=result.Kind!="CardsSkipped" && !SkippedItem(result.Kind);
            int needed=result.Amount;
            for(int i=0;i<remaining.Count && needed>0;i++)
            {
                var reward=remaining[i];
                if(reward.Kind!=kind)continue;
                if(kind=="CardReward")
                {
                    // Keep native reward screens and rerolls together. Floor-history
                    // cards can be moved individually while retaining their saved faces.
                    if(!reward.Recovered)
                    {
                        var picks=reward.Rounds.SelectMany(r=>r.Cards).Where(c=>c.Selected).Take(2).ToList();
                        if(selected && picks.Count==1 && picks[0].Face.CardId==result.ModelId &&
                            picks[0].Face.UpgradeLevel==result.UpgradeLevel)
                        {
                            page.Add(reward);
                            remaining.RemoveAt(i--);
                            needed--;
                        }
                        continue;
                    }
                    if(reward.Rounds.Count!=1)continue;
                    var round=reward.Rounds[0];
                    var rest=round.Cards.ToList();
                    foreach(var card in round.Cards.Where(c=>c.Selected==selected && c.Face.CardId==result.ModelId &&
                        c.Face.UpgradeLevel==result.UpgradeLevel).Take(needed))
                    {
                        cards.Add(card);
                        rest.Remove(card);
                        needed--;
                    }
                    if(rest.Count>0)remaining[i]=reward with {Rounds=[round with {Cards=rest}]};
                    else remaining.RemoveAt(i--);
                    continue;
                }
                if(reward.ModelId!=result.ModelId || reward.Status!=(selected?RouteRewardStatus.Claimed:RouteRewardStatus.Skipped))continue;
                int amount=System.Math.Min(needed,reward.Amount);
                page.Add(reward with {Amount=amount});
                needed-=amount;
                if(amount==reward.Amount)remaining.RemoveAt(i--);
                else remaining[i]=reward with {Amount=reward.Amount-amount};
            }
        }
        if(cards.Count>0)page.Add(Cards(cards));
        return page;
    }

    internal static string RewardKind(string resultKind) => resultKind switch
    {
        "GoldGained"=>"GoldReward","RelicsGained" or "RelicsSkipped"=>"RelicReward",
        "PotionsGained" or "PotionsSkipped"=>"PotionReward",
        "CardsGained" or "CardsSkipped"=>"CardReward",_=>""
    };

    private static bool SkippedItem(string kind)=>kind is "RelicsSkipped" or "PotionsSkipped";

    internal static IEnumerable<RouteResultReport> UnmatchedFloorResults(IEnumerable<RouteResultReport> results,
        IEnumerable<RouteRewardReport> observed)
    {
        var supplied=observed.ToList();
        var claimed=supplied.Where(r=>r.Status==RouteRewardStatus.Claimed).ToList();
        var covered=claimed.Where(r=>r.Kind=="GoldReward" ||
                (r.ModelId.Length>0 && r.Kind is "RelicReward" or "PotionReward"))
            .GroupBy(r=>(r.Kind,r.ModelId,Upgrade:0))
            .ToDictionary(g=>g.Key,g=>g.Sum(r=>r.Kind=="GoldReward"?r.Amount:System.Math.Max(1,r.Amount)));
        foreach(var card in claimed.SelectMany(r=>r.Rounds).SelectMany(r=>r.Cards).Where(c=>c.Selected))
        {
            var key=("CardReward",card.Face.CardId,card.Face.UpgradeLevel);
            covered[key]=covered.GetValueOrDefault(key)+1;
        }
        var skipped=supplied.Where(r=>r.Status!=RouteRewardStatus.Offered).SelectMany(r=>r.Rounds)
            .SelectMany(r=>r.Cards).Where(c=>!c.Selected).GroupBy(c=>(c.Face.CardId,c.Face.UpgradeLevel))
            .ToDictionary(g=>g.Key,g=>g.Count());
        var skippedItems=supplied.Where(r=>r.Status==RouteRewardStatus.Skipped && r.Kind is "RelicReward" or "PotionReward")
            .GroupBy(r=>(r.Kind,r.ModelId,Upgrade:0)).ToDictionary(g=>g.Key,g=>g.Sum(r=>System.Math.Max(1,r.Amount)));
        foreach(var result in results)
        {
            int overlap=0;
            if(result.Kind=="CardsSkipped")
            {
                var card=(result.ModelId,result.UpgradeLevel);
                overlap=System.Math.Min(skipped.GetValueOrDefault(card),result.Amount);
                if(overlap>0)skipped[card]-=overlap;
            }
            else if(RewardKind(result.Kind) is {Length:>0} kind)
            {
                var key=(kind,result.ModelId,result.UpgradeLevel);
                var recorded=SkippedItem(result.Kind)?skippedItems:covered;
                overlap=System.Math.Min(result.Amount,recorded.GetValueOrDefault(key));
                if(overlap>0)recorded[key]-=overlap;
            }
            if(overlap==0)yield return result;
            else if(overlap<result.Amount)yield return result.WithAmount(result.Amount-overlap);
        }
    }

    internal static RouteRewardReport Item(string kind,string id,int amount,bool selected=true) =>
        new(kind,new(),amount,id,selected?RouteRewardStatus.Claimed:RouteRewardStatus.Skipped,[]){Recovered=true};

    internal static RouteRewardReport Cards(List<RouteRewardCard> cards) =>
        new("CardReward",new(),0,"",cards.Any(c=>c.Selected)?RouteRewardStatus.Claimed:RouteRewardStatus.Skipped,
            [new(cards,[])]){Recovered=true};

}
