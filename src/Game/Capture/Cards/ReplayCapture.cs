using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class CardCapture
{
    private sealed class CardReplayLayers
    {
        internal readonly ReplayLayers<EffectProvider> Permanent=new(),Temporary=new();
    }
    private static readonly Dictionary<CardModel,CardReplayLayers> replayLayers=new(ReferenceEqualityComparer.Instance);

    private static void UpdateReplayLayers(CardModel card,bool temporary,int before,int after,CardChangeReport? change)
    {
        if(!replayLayers.TryGetValue(card,out var layers))
        {
            if(change==null || after<=before)return;
            replayLayers[card]=layers=new();
        }
        EffectProvider? provider=null;
        if(after>before && change!=null)
        {
            // Attribute a delayed modifier only with an explicit applying play. A trigger may be unrelated.
            var frame=Frame;
            string sourcePlay=SourcePlay(frame?.Model);
            provider=frame?.Model is PowerModel power?ResolveProvider(power):
                new(change.PlayerId,change.Source,change.Source,sourcePlay,change.SourceCard,null);
        }
        if(!(temporary?layers.Temporary:layers.Permanent).Change(before,after,provider))
            Current!.Report.ReplayCaptureVersion=0;
    }
    private sealed class ReplayRun(CardModel card,BattleLedger ledger)
    {
        internal readonly CardModel Card=card;
        internal readonly BattleLedger Ledger=ledger;
        internal readonly ReplayLayers<EffectProvider> Ranges=new();
        internal bool Counted;
    }
    private static readonly AsyncLocal<ReplayRun?> PlayingForReplay=new();
    [ThreadStatic] private static ReplayRun? countingReplays;

    // The native play wrapper creates one CardPlay per loop iteration. A nested autoplay,
    // including a second play of the same card, gets its own execution context.
    [HarmonyPatch]
    private static class RealPlayForReplay
    {
        private static readonly Type Machine=AccessTools.Method(typeof(CardModel),"OnPlayWrapper")
            .GetCustomAttribute<AsyncStateMachineAttribute>()!.StateMachineType;
        private static readonly FieldInfo Stage=AccessTools.Field(Machine,"<>1__state");
        private static readonly FieldInfo Card=AccessTools.Field(Machine,"<>4__this");
        private static MethodBase TargetMethod()=>AccessTools.Method(Machine,"MoveNext");

        // A mod may already have compiled the outer wrapper. The native action itself
        // captures this context across awaits and starts a fresh one for nested plays.
        private static void Prefix(object __instance,out ReplayRun? __state)
        {
            __state=PlayingForReplay.Value;
            if((int)Stage.GetValue(__instance)! == -1)
                PlayingForReplay.Value=Current is {} ledger && state!=null ? new((CardModel)Card.GetValue(__instance)!,ledger) : null;
        }
        private static void Finalizer(ReplayRun? __state)=>PlayingForReplay.Value=__state;
    }

    // GeneratePlayCount synchronously evaluates the count, then awaits consumption of the
    // modifying powers. Preview calculations have no real play wrapper and cannot add credit.
    [HarmonyPatch(typeof(CardModel),"GeneratePlayCount")]
    private static class NativeReplayCount
    {
        private static void Prefix(CardModel __instance,out ReplayRun? __state)
        {
            __state=countingReplays;
            var run=PlayingForReplay.Value;
            countingReplays=run is {Counted:false} && ReferenceEquals(run.Card,__instance) ? run : null;
        }
        private static void Finalizer(ReplayRun? __state)=>countingReplays=__state;
    }

    [HarmonyPatch(typeof(Hook),nameof(Hook.ModifyCardPlayCount))]
    private static class ReplayModifiers
    {
        private static void Prefix(CardModel __1,int __2)
        {
            if(countingReplays is not {Counted:false} run || !ReferenceEquals(run.Card,__1) ||
                !replayLayers.TryGetValue(__1,out var layers))return;
            Observe(()=>
            {
                int initial=__1.BaseReplayCount,temporary=CardReplayChanged.Temporary(__1);
                bool valid=layers.Permanent.Sync(initial) & layers.Temporary.Sync(temporary);
                if(!valid || initial<0 || temporary<0 || (long)initial+temporary+1>__2)
                    run.Ledger.Report.ReplayCaptureVersion=0;
                if(initial<0 || temporary<0 || __2<=1)return;
                layers.Permanent.AppendTo(run.Ranges,1,__2);
                if(initial<__2-1)layers.Temporary.AppendTo(run.Ranges,1+initial,__2);
                run.Ranges.Sync(__2);
            });
        }

        private static void Postfix(CardModel __1)
        {
            if(countingReplays is {} run && ReferenceEquals(run.Card,__1))run.Counted=true;
        }
    }

    internal static void ReplayCountModified(AbstractModel __instance,CardModel __0,int __2,int __result)
    {
        if(countingReplays is {Counted:false} run && ReferenceEquals(run.Card,__0) && __2!=__result)
            Observe(()=>UpdateReplayRanges(run,__instance,__2,__result));
    }

    private static void UpdateReplayRanges(ReplayRun run,AbstractModel model,int before,int after)
    {
        if(!ReferenceEquals(run.Ledger,Current))return;
        if(!run.Ranges.Change(before,after,after>before?ResolveProvider(model):null))
            run.Ledger.Report.ReplayCaptureVersion=0;
    }

    internal static void RecordResolvedReplay(CardPlay play)
    {
        var run=PlayingForReplay.Value;
        if(play.PlayIndex<=0 || run==null || !ReferenceEquals(run.Card,play.Card) || !ReferenceEquals(run.Ledger,Current) ||
            run.Ranges.At(play.PlayIndex) is not {} provider ||
            !PlayInstances.TryGetValue(play,out string? playId) || state==null)return;
        bool generated=DeckCapture.IsGenerated(play.Card);
        var deck=generated?null:play.Card.DeckVersion;
        string recipient=PlayerId(play.Player);
        run.Ledger.Report.CardChanges.Add(new CardChangeReport {
            Metric="cardReplayed",Before=0,After=1,ReplayIndex=play.PlayIndex,Round=state.RoundNumber,
            PlayerId=provider.Owner,Source=provider.Source,SourcePlayId=provider.SourcePlay,SourceCard=provider.Face,
            Subject=provider.Effect,ReplayOrigins=provider.Origins,PlayId=playId,Trigger=play.Card.Id.ToString(),
            TriggerPlayerId=recipient,RecipientId=recipient,Card=DeckCapture.SnapshotCard(play.Card),
            Origin=generated?"generated":deck!=null?"deck":"",DeckInstanceId=deck!=null?Instance(deck):"" });
    }
}
