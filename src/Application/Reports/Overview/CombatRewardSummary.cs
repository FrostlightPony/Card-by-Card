using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed class CombatRewardSummary
{
    internal sealed record Item(string Kind,string Id,DeckCardSnapshot? Card,RouteChoiceReport Label)
    {
        internal int Amount;
        internal readonly SortedSet<int> Floors=new();
    }
    internal readonly Dictionary<(string Kind,string Id,int Upgrade),Item> Items=new();
    internal int Skipped {get;private set;}
    internal bool Pending {get;private set;}

    internal void Add(int floor,IEnumerable<RouteRewardReport> rewards)
    {
        foreach(var reward in rewards)
        {
            Pending|=reward.Status==RouteRewardStatus.Offered;
            if(reward.Rounds.Count>0)
            {
                // A reroll is another offer within the same reward. Old floor history can combine several offers.
                var picks=reward.Rounds.SelectMany(r=>r.Cards).Where(c=>c.Selected).ToList();
                foreach(var card in picks)Count("card",card.Face.CardId,card.Face,1,reward.Label);
                if(picks.Count==0 && !reward.Recovered && reward.Status==RouteRewardStatus.Skipped)
                    Skipped++;
            }
            else if(reward.Status==RouteRewardStatus.Claimed)
            {
                if(reward.Kind=="GoldReward")Count("gold","",null,reward.Amount,reward.Label);
                else if(reward.Kind is "PotionReward" or "RelicReward")
                    Count(reward.Kind=="PotionReward"?"potion":"relic",reward.ModelId,null,1,reward.Label);
                else Count("other",reward.ModelId.Length>0?reward.ModelId:reward.Label.Key,null,1,reward.Label);
            }
        }
        void Count(string kind,string id,DeckCardSnapshot? face,int amount,RouteChoiceReport label)
        {
            var key=(kind,id,face?.UpgradeLevel??0);
            if(!Items.TryGetValue(key,out var item))Items[key]=item=new(kind,id,face,label);
            item.Amount+=amount;
            item.Floors.Add(floor);
        }
    }
}
