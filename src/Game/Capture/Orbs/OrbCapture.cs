using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat.History;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Orbs;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Orbs;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class OrbCapture
{
    private static readonly Dictionary<OrbModel,OrbInstanceReport> OrbInstances=new(ReferenceEqualityComparer.Instance);
    private static readonly HashSet<Type> WatchedOrbTypes=new();
    private static readonly HashSet<MethodInfo> WatchedOrbActions=new();
    private static readonly PropertyInfo? HistoryRound=AccessTools.Property(typeof(CombatHistoryEntry),"RoundNumber");
    private sealed record EvokeRequest(OrbModel Orb,int? Slot,bool Overflow)
    {
        public bool Removed;
    }
    private sealed class PassiveBatch(OrbModel orb)
    {
        public readonly OrbModel Orb=orb;
        public readonly List<OrbCause?> ExtraCauses=[];
        public int Calls;
    }
    private sealed class OrbAction(BattleLedger ledger,OrbModel orb,string kind,OrbCause? cause,string reason,int? slot,int round)
    {
        public readonly BattleLedger Ledger=ledger;
        public readonly OrbModel Orb=orb;
        public readonly string Kind=kind;
        public readonly OrbCause? Cause=cause;
        public readonly string Reason=reason;
        public readonly int? Slot=slot;
        public readonly int Round=round;
        public readonly decimal? Before=orb is DarkOrb && kind==OrbHistory.Passive?orb.EvokeVal:null;
        public OrbActivationReport? Report;
        public bool? RemovedFromQueue;
        public OrbAction? Parent;
        public OrbValueSample? Value;
    }
    private static readonly AsyncLocal<OrbAction?> RunningOrb=new();
    private static readonly AsyncLocal<EvokeRequest?> InvokedEvoke=new();
    private static readonly AsyncLocal<OrbModel?> OverflowOrb=new();
    private static readonly AsyncLocal<PassiveBatch?> PassiveSeries=new();
    private static readonly AsyncLocal<string?> OrbTurnPhase=new();

    internal static void ClearOrbObservers()
    {
        OrbInstances.Clear();
        DarkChargeModifiers.Clear();
        RunningOrb.Value=null;
        InvokedEvoke.Value=null;
        OverflowOrb.Value=null;
        PassiveSeries.Value=null;
        OrbTurnPhase.Value=null;
    }

    private static int? OrbSlot(OrbModel orb)
    {
        if(orb.Owner?.PlayerCombatState?.OrbQueue.Orbs is {} orbs)
            for(int i=0;i<orbs.Count;i++)if(ReferenceEquals(orbs[i],orb))return i+1;
        return null;
    }

    private static OrbCause? CauseOfOrb(OrbModel? acting=null,AbstractModel? source=null,Player? recipient=null,string metric="")
    {
        if(source==null)
            for(var frame=Frame;frame!=null;frame=frame.Parent)
                if(!ReferenceEquals(frame.Model,acting)){source=frame.Model;break;}
        var trigger=Trigger();
        source??=trigger;
        if(source==null)return recipient!=null && MechanismCapture.Resource(recipient,metric) is {} mechanism
            ? new OrbCause {PlayerId=PlayerId(recipient),Source=mechanism}:null;
        var owner=Owner(source);
        return new() {
            PlayerId=owner==null?"":PlayerId(owner), Source=owner==null?SourceId(source):Register(owner,source),
            Card=source is CardModel card?DeckCapture.SnapshotCard(card):null, PlayId=SourcePlay(source),
            Trigger=trigger==null?"":Register(trigger.Owner,trigger), TriggerPlayerId=trigger==null?"":PlayerId(trigger.Owner),
            TriggerPlayId=PlayId(trigger), Origins=source is PowerModel power?PowerOrigins(power)?.ToList():null
        };
    }

    private static OrbInstanceReport OrbInstance(OrbModel orb)
    {
        if(!OrbInstances.TryGetValue(orb,out var found))
            OrbInstances[orb]=found=Current!.ObserveOrb(PlayerId(orb.Owner),Register(orb.Owner,orb),0,channelObserved:false);
        return found;
    }

    internal static void ReadOrbChannel(OrbChanneledEntry entry,bool recovering)
    {
        var orb=entry.Orb;
        WatchOrb(orb);
        if(orb.Owner is not {} recipient)return;
        // Only successful TryEnqueue calls add history. Re-inserting an existing
        // object to reorder a queue and evoking with dequeue=false do not.
        string id=Register(recipient,orb);
        int round=recovering?HistoryRound?.GetValue(entry) as int? ?? 0:state!.RoundNumber;
        string metric=OrbChannels.Metric(id);
        var observed=Current!.ObserveOrb(PlayerId(recipient),id,round,recovering?null:CauseOfOrb(recipient:recipient,metric:metric));
        if(!recovering)observed.ChannelSlot=OrbSlot(orb);
        OrbInstances[orb]=observed;
        ResourceCapture.Resource(recipient,metric,1);
    }

    internal static OrbActivationReport? CurrentOrbActivation(AbstractModel? source)
    {
        if(RunningOrb.Value is not {} action || !ReferenceEquals(source,action.Orb) ||
            !ReferenceEquals(Current,action.Ledger))return null;
        if(action.Report!=null)return action.Report;
        var row=action.Ledger.BeginOrbActivation(OrbInstance(action.Orb),action.Kind,action.Round,action.Cause);
        row.Reason=action.Reason;
        row.Slot=action.Slot;
        row.ChargeBefore=action.Before;
        row.RemovedFromQueue=action.RemovedFromQueue;
        return action.Report=row;
    }

    // Watch the resolved overrides, including custom orb subclasses. A virtual
    // callback can exit without activating (e.g. Dark with no enemy remaining).
    internal static void WatchOrb(OrbModel orb)
    {
        ResourceCapture.WatchModel(orb);
        if(!WatchedOrbTypes.Add(orb.GetType()))return;
        foreach(string name in new[]{nameof(OrbModel.Passive),nameof(OrbModel.Evoke)})
        {
            var method=ResourceCapture.Declaration(AccessTools.Method(orb.GetType(),name,
                name==nameof(OrbModel.Evoke)?[typeof(PlayerChoiceContext)]:[typeof(PlayerChoiceContext),typeof(Creature)]));
            if(method.IsAbstract || !WatchedOrbActions.Add(method))continue;
            ResourceCapture.ModelObservers.Patch(method,prefix:new HarmonyMethod(typeof(OrbBody),nameof(OrbBody.Begin)),
                postfix:new HarmonyMethod(typeof(OrbBody),name==nameof(OrbModel.Passive)?nameof(OrbBody.AwaitPassive):nameof(OrbBody.AwaitEvoke)),
                finalizer:new HarmonyMethod(typeof(OrbBody),nameof(OrbBody.Restore)));
        }
    }

    // An external effect can move an existing orb between slots without
    // channeling. Observe its later activations without inventing a generator.
    [HarmonyPatch(typeof(OrbQueue),nameof(OrbQueue.Insert))]
    private static class InsertedOrb
    {
        private static void Postfix(OrbModel __1)
        {
            if(Current!=null && state!=null && ReferenceEquals(__1.Owner?.Creature.CombatState,state))
                Observe(()=>WatchOrb(__1));
        }
    }

    // Harmony keys __state by the patch's declaring type. Keep it separate
    // from WatchModel's general purpose model scope on the same native method.
    private static class OrbBody
    {
        public static void Begin(OrbModel __instance,MethodBase __originalMethod,out OrbAction? __state)
        {
            OrbAction? observed=null;
            Observe(()=>observed=BeginOrbAction(__instance,__originalMethod));
            __state=observed;
            if(observed!=null)RunningOrb.Value=observed;
        }
        public static void AwaitPassive(ref Task __result,OrbAction? __state)
        {
            if(__state!=null)__result=FinishPassive(__result,__state);
        }
        public static void AwaitEvoke(ref Task<IEnumerable<Creature>> __result,OrbAction? __state)
        {
            if(__state!=null)__result=FinishEvoke(__result,__state);
        }
        public static void Restore(OrbAction? __state)
        {
            if(__state!=null)RunningOrb.Value=__state.Parent;
        }
    }
    private static OrbAction? BeginOrbAction(OrbModel __instance,MethodBase __originalMethod)
    {
        if(Current==null || state==null || !ReferenceEquals(__instance.Owner?.Creature.CombatState,state))return null;
        var kind=__originalMethod.Name==nameof(OrbModel.Evoke)?OrbHistory.Evoke:OrbHistory.Passive;
        var cause=CauseOfOrb(__instance);
        string reason=cause==null?OrbTurnPhase.Value??"unknown":cause.Source.StartsWith("CARD.",StringComparison.Ordinal)?"card":"effect";
        int? slot=OrbSlot(__instance);
        bool? removed=null;
        if(kind==OrbHistory.Evoke && InvokedEvoke.Value is {} request && ReferenceEquals(request.Orb,__instance))
        {
            slot=request.Slot;
            removed=request.Removed;
            if(request.Overflow)reason="fullQueue";
        }
        if(kind==OrbHistory.Passive && PassiveSeries.Value is {} series && ReferenceEquals(series.Orb,__instance))
        {
            int index=series.Calls++;
            if(index>0)
            {
                reason="extraPassive";
                cause=index<=series.ExtraCauses.Count?series.ExtraCauses[index-1]:null;
            }
        }
        return new OrbAction(Current,__instance,kind,cause,reason,slot,state.RoundNumber)
            {Parent=RunningOrb.Value,RemovedFromQueue=removed};
    }

    [HarmonyPatch]
    private static class ConfirmOrbActivation
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(OrbModel),"ActivatePassive");
            yield return AccessTools.Method(typeof(OrbModel),nameof(OrbModel.ActivateEvoke));
        }
        private static void Prefix(OrbModel __instance,MethodBase __originalMethod)
        {
            if(RunningOrb.Value is {} action && (action.Kind==OrbHistory.Passive)==(__originalMethod.Name=="ActivatePassive"))
                Observe(()=>CurrentOrbActivation(__instance));
        }
    }

    private static async Task FinishPassive(Task native,OrbAction action)
    {
        await native;
        Observe(()=>FinishOrbAction(action));
    }
    private static async Task<IEnumerable<Creature>> FinishEvoke(Task<IEnumerable<Creature>> native,OrbAction action)
    {
        var targets=await native;
        Observe(()=>FinishOrbAction(action));
        return targets;
    }
    private static void FinishOrbAction(OrbAction action)
    {
        if(action.Report==null && action.Before is {} prior && action.Orb.EvokeVal!=prior)
            CurrentOrbActivation(action.Orb);
        if(action.Report is not {} row)return;
        if(action.Before is {} before)
        {
            row.ChargeAfter=action.Orb.EvokeVal;
            row.Charge=row.ChargeAfter.Value-before;
            RememberDarkCharge(action,row.Charge);
        }
        row.Completed=true;
        if(ReferenceEquals(action.Ledger,Current))ModRuntime.Touch();
    }
    [HarmonyPatch(typeof(OrbCmd),"Evoke")]
    private static class CaptureEvokeRequest
    {
        private static void Prefix(OrbModel __2,out EvokeRequest? __state)
        {
            __state=InvokedEvoke.Value;
            bool overflow=ReferenceEquals(OverflowOrb.Value,__2);
            if(overflow)OverflowOrb.Value=null;
            InvokedEvoke.Value=new(__2,OrbSlot(__2),overflow);
        }
        private static void Finalizer(EvokeRequest? __state)=>InvokedEvoke.Value=__state;
    }

    [HarmonyPatch(typeof(OrbQueue),nameof(OrbQueue.Remove))]
    private static class OrbRemoved
    {
        private static void Postfix(OrbModel __0,bool __result)
        {
            if(__result && InvokedEvoke.Value is {} request && ReferenceEquals(request.Orb,__0))request.Removed=true;
        }
    }

    // Mark only the EvokeNext call in Channel's full-queue branch. The same
    // request from a relic/card after channeling has a different cause.
    [HarmonyPatch]
    private static class ChannelOverflow
    {
        private static MethodBase TargetMethod()=>AccessTools.Method(typeof(OrbCmd),nameof(OrbCmd.Channel),
            [typeof(PlayerChoiceContext),typeof(OrbModel),typeof(Player)]).GetCustomAttribute<AsyncStateMachineAttribute>()!
            .StateMachineType.GetMethod("MoveNext",BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance)!;
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var native=AccessTools.Method(typeof(OrbCmd),nameof(OrbCmd.EvokeNext));
            foreach(var instruction in instructions)
            {
                if(instruction.Calls(native))instruction.operand=AccessTools.Method(typeof(OrbCapture),nameof(EvokeOverflow));
                yield return instruction;
            }
        }
    }
    private static Task EvokeOverflow(PlayerChoiceContext context,Player player,bool dequeue)
    {
        var previous=OverflowOrb.Value;
        OverflowOrb.Value=player.PlayerCombatState?.OrbQueue.Orbs.FirstOrDefault();
        try {return OrbCmd.EvokeNext(context,player,dequeue);}
        finally {OverflowOrb.Value=previous;}
    }

    [HarmonyPatch(typeof(OrbModel),nameof(OrbModel.TriggerPassive))]
    private static class PassiveRepetitions
    {
        private static void Prefix(OrbModel __instance,out PassiveBatch? __state)
        {
            __state=PassiveSeries.Value;
            PassiveSeries.Value=new(__instance);
        }
        private static void Finalizer(PassiveBatch? __state)=>PassiveSeries.Value=__state;
    }

    [HarmonyPatch(typeof(Hook),nameof(Hook.ModifyOrbPassiveTriggerCount))]
    private static class ExtraPassiveCause
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var native=AccessTools.Method(typeof(AbstractModel),nameof(AbstractModel.ModifyOrbPassiveTriggerCounts));
            foreach(var instruction in instructions)
            {
                if(instruction.Calls(native))
                {
                    instruction.opcode=OpCodes.Call;
                    instruction.operand=AccessTools.Method(typeof(OrbCapture),nameof(ObservedPassiveCount));
                }
                yield return instruction;
            }
        }
    }
    private static int ObservedPassiveCount(AbstractModel source,OrbModel orb,int before)
    {
        int after=source.ModifyOrbPassiveTriggerCounts(orb,before);
        if(after!=before && PassiveSeries.Value is {} batch && ReferenceEquals(orb,batch.Orb))
            Observe(()=>
            {
                int extra=Math.Max(0,after-1);
                if(extra<batch.ExtraCauses.Count)batch.ExtraCauses.RemoveRange(extra,batch.ExtraCauses.Count-extra);
                else if(extra>batch.ExtraCauses.Count)
                {
                    var cause=CauseOfOrb(orb,source);
                    batch.ExtraCauses.AddRange(Enumerable.Repeat(cause,extra-batch.ExtraCauses.Count));
                }
            });
        return after;
    }

    [HarmonyPatch]
    private static class OrbTurn
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(OrbQueue),nameof(OrbQueue.AfterTurnStart));
            yield return AccessTools.Method(typeof(OrbQueue),nameof(OrbQueue.BeforeTurnEnd));
        }
        private static void Prefix(MethodBase __originalMethod,out string? __state)
        {
            __state=OrbTurnPhase.Value;
            OrbTurnPhase.Value=__originalMethod.Name==nameof(OrbQueue.AfterTurnStart)?"turnStart":"turnEnd";
        }
        private static void Finalizer(string? __state)=>OrbTurnPhase.Value=__state;
    }

    // The runtime can inline the small queue mutator into AddSlots. Observe
    // the settled command too, but never book the same queue change twice.
    [HarmonyPatch]
    private static class OrbSlotCommand
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(OrbCmd),nameof(OrbCmd.AddSlots));
            yield return AccessTools.Method(typeof(OrbCmd),nameof(OrbCmd.RemoveSlots));
        }
        private static void Prefix(Player __0,out (OrbQueue Queue,int Before,int Index)? __state)=>
            __state=Current!=null && __0.PlayerCombatState?.OrbQueue is {} queue
                ?(queue,queue.Capacity,Current.Report.OrbSlotChanges.Count):null;
        private static void Postfix(Player __0,(OrbQueue Queue,int Before,int Index)? __state)
        {
            if(__state is not {} start || Current==null || start.Queue.Capacity==start.Before ||
                Current.Report.OrbSlotChanges.Skip(start.Index).Any(c=>c.PlayerId==PlayerId(__0)))return;
            OrbCapacity.Record(__0,start.Queue,start.Before);
        }
    }

    [HarmonyPatch]
    private static class OrbCapacity
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(OrbQueue),nameof(OrbQueue.AddCapacity));
            yield return AccessTools.Method(typeof(OrbQueue),nameof(OrbQueue.RemoveCapacity));
        }
        private static void Prefix(OrbQueue __instance,out int __state)=>__state=__instance.Capacity;
        private static void Postfix(OrbQueue __instance,Player ____owner,int __state)=>Record(____owner,__instance,__state);
        internal static void Record(Player owner,OrbQueue queue,int before)
        {
            int after=queue.Capacity;
            if(Current==null || state==null || before==after || !ReferenceEquals(owner.Creature.CombatState,state) ||
                !ReferenceEquals(owner.PlayerCombatState?.OrbQueue,queue))return;
            Observe(()=>
            {
                string metric=after>before?"orbSlotsGained":"orbSlotsLost";
                Current.Report.OrbSlotChanges.Add(new() {PlayerId=PlayerId(owner),Round=state.RoundNumber,
                    Before=before,After=after,Cause=CauseOfOrb(recipient:owner,metric:metric)});
                ResourceCapture.Resource(owner,metric,Math.Abs(after-before));
            });
        }
    }
}
