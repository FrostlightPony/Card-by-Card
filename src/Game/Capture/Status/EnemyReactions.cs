using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class EnemyReactions
{
    internal static void ClearBattle()=>ReactionCounters.Clear();
    internal static bool IsTracked(PowerModel power)=>ReactionCounters.ContainsKey(power);
    internal static IReadOnlyList<Contribution>? OwnersOf(PowerModel power)=>
        ReactionCounters.TryGetValue(power,out var stacks)?stacks.Snapshot(power.Amount):null;

    // A counter belongs to an actual power, not its model ID. Reapplying a removed
    // power or fighting two copies of the same monster starts separate histories.
    private static readonly Dictionary<PowerModel,ReactionStacks> ReactionCounters=new(ReferenceEqualityComparer.Instance);
    internal const string ReactionGrantPrefix="enemyStrengthGrants:";

    internal sealed class EnemyReaction(PowerModel power, CardPlay play, Contribution trigger, BattleLedger ledger)
    {
        internal PowerModel Power=>power;
        internal CardModel Card=>play.Card;
        internal Contribution Trigger=>trigger;
        private PowerModel? counter;
        private PowerModel? added;
        private List<Contribution>? spent;
        private int pendingStrength;
        private bool finished;

        internal bool Active=>!finished && ReferenceEquals(ledger,Current) && ReferenceEquals(play,ExecutingPlay.Value);

        internal IReadOnlyList<Contribution> Owners()
        {
            if(spent!=null)return spent;
            if(counter==null)return [trigger];
            return ReactionCounters.TryGetValue(counter,out var stacks)?stacks.Snapshot(counter.Amount):[];
        }

        internal void Added(PowerModel changed)
        {
            // Gaining an unrelated buff during the callback is not proof that its
            // older stacks paid for the next effect. Require a matching spend.
            added=changed;
            if(ReferenceEquals(changed,power))counter=changed;
            spent=null;
        }

        internal void Consumed(PowerModel changed,List<Contribution> used)
        {
            if(!ReferenceEquals(changed,power) && !ReferenceEquals(changed,added))return;
            counter=changed;
            spent=used;
            if(pendingStrength>0)
            {
                Grant(pendingStrength);
                pendingStrength=0;
            }
        }

        internal void Strength(int amount)
        {
            // A mod can pay before subtracting the threshold. Wait for the debit
            // in this same callback, without attributing any overflow to the payout.
            if((counter!=null || added!=null) && spent==null)pendingStrength+=amount;
            else Grant(amount);
        }

        private void Grant(int amount)
        {
            foreach(var origin in BattleLedger.Allocate(Owners(),amount))
            {
                if(origin.PlayerId.Length==0)continue;
                ledger.ChangeStatus(EnemyId(power.Owner),ReactionGrantPrefix+SourceId(power),origin.PlayerId,
                    origin.Source,origin.Amount,trigger.Source,trigger.PlayerId,origin.PlayId,trigger.PlayId);
            }
        }

        internal void Finish()
        {
            finished=true;
            if(pendingStrength>0 && ReferenceEquals(ledger,Current))
                Grant(pendingStrength);
        }
    }

    internal static EnemyReaction? BeginEnemyReaction(PowerModel power,string method,object[] args)
    {
        if(ExecutingPlay.Value is not {} play || !PlayInstances.TryGetValue(play,out string? id) ||
            !ReferenceEquals(power.Owner.CombatState,state) || !power.Owner.CombatId.HasValue)return null;
        bool counter=method=="AfterPowerAmountChanged";
        if(counter)
        {
            // Only the counter's own positive change can explain a threshold.
            // Most powers also receive notifications for every other creature.
            if(args.Length<3 || !ReferenceEquals(args[1],power) || args[2] is not decimal change || change<=0 ||
                StatusTracking.Applying.Value is not {CreditedPlay:{} credited} app || !ReferenceEquals(app.Power,power) ||
                !ReferenceEquals(credited,play))return null;
        }
        else if(!ReferenceEquals(Frame?.PlayHook,play) ||
            Frame?.Origins?.Any(p=>p.PlayerId.Length>0)==true)return null;
        var trigger=new Contribution {PlayerId=PlayerId(play.Player),Source=SourceId(play.Card),PlayId=id,Amount=1};
        var reaction=new EnemyReaction(power,play,trigger,Current!);
        if(counter)reaction.Added(power);
        return reaction;
    }

    internal static EnemyReaction? ReactionFrom(AbstractModel? source)
    {
        var reaction=Frame?.Reaction;
        // Some mods forward the triggering card as cardSource, others leave it
        // null. In both cases require the exact concrete power callback.
        return reaction is {Active:true} &&
            (ReferenceEquals(reaction.Power,source) || ReferenceEquals(reaction.Card,source))?reaction:null;
    }

    internal static void TrackReactionStacks(PowerModel power,int delta,StatusTracking.Application? context,AbstractModel? source)
    {
        if(power is StrengthPower or TemporaryStrengthPower || power.Owner.Side!=CombatSide.Enemy)return;
        int before=Math.Max(0,power.Amount-delta);
        int change=Math.Max(0,power.Amount)-before;
        if(change==0)return;
        var reaction=ReactionFrom(source);
        if(reaction!=null && !ReferenceEquals(power.Owner,reaction.Power.Owner))reaction=null;
        if(change<0)
        {
            ConsumeReactionStacks(power,before,-change,reaction);
            return;
        }
        Contribution? grant=null;
        if(reaction!=null && (context==null || ReferenceEquals(context.Applier,power.Owner)))
        {
            grant=reaction.Trigger;
            reaction.Added(power);
        }
        else if(source is CardModel card && ExecutingPlay.Value is {} play && ReferenceEquals(play.Card,card) &&
            PlayInstances.TryGetValue(play,out string? id))
            grant=new() {PlayerId=PlayerId(play.Player),Source=SourceId(card),PlayId=id};
        if(!ReactionCounters.TryGetValue(power,out var stacks))
        {
            if(grant==null)return;
            ReactionCounters.Add(power,stacks=new());
        }
        stacks.Credit(before,change,grant);
        if(context!=null && grant!=null)context.CreditedPlay=ExecutingPlay.Value;
    }

    internal static void ConsumeReactionStacks(PowerModel power,int before,int amount,EnemyReaction? reaction)
    {
        if(!ReactionCounters.TryGetValue(power,out var stacks))return;
        var used=stacks.Spend(before,amount);
        reaction?.Consumed(power,used);
        if(amount>=before)ReactionCounters.Remove(power);
    }

    internal static void RecordEnemyBenefit(Creature target,string metric,int delta)
    {
        if(metric=="enemyBlock" && CommandCapture.Provider("block") is {} command)
        {
            RecordEffect(command,CommandSource.Id,"",metric,delta,recipient:EnemyId(target));
            ModRuntime.Touch();
            return;
        }
        if(Frame?.Reaction is not {Active:true} reaction || !ReferenceEquals(target,reaction.Power.Owner))return;
        foreach(var part in BattleLedger.Allocate(reaction.Owners(),delta))
            if(part.PlayerId.Length>0)
                RecordEffect(part.PlayerId,part.Source,SourceId(reaction.Power),metric,part.Amount,
                    play:part.PlayId,recipient:EnemyId(target));
        ModRuntime.Touch();
    }

    internal static IEnumerable<EffectBalance> ReactionGrants(string enemy)=>
        Current!.Report.Balances.Where(b=>b.Target==enemy && b.Parts.Count>0 &&
            b.Effect.StartsWith(ReactionGrantPrefix,StringComparison.Ordinal));
}
