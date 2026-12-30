using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class CardCapture
{
    // A canonical card, deck snapshot or newly constructed preview can run the same setters.
    // Only a card in a live combat pile can be the target of a recorded change.
    private static bool CanRecordCardChange(CardModel card) => (Frame!=null || CommandCapture.Provider("cardUpgraded")!=null ||
        CommandCapture.Provider("cardEnchanted")!=null || CommandCapture.Provider("cardAfflicted")!=null || MechanismCapture.CardChange(card)!=null) && LiveCard(card);
    private static bool LiveCard(CardModel card) =>
        state!=null && !card.IsCanonical && card.Pile?.Type is
            (PileType.Hand or PileType.Draw or PileType.Discard or PileType.Play or PileType.Exhaust) &&
        ReferenceEquals(card.Owner?.Creature.CombatState,state);

    internal static CardChangeReport? RecordCardChange(CardModel target,string metric,decimal before,decimal after,
        DeckCardSnapshot? beforeCard=null,string subject="",CardModel? original=null,AbstractModel? source=null,string? mechanism=null)
    {
        source??=Frame?.Model;
        if(before==after || Current==null || state==null)return null;
        bool stat=CardChangeReport.IsBaseValue(metric);
        var owner=stat && EnemySource(source)?null:Owner(source);
        var command=source==null?CommandCapture.Provider(metric is "cardRemoved" or "deckRemoved"?"remove_card":metric):null;
        if(stat && source==null)command??=CommandCapture.Provider("cardEnchanted")??CommandCapture.Provider("cardAfflicted");
        if(source==null && command==null)
        {
            mechanism??=MechanismCapture.CardChange(original??target);
            if(mechanism!=null)owner=target.Owner;
        }
        if(owner==null && !stat && command==null || owner!=null && !ReferenceEquals(owner.Creature.CombatState,state))return null;
        var play=owner==null?null:ExecutingPlay.Value;
        string playId=play!=null && PlayInstances.TryGetValue(play,out var id)?id:"";
        var initial=original??target;
        bool generated=DeckCapture.IsGenerated(initial) || DeckCapture.IsGenerated(target);
        var deck=generated?null:initial.DeckVersion;
        var change=new CardChangeReport {
            CommandAction=command==null?null:CommandCapture.For(command),
            PlayerId=command??(owner==null?"":PlayerId(owner)), Source=command!=null?CommandSource.Id:source==null?mechanism??"UNKNOWN":Register(owner,source),
            SourceCard=source is CardModel card?DeckCapture.SnapshotCard(card):null,
            Trigger=playId.Length>0?play!.Card.Id.ToString():"",
            TriggerPlayerId=playId.Length>0?PlayerId(play!.Card.Owner):"", PlayId=playId,Round=state.RoundNumber,
            RecipientId=PlayerId(target.Owner),Card=DeckCapture.SnapshotCard(target),BeforeCard=beforeCard,Subject=subject,
            DeckInstanceId=deck!=null?Instance(deck):"",
            Origin=generated?"generated":deck!=null?"deck":"",
            Metric=metric,Before=before,After=after,
            PlaysAtUpgrade=metric=="cardUpgraded"?Current.Report.Plays.Count:null };
        Current.Report.CardChanges.Add(change);
        ModRuntime.Touch();
        return change;
    }

    private sealed record PendingKeyword(BattleLedger Battle,AbstractModel Source);
    private static readonly ConditionalWeakTable<CardModel,Dictionary<CardKeyword,PendingKeyword>> UnplacedKeywords=new();

    internal static void ConfirmGeneratedKeywords(CardModel card)
    {
        if(!UnplacedKeywords.TryGetValue(card,out var keywords))return;
        UnplacedKeywords.Remove(card);
        foreach(var (keyword,origin) in keywords)
            if(ReferenceEquals(origin.Battle,Current) && card.Keywords.Contains(keyword))
                RecordCardChange(card,"keyword:"+keyword,0,1,source:origin.Source);
    }

    [HarmonyPatch]
    private static class CardKeywordsChanged
    {
        private static IEnumerable<MethodBase> TargetMethods() => typeof(CardCmd).GetMethods()
            .Where(m=>m.Name is nameof(CardCmd.ApplyKeyword) or nameof(CardCmd.RemoveKeyword));
        private static void Prefix(CardModel __0,CardKeyword[] __1,MethodBase __originalMethod,out CardKeyword[]? __state)
        {
            CardKeyword[]? candidates=null;
            Observe(()=>
            {
                if(CanRecordCardChange(__0) || !__0.IsCanonical && __0.Pile==null && Frame?.Model is CardModel or RelicModel)
                {
                    bool adding=__originalMethod.Name==nameof(CardCmd.ApplyKeyword);
                    candidates=__1.Where(k=>k!=CardKeyword.None && __0.Keywords.Contains(k)!=adding).Distinct().ToArray();
                }
            });
            __state=candidates;
        }
        private static void Postfix(CardModel __0,MethodBase __originalMethod,CardKeyword[]? __state)
        {
            if(__state==null || __state.Length==0)return;
            Observe(()=>
            {
                bool adding=__originalMethod.Name==nameof(CardCmd.ApplyKeyword);
                foreach(var keyword in __state.Where(k=>__0.Keywords.Contains(k)==adding))
                {
                    if(__0.Pile!=null)
                        RecordCardChange(__0,(adding?"keyword:":"removedKeyword:")+keyword,adding?0:1,adding?1:0);
                    else if(adding && Frame is {} frame)
                        UnplacedKeywords.GetOrCreateValue(__0)[keyword]=new(frame.Ledger,frame.Model);
                    else if(UnplacedKeywords.TryGetValue(__0,out var pending))pending.Remove(keyword);
                }
            });
        }
    }

    [HarmonyPatch]
    private static class SingleTurnKeywordApplied
    {
        private static IEnumerable<MethodBase> TargetMethods() => typeof(CardModel).GetMethods()
            .Where(m=>m.Name is "GiveSingleTurnRetain" or "GiveSingleTurnSly");
        private static bool HasKeyword(CardModel card,MethodBase command) =>
            command.Name=="GiveSingleTurnRetain"?card.ShouldRetainThisTurn:card.IsSlyThisTurn;
        private static void Prefix(CardModel __instance,MethodBase __originalMethod,out bool __state)
        {
            bool eligible=false;
            Observe(()=>eligible=CanRecordCardChange(__instance) && !HasKeyword(__instance,__originalMethod));
            __state=eligible;
        }
        private static void Postfix(CardModel __instance,MethodBase __originalMethod,bool __state)
        {
            if(__state)Observe(()=>
            {
                if(HasKeyword(__instance,__originalMethod))
                    RecordCardChange(__instance,__originalMethod.Name=="GiveSingleTurnRetain"?"turnKeyword:Retain":"turnKeyword:Sly",0,1);
            });
        }
    }

    [HarmonyPatch]
    private static class CardReplayChanged
    {
        private static readonly Func<CardModel,int>? Extra=typeof(CardModel).GetProperty("ExtraReplayThisTurn")
            ?.GetMethod?.CreateDelegate<Func<CardModel,int>>();
        internal static int Temporary(CardModel card)=>Extra?.Invoke(card)??0;
        private static IEnumerable<MethodBase> TargetMethods() => typeof(CardModel).GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)
            .Where(m=>m.Name is "set_BaseReplayCount" or "set_ExtraReplayThisTurn");
        private static void Prefix(CardModel __instance,MethodBase __originalMethod,out (int Count,bool Temporary,bool Capture)? __state)
        {
            (int,bool,bool)? before=null;
            if(Current!=null && state!=null)Observe(()=>
            {
                bool capture=CanRecordCardChange(__instance);
                // Turn resets can run without a gameplay frame. They still retire tracked slots.
                if(!capture && !replayLayers.ContainsKey(__instance))return;
                bool temporary=__originalMethod.Name=="set_ExtraReplayThisTurn";
                before=(temporary?Temporary(__instance):__instance.BaseReplayCount,temporary,capture);
            });
            __state=before;
        }
        private static void Postfix(CardModel __instance,(int Count,bool Temporary,bool Capture)? __state)
        {
            if(__state is {} previous && Current!=null)Observe(()=>
            {
                int after=previous.Temporary?Temporary(__instance):__instance.BaseReplayCount;
                if(after==previous.Count)return;
                int other=previous.Temporary?__instance.BaseReplayCount:Temporary(__instance);
                var change=previous.Capture?RecordCardChange(__instance,
                    after<previous.Count?"cardReplayDecrease":"cardReplay",previous.Count+other,after+other):null;
                UpdateReplayLayers(__instance,previous.Temporary,previous.Count,after,change);
            });
        }
    }

    [ThreadStatic] private static CardModel? makingFree;

    private sealed record LocalPriceSource(CardModel Card,BattleLedger Ledger,EffectProvider Provider);
    private static readonly ConditionalWeakTable<object,LocalPriceSource> LocalPriceSources=new();
    internal static readonly AccessTools.FieldRef<CardEnergyCost,List<LocalCostModifier>> EnergyModifiers=
        AccessTools.FieldRefAccess<CardEnergyCost,List<LocalCostModifier>>("_localModifiers");
    internal static readonly AccessTools.FieldRef<CardModel,List<TemporaryCardCost>> StarModifiers=
        AccessTools.FieldRefAccess<CardModel,List<TemporaryCardCost>>("_temporaryStarCosts");

    private static void RememberPrice(CardModel card,object modifier)
    {
        if(Current is {} ledger && state!=null && !card.IsCanonical && ReferenceEquals(card.Owner?.Creature.CombatState,state) &&
            Frame?.Model is {} model && ResolveProvider(model) is {} source)
            LocalPriceSources.AddOrUpdate(modifier,new(card,ledger,source));
    }
    internal static EffectProvider? PriceSource(CardModel card,object modifier)=>
        LocalPriceSources.TryGetValue(modifier,out var origin) && ReferenceEquals(origin.Card,card) &&
        ReferenceEquals(origin.Ledger,Current)?origin.Provider:null;

    private static void RememberAddedPrice(CardModel card,int previousCount)
    {
        var modifiers=EnergyModifiers(card.EnergyCost);
        if(modifiers.Count==previousCount+1 && !LocalPriceSources.TryGetValue(modifiers[^1],out _))
            Observe(()=>RememberPrice(card,modifiers[^1]));
    }

    [HarmonyPatch(typeof(CardModel),"AddTemporaryStarCost")]
    private static class StarCostChanged
    {
        private static void Prefix(CardModel __instance,out int? __state)=>
            __state=CanRecordCardChange(__instance) && !__instance.HasStarCostX?Math.Max(0,__instance.CurrentStarCost):null;
        private static void Postfix(CardModel __instance,TemporaryCardCost __0,int? __state)=>Observe(()=>
        {
            if(!ReferenceEquals(__instance.TemporaryStarCost,__0))return;
            RememberPrice(__instance,__0);
            if(__state is not int before)return;
            int after=Math.Max(0,__instance.CurrentStarCost);
            RecordCardChange(__instance,after<before?"starCostDecrease":"starCostIncrease",before,after);
        });
    }

    [HarmonyPatch]
    private static class FreeCardCost
    {
        private static IEnumerable<MethodBase> TargetMethods() => typeof(CardModel).GetMethods()
            .Where(m=>m.Name is "SetToFreeThisTurn" or "SetToFreeThisCombat" or "SetToFreeUntilPlayed");

        private static void Prefix(CardModel __instance,out (CardModel? Parent,(int? Before,bool Pending) Cost,int Count) __state)
        {
            __state=(makingFree,CardCostChanged.Sample(__instance.EnergyCost,__instance),EnergyModifiers(__instance.EnergyCost).Count);
            makingFree=__instance;
        }

        private static void Postfix(CardModel __instance,(CardModel? Parent,(int? Before,bool Pending) Cost,int Count) __state)
        {
            RememberAddedPrice(__instance,__state.Count);
            CardCostChanged.Finish(__instance.EnergyCost,__instance,__state.Cost);
        }

        private static void Finalizer((CardModel? Parent,(int? Before,bool Pending) Cost,int Count) __state)
            =>makingFree=__state.Parent;
    }

    [HarmonyPatch]
    private static class CardCostChanged
    {
        private static IEnumerable<MethodBase> TargetMethods() => typeof(CardEnergyCost).GetMethods()
            .Where(m=>m.Name is "SetUntilPlayed" or "SetThisTurnOrUntilPlayed" or "SetThisTurn" or "SetThisCombat" or
                "AddUntilPlayed" or "AddThisTurnOrUntilPlayed" or "AddThisTurn" or "AddThisCombat");
        private static void Prefix(CardEnergyCost __instance,CardModel ____card,out ((int? Before,bool Pending) Cost,int Count) __state)
        {
            __state=(Sample(__instance,____card),EnergyModifiers(__instance).Count);
        }

        internal static (int? Before,bool Pending) Sample(CardEnergyCost cost,CardModel card)
        {
            if(ReferenceEquals(makingFree,card))return default;
            int? before=null;
            bool pending=false;
            Observe(()=>
            {
                if(cost.CostsX || Frame==null || card.IsCanonical)return;
                pending=card.Pile==null && ReferenceEquals(card.Owner?.Creature.CombatState,state);
                if(pending || CanRecordCardChange(card))before=cost.GetWithModifiers(CostModifiers.Local);
            });
            return (before,pending);
        }
        private static void Postfix(CardEnergyCost __instance,CardModel ____card,((int? Before,bool Pending) Cost,int Count) __state)
        {
            RememberAddedPrice(____card,__state.Count);
            Finish(__instance,____card,__state.Cost);
        }

        internal static void Finish(CardEnergyCost cost,CardModel card,(int? Before,bool Pending) change)
        {
            if(change.Before is not int before || before<0)return;
            Observe(()=>
            {
                int after=cost.GetWithModifiers(CostModifiers.Local);
                if(after<0 || after==before)return;
                if(change.Pending)StageGeneratedCost(card,before,after);
                else RecordCardChange(card,after<before?"cardCostDecrease":"cardCostIncrease",before,after);
            });
        }
    }
}
