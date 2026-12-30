using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class RuleContributionCapture
{
    internal static void RoomMetric(AbstractModel source,Player recipient,string metric,int amount,PotionModel? potion=null,string? relicId=null) =>
        RoomCapture.SaveRoomEffect(source,room=>(source switch {CardModel=>room.CardEffects,PotionModel=>room.PotionEffects,_=>room.RelicEffects}).Add(new() {Source=SourceId(source),
            PlayerId=PlayerId(Owner(source)!),SourceInstanceId=source is CardModel c?DeckCapture.Identity(c).Id:null,
            RecipientId=PlayerId(recipient),Metric=metric,Amount=amount,RelicId=relicId,Potion=potion==null?null:PotionCapture.PotionFace(potion)}));

    internal static void ChangedResource(Player player,int change,string gain,string loss)
    {
        if(change==0)return;
        string metric=change>0?gain:loss;
        if(CommandCapture.Item(player,metric,Math.Abs(change)))return;
        if(state!=null && ReferenceEquals(player.Creature.CombatState,state) && ((Frame?.Model??Trigger())!=null || MechanismCapture.Resource(player,metric)!=null))
            ResourceCapture.Resource(player,metric,Math.Abs(change));
        else if(RoomCapture.RoomSource(player.RunState,includePotions:true) is {} source)
            RoomMetric(source,player,metric,Math.Abs(change));
    }

    [HarmonyPatch(typeof(Player),nameof(Player.Gold),MethodType.Setter)]
    private static class GoldChange
    {
        private static void Prefix(Player __instance,out int __state)=>__state=__instance.Gold;
        private static void Postfix(Player __instance,int __state)
        {
            int delta=__instance.Gold-__state;
            if(delta>0 && SettledRuleCapture.GoldReceiptScope.Value is {} transaction && ReferenceEquals(transaction.Player,__instance))transaction.Gained+=delta;
            Observe(()=>ChangedResource(__instance,delta,"goldGained","goldLost"));
        }
    }

    [HarmonyPatch(typeof(Creature),"SetMaxHpInternal")]
    private static class MaxHpChangeRecorded
    {
        private static void Prefix(Creature __instance,out int __state)=>__state=__instance.MaxHp;
        private static void Postfix(Creature __instance,int __state)
        {
            if(__instance.Player is {} p)Observe(()=>ChangedResource(p,__instance.MaxHp-__state,"maxHpGained","maxHpLost"));
        }
    }

    [HarmonyPatch(typeof(Player),"SetMaxPotionCountInternal")]
    private static class PotionCapacity
    {
        private static void Prefix(Player __instance,out int __state)=>__state=__instance.MaxPotionCount;
        private static void Postfix(Player __instance,int __state)=>Observe(()=>ChangedResource(__instance,__instance.MaxPotionCount-__state,"potionSlotsGained","potionSlotsLost"));
    }

    // The callback is issued once per refused draw operation, also for a refused batch.
    [HarmonyPatch(typeof(Hook),nameof(Hook.AfterPreventingDraw))]
    private static class DrawRefused
    {
        private static void Prefix(AbstractModel __1)=>Observe(()=>RuleAmount(__1,"drawBlocked",1,Trigger()));
    }

    internal static void RuleAmount(AbstractModel model,string metric,decimal amount,CardModel? target,Player? recipient=null)
    {
        if(amount<=0 || state==null || Current==null || ResolveProvider(model) is not {} source)return;
        RecordEffect(source.Owner,source.Source,target==null?"":SourceId(target),metric,amount,
            target==null?"":PlayerId(target.Owner),source.SourcePlay,target==null?"":PlayId(target),
            recipient:recipient==null?null:PlayerId(recipient),sourceInstanceId:SourceInstance(model,source.SourcePlay));
        ModRuntime.Touch();
    }

    internal sealed record RewardProvider(RelicModel Relic,string Metric);
    internal static readonly ConditionalWeakTable<Reward,RewardProvider> RewardSources=new();
    internal static readonly ConditionalWeakTable<CardReward,RelicModel> RerollSources=new();
    private sealed record RewardState(Reward[] Rewards,HashSet<CardReward> Rerollable);
    private static void BeforeRewardRule(List<Reward> __1,out RewardState __state)=>
        __state=new(__1.ToArray(),__1.OfType<CardReward>().Where(c=>c.CanReroll).ToHashSet());
    private static void AfterRewardRule(RelicModel __instance,List<Reward> __1,bool __result,RewardState __state)
    {
        if(!__result)return;
        // A rule can change an existing offer without adding or replacing a reward.
        foreach(var card in __1.OfType<CardReward>())
            if(!card.CanReroll)RerollSources.Remove(card);
            else if(!__state.Rerollable.Contains(card))RerollSources.AddOrUpdate(card,__instance);
        bool replaced=__state.Rewards.Except(__1).Any();
        foreach(var reward in __1.Except(__state.Rewards))
            RewardSources.AddOrUpdate(reward,new(__instance,replaced?"rewardReplacement":"rewardOffered"));
    }

    private static readonly HashSet<MethodInfo> RuleObservers=new();
    internal static void WatchRule(MethodInfo method,AbstractModel model)
    {
        if(!method.IsVirtual || method.IsAbstract || method.DeclaringType==typeof(AbstractModel))return;
        (Type? observer,string? before,string? after)=method.Name switch
        {
            "TryModifyRewards" or "TryModifyRewardsLate" or "TryReplaceDefaultRoomRewards" or "TryModifyRestSiteHealRewards" when model is RelicModel=>(typeof(RuleContributionCapture),nameof(BeforeRewardRule),nameof(AfterRewardRule)),
            "ModifyCardRewardCreationOptions" or "ModifyCardRewardCreationOptionsLate" when model is RelicModel=>(typeof(RoomCapture),null,nameof(RoomCapture.RewardPoolChanged)),
            "ModifyGoldGained"=>(typeof(SettledRuleCapture),null,nameof(SettledRuleCapture.GoldAdjusted)),
            "ShouldPlayerResetEnergy"=>(typeof(TurnResourceCapture),null,nameof(TurnResourceCapture.EnergyPreserved)),
            "ShouldFlush"=>(typeof(CardCapture),null,nameof(CardCapture.HandPreserved)),
            "ModifyRestSiteHealAmount" when model is RelicModel or CardModel=>(typeof(RoomCapture),null,nameof(RoomCapture.RestAmountChanged)),
            "ModifyPowerAmountGivenAdditive" or "ModifyPowerAmountGivenMultiplicative"=>(typeof(StatusTracking),null,nameof(StatusTracking.GivenAmountChanged)),
            "TryModifyPowerAmountReceived"=>(typeof(StatusTracking),null,nameof(StatusTracking.ReceivedAmountChanged)),
            "ModifyHpLostAfterOsty" or "ModifyHpLostAfterOstyLate"=>(typeof(DamageCapture),null,nameof(DamageCapture.HpLossStep)),
            "ShouldForcePotionReward" when model is RelicModel=>(typeof(RoomCapture),null,nameof(RoomCapture.PotionGuaranteed)),
            "TryModifyCardRewardAlternatives" when model is RelicModel=>(typeof(RoomCapture),nameof(RoomCapture.BeforeRewardActions),nameof(RoomCapture.AfterRewardActions)),
            "ModifyNextEvent" when model is CardModel or RelicModel=>(typeof(SettledRuleCapture),null,nameof(SettledRuleCapture.EventChanged)),
            "ShouldGenerateTreasure" when model is CardModel or RelicModel=>(typeof(SettledRuleCapture),null,nameof(SettledRuleCapture.TreasureRefused)),
            "ModifyShuffleOrder"=>(typeof(CardCapture),nameof(CardCapture.BeforeShuffleOrder),nameof(CardCapture.AfterShuffleOrder)),
            "ModifyUnknownMapPointRoomTypes" when model is CardModel or RelicModel=>(typeof(SettledRuleCapture),nameof(SettledRuleCapture.BeforeRoomPool),nameof(SettledRuleCapture.AfterRoomPool)),
            "ShouldProcurePotion"=>(typeof(SettledRuleCapture),null,nameof(SettledRuleCapture.RefusedPotion)),
            "ShouldDisableRemainingRestSiteOptions" when model is CardModel or RelicModel=>(typeof(RoomCapture),null,nameof(RoomCapture.RestContinues)),
            "ModifyGeneratedMap" or "ModifyGeneratedMapLate" when model is RelicModel or CardModel=>(typeof(SettledRuleCapture),nameof(SettledRuleCapture.BeforeMapRule),nameof(SettledRuleCapture.AfterMapRule)),
            "ShouldTakeExtraTurn" or "ShouldTakeExtraTurnEarly" or "ShouldTakeExtraTurnLate"=>(typeof(SettledRuleCapture),null,nameof(SettledRuleCapture.ExtraTurnAllowed)),
            "ShouldRefillMerchantEntry" when model is RelicModel=>(typeof(RuleContributionCapture),null,nameof(RefillAllowed)),
            "TryModifyCardRewardOptions" or "TryModifyCardRewardOptionsLate" when model is RelicModel=>(typeof(RoomCapture),nameof(RoomCapture.BeforeRewardCards),nameof(RoomCapture.AfterRewardCards)),
            "ShouldPayExcessEnergyCostWithStars"=>(typeof(RuleContributionCapture),null,nameof(StarPaymentAllowed)),
            "TryModifyRestSiteOptions" when model is RelicModel or CardModel=>(typeof(RoomCapture),nameof(RoomCapture.BeforeRestOptions),nameof(RoomCapture.AfterRestOptions)),
            "ModifyMerchantPrice" when model is RelicModel=>(typeof(RuleContributionCapture),null,nameof(PriceModified)),
            "TryModifyEnergyCostInCombat" or "TryModifyEnergyCostInCombatLate" or "TryModifyStarCost"=>(typeof(RuleContributionCapture),null,nameof(PaymentModified)),
            "ModifyCardPlayCount"=>(typeof(CardCapture),null,nameof(CardCapture.ReplayCountModified)),
            "ModifyAttackHitCount"=>(typeof(RuleContributionCapture),null,nameof(HitsModified)),
            "ModifyXValue"=>(typeof(RuleContributionCapture),null,nameof(XModified)),
            "ShouldAllowFreeTravel" when model is RelicModel=>(typeof(RuleContributionCapture),null,nameof(TravelAllowed)),
            "AfterRoomEntered" when model is RelicModel && AccessTools.Method(model.GetType(),"ShouldAllowFreeTravel")?.DeclaringType!=typeof(AbstractModel)
                =>(typeof(TravelCharge),nameof(TravelCharge.Before),nameof(TravelCharge.After)),
            _=>(null,null,null)
        };
        if(observer==null || after==null || !RuleObservers.Add(method))return;
        Observe(()=>ResourceCapture.ModelObservers.Patch(method,prefix:before==null?null:new HarmonyMethod(observer,before),
            postfix:new HarmonyMethod(observer,after)));
    }

    private sealed class TravelEvidence
    {
        public readonly Dictionary<(int Act,MegaCrit.Sts2.Core.Map.MapCoord From),RelicModel> Permissions=new();
        public readonly ConditionalWeakTable<MegaCrit.Sts2.Core.Runs.History.MapPointHistoryEntry,object> Settled=new();
    }
    private static readonly ConditionalWeakTable<RunState,TravelEvidence> Travel=new();

    [HarmonyPatch(typeof(Hook),nameof(Hook.ShouldAllowFreeTravel))]
    private static class TravelQuery
    {
        private static void Prefix(IRunState __0)
        {
            if(__0 is RunState run && run.CurrentMapPoint is {} from && Travel.TryGetValue(run,out var evidence))
                evidence.Permissions.Remove((run.CurrentActIndex,from.coord));
        }
    }

    private static void TravelAllowed(RelicModel __instance,bool __result)
    {
        if(__result && __instance.Owner.RunState is RunState run && run.CurrentMapPoint is {} from)
            Travel.GetOrCreateValue(run).Permissions[(run.CurrentActIndex,from.coord)]=__instance;
    }

    internal static void ConfirmTravel(RunState run,RelicModel? spent=null)
    {
        if(run.CurrentRoomCount!=1 || run.VisitedMapCoords.Count<2 ||
            run.CurrentMapPointHistoryEntry is not {} destination || run.CurrentMapPoint is not {} to ||
            run.Map.GetPoint(run.VisitedMapCoords[^2]) is not {} from)return;
        var evidence=Travel.GetOrCreateValue(run);
        evidence.Permissions.Remove((run.CurrentActIndex,from.coord),out var allowed);
        var provider=spent??allowed;
        if(provider==null || !provider.Owner.Relics.Contains(provider) || from.Children.Contains(to) ||
            evidence.Settled.TryGetValue(destination,out _))return;
        evidence.Settled.Add(destination,new());
        RoomMetric(provider,provider.Owner,"freeTravel",1);
    }

    private static class TravelCharge
    {
        internal static void Before(RelicModel __instance,out int __state)=>__state=__instance.DisplayAmount;
        internal static void After(RelicModel __instance,int __state,Task __result)
        {
            if(__result.IsCompletedSuccessfully)Observe(()=>Confirm());
            else Finish();
            async void Finish(){try{await __result;}catch{return;}Observe(()=>Confirm());}
            void Confirm()
            {
                if(__instance.DisplayAmount<__state && __instance.Owner.RunState is RunState run)ConfirmTravel(run,__instance);
            }
        }
    }

    private static void RefillAllowed(RelicModel __instance,MerchantEntry __0,bool __result)
    {
        if(__result && RoomCapture.Buying.Value is {} p && ReferenceEquals(p.Entry,__0))p.Refill=__instance;
    }

    private static void PriceModified(RelicModel __instance,MerchantEntry __1,decimal __2,decimal __result)
    {
        if(RoomCapture.Buying.Value is {} p && ReferenceEquals(p.Entry,__1) && (int)__result!=(int)__2)
            p.Prices.Add(new(SourceId(__instance),PlayerId(__instance.Owner),(int)__2,(int)__result));
    }

    internal sealed record Adjustment(AbstractModel Model,int Before,int After);
    internal sealed class Payment(CardModel card,BattleLedger ledger)
    {
        public readonly CardModel Card=card;
        public readonly BattleLedger Ledger=ledger;
        public readonly List<CostAdjustment<EffectProvider?>> Energy=new(), Stars=new();
        public AbstractModel? Exchange;
        public int? RequestedEnergy,RequestedStars;
    }
    internal static readonly AsyncLocal<Payment?> Paying=new();
    private sealed record Receipt(BattleLedger Ledger,int Level,int? Energy,int? Stars);
    private static readonly ConditionalWeakTable<CardModel,Receipt> Paid=new();

    internal static void AttachPayment(CardPlay play,CardPlayReport reported)
    {
        if(!Paid.TryGetValue(play.Card,out var receipt))return;
        Paid.Remove(play.Card);
        if(play.IsAutoPlay || !play.IsFirstInSeries || !ReferenceEquals(Current,receipt.Ledger) ||
            receipt.Level!=reported.UpgradeLevel)return;
        if(receipt.Energy==play.Resources.EnergySpent)reported.PaidEnergy=receipt.Energy;
        if(receipt.Stars==play.Resources.StarsSpent)reported.PaidStars=receipt.Stars;
    }

    [HarmonyPatch(typeof(CardModel),"SpendResources")]
    private static class CardPayment
    {
        private static void Prefix(CardModel __instance,out Payment? __state)
        {
            __state=Paying.Value;
            Paid.Remove(__instance);
            Paying.Value=Current is {} ledger?new(__instance,ledger):null;
        }
        private static void Postfix(ref Task<(int,int)> __result)
        {
            if(Paying.Value is {} payment)__result=Complete(__result,payment);
        }
        private static async Task<(int,int)> Complete(Task<(int,int)> native,Payment payment)
        {
            var paid=await native;
            if(ReferenceEquals(payment.Ledger,Current))Observe(()=>
            {
                var (energy,stars)=paid;
                var card=payment.Card;
                if(card.IsUpgraded && payment.Exchange==null)
                {
                    // A temporary override or a second discount can mask an upgrade.
                    bool simpleEnergy=!card.EnergyCost.CostsX && !card.EnergyCost.HasLocalModifiers &&
                        payment.Energy.Count==0 && energy==card.EnergyCost.GetWithModifiers(CostModifiers.None);
                    bool simpleStars=!card.HasStarCostX && CardCapture.StarModifiers(card).Count==0 &&
                        payment.Stars.Count==0 && stars==card.BaseStarCost;
                    if(simpleEnergy || simpleStars)Paid.AddOrUpdate(card,new(payment.Ledger,card.CurrentUpgradeLevel,
                        simpleEnergy?energy:null,simpleStars?stars:null));
                }
                if(stars>0)SecondaryResourceCapture.RecordPayment(payment.Card.Owner,payment.Card,"starsSpent",stars);
                if(payment.Exchange is {} source && payment.RequestedEnergy is int requested && requested>energy &&
                    payment.RequestedStars is int starCost && stars>starCost)
                {
                    RuleAmount(source,"substitutedEnergy",requested-energy,payment.Card,payment.Card.Owner);
                    RuleAmount(source,"substituteStars",stars-starCost,payment.Card,payment.Card.Owner);
                    energy=requested;
                    stars=starCost;
                }
                Settle(payment.Energy,energy,paid.Item1,"energySaved","energySurcharge");
                Settle(payment.Stars,stars,paid.Item2,"starsSaved","starsSurcharge");
            });
            return paid;
            void Settle(List<CostAdjustment<EffectProvider?>> steps,int price,int paidAmount,string saved,string surcharge)
            {
                if(steps.Count==0 || steps[^1].After!=price)return;
                foreach(var step in steps)
                {
                    if(step.Source is not {} source)continue;
                    int after=step.After>step.Before?Math.Min(step.After,paidAmount):step.After;
                    if(step.After>step.Before && after<=step.Before)continue;
                    payment.Ledger.Report.CardChanges.Add(new() {Source=source.Source,PlayerId=source.Owner,
                        SourceCard=source.Face,SourcePlayId=source.SourcePlay,RecipientId=PlayerId(payment.Card.Owner),
                        Card=DeckCapture.SnapshotCard(payment.Card),Metric=step.After<step.Before?saved:surcharge,Before=step.Before,
                        After=after,Paid=paidAmount,Round=state?.RoundNumber??0});
                }
                ModRuntime.Touch();
            }
        }
        private static void Finalizer(Payment? __state)=>Paying.Value=__state;
    }

    private static void StarPaymentAllowed(AbstractModel __instance,Player __0,bool __result)
    {
        if(__result && Paying.Value is {} p && ReferenceEquals(p.Card.Owner,__0))p.Exchange=__instance;
    }
    [HarmonyPatch(typeof(CardEnergyCost),nameof(CardEnergyCost.GetAmountToSpend))]
    private static class RequestedEnergy
    {
        private static void Postfix(CardEnergyCost __instance,int __result)
        {
            if(Paying.Value is {} p && ReferenceEquals(p.Card.EnergyCost,__instance))p.RequestedEnergy=__result;
        }
    }
    [HarmonyPatch(typeof(CardModel),nameof(CardModel.GetStarCostWithModifiers))]
    private static class RequestedStars
    {
        private static void Postfix(CardModel __instance,int __result)
        {
            if(Paying.Value is {} p && ReferenceEquals(p.Card,__instance))p.RequestedStars=Math.Max(0,__result);
        }
    }

    private static void PaymentModified(AbstractModel __instance,CardModel __0,decimal __1,decimal __2,bool __result,MethodBase __originalMethod)
    {
        if(!__result || Paying.Value is not {} payment || !ReferenceEquals(payment.Card,__0))return;
        var steps=__originalMethod.Name=="TryModifyStarCost"?payment.Stars:payment.Energy;
        int before=Math.Max(0,(int)__1),after=Math.Max(0,(int)__2);
        if(before!=after)AddPriceStep(steps,ResolveProvider(__instance),before,after);
    }

    private static void AddPriceStep(List<CostAdjustment<EffectProvider?>> steps,EffectProvider? source,int before,int after)
    {
        // An unowned starting price is the baseline for subsequent attributable discounts.
        // A later unowned change still offsets recorded increases or reductions.
        if(source==null && steps.Count==0)return;
        CostAdjustment<EffectProvider?>.Add(steps,source,before,after);
        if(steps.Count==1 && steps[0].Source==null)steps.Clear();
    }

    // Each price query replaces the previous sample. Only a completed purchase or payment consumes it.
    [HarmonyPatch(typeof(Hook),nameof(Hook.ModifyMerchantPrice))]
    private static class MerchantPriceQuery
    {
        private static void Prefix(MerchantEntry __2)
        {
            if(RoomCapture.Buying.Value is {} buy && ReferenceEquals(buy.Entry,__2))buy.Prices.Clear();
        }
    }

    [HarmonyPatch]
    private static class PaymentQuery
    {
        private static IEnumerable<MethodBase> TargetMethods()=>typeof(Hook).GetMethods().Where(m=>
            m.Name is "ModifyEnergyCostInCombat" or "ModifyStarCost");
        private static void Prefix(CardModel __1,decimal __2,MethodBase __originalMethod)
        {
            if(Paying.Value is not {} p || !ReferenceEquals(p.Card,__1))return;
            bool stars=__originalMethod.Name=="ModifyStarCost";
            var steps=stars?p.Stars:p.Energy;
            steps.Clear();
            if(stars)
            {
                if(__1.HasStarCostX)return;
                int amount=Math.Max(0,__1.BaseStarCost);
                foreach(var mod in CardCapture.StarModifiers(__1))
                {
                    int next=Math.Max(0,mod.Cost);
                    AddPriceStep(steps,CardCapture.PriceSource(__1,mod),amount,next);
                    amount=next;
                }
            }
            else if(!__1.EnergyCost.CostsX && __1.EnergyCost.HasLocalModifiers)
            {
                int amount=__1.EnergyCost.GetWithModifiers(CostModifiers.None);
                if(amount<0)return;
                foreach(var mod in CardCapture.EnergyModifiers(__1.EnergyCost))
                {
                    int next=mod.Modify(amount);
                    AddPriceStep(steps,CardCapture.PriceSource(__1,mod),Math.Max(0,amount),Math.Max(0,next));
                    amount=next;
                }
            }
            if(steps.Count>0 && steps[^1].After!=Math.Max(0,(int)__2))steps.Clear();
        }
    }

    private static readonly ConditionalWeakTable<AttackCommand,List<Adjustment>> AttackRules=new();
    [HarmonyPatch(typeof(Hook),nameof(Hook.ModifyAttackHitCount))]
    private static class StartHitCount
    {
        private static void Prefix(AttackCommand __1)=>AttackRules.Remove(__1);
    }
    private static void HitsModified(AbstractModel __instance,AttackCommand __0,int __1,int __result)
    {
        if(Current!=null && __result!=__1)AttackRules.GetOrCreateValue(__0).Add(new(__instance,__1,__result));
    }

    [HarmonyPatch(typeof(AttackCommand),"AddResultsInternal")]
    private static class SettledHit
    {
        private static void ExtraTargets(AttackCommand command,CardModel card,CardPlay play)
        {
            if(Current==null || card.TargetType!=TargetType.AllEnemies || !ReferenceEquals(card,play.Card) ||
                !ReferenceEquals(ExecutingPlay.Value,play) || command.Results.LastOrDefault() is not {Count:>1} hits)return;
            var targets=hits.GroupBy(DamageCapture.DamagePass.OriginalEnemy).ToList();
            // A lethal hit can detach the enemy before AddResultsInternal runs.
            if(!ReferenceEquals(card.Owner.Creature.CombatState,state) ||
                targets.Any(t=>t.Key.Side!=MegaCrit.Sts2.Core.Combat.CombatSide.Enemy))return;
            var extra=TargetExpansion.FromSingle(targets.Select(t=>t.Sum(h=>(decimal)h.TotalDamage)).ToArray());
            if(extra==null)return;
            // Sovereign Blade uses this power to switch its single attack to all enemies.
            if(card is SovereignBlade && card.Owner.Creature.GetPower<SeekingEdgePower>() is {} power)
            {
                RuleAmount(power,"extraTargets",extra.Count,card);
                if(extra.Damage is {} amount)RuleAmount(power,"extraTargetDamage",amount,card);
            }
            else if(card.IsUpgraded && Current.FindPlay(PlayerId(card.Owner),PlayId(card,play)) is {} report)
                (report.ExpandedHits??=[]).Add(extra);
        }

        private static void Postfix(AttackCommand __instance)
        {
            if(__instance is {IsMultiTargeted:true,IsRandomlyTargeted:false,ModelSource:CardModel card,CardPlay:{} play} &&
                (card is SovereignBlade || card.IsUpgraded))Observe(()=>ExtraTargets(__instance,card,play));
            if(!AttackRules.TryGetValue(__instance,out var steps))return;
            Observe(()=>
            {
                int hit=__instance.Results.Count();
                if(hit<=0 || !__instance.Results.Last().Any())return;
                foreach(var step in steps.AsEnumerable().Reverse())
                {
                    if(hit>step.After)break;
                    if(hit<=step.Before)continue;
                    RuleAmount(step.Model,"extraHit",1,__instance.ModelSource as CardModel);
                    break;
                }
            });
        }
    }

    private static readonly ConditionalWeakTable<CardPlay,HashSet<(AbstractModel,string)>> ResolvedX=new();
    [ThreadStatic] private static string? resolvingX;
    [HarmonyPatch]
    private static class XResolution
    {
        private static IEnumerable<MethodBase> TargetMethods()=>typeof(CardModel).GetMethods().Where(m=>m.Name is "ResolveEnergyXValue" or "ResolveStarXValue");
        private static void Prefix(CardModel __instance,MethodBase __originalMethod,out string? __state)
        {
            __state=resolvingX;
            resolvingX=ReferenceEquals(Frame?.Model,__instance) && ReferenceEquals(ExecutingPlay.Value?.Card,__instance)?__originalMethod.Name:null;
        }
        private static void Finalizer(string? __state)=>resolvingX=__state;
    }
    private static void XModified(AbstractModel __instance,CardModel __0,int __1,int __result)
    {
        if(resolvingX is {} currency && __result>__1 && ExecutingPlay.Value is {} play && ReferenceEquals(play.Card,__0) &&
            ResolvedX.GetOrCreateValue(play).Add((__instance,currency)))Observe(()=>RuleAmount(__instance,"extraX",__result-__1,__0));
    }
}
