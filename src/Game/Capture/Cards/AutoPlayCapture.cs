using System;
using System.Linq;
using System.Threading;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class CardCapture
{
    private sealed record AutoPlayRequest(Scope Source,CardModel Target,string SourcePlayId);
    private static readonly AsyncLocal<AutoPlayRequest?> RequestedAutoPlay=new();

    [HarmonyPatch(typeof(CardCmd),nameof(CardCmd.AutoPlay))]
    private static class NativeAutoPlay
    {
        private static void Prefix(CardModel __1,out AutoPlayRequest? __state)
        {
            __state=RequestedAutoPlay.Value;
            RequestedAutoPlay.Value=null;
            if(Frame is not {} frame)return;
            RequestedAutoPlay.Value=new(frame,__1,SourcePlay(frame.Model));
        }

        private static void Finalizer(AutoPlayRequest? __state)=>RequestedAutoPlay.Value=__state;
    }

    private sealed class PlayAttempt
    {
        public MegaCrit.Sts2.Core.GameActions.PlayCardAction? Action;
        public CardModel? AutoCard;
        public CardModel? Target=>Action==null?AutoCard:ActionCard(Action);
        public AbstractModel? Preventer;
        public bool Refused;
    }
    private static readonly AccessTools.FieldRef<MegaCrit.Sts2.Core.GameActions.PlayCardAction,CardModel> ActionCard=
        AccessTools.FieldRefAccess<MegaCrit.Sts2.Core.GameActions.PlayCardAction,CardModel>("_card");
    private static readonly AsyncLocal<PlayAttempt?> Attempt=new();
    [HarmonyPatch]
    private static class ActualPlayAttempt
    {
        private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(MegaCrit.Sts2.Core.GameActions.PlayCardAction),"ExecuteAction");
            yield return AccessTools.Method(typeof(CardCmd),nameof(CardCmd.AutoPlay));
        }
        private static void Prefix(object? __instance,object[] __args,out PlayAttempt? __state)
        {
            __state=Attempt.Value;
            Attempt.Value=new() {Action=__instance as MegaCrit.Sts2.Core.GameActions.PlayCardAction,AutoCard=__args.OfType<CardModel>().FirstOrDefault()};
        }
        private static void Postfix(ref System.Threading.Tasks.Task __result)
        {
            if(Attempt.Value is {} attempt)__result=Finish(__result,attempt);
        }
        private static async System.Threading.Tasks.Task Finish(System.Threading.Tasks.Task native,PlayAttempt attempt)
        {
            await native;
            if(attempt.Refused && attempt.Preventer is {} source && attempt.Target is {} card)
                Observe(()=>RecordPlayRule(source,card,"playBlocked",attempt.Action==null?"auto":"manual"));
        }
        private static void Finalizer(PlayAttempt? __state)=>Attempt.Value=__state;
    }

    [HarmonyPatch(typeof(VelvetChoker),nameof(VelvetChoker.AfterCardPlayed))]
    private static class PlayLimitReached
    {
        private static readonly Func<VelvetChoker,bool> AtLimit=AccessTools.PropertyGetter(typeof(VelvetChoker),
            "ShouldPreventCardPlay").CreateDelegate<Func<VelvetChoker,bool>>();
        private static void Postfix(VelvetChoker __instance,CardPlay __1)=>Observe(()=>
        {
            if(!ReferenceEquals(__instance.Owner,__1.Player) || !AtLimit(__instance) || Current==null || state==null)return;
            string owner=PlayerId(__1.Player),source=SourceId(__instance);
            if(Current.Report.CardChanges.Any(c=>c.Metric=="playLimitTurn" && c.Round==state.RoundNumber &&
                c.PlayerId==owner && c.Source==source))return;
            RecordPlayRule(__instance,__1.Card,"playLimitTurn","",__1);
        });
    }

    private static void RecordPlayRule(AbstractModel model,CardModel target,string metric,string origin,CardPlay? play=null)
    {
        if(Current==null || state==null || ResolveProvider(model) is not {} source)return;
        Current.Report.CardChanges.Add(new() {Metric=metric,After=1,Round=state.RoundNumber,Origin=origin,
            PlayerId=source.Owner,Source=source.Source,SourceCard=source.Face,SourcePlayId=source.SourcePlay,
            PlayId=play!=null && PlayInstances.TryGetValue(play,out var id)?id:"",
            RecipientId=PlayerId(target.Owner),Card=DeckCapture.SnapshotCard(target)});
        ModRuntime.Touch();
    }

    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.GameActions.GameAction),"Cancel")]
    private static class ManualPlayRefused
    {
        private static void Postfix(MegaCrit.Sts2.Core.GameActions.GameAction __instance)
        {
            if(Attempt.Value is {} a && ReferenceEquals(a.Action,__instance))a.Refused=true;
        }
    }
    [HarmonyPatch]
    private static class AutoPlayRefused
    {
        private static System.Reflection.MethodBase TargetMethod()=>AccessTools.DeclaredMethod(typeof(CardCmd),"MoveToResultPileWithoutPlaying") ??
            AccessTools.DeclaredMethod(typeof(CardModel),"MoveToResultPileWithoutPlaying");
        private static void Prefix(object? __instance,object[] __args)
        {
            var card=__instance as CardModel??__args.OfType<CardModel>().FirstOrDefault();
            if(card!=null && Attempt.Value is {} a && ReferenceEquals(a.Target,card))a.Refused=true;
        }
    }

    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook),"ShouldPlay")]
    private static class PlayPermission
    {
        private static void Postfix(CardModel __1,AbstractModel? __2,bool __result)
        {
            if(Attempt.Value is not {} attempt || !ReferenceEquals(attempt.Target,__1))return;
            attempt.Preventer=__result?null:__2;
        }
    }

    internal static void RecordAutoPlay(CardPlay play,CardPlayReport played)
    {
        // The first native play proves the command actually played this card. Further
        // iterations belong to replay accounting, and blocked requests never get here.
        if(!play.IsAutoPlay || !play.IsFirstInSeries || RequestedAutoPlay.Value is not {} request ||
            !ReferenceEquals(request.Target,play.Card) || !ReferenceEquals(request.Source.Ledger,Current) ||
            state==null || Owner(request.Source.Model) is not {} owner)return;

        var report=request.Source.Ledger.Report;
        string player=PlayerId(owner);
        string source=Register(owner,request.Source.Model);
        string sourcePlayId=request.SourcePlayId, subject="";
        var sourceCard=request.Source.Model as CardModel;
        var sourceFace=sourceCard==null?null:report.Plays.Find(p=>
            p.Id==sourcePlayId && p.PlayerId==player && p.CardId==source)?.Card??DeckCapture.SnapshotCard(sourceCard);
        if(request.Source.Model is PowerModel && request.Source.Origins is {Count:>0} origins)
        {
            // An autoplay is indivisible. Only credit a card when every stack shares
            // the same recorded applying play.
            if(EffectSourceTracker.SingleProvider(origins) is {Play.Length:>0} provider &&
                request.Source.Ledger.FindPlay(provider.Player,provider.Play) is {} applying && applying.CardId==provider.Source)
            {
                subject=source;
                (player,source,sourcePlayId,sourceFace)=(applying.PlayerId,applying.CardId,applying.Id,applying.Card);
            }
        }
        report.CardChanges.Add(new CardChangeReport {
            Metric="cardAutoPlayed",After=1,Round=state.RoundNumber,
            PlayerId=player,Source=source,SourcePlayId=sourcePlayId,SourceCard=sourceFace,Subject=subject,
            RecipientId=played.PlayerId,PlayId=played.Id,Card=DeckCapture.SnapshotCard(play.Card),
            DeckInstanceId=played.DeckInstanceId,
            Origin=DeckCapture.IsGenerated(play.Card)?"generated":played.DeckInstanceId.Length>0?"deck":"" });
    }
}
