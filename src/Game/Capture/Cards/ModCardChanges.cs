using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Linq;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class CardCapture
{
    private static bool InDeck(CardModel card)=>!card.IsCanonical && card.Pile?.Type==PileType.Deck &&
        card.Owner is {} owner && ReferenceEquals(owner.Deck,card.Pile) && owner.Deck.Cards.Contains(card);

    private static string? DeckMod(CardModel card,Type command,string method)=>
        InDeck(card) && Frame==null && RoomCapture.DeckChangeSource(card)==null
            ?MechanismCapture.CardChange(card)??MechanismCapture.DirectMod(command,method):null;

    private static void RecordModDeckChange(CardModel card,string source,string metric,int before,int after,string subject="")
    {
        if(!InDeck(card) || card.RunState is not {} run)return;
        var battle=state!=null && Current?.Report.Completed==false && ReferenceEquals(card.Owner.Creature.CombatState,state)
            ?Current:null;
        var id=battle!=null?Instance(card):DeckCapture.Identity(card).Id;
        var change=new CardChangeReport {Source=source,PlayerId=PlayerId(card.Owner),RecipientId=PlayerId(card.Owner),
            Card=DeckCapture.SnapshotCard(card,id),Origin="deck",DeckInstanceId=id,Metric=metric,
            Before=before,After=after,Subject=subject,Round=battle?.CurrentRound??0};
        if(battle==null)RoomCapture.SaveRoomEffect(run,room=>room.CardChanges.Add(change));
        else
        {
            battle.Report.CardChanges.Add(change);
            if(metric=="cardEnchanted")DeckCapture.RefreshDeck(card);
            ModRuntime.Touch();
        }
    }

    // A mod can rebuild a stack by clearing and immediately reapplying it.
    // Join only adjacent writes by the same provider to this exact instance.
    private sealed record EnchantmentWrite(ulong Frame,string Source,string Id,int Before,int After);
    private static readonly ConditionalWeakTable<CardModel,EnchantmentWrite> LastWrite=new();
    private readonly record struct EnchantmentState(string Source,string? Id,int Amount)
    {
        internal static EnchantmentState Read(CardModel card,string source)=>
            new(source,card.Enchantment?.Id.ToString(),card.Enchantment?.Amount??0);

        internal void Settle(CardModel card)
        {
            var frame=Godot.Engine.GetProcessFrames();
            if(card.Enchantment is not {} applied)
            {
                if(Id!=null)LastWrite.AddOrUpdate(card,new(frame,Source,Id,Math.Max(1,Amount),0));
                return;
            }
            string id=applied.Id.ToString();
            int before=id==Id?Math.Max(1,Amount):0,after=Math.Max(1,applied.Amount);
            if(Id==null && LastWrite.TryGetValue(card,out var clear) && clear.After==0 && clear.Id==id &&
                clear.Frame==frame && clear.Source==Source)before=clear.Before;
            var write=new EnchantmentWrite(frame,Source,id,before,after);
            LastWrite.AddOrUpdate(card,write);
            if(after<=before)return;
            if(InDeck(card))RecordModDeckChange(card,Source,"cardEnchanted",before,after,id);
            else if(LiveCard(card))
            {
                // The combat copy can mirror the same permanent change synchronously.
                if(card.DeckVersion is {} deck && LastWrite.TryGetValue(deck,out var original) && original==write &&
                    deck.Enchantment is {} permanent && permanent.Id==applied.Id && permanent.Amount==applied.Amount)return;
                RecordCardChange(card,"cardEnchanted",before,after,subject:id,mechanism:Source);
                DeckCapture.SnapshotGenerated(card);
            }
        }
    }

    // Only the direct caller of the native write is evidence. CardCmd, cloning and
    // deserialization all enter here too, but none of them is a mod caller.
    [HarmonyPatch]
    private static class DirectEnchantment
    {
        private static MethodBase[] TargetMethods()=>[
            AccessTools.DeclaredMethod(typeof(CardModel),"EnchantInternal",[typeof(EnchantmentModel),typeof(decimal)]),
            AccessTools.DeclaredMethod(typeof(CardModel),"ClearEnchantmentInternal"),
            AccessTools.DeclaredMethod(typeof(CardCmd),nameof(CardCmd.ClearEnchantment),[typeof(CardModel)]),
            AccessTools.PropertySetter(typeof(EnchantmentModel),nameof(EnchantmentModel.Amount))];

        private static void Prefix(object? __instance,MethodBase __originalMethod,object[] __args,out (CardModel? Card,EnchantmentState Value) __state)
        {
            __state=default;
            var card=__instance switch
            {
                CardModel target=>target,
                EnchantmentModel {HasCard:true} e when ReferenceEquals(e.Card.Enchantment,e)=>e.Card,
                null when __args is [CardModel target]=>target,
                _=>null
            };
            if(card==null || !LiveCard(card) && !InDeck(card))return;
            if(MechanismCapture.DirectMod(__originalMethod.DeclaringType!,__originalMethod.Name) is {} mod)
                __state=(card,EnchantmentState.Read(card,mod));
        }

        private static void Postfix((CardModel? Card,EnchantmentState Value) __state)
        {
            if(__state.Card is {} card)Observe(()=>__state.Value.Settle(card));
        }
    }

}
