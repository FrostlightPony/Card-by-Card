using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class TeamSupportCapture
{
    internal static void RecordTeam(string giverId,string recipientId,string source,string kind,decimal amount,string subject="",
        string sourcePlayId="",string enemyId="",int hitNumber=0,DeckCardSnapshot? face=null,string pile="",DeckCardSnapshot? sourceFace=null,
        string? triggerPlayId=null)
    {
        if (state == null || Current == null || amount <= 0 || giverId.Length == 0 || recipientId.Length == 0 ||
            (CommandSource.Issuer(giverId) == recipientId && kind != TeamSupportEvent.ExtraHpLoss)) return;
        recorder.RecordSupport(Current, new TeamSupportEvent { GiverId=giverId,RecipientId=recipientId,
            Source=source,Kind=kind,Subject=subject,Amount=amount,Round=state.RoundNumber,
            SourcePlayId=sourcePlayId,EnemyId=enemyId,HitNumber=hitNumber,Card=face,Pile=pile,SourceCard=sourceFace,
            TriggerPlayId=triggerPlayId is {Length:>0} && triggerPlayId!=sourcePlayId?triggerPlayId:null });
        ModRuntime.Touch();
    }

    private static DeckCardSnapshot? ExternalSourceFace(AbstractModel? source) =>
        source is CardModel card && card.GetType().Assembly!=typeof(CardModel).Assembly ? DeckCapture.SnapshotCard(card) : null;

    // Summon heals Osty through GainMaxHp or directly on revival. Its async
    // scope ends before a subsequent Heal from the very same play.
    private static readonly AsyncLocal<Player?> Summoning=new();
    [HarmonyPatch(typeof(OstyCmd),nameof(OstyCmd.Summon))]
    private static class SummonScope
    {
        private static void Prefix(Player __1,out Player? __state)
        {
            __state=Summoning.Value;
            Summoning.Value=__1;
        }
        private static void Finalizer(Player? __state)=>Summoning.Value=__state;
    }

    [HarmonyPatch(typeof(Creature),nameof(Creature.HealInternal))]
    private static class HealedTeammate
    {
        private static void Prefix(Creature __instance,out int __state) => __state=__instance.CurrentHp;
        private static void Postfix(Creature __instance,int __state)
        {
            if(__instance.CurrentHp<=__state)return;
            if(__instance.Side==MegaCrit.Sts2.Core.Combat.CombatSide.Enemy && Frame?.Reaction!=null)
                Observe(()=>EnemyReactions.RecordEnemyBenefit(__instance,"enemyHeal",__instance.CurrentHp-__state));
            if(__instance.PetOwner is {} petOwner && ReferenceEquals(__instance.CombatState,state) && state!=null &&
                ((Frame?.Model??Trigger())!=null || CommandCapture.Provider("heal")!=null || MechanismCapture.Resource(petOwner,"petHeal")!=null))
                Observe(()=>ResourceCapture.Resource(petOwner,"petHeal",__instance.CurrentHp-__state,
                    fromSummon:ReferenceEquals(petOwner,Summoning.Value) && ReferenceEquals(petOwner.Osty,__instance)));
            if(__instance.Player is not {} recipient)return;
            if(state!=null && ReferenceEquals(__instance.CombatState,state) &&
                MegaCrit.Sts2.Core.Combat.CombatManager.Instance is {IsInProgress:true,IsEnding:false})
                Observe(()=>
                {
                    if(Current?.Report.Players.Find(p=>p.Id==PlayerId(recipient))?.Life is {} life)
                        life.Healed+=__instance.CurrentHp-__state;
                });
            if(RoomCapture.Resting.Value!=null)Observe(()=>RoomCapture.RecordRestHeal(recipient,__instance.CurrentHp-__state));
            if(state==null && RoomCapture.RoomSource(recipient.RunState,includePotions:true) is {} provider)
                Observe(()=>RuleContributionCapture.RoomMetric(provider,recipient,"heal",__instance.CurrentHp-__state));
            if(state==null && CommandCapture.Provider("heal")!=null)
                Observe(()=>CommandCapture.Item(recipient,"heal",__instance.CurrentHp-__state));
            if(state!=null && ReferenceEquals(recipient.Creature.CombatState,state) &&
                ((Frame?.Model ?? Trigger())!=null || CommandCapture.Provider("heal")!=null || MechanismCapture.Resource(recipient,"heal")!=null))
                Observe(()=>ResourceCapture.Resource(recipient,"heal",__instance.CurrentHp-__state));
        }
    }

    [HarmonyPatch(typeof(CardPileCmd),nameof(CardPileCmd.AddGeneratedCardsToCombat))]
    private static class CreatedForTeammate
    {
        // The history entry precedes insertion. Read the actual add results, including replacements.
        private static void Prefix(out CardCapture.GeneratedCostBatch? __state)
        {
            __state=CardCapture.AddingGenerated.Value;
            CardCapture.AddingGenerated.Value=Current==null?null:new();
        }
        private static void Finalizer(CardCapture.GeneratedCostBatch? __state)=>CardCapture.AddingGenerated.Value=__state;
        private static void Postfix(Player? creator,ref Task<IReadOnlyList<CardPileAddResult>> __result)
        {
            if(state==null || Current==null) return;
            var ledger=Current;
            var source=EffectSource(creator) ?? Trigger();
            bool enemy=EnemySource(source);
            var giver=enemy?null:Owner(source)??creator;
            var play=source is CardModel?SourcePlay(source):PlayId(Trigger());
            var origins=!enemy && source is PowerModel power?PowerOrigins(power):null;
            var costs=CardCapture.AddingGenerated.Value;
            if(__result.IsCompletedSuccessfully) Read(__result.Result,ledger,source,giver,play,origins,costs);
            else __result=After(__result,ledger,source,giver,play,origins,costs);
        }
        private static async Task<IReadOnlyList<CardPileAddResult>> After(Task<IReadOnlyList<CardPileAddResult>> original,
            BattleLedger ledger,AbstractModel? source,Player? giver,string play,IReadOnlyList<Contribution>? origins,CardCapture.GeneratedCostBatch? costs)
        {
            var results=await original;
            Read(results,ledger,source,giver,play,origins,costs);
            return results;
        }
        private static void Read(IReadOnlyList<CardPileAddResult> results,BattleLedger ledger,AbstractModel? source,Player? giver,string play,IReadOnlyList<Contribution>? origins,CardCapture.GeneratedCostBatch? costs)
        {
            if(!ReferenceEquals(ledger,Current) || state==null) return;
            foreach(var result in results)
            {
                if(!result.success || result.cardAdded is not {} card)continue;
                Observe(()=>
                {
                    if(card.Owner is not {} owner)return;
                    string? mod=null;
                    if(costs?.ModCreations?.Remove(card,out var created)==true)
                    {
                        created.RecipientId=PlayerId(owner);
                        ledger.RecordGenerated(created);
                        mod=created.Source;
                        ModRuntime.Touch();
                    }
                    CardCapture.CommitGeneratedCost(costs,card);
                    CardCapture.ConfirmGeneratedKeywords(card);
                    // A monster or an unowned effect can insert a real card without a player giver.
                    // Power stacks may still identify individual providers independently of creator.
                    if(origins is not {Count:>0} && (giver==null || ReferenceEquals(giver,owner)))return;
                    var subject=Register(owner,card);
                    var face=DeckCapture.SnapshotCard(card);
                    var pile=result.targetPile.ToString();
                    string recipient=PlayerId(owner);
                    if(origins is {Count:>0})
                    {
                        foreach(var part in BattleLedger.Allocate(origins,1))
                            RecordTeam(part.PlayerId,recipient,part.Source,"cardCreated",part.Amount,subject,part.PlayId,
                                face:face,pile:pile,triggerPlayId:play);
                    }
                    else if(giver!=null)RecordTeam(PlayerId(giver),recipient,source==null?mod??"UNKNOWN":Register(giver,source),
                        "cardCreated",1,subject,play,face:face,pile:pile,sourceFace:ExternalSourceFace(source));
                });
            }
        }
    }

    private sealed record CardGift(BattleLedger Ledger,CardModel Card,Player Giver,Player Recipient,string Source,string Play,DeckCardSnapshot? SourceFace)
    {
        public bool Delivered { get; set; }
    }
    private static readonly AsyncLocal<CardGift?> GivingCard=new();

    [HarmonyPatch(typeof(CardPileCmd),nameof(CardPileCmd.GiveToAnotherPlayer))]
    private static class StartedCardGift
    {
        private static void Prefix(CardModel __0,Player __1,AbstractModel? __4,out CardGift? __state)
        {
            __state=GivingCard.Value;
            if(Current==null || state==null || __0.Owner is not {} giver || ReferenceEquals(giver,__1))return;
            var trigger=Trigger();
            string play=PlayId(trigger);
            if(play.Length==0 && (trigger==null || ReferenceEquals(trigger,__0)) &&
                __0.Pile?.Type==PileType.Play && LatestPlay.TryGetValue(__0,out var settled))
                (trigger,play)=(__0,settled);
            var source=__4 ?? Frame?.Model ?? trigger;
            // The Ball changes its own owner. Register its source before that change.
            GivingCard.Value=new(Current,__0,giver,__1,source==null?"UNKNOWN":Register(giver,source),play,ExternalSourceFace(source));
        }
        private static void Finalizer(CardGift? __state) => GivingCard.Value=__state;
    }

    [HarmonyPatch(typeof(CardPile),nameof(CardPile.AddInternal))]
    private static class DeliveredCardGift
    {
        private static void Postfix(CardPile __instance,CardModel __0)
        {
            if(__instance.Type==PileType.Deck)Observe(()=>
            {
                CardCapture.ConfirmDeckOffer(__0);
                if(!DeckCapture.TransformOriginals.TryGetValue(__0,out _))CardCapture.DeckMembership(__0,true);
            });
            if((__instance.IsCombatPile || __instance.Type==PileType.Deck) && !ResourceCapture.WatchedTypes.Contains(__0.GetType()))Observe(()=>ResourceCapture.WatchModel(__0));
            if(CardCapture.AddingGenerated.Value is {} batch && batch.Candidates.Count>0)Observe(()=>CardCapture.ConfirmInsertedCost(__instance,__0));
            if(GivingCard.Value is not {Delivered:false} gift || !ReferenceEquals(Current,gift.Ledger) ||
                !ReferenceEquals(gift.Card,__0) || !ReferenceEquals(__0.Owner,gift.Recipient) ||
                !__instance.IsCombatPile || !__instance.Cards.Contains(__0)) return;
            gift.Delivered=true;
            Observe(()=>RecordTeam(PlayerId(gift.Giver),PlayerId(gift.Recipient),gift.Source,"cardGiven",1,
                Register(gift.Recipient,__0),gift.Play,face:DeckCapture.SnapshotCard(__0),pile:__instance.Type.ToString(),sourceFace:gift.SourceFace));
        }
    }
}
