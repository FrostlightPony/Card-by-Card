using System.Threading;
using System.Runtime.CompilerServices;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using System.Collections.Generic;
using System.Reflection;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class CardCapture
{
    internal static void ClearExhaustScope()
    {
        Exhausting.Value=null;
        DirectDelivery.Value=null;
    }

    private sealed record ExhaustOperation(BattleLedger Ledger, CardModel Card, PileType From, bool Ethereal,
        AbstractModel? Source, CardModel? Trigger, string PlayId, string? Mechanism)
    {
        public bool Recorded { get; set; }
    }
    private static readonly AsyncLocal<ExhaustOperation?> Exhausting = new();

    // This command carries the Ethereal flag and the native choice context. Its call alone
    // is not a success: it also returns early during combat cleanup or for a dead owner.
    [HarmonyPatch(typeof(CardCmd), nameof(CardCmd.Exhaust))]
    private static class ExhaustStarted
    {
        private static void Prefix(PlayerChoiceContext choiceContext, CardModel card, bool causedByEthereal, out ExhaustOperation? __state)
        {
            __state = Exhausting.Value;
            if (state == null || Current == null || !ReferenceEquals(card.Owner?.Creature.CombatState, state)) return;
            var from = card.Pile?.Type ?? PileType.None;
            var trigger = causedByEthereal ? null : Trigger();
            var source = causedByEthereal ? card : ImmediateSource(choiceContext, null) ?? trigger;
            var mechanism=source==null?MechanismCapture.DirectMod(typeof(CardCmd),nameof(CardCmd.Exhaust)):null;
            Exhausting.Value = new(Current, card, from, causedByEthereal, source, trigger, PlayId(trigger),mechanism);
        }
        private static void Finalizer(ExhaustOperation? __state) => Exhausting.Value = __state;
    }

    internal sealed record ShufflePosition(CardModel Original,CardModel Final,AbstractModel Source);
    internal static readonly AsyncLocal<Dictionary<int,ShufflePosition>?> ShufflingPiles=new();
    internal static void BeforeShuffleOrder(List<CardModel> __1,out CardModel[]? __state)
        =>__state=ShufflingPiles.Value==null?null:__1.ToArray();
    internal static void AfterShuffleOrder(AbstractModel __instance,List<CardModel> __1,CardModel[]? __state)
    {
        if(ShufflingPiles.Value is not {} positions || __state==null || __state.Length!=__1.Count)return;
        for(int i=0;i<__1.Count;i++)
        {
            if(ReferenceEquals(__state[i],__1[i]))continue;
            var original=positions.TryGetValue(i,out var old) && ReferenceEquals(old.Final,__state[i])?old.Original:__state[i];
            if(ReferenceEquals(original,__1[i]))positions.Remove(i);
            else positions[i]=new(original,__1[i],__instance);
        }
    }

    [HarmonyPatch]
    private static class ShuffleBoundary
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
            AccessTools.GetDeclaredMethods(typeof(CardPileCmd)).FindAll(method=>method.Name==nameof(CardPileCmd.Shuffle));

        private static void Prefix(out Dictionary<int,ShufflePosition>? __state)
        {
            __state=ShufflingPiles.Value;
            ShufflingPiles.Value=new();
        }
        private static void Finalizer(Dictionary<int,ShufflePosition>? __state)=>ShufflingPiles.Value=__state;
    }

    internal static readonly ConditionalWeakTable<CardModel,CardChangeReport> UnclassifiedDeliveries=new();

    // The native overloads delegate to one another. Keep the original direct caller
    // only for the supplied cards, until the game confirms the actual pile change.
    private sealed record ModDelivery(BattleLedger? Battle,CardModel[] Cards,string Source,bool Generated,PileType? Destination)
    {
        internal bool Includes(CardModel card)=>System.Array.Exists(Cards,c=>ReferenceEquals(c,card));
    }
    private static readonly AsyncLocal<ModDelivery?> DirectDelivery=new();

    internal static string? DirectGeneration(CardModel card)=>DirectDelivery.Value is {Generated:true} delivery &&
        ReferenceEquals(delivery.Battle,Current) && delivery.Includes(card)?delivery.Source:null;

    private static string? DirectDeckAddition(CardModel card)=>DirectDelivery.Value is {Generated:false,Destination:PileType.Deck} delivery &&
        ReferenceEquals(delivery.Battle,Current) && delivery.Includes(card)?delivery.Source:null;

    [HarmonyPatch]
    private static class AddingModCard
    {
        private static IEnumerable<MethodBase> TargetMethods()=>
            AccessTools.GetDeclaredMethods(typeof(CardPileCmd)).FindAll(m=>
                m.Name is nameof(CardPileCmd.AddGeneratedCardToCombat) or nameof(CardPileCmd.AddGeneratedCardsToCombat) ||
                m.Name==nameof(CardPileCmd.Add) &&
                m.GetParameters() is [{ParameterType:var cards},_,_,{ParameterType:var source},..] &&
                (cards==typeof(CardModel) || cards==typeof(IEnumerable<CardModel>)) && source==typeof(AbstractModel));

        private static bool NewCard(CardModel card)=>card!=null && !card.IsCanonical && card.Pile is not {Type:not PileType.None} &&
            card.DeckVersion==null && ReferenceEquals(card.Owner?.Creature.CombatState,state);

        private static void Prefix(MethodBase __originalMethod,object __0,object? __1,object? __3,out ModDelivery? __state)
        {
            __state=DirectDelivery.Value;
            bool generated=__originalMethod.Name!=nameof(CardPileCmd.Add);
            PileType? destination=__1 switch {PileType type=>type,CardPile pile=>pile.Type,_=>null};
            bool deck=!generated && destination==PileType.Deck;
            if(!deck && (Current==null || state==null) || !generated && __3!=null || EffectSource()!=null || Trigger()!=null)return;
            // Moving an existing card can also settle a search, retrieval or exhaust.
            // Only consider measured moves. A new card entering Exhaust is not a loss.
            bool Candidate(CardModel card)=>deck
                ?card!=null && !card.IsCanonical && card.RunState!=null && card.Pile is null or {Type:PileType.None}
                :NewCard(card) || !generated && card!=null && LiveCard(card) &&
                (destination==PileType.Exhaust || destination==PileType.Hand && card.Pile?.Type is PileType.Draw or PileType.Discard ||
                    destination==PileType.Draw && card.Pile?.Type==PileType.Discard);
            // Never enumerate a lazy batch ahead of the game.
            bool candidate=__0 switch
            {
                CardModel card=>__state?.Includes(card)!=true && Candidate(card),
                CardModel[] array=>System.Array.Exists(array,Candidate),
                List<CardModel> list=>list.Exists(Candidate),
                _=>false
            };
            if(!candidate || MechanismCapture.DirectMod(typeof(CardPileCmd),__originalMethod.Name) is not {} source)return;
            CardModel[] cards=__0 switch {CardModel card=>[card],CardModel[] batch=>[..batch],List<CardModel> list=>[..list],_=>[]};
            DirectDelivery.Value=new(Current,cards,source,generated,destination);
        }
        private static void Finalizer(ModDelivery? __state)=>DirectDelivery.Value=__state;
    }

    // Native draws use the same Draw -> Hand movement as searches. A nested effect has its own frame.
    private static readonly AsyncLocal<Scope?> DrawingCards=new();
    internal static readonly AsyncLocal<Scope?> ExchangingCards=new();

    [HarmonyPatch(typeof(CardPileCmd),"DrawInternal")]
    private static class DrawingFromPile
    {
        private static void Prefix(out Scope? __state){__state=DrawingCards.Value;DrawingCards.Value=Frame;}
        private static void Finalizer(Scope? __state)=>DrawingCards.Value=__state;
    }

    [HarmonyPatch(typeof(CardCmd),nameof(CardCmd.DiscardAndDraw))]
    private static class ExchangingHand
    {
        private static void Prefix(out Scope? __state){__state=ExchangingCards.Value;ExchangingCards.Value=Frame;}
        private static void Finalizer(Scope? __state)=>ExchangingCards.Value=__state;
    }

    [HarmonyPatch(typeof(Hook),nameof(Hook.AfterCardDiscarded))]
    private static class CardDiscarded
    {
        private static void Prefix(ICombatState __0,CardModel __2)
        {
            if(state!=null && ReferenceEquals(__0,state) && (Frame?.Model is CardModel or RelicModel || MechanismCapture.CardChange(__2)!=null) &&
                __2.Pile?.Type==PileType.Discard)
                Observe(()=>RecordCardChange(__2,"cardDiscarded",0,1));
        }
    }

    // CardPileCmd calls this only for a successful change. It supplies the old pile,
    // even for a batch or for a mod that moves a card through the ordinary pile API.
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardChangedPiles))]
    private static class CardMoved
    {
        private static void Prefix(ICombatState __1, CardModel __2, PileType __3,AbstractModel? __4)
        {
            var combatState = __1;
            var card = __2;
            if (state == null || !ReferenceEquals(state, combatState)) return;
            // Hand -> Play is only an attempt. A real CardPlayStarted consumes the pending interval.
            if (retainedHand.HasPending && CardInstances.TryGetValue(card,out var retainedId) &&
                !(__3==PileType.Hand && card.Pile?.Type is PileType.Play or PileType.Hand))
                retainedHand.Left(retainedId);
            if(__3==PileType.Hand && card.Pile?.Type!=PileType.Play)RetrievedCards.Remove(card);
            var provider=__4??Frame?.Model??Trigger();
            var mechanism=provider==null && DirectDelivery.Value is {Generated:false} delivery &&
                ReferenceEquals(delivery.Battle,Current) && delivery.Destination==card.Pile?.Type &&
                delivery.Includes(card)?delivery.Source:null;
            if(__3==PileType.Draw && card.Pile?.Type==PileType.Hand && (mechanism!=null ||
                provider is CardModel or RelicModel && (__4!=null || Frame!=null && !ReferenceEquals(DrawingCards.Value,Frame))))
                Observe(()=>RecordCardChange(card,"cardFetched",0,1,source:provider,mechanism:mechanism));
            if(__3==PileType.None && card.Pile is {IsCombatPile:true} destination &&
                card.DeckVersion==null && !DeckCapture.IsGenerated(card) && !DeckCapture.TransformOriginals.TryGetValue(card,out _) &&
                (provider is CardModel or RelicModel || mechanism!=null) && !ReferenceEquals(card,provider) && Current is {} ledger)
                Observe(()=>
                {
                    var change=new CardChangeReport {Source=mechanism??Register(Owner(provider!)!,provider!),
                        PlayerId=mechanism==null?PlayerId(Owner(provider!)!):"",
                        SourceCard=provider is CardModel c?DeckCapture.SnapshotCard(c):null,SourcePlayId=provider is CardModel played?PlayId(played):"",
                        RecipientId=PlayerId(card.Owner),Card=DeckCapture.SnapshotCard(card),Round=combatState.RoundNumber,Subject=destination.Type.ToString(),
                        Metric="combatCardAdded",After=1};
                    ledger.Report.CardChanges.Add(change);
                    UnclassifiedDeliveries.AddOrUpdate(card,change);
                    ModRuntime.Touch();
                });
            if (__3==PileType.Discard && ShufflingPiles.Value==null && (provider!=null || mechanism!=null) && card.Owner is {} owner)
            {
                CardEffect? effect=card.Pile?.Type switch
                {
                    PileType.Hand=>CardEffect.RetrieveToHand,
                    PileType.Draw=>CardEffect.ReturnToDraw,
                    _=>null
                };
                if(effect is {} moved)Observe(()=>
                {
                    if(card.Pile?.Type==PileType.Hand)RetrievedCards.Add(card);
                    if(__4==null || ReferenceEquals(__4,Frame?.Model??Trigger()))ResourceCapture.Resource(owner,moved.Metric,1,mechanism:mechanism);
                    else RuleContributionCapture.RuleAmount(__4,moved.Metric,1,Trigger(),owner);
                });
            }
            if (card.Pile?.Type != PileType.Exhaust || __3 == PileType.Exhaust) return;
            Observe(() =>
            {
                var op = OperationFor(card);
                // A card created directly in the exhaust pile was never exhausted from a playable pile.
                if (__3 == PileType.None && op == null) return;
                RecordExhaustMove(card, __3, op, combatState.RoundNumber, combatState.CurrentSide,provider,mechanism);
            });
        }
    }

    private static ExhaustOperation? OperationFor(CardModel card) =>
        Exhausting.Value is { } op && ReferenceEquals(op.Ledger, Current) && ReferenceEquals(op.Card, card) ? op : null;

    internal static void ReadExhaust(CardExhaustedEntry entry)
    {
        var op = OperationFor(entry.Card);
        // In 0.113.1 the history write does not itself examine the move result. If the
        // move callback was absent, require an observed before/after pile on this command.
        if (state != null && op is { Recorded: false } && op.From != PileType.Exhaust && entry.Card.Pile?.Type == PileType.Exhaust)
            RecordExhaustMove(entry.Card, op.From, op, state.RoundNumber, state.CurrentSide);
    }

    private static void RecordExhaustMove(CardModel card, PileType from, ExhaustOperation? op, int round, CombatSide side,
        AbstractModel? provider=null,string? mechanism=null)
    {
        if (Current == null || op?.Recorded == true || card.Owner == null) return;
        var trigger = op != null ? op.Trigger : Trigger();
        var source = op != null ? op.Source : provider??Frame?.Model;
        if(op!=null)mechanism=op.Mechanism;
        var sourceOwner = Owner(source);
        var triggerOwner = trigger?.Owner;
        // Native self-exhaust can run after OnPlay has cleared the trigger.
        string play=op?.PlayId??PlayId(trigger);
        if(play.Length==0 && from==PileType.Play && ReferenceEquals(trigger??source,card) &&
            op?.Ethereal!=true && LatestPlay.TryGetValue(card,out var settled))play=settled;
        var item = new ExhaustReport
        {
            Sequence = Current.Report.Exhausts.Count + 1, PlayerId = PlayerId(card.Owner), CardId = Register(card.Owner, card),
            InstanceId = Instance(card), Card = DeckCapture.SnapshotCard(card), UpgradeLevel = card.CurrentUpgradeLevel,
            DeckInstanceId = card.DeckVersion is { } deck ? Instance(deck) : "", Round = round, Side = side.ToString(),
            FromPile = from.ToString(), Source = sourceOwner == null ? source?.Id.ToString() ?? mechanism ?? "UNKNOWN" : Register(sourceOwner, source),
            SourcePlayerId = sourceOwner == null ? "" : PlayerId(sourceOwner), Trigger = trigger?.Id.ToString() ?? "",
            TriggerPlayerId = triggerOwner == null ? "" : PlayerId(triggerOwner),
            PlayId = play,
            Reason = op?.Ethereal == true ? "ethereal" : ReferenceEquals(source, card) ? "self" :
                mechanism!=null ? "mechanism" : source == null ? "unknown" : "effect"
        };
        if (!Current.RecordExhaust(item, true, "Exhaust")) return;
        if (op != null) op.Recorded = true;
        ModRuntime.Touch();
    }
}
