using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class CardCapture
{
    internal static void DeckMembership(CardModel card,bool added)
    {
        string metric=added?"deckAdded":"deckRemoved";
        if(RoomCapture.DeckChangeSource(card) is {} relic)RoomCapture.SaveDeckChange(relic,card,metric,added?0:1,added?1:0);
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

    // Rewards and shops may modify many offers. Credit only the actual card inserted into the permanent deck.
    private sealed record DeckOfferChange(AbstractModel Source,string Metric,int Before,int After,string Subject);
    private static readonly ConditionalWeakTable<CardModel,List<DeckOfferChange>> DeckOffers=new();

    private static void DeckProviderChangedCard(AbstractModel relic,CardModel card,string metric,int before,int after,string subject="")
    {
        if(card.Pile==null)DeckOffers.GetOrCreateValue(card).Add(new(relic,metric,before,after,subject));
        else RoomCapture.SaveDeckChange(relic,card,metric,before,after,subject);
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
            foreach(var change in retained)RoomCapture.SaveDeckChange(change.Source,card,change.Metric,change.Before,change.After,change.Subject);
        }
    }

    // Single-card and batch commands both call UpgradeInternal once per eligible card.
    [HarmonyPatch(typeof(CardModel),"UpgradeInternal")]
    private static class CombatCardUpgrade
    {
        private static void Prefix(CardModel __instance,out int? __state) =>
            __state=ChangesExistingCard(__instance) || RoomCapture.DeckChangeSource(__instance)!=null ? __instance.CurrentUpgradeLevel : null;

        private static void Postfix(CardModel __instance,int? __state)
        {
            if(RoomCapture.Resting.Value!=null)Observe(()=>RoomCapture.RecordRestUpgrade(__instance));
            if(__state is int before && __instance.CurrentUpgradeLevel>before)
                Observe(()=>
                {
                    if(RoomCapture.DeckChangeSource(__instance) is {} relic)
                        DeckProviderChangedCard(relic,__instance,"cardUpgraded",before,__instance.CurrentUpgradeLevel);
                    else RecordCardChange(__instance,"cardUpgraded",before,__instance.CurrentUpgradeLevel);
                });
        }
    }

    [HarmonyPatch(typeof(CardCmd),nameof(CardCmd.Enchant),[typeof(EnchantmentModel),typeof(CardModel),typeof(decimal)])]
    private static class CombatCardEnchantment
    {
        private static int Amount(CardModel card,EnchantmentModel enchantment) =>
            card.Enchantment is {} applied && applied.Id==enchantment.Id ? Math.Max(1,applied.Amount) : 0;

        private static void Prefix(EnchantmentModel __0,CardModel __1,out int? __state) =>
            __state=ChangesExistingCard(__1) || RoomCapture.DeckChangeSource(__1)!=null ? Amount(__1,__0) : null;

        private static void Postfix(EnchantmentModel __0,CardModel __1,int? __state)
        {
            if(__state is not int before)return;
            int after=Amount(__1,__0);
            if(after<=before)return;
            Observe(()=>
            {
                if(RoomCapture.DeckChangeSource(__1) is {} relic)
                {
                    DeckProviderChangedCard(relic,__1,"cardEnchanted",before,after,__0.Id.ToString());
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
        if(ReferenceEquals(pending.Ledger,Current) && ReferenceEquals(original,pending.Original) && CanRecordCardChange(replacement))
            RecordCardChange(replacement,"cardTransformed",0,1,pending.Face,original:original);
    }
}
