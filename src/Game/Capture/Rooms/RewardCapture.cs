using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs.History;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class RoomCapture
{
    private sealed class RewardCapture(Reward native,RouteRewardReport report)
    {
        public Reward Native { get; } = native;
        public RouteRewardReport Report { get; set; } = report;

        public void Claim()
        {
            if(Report.Status==RouteRewardStatus.Claimed)return;
            Report=Report with {Status=RouteRewardStatus.Claimed};
            // Only a single fixed card is identified by the reward itself.
            if(Native is SpecialCardReward && Report.Rounds.FirstOrDefault() is {Cards.Count:1} special)
                special.Cards[0]=special.Cards[0] with {Selected=true};
        }
    }

    private static readonly ConditionalWeakTable<MapPointHistoryEntry,Dictionary<int,Dictionary<string,List<RewardCapture>>>> SeenRewards=new();
    private static readonly ConditionalWeakTable<Reward,RewardCapture> CapturedRewards=new();
    private static readonly ConditionalWeakTable<RewardsSet,List<RewardCapture>> CapturedRewardSets=new();
    private sealed record RewardActionCapture(RouteRewardRound Round,int Index,RelicModel? Source);
    private static readonly ConditionalWeakTable<CardRewardAlternative,RelicModel> AlternativeSources=new();
    internal static void BeforeRewardActions(List<CardRewardAlternative> __2,out CardRewardAlternative[] __state)=>__state=__2.ToArray();
    internal static void AfterRewardActions(RelicModel __instance,List<CardRewardAlternative> __2,bool __result,CardRewardAlternative[] __state)
    {
        if(__result)foreach(var option in __2.Except(__state))AlternativeSources.AddOrUpdate(option,__instance);
    }

    private sealed class PotionRoll(Player player)
    {
        public readonly Player Player=player;
        public readonly HashSet<RelicModel> Providers=new();
    }
    [ThreadStatic] private static PotionRoll? rollingPotion;
    [HarmonyPatch(typeof(RewardsSet),"RollForPotionAndAddTo")]
    private static class PotionOffered
    {
        private static void Prefix(Player __1,ICollection<Reward> __0,out (PotionRoll?,Reward[]) __state)
        {
            __state=(rollingPotion,__0.ToArray());
            rollingPotion=new(__1);
        }
        private static void Postfix(ICollection<Reward> __0,(PotionRoll?,Reward[]) __state)
        {
            if(rollingPotion is {Providers.Count:1} roll)
                foreach(var potion in __0.Except(__state.Item2).OfType<PotionReward>())
                    RuleContributionCapture.RewardSources.AddOrUpdate(potion,new(roll.Providers.Single(),"potionGuaranteed"));
        }
        private static void Finalizer((PotionRoll?,Reward[]) __state)=>rollingPotion=__state.Item1;
    }
    internal static void PotionGuaranteed(RelicModel __instance,Player __0,bool __result)
    {
        if(__result && rollingPotion is {} roll && ReferenceEquals(__0,roll.Player))roll.Providers.Add(__instance);
    }

    private static readonly ConditionalWeakTable<CardRewardAlternative,RewardActionCapture> RewardActions=new();

    private static Dictionary<string,List<RouteRewardReport>> SavedRewards(MapPointHistoryEntry point,int room)
    {
        if(SeenRewards.TryGetValue(point,out var rooms) && rooms.TryGetValue(room,out var players))
            return players.ToDictionary(p=>p.Key,p=>p.Value.Select(capture=>capture.Report with
            {
                Rounds=capture.Report.Rounds.Select(r=>new RouteRewardRound(r.Cards.ToList(),r.Actions.ToList())).ToList()
            }).ToList());
        return new();
    }

    private sealed record RewardOptionProvider(RelicModel Relic,string Metric);
    private static readonly ConditionalWeakTable<CardModel,RewardOptionProvider> RewardCardSources=new();
    internal static void BeforeRewardCards(List<MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult> __1,out CardModel[] __state)
        =>__state=__1.Select(c=>c.Card).ToArray();
    internal static void AfterRewardCards(RelicModel __instance,List<MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult> __1,
        bool __result,CardModel[] __state)
    {
        if(!__result)return;
        var cards=__1.Select(c=>c.Card).ToList();
        string metric=__state.Except(cards).Any()?"rewardCardReplaced":"rewardCardAdded";
        foreach(var card in cards.Except(__state))RewardCardSources.AddOrUpdate(card,new(__instance,metric));
    }

    private sealed record PoolRule(RelicModel Source,CardPoolModel[] Added,bool ChangedOdds);
    [ThreadStatic] private static List<PoolRule>? generatingCard;
    private static readonly ConditionalWeakTable<CardModel,List<OfferProvider>> PoolProviders=new();

    [HarmonyPatch]
    private static class RewardRolled
    {
        private static System.Reflection.MethodBase TargetMethod()=>AccessTools.GetDeclaredMethods(typeof(MegaCrit.Sts2.Core.Factories.CardFactory))
            .Single(m=>m.Name=="CreateForReward" && m.ReturnType==typeof(CardModel));
        private static void Prefix(out List<PoolRule>? __state){__state=generatingCard;generatingCard=new();}
        private static void Postfix(CardModel __result)
        {
            if(generatingCard==null || __result==null)return;
            foreach(var change in generatingCard)
            {
                var metric=change.Added.Contains(__result.Pool)?"rewardPool":change.ChangedOdds?"rewardOdds":null;
                if(metric!=null)PoolProviders.GetOrCreateValue(__result).Add(new(SourceId(change.Source),PlayerId(change.Source.Owner),metric));
            }
        }
        private static void Finalizer(List<PoolRule>? __state)=>generatingCard=__state;
    }
    internal static void RewardPoolChanged(RelicModel __instance,MegaCrit.Sts2.Core.Runs.CardCreationOptions __1,
        MegaCrit.Sts2.Core.Runs.CardCreationOptions __result)
    {
        if(generatingCard!=null && !ReferenceEquals(__1,__result))
            generatingCard.Add(new(__instance,__result.CardPools.Except(__1.CardPools).ToArray(),__1.RarityOdds!=__result.RarityOdds));
    }

    private static RouteRewardRound CardRound(CardReward reward) =>
        new(reward.Cards.Select(c=>new RouteRewardCard(DeckCapture.SnapshotCard(c,"")) {Generation=PoolProviders.TryGetValue(c,out var pool)?pool.Distinct().ToList():[],Provider=RewardCardSources.TryGetValue(c,out var p)?
            new(SourceId(p.Relic),PlayerId(p.Relic.Owner),p.Metric):null}).ToList(),new());

    private static IEnumerable<RewardCapture> CaptureRewards(Reward reward,AbstractModel? source,string metric="rewardOffered")
    {
        if(RuleContributionCapture.RewardSources.TryGetValue(reward,out var provider)){source=provider.Relic;metric=provider.Metric;}
        if(reward is LinkedRewardSet linked)
        {
            foreach(var item in linked.Rewards)
                foreach(var capture in CaptureRewards(item,source,metric))yield return capture;
        }
        else yield return CaptureReward(reward,source,metric);
    }

    private static RewardCapture CaptureReward(Reward reward,AbstractModel? source,string metric)
    {
        var special=(reward as SpecialCardReward)?.ToSerializable().SpecialCard;
        var id=reward switch
        {
            PotionReward potion => potion.Potion?.Id.ToString(),
            RelicReward relic => relic.Relic?.Id.ToString(),
            SpecialCardReward => special?.Id?.ToString(),
            _ => null
        };
        var report=new RouteRewardReport(reward.GetType().Name,ReadChoice("Reward",reward.Description),
            reward is GoldReward gold?gold.Amount:0,id??"",RouteRewardStatus.Offered,
            reward is CardReward cards?[CardRound(cards)]:
                special?.Id is {} cardId?[new([new(new DeckCardSnapshot {CardId=cardId.ToString(),
                    UpgradeLevel=special.CurrentUpgradeLevel})],[])]:[]);
        if(source!=null && Owner(source) is {} owner)
            report=report with {SourcePlayer=PlayerId(owner),SourceMetric=metric,
                SourceRelic=source is RelicModel?SourceId(source):"",
                SourceCard=source is CardModel card?DeckCapture.SnapshotCard(card,DeckCapture.Identity(card).Id):null};
        if(reward is CardReward {CanReroll:true} reroll && RuleContributionCapture.RerollSources.TryGetValue(reroll,out var enabler))
            report=report with {RerollProvider=new(SourceId(enabler),PlayerId(enabler.Owner),"rewardReroll")};
        var capture=new RewardCapture(reward,report);
        CapturedRewards.AddOrUpdate(reward,capture);
        return capture;
    }

    [HarmonyPatch(typeof(RewardsSetSynchronizer),nameof(RewardsSetSynchronizer.BeginRewardsSet))]
    private static class RewardsOffered
    {
        private static void Prefix(RewardsSet __0) => Observe(()=>
        {
            var run=__0.Player.RunState;
            var source=RoomSource(run);
            var room=__0.Room??(source!=null || run.CurrentRoom is EventRoom or TreasureRoom or RestSiteRoom?run.CurrentRoom:null);
            if(room==null || !ReferenceEquals(room,run.CurrentRoom) ||
                run.CurrentMapPointHistoryEntry is not {} point) return;
            var model=room switch {CombatRoom combat=>combat.Encounter.Id,EventRoom ev=>ev.ModelId,_=>null};
            int index=point.Rooms.FindLastIndex(r=>r.RoomType==room.RoomType && (model==null || r.ModelId==model));
            if(index<0 || CapturedRewardSets.TryGetValue(__0,out _))return;
            var rooms=SeenRewards.GetOrCreateValue(point);
            if(!rooms.TryGetValue(index,out var players))rooms[index]=players=new();
            var id=PlayerId(__0.Player);
            if(!players.TryGetValue(id,out var rewards))players[id]=rewards=new();
            var set=__0.Rewards.SelectMany(r=>CaptureRewards(r,source)).ToList();
            rewards.AddRange(set);
            CapturedRewardSets.Add(__0,set);
            SyncRoute();
        });

        private static void Postfix(RewardsSet __0,Task __result)
        {
            if(CapturedRewardSets.TryGetValue(__0,out var set)) CompleteRewards(__result,set);
        }
    }

    private static async void CompleteRewards(Task native,List<RewardCapture> rewards)
    {
        try { await native; }
        catch { return; }
        Observe(()=>
        {
            foreach(var capture in rewards)
                if(capture.Native.SuccessfullySelected)capture.Claim();
                else capture.Report=capture.Report with {Status=RouteRewardStatus.Skipped};
            SyncRoute();
        });
    }

    [HarmonyPatch(typeof(Reward),"SelectUnsynchronized")]
    private static class RewardSelected
    {
        private static void Prefix(Reward __instance,out int __state)
        {
            int start=0;
            if(__instance is CardReward && CapturedRewards.TryGetValue(__instance,out _))
                Observe(()=>start=CardChoices(__instance)?.Count??0);
            __state=start;
        }

        private static void Postfix(Reward __instance,int __state,ref Task<bool> __result)
        {
            if(CapturedRewards.TryGetValue(__instance,out var capture)) __result=RecordRewardResult(__result,capture,__state);
        }
    }

    private static List<CardChoiceHistoryEntry>? CardChoices(Reward reward) =>
        reward.Player.RunState.CurrentMapPointHistoryEntry?.GetEntry(reward.Player.NetId).CardChoices;

    private static async Task<bool> RecordRewardResult(Task<bool> native,RewardCapture capture,int firstChoice)
    {
        bool success=await native;
        Observe(()=>
        {
            if(capture.Native.SuccessfullySelected)capture.Claim();
            if(capture.Native is CardReward && capture.Report.Rounds.LastOrDefault() is {} round &&
                CardChoices(capture.Native) is {} choices)
            {
                foreach(var picked in choices.Skip(firstChoice).Where(c=>c.wasPicked))
                {
                    int index=round.Cards.FindIndex(c=>!c.Selected && c.Face.CardId==picked.Card.Id?.ToString() &&
                        c.Face.UpgradeLevel==picked.Card.CurrentUpgradeLevel);
                    if(index>=0)round.Cards[index]=round.Cards[index] with {Selected=true};
                }
            }
            SyncRoute();
        });
        return success;
    }

    [HarmonyPatch(typeof(CardReward),nameof(CardReward.Reroll))]
    private static class RewardRerolled
    {
        private static void Postfix(CardReward __instance) => Observe(()=>
        {
            if(!CapturedRewards.TryGetValue(__instance,out var capture))return;
            capture.Report.Rounds.Add(CardRound(__instance));
            SyncRoute();
        });
    }

    [HarmonyPatch(typeof(CardRewardAlternative),nameof(CardRewardAlternative.Generate))]
    private static class RewardActionsOffered
    {
        private static void Postfix(CardReward __0,IReadOnlyList<CardRewardAlternative> __result) => Observe(()=>
        {
            if(!CapturedRewards.TryGetValue(__0,out var capture))return;
            var round=capture.Report.Rounds[^1];
            foreach(var option in __result)
            {
                AlternativeSources.TryGetValue(option,out var relic);
                var provider=relic!=null?new OfferProvider(SourceId(relic),PlayerId(relic.Owner),"rewardOption"):
                    option.OptionId=="REROLL" && capture.Report.Rounds.Count==1?capture.Report.RerollProvider:null;
                int index=round.Actions.FindIndex(a=>a.Id==option.OptionId);
                if(index<0)
                {
                    index=round.Actions.Count;
                    round.Actions.Add(new(ReadChoice("Reward",option.Title),option.OptionId) {Provider=provider});
                }
                RewardActions.AddOrUpdate(option,new RewardActionCapture(round,index,relic));
            }
            SyncRoute();
        });
    }

    [HarmonyPatch(typeof(CardRewardAlternative),"get_OnSelect")]
    private static class RewardActionSelected
    {
        private static void Postfix(CardRewardAlternative __instance,ref Func<Task> __result)
        {
            if(__result==null || !RewardActions.TryGetValue(__instance,out var action))return;
            var native=__result;
            __result=async ()=>
            {
                var previous=ResourceCapture.RoomEffectSource.Value;
                try
                {
                    if(action.Source!=null)ResourceCapture.RoomEffectSource.Value=action.Source;
                    await native();
                }
                finally { ResourceCapture.RoomEffectSource.Value=previous; }
                Observe(()=>
                {
                    action.Round.Actions[action.Index]=action.Round.Actions[action.Index] with {Selected=true};
                    SyncRoute();
                });
            };
        }
    }
}
