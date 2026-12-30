using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class MechanismCapture
{
    // Native operations with a declared provider can generate several receipts.
    // Use the same scoped model as OnPlay and concrete hooks. A child hook takes
    // precedence and the async body keeps its own frame across awaits.
    [HarmonyPatch]
    private static class SuppliedSource
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach(var type in new[]{typeof(ForgeCmd),typeof(OstyCmd),typeof(CardPileCmd),
                typeof(CardCmd).Assembly.GetType("MegaCrit.Sts2.Core.Commands.ArrowCmd")})
                if(type!=null)
                    foreach(var m in type.GetMethods(BindingFlags.Public|BindingFlags.Static))
                        if(!m.ContainsGenericParameters && m.GetParameters().Any(p=>p.Name=="source" &&
                            typeof(AbstractModel).IsAssignableFrom(p.ParameterType)))yield return m;
        }

        [HarmonyPriority(Priority.First)]
        private static void Prefix(AbstractModel? source,out Scope? __state)
        {
            __state=Active.Value;
            if(source==null || state==null || Current is not {} ledger || ReferenceEquals(Frame?.Model,source))return;
            Observe(()=>
            {
                if(source.IsCanonical || Owner(source) is {} player && !ReferenceEquals(player.Creature.CombatState,state))return;
                Active.Value=new Scope(source,null,ledger,Frame);
            });
        }
        private static void Finalizer(Scope? __state)=>Active.Value=__state;
    }

    // A mod without its own model can still call a native operation. Only a
    // matching receipt on this battle and target may consume that evidence.
    private sealed record Operation(BattleLedger Battle,string Source,string Method,Player Player,CardModel[] Cards);
    private static readonly AsyncLocal<Operation?> Pending=new();

    private static Operation? Unframed=>Pending.Value is {} op && ReferenceEquals(op.Battle,Current) &&
        state!=null && Frame==null && CommandCapture.Execution==null && Trigger()==null?op:null;

    internal static string? Resource(Player recipient,string metric)
    {
        if(Unframed is not {} op || !ReferenceEquals(op.Player,recipient))return null;
        bool matches=op.Method switch
        {
            nameof(CardPileCmd.Draw) or nameof(CardCmd.DiscardAndDraw)=>metric=="draw",
            nameof(PlayerCmd.GainEnergy)=>metric=="energy",
            nameof(PlayerCmd.GainStars)=>metric=="stars",
            nameof(PlayerCmd.GainGold)=>metric=="goldGained",
            nameof(PlayerCmd.LoseGold)=>metric=="goldLost",
            nameof(CreatureCmd.Heal)=>metric is "heal" or "petHeal",
            nameof(CreatureCmd.GainMaxHp)=>metric is "maxHpGained" or "heal",
            nameof(OstyCmd.Summon)=>metric=="summon",
            nameof(OrbCmd.Channel)=>OrbChannels.IsMetric(metric),
            nameof(OrbCmd.AddSlots)=>metric=="orbSlotsGained",
            nameof(OrbCmd.RemoveSlots)=>metric=="orbSlotsLost",
            nameof(ForgeCmd.Forge)=>metric is "forge" or "generated",
            _=>false
        };
        return matches?op.Source:null;
    }

    internal static string? CardChange(CardModel card)
    {
        if(Unframed is not {} op)return null;
        if(Array.Exists(op.Cards,c=>ReferenceEquals(c,card)))return op.Source;
        return op.Method==nameof(ForgeCmd.Forge) && ReferenceEquals(op.Player,card.Owner)?op.Source:null;
    }

    [HarmonyPatch]
    private static class DirectOperation
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            static IEnumerable<MethodBase> Commands(Type type,params string[] names)=>
                type.GetMethods(BindingFlags.Public|BindingFlags.Static)
                    .Where(m=>!m.ContainsGenericParameters && names.Contains(m.Name));

            return Commands(typeof(PlayerCmd),nameof(PlayerCmd.GainEnergy),nameof(PlayerCmd.GainStars),
                    nameof(PlayerCmd.GainGold),nameof(PlayerCmd.LoseGold))
                .Concat(Commands(typeof(CreatureCmd),nameof(CreatureCmd.Heal),nameof(CreatureCmd.GainMaxHp)))
                .Concat(Commands(typeof(OrbCmd),nameof(OrbCmd.Channel),nameof(OrbCmd.AddSlots),nameof(OrbCmd.RemoveSlots)))
                .Concat(Commands(typeof(CardPileCmd),nameof(CardPileCmd.Draw)))
                .Concat(Commands(typeof(ForgeCmd),nameof(ForgeCmd.Forge)))
                .Concat(Commands(typeof(OstyCmd),nameof(OstyCmd.Summon)))
                .Concat(Commands(typeof(CardCmd),nameof(CardCmd.ApplyKeyword),nameof(CardCmd.RemoveKeyword),
                    nameof(CardCmd.Upgrade),nameof(CardCmd.Enchant),nameof(CardCmd.Transform),nameof(CardCmd.Discard),
                    nameof(CardCmd.DiscardAndDraw),nameof(CardCmd.TransformToRandom)));
        }

        // Take a snapshot of actual cards only. Enumerating a lazy command
        // argument before the game does can alter choices and RNG.
        private static CardModel[] Targets(object[] args)
        {
            foreach(var arg in args)
            {
                if(arg is CardModel single)return [single];
                if(arg is CardModel[] array)return [..array];
                if(arg is List<CardModel> list)return [..list];
            }
            return [];
        }

        [HarmonyPriority(Priority.High)]
        private static void Prefix(MethodBase __originalMethod,object[] __args,out Operation? __state)
        {
            __state=Pending.Value;
            if(state==null || Current is not {} ledger || Frame!=null || Trigger()!=null || CommandCapture.Execution!=null ||
                TurnResourceCapture.OpeningTurn.Value!=null)return;
            if(DirectMod(__originalMethod.DeclaringType!,__originalMethod.Name) is not {} mod)return;
            Observe(()=>
            {
                var cards=__originalMethod.DeclaringType==typeof(CardCmd)?Targets(__args):[];
                var recipient=__args.OfType<Player>().FirstOrDefault()??PlayerOf(__args.OfType<Creature>().FirstOrDefault())??
                    (cards.FirstOrDefault() is {IsCanonical:false} card?card.Owner:null);
                if(recipient==null || !ReferenceEquals(recipient.Creature.CombatState,state) ||
                    cards.Any(c=>c==null || c.IsCanonical || !ReferenceEquals(c.Owner,recipient)))return;
                Pending.Value=new(ledger,mod,__originalMethod.Name,recipient,cards);
            });
        }

        private static void Finalizer(Operation? __state)=>Pending.Value=__state;
    }

    // Follow only overloads of the same operation and their synchronous
    // async entry. An intervening model, hook or task resumption
    // is a boundary. Never search the entire stack for an arbitrary loaded mod.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static string? DirectMod(Type command,string method)
    {
        if(CommandCapture.Execution!=null)return null;
        try
        {
            var stack=new StackTrace(1,false);
            int i=0;
            while(i<4 && stack.GetFrame(i)?.GetMethod()?.DeclaringType?.Assembly==typeof(MechanismCapture).Assembly)i++;
            bool entered=false,asyncWrapper=false;
            for(;i<Math.Min(stack.FrameCount,24);i++)
            {
                var frame=stack.GetFrame(i)?.GetMethod();
                if(frame==null)return null;
                var type=frame.DeclaringType;
                if(type==command && frame.Name==method ||
                    type==null && (frame.Name.Contains(command.FullName+"::"+method,StringComparison.Ordinal) ||
                        frame.Name.Contains(command.FullName+"."+method,StringComparison.Ordinal)))
                {
                    entered=true;
                    asyncWrapper=false;
                    continue;
                }
                if(!entered || type==null)return null;
                if(type.DeclaringType==command && frame.Name=="MoveNext")
                {
                    // Apply<T> calls ModifyAmount directly for an existing stack.
                    if(command==typeof(PowerCmd) && method==nameof(PowerCmd.ModifyAmount) &&
                        type.Name.StartsWith("<"+nameof(PowerCmd.Apply)+">",StringComparison.Ordinal))
                        method=nameof(PowerCmd.Apply);
                    if(!type.Name.StartsWith("<"+method+">",StringComparison.Ordinal))return null;
                    asyncWrapper=true;
                    continue;
                }
                if(asyncWrapper && type.Assembly==typeof(object).Assembly && type.Namespace=="System.Runtime.CompilerServices" &&
                    frame.Name=="Start")continue;
                var caller=type.Assembly;
                if(caller==command.Assembly || caller==typeof(MechanismCapture).Assembly)return null;
                string? id=null;
                foreach(var mod in ModManager.GetLoadedMods())
                {
                    if(mod.assemblies?.Contains(caller)!=true)continue;
                    if(id!=null || mod.manifest?.id is not {Length:>0} found)return null;
                    id=found;
                }
                return id==null?null:SourceIdentity.ModMechanic(id);
            }
        }
        catch(Exception) { /* Some runtimes do not expose dynamic method frames. */ }
        return null;
    }
}
