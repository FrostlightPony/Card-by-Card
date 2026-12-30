using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class BlockModifiers
{
    private sealed class BlockPass(Creature target, decimal raw)
    {
        public Creature Target = target;
        public decimal Raw = raw;
        public decimal CommandAmount = raw;
        public decimal? Modified;
        public AbstractModel? Source;
        public string? Mechanism;
        public CardModel? Trigger;
        public CardPlay? Play;
        public decimal? CardBase;
        public bool HasGrowth;
        public IReadOnlyList<Contribution>? Origins;
        public List<DamageModifier> Factors = new();
    }
    private static readonly AsyncLocal<BlockPass?> GainingBlock = new();
    [ThreadStatic] private static BlockPass? blockCalculation;

    // The native BlockVar overload forwards to the numeric command. Accept
    // only the registered variable on this play, never an equal flat amount.
    private sealed record CardBlock(Creature Target,BlockVar Variable,CardPlay Play);
    private static readonly AsyncLocal<CardBlock?> Input=new();
    [HarmonyPatch(typeof(CreatureCmd),nameof(CreatureCmd.GainBlock),
        [typeof(Creature),typeof(BlockVar),typeof(CardPlay),typeof(bool)])]
    private static class CardBlockCommand
    {
        private static void Prefix(Creature __0,BlockVar __1,CardPlay? __2,out CardBlock? __state)
        {
            __state=Input.Value;
            Input.Value=__2!=null && __2.Card.DynamicVars.TryGetValue(__1.Name,out var live) &&
                ReferenceEquals(__1,live)?new(__0,__1,__2):null;
        }
        private static void Finalizer(CardBlock? __state)=>Input.Value=__state;
    }

    [HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.GainBlock),
        [typeof(Creature),typeof(decimal),typeof(ValueProp),typeof(CardPlay),typeof(bool)])]
    private static class BlockCommand
    {
        private static void Prefix(Creature creature, decimal amount, CardPlay? cardPlay, out BlockPass? __state)
        {
            __state = GainingBlock.Value;
            GainingBlock.Value = null;
            if (state == null || creature.Side != CombatSide.Player || !ReferenceEquals(state, creature.CombatState)) return;
            var source = Frame?.Model ?? cardPlay?.Card;
            var value = OrbCapture.OrbValueFor(source,amount);
            var pass = new BlockPass(creature, amount) { Source = source, Trigger = cardPlay?.Card ?? Trigger(),
                Play = cardPlay ?? ExecutingPlay.Value, Origins=source is PowerModel power?PowerOrigins(power):null };
            if(source==null && pass.Trigger==null && CommandCapture.Execution==null)
                pass.Mechanism=MechanismCapture.DirectMod(typeof(CreatureCmd),nameof(CreatureCmd.GainBlock));
            if (value != null)
            {
                pass.Raw = value.Raw;
                pass.Factors.AddRange(value.Factors);
            }
            else if(Input.Value is {} read && ReferenceEquals(read.Play,cardPlay) && ReferenceEquals(read.Target,creature) &&
                ReferenceEquals(source,read.Play.Card) && read.Variable.BaseValue==amount)
            {
                if(CardCapture.GrowthFor(read.Play.Card,read.Variable) is {} growth)
                {
                    pass.Raw-=growth.Additive;
                    pass.Factors.Add(growth);
                    pass.HasGrowth=true;
                }
                if(read.Variable.Name=="Block")pass.CardBase=pass.Raw;
            }
            GainingBlock.Value = pass;
        }
        private static void Finalizer(BlockPass? __state) => GainingBlock.Value = __state;
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.ModifyBlock))]
    private static class BlockCalculation
    {
        private static void Prefix(Creature __1, decimal __2, out BlockPass? __state)
        {
            __state = blockCalculation;
            var pass = GainingBlock.Value;
            blockCalculation = pass != null && pass.Modified == null && pass.Target == __1 && pass.CommandAmount == __2 ? pass : null;
        }
        private static void Postfix(decimal __result)
        {
            if (blockCalculation != null) blockCalculation.Modified = __result;
        }
        private static void Finalizer(BlockPass? __state) => blockCalculation = __state;

        // Replace each call with a wrapper that calls the same virtual method exactly
        // once and observes its return. Re-evaluating hooks can mutate third-party models.
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var code in instructions)
            {
                if (code.opcode == OpCodes.Callvirt && code.operand is MethodInfo method)
                {
                    string? wrapper = method.Name switch
                    {
                        nameof(AbstractModel.ModifyBlockAdditive) => nameof(Add),
                        nameof(AbstractModel.ModifyBlockMultiplicative) => nameof(Multiply),
                        nameof(EnchantmentModel.EnchantBlockAdditive) => nameof(EnchantAdd),
                        nameof(EnchantmentModel.EnchantBlockMultiplicative) => nameof(EnchantMultiply),
                        _ => null
                    };
                    if (wrapper != null)
                    {
                        code.opcode = OpCodes.Call;
                        code.operand = AccessTools.Method(typeof(BlockCalculation), wrapper);
                    }
                }
                yield return code;
            }
        }
        private static decimal Remember(AbstractModel model, decimal value, bool product)
        {
            if (blockCalculation == null || value == (product ? 1 : 0)) return value;
            Observe(() =>
            {
                var factor = DamageCapture.DescribeModifier(model);
                if (product) factor.Multiplier = value;
                else factor.Additive = value;
                blockCalculation.Factors.Add(factor);
            });
            return value;
        }
        private static decimal EnchantAdd(EnchantmentModel model, decimal block) =>
            Remember(model, model.EnchantBlockAdditive(block), false);
        private static decimal EnchantMultiply(EnchantmentModel model, decimal block) =>
            Remember(model, model.EnchantBlockMultiplicative(block), true);
        private static decimal Add(AbstractModel model, Creature creature, decimal amount, ValueProp props, CardModel? card, CardPlay? play) =>
            Remember(model, model.ModifyBlockAdditive(creature,amount,props,card,play), false);
        private static decimal Multiply(AbstractModel model, Creature creature, decimal amount, ValueProp props, CardModel? card, CardPlay? play) =>
            Remember(model, model.ModifyBlockMultiplicative(creature,amount,props,card,play), true);
    }

    internal static void GrantedBlock(Creature target, int delta, int after)
    {
        var pass = GainingBlock.Value;
        if (!ReferenceEquals(pass?.Target, target)) pass = null;
        var source = pass?.Source ?? Frame?.Model;
        var owner = Owner(source);
        var receiver = PlayerOf(target);
        var trigger = pass?.Trigger ?? Trigger();
        var id = owner == null ? source?.Id.ToString() ?? "UNKNOWN" : Register(owner,source);
        var sourcePlayer = owner == null ? "" : PlayerId(owner);
        if(source==null && trigger==null && CommandCapture.Provider("block") is {} command)
        {
            sourcePlayer=command;
            id=CommandSource.Id;
        }
        else if(source==null && trigger==null && pass?.Mechanism is {} mod && receiver!=null)
        {
            sourcePlayer=PlayerId(receiver);
            id=mod;
        }
        var triggerId = trigger?.Id.ToString() ?? "";
        var origins=source is PowerModel power?pass?.Origins??PowerOrigins(power):null;
        var play = pass?.Play ?? ExecutingPlay.Value;
        var triggerPlay = play != null && ReferenceEquals(play.Card,trigger) && PlayInstances.TryGetValue(play,out var found)
            ?found:SourcePlay(trigger);
        var sourcePlay=SourcePlay(source);
        if(sourcePlay.Length==0 && source is CardModel && ReferenceEquals(source,trigger))sourcePlay=triggerPlay;
        CardPlayReport? upgradedPlay=null;
        CardBlockGrant? grant=null;
        DamageModifier? upgrade=null;
        if(pass is {CardBase:{} basis,Modified:{} final} && source is CardModel {IsUpgraded:true} &&
            Current!.FindPlay(sourcePlayer,sourcePlay) is {} played && pass.Factors.All(f=>f.Multiplier>=0))
        {
            decimal check=pass.Raw,factor=1;
            foreach(var f in pass.Factors)
            {
                check=(check+f.Additive)*f.Multiplier;
                factor*=f.Multiplier;
            }
            if(check==final && Math.Floor(final)>=delta)
            {
                upgradedPlay=played;
                grant=new(basis,final,factor,delta);
                if(pass.Factors.Count(f=>f.Additive>0 || f.Multiplier>1)<12)
                    upgrade=UpgradeModifier.Block(Current.Report,played,basis);
            }
        }
        var parts = new List<Contribution>();
        if(pass is {HasGrowth:true,Factors.Count:>12} &&
            pass.Factors.Count(f=>f.Additive>0 || f.Multiplier>1)>12)
        {
            pass.Raw=pass.CommandAmount;
            pass.Factors.RemoveAt(0);
        }
        if(upgrade!=null)
        {
            pass!.Raw-=upgrade.Additive;
            pass.Factors.Insert(0,upgrade);
        }
        if (pass?.Modified is decimal modified && pass.Factors.Count > 0)
        {
            // When the native block maximum binds, the measured delta is the room left under that bound.
            var available = Math.Floor(modified) > delta && after == 999999999 ? delta : decimal.MaxValue;
            decimal? credit=null;
            var split = DefenseAttribution.Shares(pass.Raw,modified,delta,available,pass.Factors,false,
                upgrade==null?null:(effect,amount)=>{if(effect==upgrade)credit=amount;});
            if (split == null)
            {
                // Preserve the real shield without issuing unverifiable cross-player attribution.
                parts.Add(new() { Amount = delta });
            }
            else
            {
                parts.AddRange(split);
                if(grant!=null)grant=grant with {UpgradeCredit=credit};
            }
        }
        if(grant!=null)(upgradedPlay!.BlockGrants??=[]).Add(grant);
        decimal baseAmount = delta - parts.Sum(p => p.Amount);
        var bonuses=parts.Where(p=>p.Source.Length>0).ToList();
        if (receiver != null)
            foreach (var p in parts)
                TeamSupportCapture.RecordTeam(p.PlayerId, PlayerId(receiver), p.Source, "block", p.Amount, p.EffectSource,sourcePlayId:p.PlayId);
        if (baseAmount > 0)
        {
            var baseSource = source == null ? new DamageModifier { PlayerId=sourcePlayer,Source = id } : DamageCapture.DescribeModifier(source);
            if(origins!=null)baseSource.Owners=origins;
            var baseParts = DefenseAttribution.Split(baseSource, baseAmount);
            foreach (var p in baseParts) if (p.Trigger.Length == 0 && trigger != null)
            {
                p.Trigger = triggerId;
                p.TriggerPlayerId = trigger.Owner == null ? "" : PlayerId(trigger.Owner);
            }
            parts.AddRange(baseParts);
            if(receiver!=null)
                foreach(var part in baseParts)
                    TeamSupportCapture.RecordTeam(part.PlayerId,PlayerId(receiver),part.Source,"block",part.Amount,sourcePlayId:origins==null?sourcePlay:part.PlayId,triggerPlayId:triggerPlay);
        }
        var metricOwner = sourcePlayer.Length==0 && receiver != null ? PlayerId(receiver) : sourcePlayer;
        var timing=origins==null ? EffectTiming.Unspecified : TurnResourceCapture.OpeningTurn.Value!=null ? EffectTiming.TurnStart :
            play==null ? EffectTiming.Deferred : EffectTiming.OnPlay;
        Current!.RecordBlockGain(StatusTracking.ActorId(target),metricOwner,id,triggerId,delta,parts,sourcePlay,triggerPlay,
            trigger?.Owner == null ? "" : PlayerId(trigger.Owner),bonuses,OrbCapture.CurrentOrbActivation(source)?.Id??0,origins,timing,
            receiver==null?null:PlayerId(receiver),SourceInstance(source,sourcePlay));
    }
}
