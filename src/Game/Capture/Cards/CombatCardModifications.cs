using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class CardCapture
{
    internal static void DeckMembership(CardModel card,bool added)
    {
        string metric=added?"deckAdded":"deckRemoved";
        if(!added && CommandCapture.Provider("remove_card") is {} account)
        {
            if(state!=null && Current?.Report.Completed==false)RecordCardChange(card,metric,1,0);
            else if(card.RunState is {} run)
            {
                var face=DeckCapture.SnapshotCard(card,DeckCapture.Identity(card).Id);
                RoomCapture.SaveRoomEffect(run,room=>room.CardChanges.Add(new() {PlayerId=account,Source=CommandSource.Id,
                    CommandAction=CommandCapture.For(account),
                    RecipientId=PlayerId(card.Owner),Origin="deck",DeckInstanceId=face.InstanceId,Card=face,Metric=metric,Before=1}));
            }
            return;
        }
        if(RoomCapture.DeckChangeSource(card) is {} relic)RoomCapture.SaveDeckChange(relic,card,metric,added?0:1,added?1:0);
        else if(added && DirectDeckAddition(card) is {} mod)RecordModDeckChange(card,mod,metric,0,1);
        else if(state!=null && Current is {} ledger && Frame?.Model is CardModel source && ReferenceEquals(card.RunState,source.RunState))
        {
            var face=DeckCapture.SnapshotCard(card,DeckCapture.Identity(card).Id);
            ledger.Report.CardChanges.Add(new() {Source=Register(source.Owner,source),SourceCard=DeckCapture.SnapshotCard(source),
                PlayerId=PlayerId(source.Owner),SourcePlayId=PlayId(source),RecipientId=PlayerId(card.Owner),
                Metric=metric,Origin="deck",DeckInstanceId=face.InstanceId,Card=face,Before=added?0:1,After=added?1:0});
            ModRuntime.Touch();
        }
    }

    // Transform and pile maintenance also remove cards internally. Only a native deck removal counts.
    private static readonly System.Threading.AsyncLocal<IReadOnlyList<CardModel>?> RemovingDeckCards=new();
    [HarmonyPatch(typeof(CardPileCmd),nameof(CardPileCmd.RemoveFromDeck),[typeof(IReadOnlyList<CardModel>),typeof(bool)])]
    private static class RemovingFromDeck
    {
        private static void Prefix(IReadOnlyList<CardModel> __0,out IReadOnlyList<CardModel>? __state)
        {
            __state=RemovingDeckCards.Value;
            RemovingDeckCards.Value=__0;
        }
        private static void Finalizer(IReadOnlyList<CardModel>? __state)=>RemovingDeckCards.Value=__state;
    }

    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Entities.Cards.CardPile),"RemoveInternal")]
    private static class DeckCardRemoved
    {
        private static void Postfix(MegaCrit.Sts2.Core.Entities.Cards.CardPile __instance,CardModel __0)
        {
            if(__instance.Type==MegaCrit.Sts2.Core.Entities.Cards.PileType.Deck && RemovingDeckCards.Value?.Contains(__0)==true &&
                !__instance.Cards.Contains(__0))Observe(()=>DeckMembership(__0,false));
        }
    }

    private static bool ChangesExistingCard(CardModel card) =>
        CanRecordCardChange(card) && !ReferenceEquals(Frame?.Model,card);

    [HarmonyPatch(typeof(CardModel),"AfflictInternal")]
    private static class CommandAffliction
    {
        private static void Prefix(CardModel __instance,out (DeckCardSnapshot? Face,string? Id,int Amount) __state)
        {
            DeckCardSnapshot? before=null;
            if(CommandCapture.Provider("cardAfflicted")!=null && LiveCard(__instance))
                Observe(()=>before=DeckCapture.SnapshotCard(__instance));
            __state=before==null?default:(before,__instance.Affliction?.Id.ToString(),__instance.Affliction?.Amount??0);
        }
        private static void Postfix(CardModel __instance,(DeckCardSnapshot? Face,string? Id,int Amount) __state)
        {
            if(__state.Face!=null && __instance.Affliction is {} effect)
                Observe(()=>RecordCardChange(__instance,"cardAfflicted",__state.Id==SourceId(effect)?__state.Amount:0,
                    Math.Max(1,effect.Amount),__state.Face,SourceId(effect)));
        }
    }

    [HarmonyPatch(typeof(CardPileCmd),nameof(CardPileCmd.RemoveFromCombat),[typeof(CardModel),typeof(bool)])]
    private static class CommandRemoval
    {
        private static void Prefix(CardModel __0,out DeckCardSnapshot? __state)
        {
            DeckCardSnapshot? before=null;
            if(CommandCapture.Provider("remove_card")!=null && LiveCard(__0))
                Observe(()=>before=DeckCapture.SnapshotCard(__0));
            __state=before;
        }
        private static async void Postfix(CardModel __0,DeckCardSnapshot? __state,System.Threading.Tasks.Task __result)
        {
            if(__state==null)return;
            var ledger=Current;
            try {await __result;}catch{return;}
            if(Current==ledger && !LiveCard(__0))Observe(()=>RecordCardChange(__0,"cardRemoved",1,0,__state));
        }
    }

    // Rewards and shops may modify many offers. Credit only the actual card inserted into the permanent deck.
    private sealed record DeckOfferChange(AbstractModel Source,string Metric,int Before,int After,string Subject,
        RouteRestCard? Upgrade);
    private static readonly ConditionalWeakTable<CardModel,List<DeckOfferChange>> DeckOffers=new();

    private static void DeckProviderChangedCard(AbstractModel relic,CardModel card,string metric,int before,int after,
        string subject="",RouteRestCard? upgrade=null)
    {
        if(card.Pile==null)DeckOffers.GetOrCreateValue(card).Add(new(relic,metric,before,after,subject,upgrade));
        else RoomCapture.SaveDeckChange(relic,card,metric,before,after,subject,upgrade:upgrade);
    }

    [HarmonyPatch]
    private static class ChangedOfferInstance
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()=>
            typeof(MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult).GetMethods().Where(m=>m.Name=="ModifyCard");
        private static void Prefix(MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult __instance,out CardModel __state)=>__state=__instance.Card;
        private static void Postfix(MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult __instance,CardModel __state)
        {
            var next=__instance.Card;
            if(!ReferenceEquals(__state,next) && next.CloneOf==__state && DeckOffers.TryGetValue(__state,out var previous))
                DeckOffers.GetOrCreateValue(next).InsertRange(0,previous);
        }
    }

    internal static void ConfirmDeckOffer(CardModel card)
    {
        if(!DeckOffers.TryGetValue(card,out var changes))return;
        DeckOffers.Remove(card);
        foreach(var chain in changes.GroupBy(change=>(change.Metric,change.Subject)))
        {
            int settled=chain.Key.Metric=="cardUpgraded"?card.CurrentUpgradeLevel:
                card.Enchantment is {} enchant && enchant.Id.ToString()==chain.Key.Subject?Math.Max(1,enchant.Amount):0;
            // Keep the contiguous changes that explain the delivered card, including successive upgrades by different sources.
            var retained=new Stack<DeckOfferChange>();
            foreach(var change in chain.Reverse())
            {
                if(change.After!=settled || !ReferenceEquals(card.RunState,Owner(change.Source)?.RunState))break;
                retained.Push(change);
                settled=change.Before;
            }
            foreach(var change in retained)RoomCapture.SaveDeckChange(change.Source,card,change.Metric,change.Before,
                change.After,change.Subject,upgrade:change.Upgrade);
        }
    }

    // Smith and combat upgrades sample the same fields, without invoking cost hooks.
    internal sealed class UpgradeSample
    {
        private readonly Dictionary<string,decimal> values=new();
        internal decimal? Damage {get;}
        internal UpgradeSample(CardModel card)
        {
            foreach(var variable in card.DynamicVars.Values)
            {
                var basis=variable.BaseValue-(GrowthFor(card,variable)?.Additive??0);
                if(variable is DamageVar && variable.Name=="Damage")Damage=basis;
                else values[variable.Name]=basis;
            }
            if(!card.EnergyCost.CostsX)values["$energy"]=card.EnergyCost.GetWithModifiers(CostModifiers.None);
            if(!card.HasStarCostX)values["$stars"]=card.BaseStarCost;
            if(card.TargetType is TargetType.AnyEnemy or TargetType.AllEnemies)
                values["$allEnemies"]=card.TargetType==TargetType.AllEnemies?1:0;
        }

        internal List<UpgradeStat>? ChangesTo(UpgradeSample after)
        {
            List<UpgradeStat>? stats=null;
            foreach(var (key,before) in values)
                if(after.values.TryGetValue(key,out var value) && value!=before && before>=0 && value>=0)
                    (stats??=[]).Add(new(key,before,value));
            return stats;
        }

        internal RouteRestCard Finish(DeckCardSnapshot before,DeckCardSnapshot face,CardModel card)
        {
            var after=new UpgradeSample(card);
            return new(before,face){DamageBefore=Damage,DamageAfter=after.Damage,UpgradeStats=ChangesTo(after)};
        }
    }

    // Single-card and batch commands both call UpgradeInternal once per eligible card.
    [HarmonyPatch(typeof(CardModel),"UpgradeInternal")]
    private static class CombatCardUpgrade
    {
        private sealed record UpgradeState(CardModel? Previous,int? Level,UpgradeSample? Sample,DeckCardSnapshot? Deck);
        private static void Prefix(CardModel __instance,out UpgradeState __state)
        {
            int? level=!ReferenceEquals(rebuilding,__instance) &&
                (ChangesExistingCard(__instance) || RoomCapture.DeckChangeSource(__instance)!=null) ? __instance.CurrentUpgradeLevel : null;
            UpgradeSample? sample=null;
            DeckCardSnapshot? deck=null;
            if(level!=null)Observe(()=>
            {
                sample=new(__instance);
                if(CommandCapture.Provider("cardUpgraded")!=null)deck=DeckCapture.SnapshotCard(__instance);
                else if(RoomCapture.DeckChangeSource(__instance)!=null)
                    deck=DeckCapture.SnapshotCard(__instance,DeckCapture.Identity(__instance).Id);
            });
            __state=new(upgrading,level,sample,deck);
            upgrading=__instance;
        }
        private static void Finalizer(UpgradeState __state)=>upgrading=__state.Previous;

        private static void Postfix(CardModel __instance,UpgradeState __state)
        {
            if(RoomCapture.Resting.Value!=null)Observe(()=>RoomCapture.RecordRestUpgrade(__instance));
            if(__state.Level is int before && __instance.CurrentUpgradeLevel>before)
                Observe(()=>
                {
                    if(RoomCapture.DeckChangeSource(__instance) is {} relic)
                    {
                        RouteRestCard? upgrade=null;
                        if(__state.Deck is {} original && __state.Sample is {} sample)
                            Observe(()=>upgrade=sample.Finish(original,DeckCapture.SnapshotCard(__instance,original.InstanceId),__instance));
                        DeckProviderChangedCard(relic,__instance,"cardUpgraded",before,__instance.CurrentUpgradeLevel,upgrade:upgrade);
                    }
                    else if(RecordCardChange(__instance,"cardUpgraded",before,__instance.CurrentUpgradeLevel,__state.Deck) is {} change &&
                        __state.Sample is {} previous)
                    {
                        var after=new UpgradeSample(__instance);
                        if(previous.Damage is {} old && after.Damage is {} value && value>old)change.UpgradeDamage=new(old,value);
                        change.UpgradeStats=previous.ChangesTo(after);
                    }
                });
        }
    }

    [HarmonyPatch(typeof(CardCmd),nameof(CardCmd.Enchant),[typeof(EnchantmentModel),typeof(CardModel),typeof(decimal)])]
    private static class CombatCardEnchantment
    {
        private static int Amount(CardModel card,EnchantmentModel enchantment) =>
            card.Enchantment is {} applied && applied.Id==enchantment.Id ? Math.Max(1,applied.Amount) : 0;

        private static void Prefix(EnchantmentModel __0,CardModel __1,out (int? Before,string? Mod) __state)
        {
            string? mod=DeckMod(__1,typeof(CardCmd),nameof(CardCmd.Enchant));
            __state=(mod!=null || ChangesExistingCard(__1) || RoomCapture.DeckChangeSource(__1)!=null ? Amount(__1,__0) : null,mod);
        }

        private static void Postfix(EnchantmentModel __0,CardModel __1,(int? Before,string? Mod) __state)
        {
            if(__state.Before is not int before)return;
            int after=Amount(__1,__0);
            if(after<=before)return;
            Observe(()=>
            {
                if(RoomCapture.DeckChangeSource(__1) is {} relic)
                {
                    DeckProviderChangedCard(relic,__1,"cardEnchanted",before,after,__0.Id.ToString());
                    return;
                }
                if(__state.Mod is {} mod)
                {
                    RecordModDeckChange(__1,mod,"cardEnchanted",before,after,__0.Id.ToString());
                    return;
                }
                // Some cards finish configuring their new cards after adding them to the hand.
                if(Frame?.Model is CardModel source && DeckCapture.Generated(__1) is {} generated &&
                    generated.PlayId.Length>0 && generated.PlayId==PlayId(source) && generated.Source==SourceId(source))
                {
                    generated.Card=DeckCapture.SnapshotCard(__1);
                    generated.FinalCard=null;
                    ModRuntime.Touch();
                    return;
                }
                RecordCardChange(__1,"cardEnchanted",before,after,subject:__0.Id.ToString());
            });
        }
    }

    private sealed record PendingDeckTransform(AbstractModel Source,CardModel Original,DeckCardSnapshot Face);
    private static readonly ConditionalWeakTable<CardModel,PendingDeckTransform> DeckTransforms=new();
    private sealed record PendingCardTransform(BattleLedger Ledger,CardModel Original,DeckCardSnapshot Face);
    private static readonly ConditionalWeakTable<CardModel,PendingCardTransform> PendingTransforms=new();

    internal static void CaptureTransformBefore(CardModel original,CardModel replacement)
    {
        if(original.Pile!=null && RoomCapture.DeckChangeSource(original) is {} relic)
            DeckTransforms.AddOrUpdate(replacement,new(relic,original,DeckCapture.SnapshotCard(original,DeckCapture.Identity(original).Id)));
        if(Current!=null && ChangesExistingCard(original))
            PendingTransforms.AddOrUpdate(replacement,new(Current,original,DeckCapture.SnapshotCard(original)));
    }

    internal static void CaptureTransformAfter(CardModel original,CardModel replacement)
    {
        if(DeckTransforms.TryGetValue(replacement,out var deck))
        {
            DeckTransforms.Remove(replacement);
            if(ReferenceEquals(original,deck.Original) && replacement.Pile?.Type==MegaCrit.Sts2.Core.Entities.Cards.PileType.Deck)
                RoomCapture.SaveDeckChange(deck.Source,replacement,"cardTransformed",0,1,original:deck.Face);
        }
        if(!PendingTransforms.TryGetValue(replacement,out var pending))return;
        PendingTransforms.Remove(replacement);
        if(ReferenceEquals(pending.Ledger,Current) && ReferenceEquals(original,pending.Original) &&
            (CanRecordCardChange(replacement) || LiveCard(replacement) && MechanismCapture.CardChange(original)!=null))
            RecordCardChange(replacement,"cardTransformed",0,1,pending.Face,original:original);
    }
}
