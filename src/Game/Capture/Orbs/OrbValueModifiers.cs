using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Orbs;
using MegaCrit.Sts2.Core.Hooks;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class OrbCapture
{
    internal sealed class OrbValueSample(decimal raw)
    {
        public readonly decimal Raw = raw;
        public decimal Result;
        public readonly List<DamageModifier> Factors = new();
    }

    private static readonly Dictionary<OrbModel,List<DamageModifier>> DarkChargeModifiers =
        new(ReferenceEqualityComparer.Instance);
    [ThreadStatic] private static OrbValueSample? samplingOrbValue;

    [HarmonyPatch(typeof(Hook),nameof(Hook.ModifyOrbValue))]
    private static class OrbValueCalculation
    {
        private static void Prefix(OrbModel __1, decimal __2, out OrbValueSample? __state)
        {
            __state = samplingOrbValue;
            samplingOrbValue = RunningOrb.Value is {} action && ReferenceEquals(action.Orb,__1) &&
                ReferenceEquals(action.Ledger,Current) ? new OrbValueSample(__2) : null;
        }

        private static void Postfix(decimal __result)
        {
            if (samplingOrbValue is not {} value || RunningOrb.Value is not {} action) return;
            value.Result = __result;
            action.Value = value.Factors.Count > 0 && value.Raw + value.Factors.Sum(f => f.Additive) == __result
                ? value : null;
        }

        private static void Finalizer(OrbValueSample? __state) => samplingOrbValue = __state;

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var native = AccessTools.Method(typeof(AbstractModel),nameof(AbstractModel.ModifyOrbValue));
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(native))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(OrbValueCalculation),nameof(ObserveValue));
                }
                yield return instruction;
            }
        }

        private static decimal ObserveValue(AbstractModel model, OrbModel orb, decimal before)
        {
            decimal after = model.ModifyOrbValue(orb,before);
            if (after != before && samplingOrbValue is {} value)
                Observe(() =>
                {
                    var factor = DamageCapture.DescribeModifier(model);
                    factor.Additive = after - before;
                    value.Factors.Add(factor);
                });
            return after;
        }
    }

    internal static OrbValueSample? OrbValueFor(AbstractModel? source, decimal amount)
    {
        if (RunningOrb.Value is not {} action || !ReferenceEquals(action.Orb,source) ||
            !ReferenceEquals(action.Ledger,Current)) return null;
        if (action.Orb is DarkOrb && action.Kind == OrbHistory.Evoke &&
            amount == action.Orb.EvokeVal && DarkChargeModifiers.TryGetValue(action.Orb,out var charge))
        {
            var accumulated = new OrbValueSample(amount - charge.Sum(f => f.Additive)) { Result = amount };
            foreach (var group in charge.GroupBy(f => (f.PlayerId,f.Source,Sign:Math.Sign(f.Additive))))
                accumulated.Factors.Add(new DamageModifier { PlayerId = group.Key.PlayerId, Source = group.Key.Source,
                    Additive = group.Sum(f => f.Additive),
                    Owners = group.SelectMany(f => DefenseAttribution.Split(f,Math.Abs(f.Additive))).ToList() });
            return accumulated;
        }
        if (action.Value is not {} value) return null;
        // The native Glass evoke doubles its modified passive value.
        if (action.Orb is GlassOrb && action.Kind == OrbHistory.Evoke && amount == 2 * value.Result)
        {
            var doubled = new OrbValueSample(2 * value.Raw) { Result = amount };
            foreach (var factor in value.Factors)
                doubled.Factors.Add(new DamageModifier { PlayerId = factor.PlayerId, Source = factor.Source,
                    Owners = factor.Owners, Additive = 2 * factor.Additive });
            return doubled;
        }
        return value.Result == amount ? value : null;
    }

    private static void RememberDarkCharge(OrbAction action, decimal gained)
    {
        if (!ReferenceEquals(action.Ledger,Current) || action.Value is not {} value || value.Result != gained) return;
        if (!DarkChargeModifiers.TryGetValue(action.Orb,out var charge))
            DarkChargeModifiers[action.Orb] = charge = new();
        charge.AddRange(value.Factors);
    }
}
