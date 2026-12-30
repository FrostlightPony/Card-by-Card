using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class CardCapture
{
    private static readonly Dictionary<(string Instance,string Field),CardValueHistory> Growth=new();
    private static readonly ConditionalWeakTable<AttackCommand,AttackInput> Inputs=new();
    internal sealed record AttackInput(BattleLedger Ledger,CardModel Card,CardPlay Play,decimal Amount,
        bool Primary,DamageModifier? Growth,List<CardGrowthStep>? Steps);
    private static readonly AsyncLocal<AttackInput?> Attacking=new();
    [ThreadStatic] private static DynamicVar? additiveWrite;
    [ThreadStatic] private static DynamicVar? increment;
    [ThreadStatic] private static CardModel? upgrading, rebuilding;

    // A decimal passed to Attack has lost its identity. Bind direct reads to the
    // actual command here, before any await, card transfer or post-hit growth.
    private static AttackCommand ReadAttack(DynamicVar variable)
    {
        decimal amount=variable.BaseValue;
        var command=DamageCmd.Attack(amount);
        if(variable is DamageVar && Current is {} ledger && ExecutingPlay.Value is {} play &&
            ReferenceEquals(Frame?.Model,play.Card))Observe(()=>
        {
            var card=play.Card;
            if(!card.DynamicVars.TryGetValue(variable.Name,out var live) || !ReferenceEquals(variable,live))return;
            var history=Growth.GetValueOrDefault((Instance(card),variable.Name));
            var growth=history?.Snapshot(amount);
            Inputs.Add(command,new(ledger,card,play,amount,variable.Name=="Damage",growth,growth==null?null:history?.Steps()));
        });
        return command;
    }

    [HarmonyPatch(typeof(AttackCommand),nameof(AttackCommand.Execute))]
    private static class ExecutingAttack
    {
        private static void Prefix(AttackCommand __instance,out AttackInput? __state)
        {
            __state=Attacking.Value;
            Attacking.Value=Inputs.TryGetValue(__instance,out var input) &&
                ReferenceEquals(__instance.ModelSource,input.Card) && ReferenceEquals(__instance.CardPlay,input.Play)
                ? input : null;
        }
        private static void Finalizer(AttackInput? __state)=>Attacking.Value=__state;
    }

    internal static AttackInput? InputFor(AbstractModel? source,CardPlay? play,decimal amount) =>
        Attacking.Value is {} input && ReferenceEquals(input.Ledger,Current) &&
        ReferenceEquals(input.Card,source) && ReferenceEquals(input.Play,play) &&
        ReferenceEquals(Frame?.Model,source) && input.Amount==amount ? input : null;

    // Preserve the identity of the right operand only for a direct x += y.BaseValue.
    private static void WriteVariable(DynamicVar variable,decimal before,DynamicVar step)
    {
        var previous=increment;
        increment=step;
        try {WriteAddition(variable,before+step.BaseValue);}
        finally {increment=previous;}
    }

    private static void WriteAddition(DynamicVar variable,decimal value)
    {
        var previous=additiveWrite;
        additiveWrite=variable;
        try {variable.BaseValue=value;}
        finally {additiveWrite=previous;}
    }

    private static readonly HashSet<MethodInfo> Inspected=new();
    private static readonly MethodInfo GetBase=AccessTools.PropertyGetter(typeof(DynamicVar),nameof(DynamicVar.BaseValue));
    private static readonly byte[] BaseToken=BitConverter.GetBytes(GetBase.MetadataToken);
    private static readonly MethodInfo SetBase=AccessTools.PropertySetter(typeof(DynamicVar),nameof(DynamicVar.BaseValue));
    private static readonly MethodInfo Add=AccessTools.Method(typeof(decimal),"op_Addition",[typeof(decimal),typeof(decimal)]);
    private static readonly MethodInfo Attack=AccessTools.Method(typeof(DamageCmd),nameof(DamageCmd.Attack),[typeof(decimal)]);

    // Only instrument a direct BaseValue -> Attack or a compound assignment on
    // the same receiver. An arbitrary write of a larger number is not evidence.
    internal static void WatchDamageOperations(MethodInfo method)
    {
        var body=method.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType.GetMethod(
            "MoveNext",BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance)??method;
        if(body.ContainsGenericParameters || body.IsAbstract || !Inspected.Add(body) || body.GetMethodBody() is not {} il)return;
        // Most callbacks do not even read BaseValue. Only same-module calls
        // share a metadata token, so external cards still use resolved operands.
        if(body.Module==GetBase.Module && il.GetILAsByteArray().AsSpan().IndexOf(BaseToken)<0)return;
        if(Sites(PatchProcessor.GetOriginalInstructions(body)).Any())
            ResourceCapture.ModelObservers.Patch(body,transpiler:new HarmonyMethod(typeof(CardCapture),nameof(TrackDamage)));
    }

    private static IEnumerable<(int Index,bool Write)> Sites(List<CodeInstruction> code)
    {
        for(int i=1;i<code.Count;i++)
        {
            if(code[i].labels.Count>0 || code[i].blocks.Count>0)continue;
            if(code[i].Calls(Attack) && code[i-1].Calls(GetBase))yield return (i,false);
            if(code[i].Calls(SetBase) && code[i-1].Calls(Add) && CompoundAddition(code,i-1))yield return (i,true);
        }
    }

    // Consume exactly the right operand of the addition backwards. A nearby
    // read alone would also accept replacements like (old * 2) + amount.
    private static bool CompoundAddition(List<CodeInstruction> code,int add)
    {
        int needed=1;
        for(int i=add;i>1;i--)
        {
            var op=code[i];
            if(op.labels.Count!=0 || op.blocks.Count!=0)return false;
            if(i==add)continue;
            if(needed==0)return op.Calls(GetBase) && code[i-1].opcode==OpCodes.Dup;
            if((op.opcode==OpCodes.Call || op.opcode==OpCodes.Callvirt) &&
                op.operand is MethodInfo method && method.ReturnType!=typeof(void))
                needed+=method.GetParameters().Length+(method.IsStatic?0:1)-1;
            else if(op.opcode==OpCodes.Newobj && op.operand is ConstructorInfo ctor)
                needed+=ctor.GetParameters().Length-1;
            else
            {
                if(op.opcode.FlowControl!=FlowControl.Next || op.opcode.StackBehaviourPush is not
                    (StackBehaviour.Push1 or StackBehaviour.Pushi or StackBehaviour.Pushi8 or
                     StackBehaviour.Pushr4 or StackBehaviour.Pushr8 or StackBehaviour.Pushref))return false;
                if(op.opcode.StackBehaviourPop==StackBehaviour.Pop0)needed--;
                else if(op.opcode.StackBehaviourPop is not (StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref))
                    return false;
            }
        }
        return false;
    }

    private static IEnumerable<CodeInstruction> TrackDamage(IEnumerable<CodeInstruction> instructions)
    {
        var code=instructions.ToList();
        foreach(var (i,write) in Sites(code).ToArray())
        {
            if(!write)
            {
                code[i-1].opcode=OpCodes.Nop;
                code[i-1].operand=null;
            }
            bool direct=write && code[i-2].Calls(GetBase) && code[i-2].labels.Count==0 && code[i-2].blocks.Count==0;
            if(direct)
                for(int n=i-2;n<i;n++){code[n].opcode=OpCodes.Nop;code[n].operand=null;}
            code[i].opcode=OpCodes.Call;
            code[i].operand=AccessTools.Method(typeof(CardCapture),direct?nameof(WriteVariable):write?nameof(WriteAddition):nameof(ReadAttack));
        }
        return code;
    }

    private static void TrackWrite(CardModel card,DynamicVar variable,decimal before,decimal after,CardChangeReport? change)
    {
        var key=(Instance(card),variable.Name);
        if(ReferenceEquals(upgrading,card))
        {
            if(Growth.TryGetValue(key,out var previous) && !previous.Rebase(before,after))Growth.Remove(key);
            return;
        }
        var model=Frame?.Model;
        if(!ReferenceEquals(additiveWrite,variable) || after<=before || change is not {PlayerId.Length:>0} ||
            model==null && SourceIdentity.ModId(change.Source)==null)
        {
            Growth.Remove(key);
            return;
        }
        var origins=model is PowerModel power?PowerOrigins(power):null;
        IReadOnlyList<Contribution> owners=origins is {Count:>0} ? origins :
            [new() {PlayerId=change.PlayerId,Source=change.Source,PlayId=SourcePlay(model),Amount=1}];
        if(!Growth.TryGetValue(key,out var history))Growth[key]=history=new();
        string? step=card.IsUpgraded && increment is {} inc && inc.BaseValue==after-before &&
            card.DynamicVars.TryGetValue(inc.Name,out var registered) && ReferenceEquals(inc,registered)?inc.Name:null;
        history.Add(before,after,owners,change.Source,step);
    }

    // A downgrade reconstructs the variables and can restore existing combat
    // gains. Never credit the restoration as a new contribution.
    [HarmonyPatch(typeof(CardModel),"DowngradeInternal")]
    private static class RebuildDamage
    {
        private static void Prefix(CardModel __instance,out CardModel? __state)
        {
            __state=rebuilding;
            rebuilding=__instance;
        }
        private static void Finalizer(CardModel __instance,CardModel? __state)
        {
            rebuilding=__state;
            if(!CardInstances.TryGetValue(__instance,out var id))return;
            Observe(()=>
            {
                foreach(var key in Growth.Keys.Where(k=>k.Instance==id).ToArray())
                    if(!__instance.DynamicVars.TryGetValue(key.Field,out var live) || live.BaseValue!=Growth[key].Value)
                        Growth.Remove(key);
                    else Growth[key].Rebase(live.BaseValue,live.BaseValue);
            });
        }
    }

    internal static DamageModifier? GrowthFor(CardModel card,DynamicVar variable)=>
        CardInstances.TryGetValue(card,out var id)?Growth.GetValueOrDefault((id,variable.Name))?.Snapshot(variable.BaseValue):null;
}
