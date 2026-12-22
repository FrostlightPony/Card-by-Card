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
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class TurnResourceCapture
{
    internal sealed record TurnSample(BattleLedger Battle, Player Player)
    {
        internal AbstractModel? RetainSource;
        internal TurnAllowance Allowance { get; } = new();
    }

    internal static void EnergyPreserved(AbstractModel __instance,Player __0,bool __result)
    {
        if(!__result && OpeningTurn.Value is {} turn && ReferenceEquals(__0,turn.Player))turn.RetainSource=__instance;
    }

    // SetupPlayerTurn can await choices from several players concurrently. Modifier loops themselves are synchronous.
    internal static readonly AsyncLocal<TurnSample?> OpeningTurn = new();
    internal static readonly AsyncLocal<TurnSample?> DrawingOpeningHand = new();
    [ThreadStatic] private static TurnSample? measuringAllowance;

    [HarmonyPatch(typeof(CombatManager), "SetupPlayerTurn")]
    private static class PlayerTurnScope
    {
        private static void Prefix(Player __1, out TurnSample? __state)
        {
            __state = OpeningTurn.Value;
            OpeningTurn.Value = Current != null && state != null && ReferenceEquals(state, __1.Creature.CombatState)
                ? new(Current, __1) : null;
        }

        private static void Finalizer(TurnSample? __state) => OpeningTurn.Value = __state;
    }

    [HarmonyPatch]
    private static class OpeningResources
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(CombatManager), "SetupPlayerTurn")
            .GetCustomAttribute<AsyncStateMachineAttribute>()!.StateMachineType.GetMethod("MoveNext",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

        // Instrument only the game's turn-start sequence. Drawing from a card or previewing a modifier
        // elsewhere cannot consume this turn's allowance.
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var instruction in instructions)
            {
                if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt) &&
                    instruction.operand is MethodInfo method)
                {
                    string? wrapper = null;
                    if (method.DeclaringType == typeof(Hook) && method.Name == nameof(Hook.ModifyHandDraw))
                        wrapper = nameof(Calculate);
                    else if (method.DeclaringType == typeof(Math) && method.Name == nameof(Math.Max) && method.ReturnType == typeof(decimal))
                        wrapper = nameof(InnateFloor);
                    else if (method.DeclaringType == typeof(CardPileCmd) && method.Name == nameof(CardPileCmd.Draw)
                        && method.GetParameters().Length == 4)
                        wrapper = nameof(Draw);
                    else if (method.DeclaringType == typeof(PlayerCombatState) && method.Name is
                        nameof(PlayerCombatState.ResetEnergy) or nameof(PlayerCombatState.AddMaxEnergyToCurrent))
                        wrapper = method.Name;
                    if (wrapper != null)
                    {
                        instruction.opcode = OpCodes.Call;
                        instruction.operand = AccessTools.Method(typeof(OpeningResources), wrapper);
                    }
                }
                yield return instruction;
            }
        }

        private static decimal Calculate(ICombatState combat, Player player, decimal initial, out IEnumerable<AbstractModel> modifiers)
        {
            var previous = measuringAllowance;
            var sample = OpeningTurn.Value;
            measuringAllowance = sample;
            try
            {
                decimal result = Hook.ModifyHandDraw(combat, player, initial, out modifiers);
                if (sample != null)
                {
                    sample.Allowance.Baseline = (int)initial;
                    sample.Allowance.Modified = (int)result;
                }
                return result;
            }
            finally { measuringAllowance = previous; }
        }

        private static decimal InnateFloor(decimal draw, decimal innate)
        {
            if (OpeningTurn.Value is {} sample)
                sample.Allowance.Baseline = Math.Max(sample.Allowance.Baseline, (int)innate);
            return Math.Max(draw, innate);
        }

        private static async Task<IEnumerable<CardModel>> Draw(PlayerChoiceContext context, decimal count, Player player, bool natural)
        {
            var previous = DrawingOpeningHand.Value;
            var sample = OpeningTurn.Value;
            DrawingOpeningHand.Value = sample;
            try
            {
                int available=0;
                if(natural && sample!=null && player.PlayerCombatState is {} piles)
                    available=Math.Min(CardPile.MaxCardsInHand-piles.Hand.Cards.Count,
                        piles.DrawPile.Cards.Count+piles.DiscardPile.Cards.Count);
                var cards = await CardPileCmd.Draw(context, count, player, natural);
                if (natural && sample != null && ReferenceEquals(player, sample.Player))
                    Observe(() =>
                    {
                        int received=cards.Count();
                        CreditTurnAllowance(sample, CardEffect.Draw, received);
                        CreditTurnShares(sample,new("drawReduced"),sample.Allowance.ReducedDraw((int)count,received,available));
                    });
                return cards;
            }
            finally { DrawingOpeningHand.Value = previous; }
        }

        private static void ResetEnergy(PlayerCombatState combat) => Refill(combat, additive: false);
        private static void AddMaxEnergyToCurrent(PlayerCombatState combat) => Refill(combat, additive: true);

        private static void Refill(PlayerCombatState combat, bool additive)
        {
            var previous = measuringAllowance;
            var turn = OpeningTurn.Value;
            var sample = turn == null ? null : new TurnSample(turn.Battle, turn.Player);
            int before = combat.Energy;
            measuringAllowance = sample;
            try
            {
                if (additive) combat.AddMaxEnergyToCurrent();
                else combat.ResetEnergy();
            }
            finally { measuringAllowance = previous; }
            if (sample == null) return;
            if(additive && turn?.RetainSource is {} source && before>0)
                Observe(()=>RuleContributionCapture.RuleAmount(source,"retainedEnergy",Math.Min(before,combat.Energy),null,turn.Player));
            if (!additive) sample.Allowance.Baseline = Math.Max(sample.Allowance.Baseline, before);
            int received = additive ? combat.Energy - before : combat.Energy;
            Observe(() => CreditTurnAllowance(sample, CardEffect.Energy, received));
        }
    }

    [HarmonyPatch]
    private static class AllowanceModifiers
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Hook), nameof(Hook.ModifyHandDraw));
            yield return AccessTools.Method(typeof(Hook), nameof(Hook.ModifyMaxEnergy));
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Callvirt && instruction.operand is MethodInfo method &&
                    method.DeclaringType == typeof(AbstractModel) && method.Name is
                        nameof(AbstractModel.ModifyHandDraw) or nameof(AbstractModel.ModifyHandDrawLate) or nameof(AbstractModel.ModifyMaxEnergy))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(AllowanceModifiers), method.Name);
                }
                yield return instruction;
            }
        }

        private delegate decimal Modifier(AbstractModel model, Player player, decimal amount);
        private static decimal ModifyHandDraw(AbstractModel model, Player player, decimal value)
            => Measure(model, player, value, static (m,p,v) => m.ModifyHandDraw(p,v));
        private static decimal ModifyHandDrawLate(AbstractModel model, Player player, decimal value)
            => Measure(model, player, value, static (m,p,v) => m.ModifyHandDrawLate(p,v));
        private static decimal ModifyMaxEnergy(AbstractModel model, Player player, decimal value)
            => Measure(model, player, value, static (m,p,v) => m.ModifyMaxEnergy(p,v));

        private static decimal Measure(AbstractModel model, Player player, decimal value, Modifier apply)
        {
            var sample = measuringAllowance;
            if (sample == null || !ReferenceEquals(sample.Player, player)) return apply(model, player, value);
            // A modifier can itself query another stat. Only its outer result belongs to this settlement.
            measuringAllowance = null;
            try
            {
                decimal result = apply(model, player, value);
                decimal increase = (int)result - (int)value;
                if (increase != 0) Observe(() => sample.Allowance.Add(DamageCapture.DescribeModifier(model), increase));
                return result;
            }
            finally { measuringAllowance = sample; }
        }

        [HarmonyPostfix]
        private static void Finish(ICombatState __0, Player __1, decimal __2, decimal __result, MethodBase __originalMethod)
        {
            if (__originalMethod.Name == nameof(Hook.ModifyMaxEnergy) && measuringAllowance is {} sample &&
                ReferenceEquals(sample.Player, __1) && ReferenceEquals(__0, state))
            {
                sample.Allowance.Baseline = (int)__2;
                sample.Allowance.Modified = (int)__result;
            }
        }
    }

    private static void CreditTurnAllowance(TurnSample sample, CardEffect effect, int received)
        =>CreditTurnShares(sample,effect,sample.Allowance.Settle(received));

    private static void CreditTurnShares(TurnSample sample,CardEffect effect,IReadOnlyList<Contribution> shares)
    {
        if (!ReferenceEquals(sample.Battle, Current) || !ReferenceEquals(sample.Player.Creature.CombatState, state)) return;
        foreach (var share in shares)
        {
            if (share.PlayerId.Length == 0 || share.Source.Length == 0) continue;
            RecordBenefit(EffectOrigin.From(share),effect with {Timing=EffectTiming.TurnStart},share.Amount,
                PlayerId(sample.Player),share.EffectSource);
        }
        if (shares.Count > 0) ModRuntime.Touch();
    }
}
