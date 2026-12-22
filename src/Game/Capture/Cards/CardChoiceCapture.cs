using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class CardCapture
{
    private sealed record OfferedCards(BattleLedger? Battle,AbstractRoom? Room,AbstractModel Source,
        CardChoiceReport Report,CardModel[] Models);

    private static OfferedCards? OfferCards(Player recipient,IEnumerable<CardModel> cards,List<int>? bundles=null)
    {
        var ledger=state==null?null:Current;
        var source=ledger==null?RoomCapture.RoomSource(recipient.RunState):Frame?.Model;
        if(source==null || Owner(source) is not {} owner || owner.RunState!=recipient.RunState)return null;
        var models=cards.ToArray();
        if(models.Length==0)return null;
        var report=new CardChoiceReport {PlayerId=PlayerId(owner),RecipientId=PlayerId(recipient),
            Source=ledger==null?SourceId(source):Register(owner,source),Round=ledger?.CurrentRound??state?.RoundNumber??0,
            SourceInstanceId=source is PotionModel potion?PotionCapture.PotionFace(potion).InstanceId:source is CardModel c?DeckCapture.Identity(c).Id:"",
            PlayId=ledger!=null && source is CardModel card?PlayId(card):"",BundleSizes=bundles,
            Candidates=models.Select(c=>ledger!=null?DeckCapture.SnapshotCard(c):DeckCapture.SnapshotCard(c,"")).ToList()};
        return new(ledger,recipient.RunState.CurrentRoom,source,report,models);
    }

    [HarmonyPatch(typeof(CardSelectCmd),nameof(CardSelectCmd.FromChooseACardScreen))]
    private static class SingleCardChoice
    {
        private static void Prefix(IReadOnlyList<CardModel> __1,Player __2,out OfferedCards? __state)
        {
            OfferedCards? offered=null;
            Observe(()=>offered=OfferCards(__2,__1));
            __state=offered;
        }

        private static void Postfix(OfferedCards? __state,ref Task<CardModel> __result)
        {
            if(__state!=null)__result=SaveChoice(__result,__state);
        }

        private static async Task<CardModel> SaveChoice(Task<CardModel> native,OfferedCards offered)
        {
            var selected=await native;
            Observe(()=>SaveSelected(offered,selected==null?[]:[selected]));
            return selected!;
        }
    }

    [HarmonyPatch]
    private static class MultipleCardChoices
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(CardSelectCmd),nameof(CardSelectCmd.FromSimpleGrid));
            yield return AccessTools.Method(typeof(CardSelectCmd),nameof(CardSelectCmd.FromSimpleGridForRewards));
            yield return AccessTools.Method(typeof(CardSelectCmd),nameof(CardSelectCmd.FromChooseABundleScreen));
        }

        private static void Prefix(object[] __args,out OfferedCards? __state)
        {
            OfferedCards? offered=null;
            if((Frame?.Model??ResourceCapture.RoomEffectSource.Value) is RelicModel or CardModel)
                Observe(()=>
                {
                    var player=__args.OfType<Player>().Single();
                    offered=__args[1] switch
                    {
                        IReadOnlyList<IReadOnlyList<CardModel>> groups=>OfferCards(player,groups.SelectMany(g=>g),groups.Select(g=>g.Count).ToList()),
                        IEnumerable<CardCreationResult> results=>OfferCards(player,results.Select(c=>c.Card)),
                        IReadOnlyList<CardModel> cards=>OfferCards(player,cards),
                        _=>null
                    };
                });
            __state=offered;
        }

        private static void Postfix(OfferedCards? __state,ref Task<IEnumerable<CardModel>> __result)
        {
            if(__state!=null)__result=SaveMany(__result,__state);
        }

        private static async Task<IEnumerable<CardModel>> SaveMany(Task<IEnumerable<CardModel>> native,OfferedCards offered)
        {
            var selected=await native;
            Observe(()=>SaveSelected(offered,selected));
            return selected;
        }
    }

    private static void SaveSelected(OfferedCards offered,IEnumerable<CardModel> selected)
    {
        var picked=new List<int>();
        foreach(var model in selected)
        {
            int index=Array.FindIndex(offered.Models,c=>ReferenceEquals(c,model));
            if(index<0 || picked.Contains(index))return;
            picked.Add(index);
        }
        var report=offered.Report;
        if(picked.Count==1)report.SelectedIndex=picked[0];
        else report.SelectedIndices=picked;
        if(offered.Battle!=null)
        {
            if(!ReferenceEquals(offered.Battle,Current))return;
            offered.Battle.Report.CardChoices.Add(report);
            ModRuntime.Touch();
        }
        else if(offered.Room!=null && ReferenceEquals(Owner(offered.Source)?.RunState.CurrentRoom,offered.Room))
            RoomCapture.SaveRoomEffect(offered.Source,room=>room.CardChoices.Add(report));
    }
}
