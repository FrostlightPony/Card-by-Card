using System;
using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Core;

public static class DefenseAttribution
{
    // Toggle only the benefits being measured. Enemy damage boosts and block penalties
    // remain in their observed position and apply to every counterfactual.
    public static List<Contribution>? Shares(decimal raw, decimal modified, decimal observed, decimal available,
        IReadOnlyList<DamageModifier> factors, bool mitigation,Action<DamageModifier,decimal>? settled=null) =>
        Replay(raw,modified,observed,factors,mitigation,m=>!m.FixedForDefense && (mitigation
            ? m.Additive<0 || m.Multiplier<1 || m.Ceiling.HasValue
            : m.Additive>0 || m.Multiplier>1),value=>Math.Min(available,value),settled);

    internal static List<Contribution>? ExtraHpLoss(decimal raw,decimal modified,decimal observed,decimal hp,decimal blocked,
        IReadOnlyList<DamageModifier> factors,IReadOnlyList<DamageModifier> harmful) =>
        Replay(raw,modified,observed,factors,false,m=>harmful.Contains(m),
            value=>Math.Min(hp,Math.Max(0,value-blocked)));

    private static List<Contribution>? Replay(decimal raw,decimal modified,decimal observed,IReadOnlyList<DamageModifier> factors,
        bool mitigation,Func<DamageModifier,bool> changes,Func<decimal,decimal> outcome,Action<DamageModifier,decimal>? settled=null)
    {
        var varying = new List<int>();
        var bits = new int[factors.Count];
        for (int i = 0; i < factors.Count; i++)
        {
            if (!changes(factors[i])) continue;
            if (varying.Count >= 12) return null;
            bits[i] = 1 << varying.Count;
            varying.Add(i);
        }
        int n = varying.Count, sets = 1 << n;
        var values = new decimal[sets];
        var enabled = new bool[factors.Count];
        for (int mask = 0; mask < sets; mask++)
        {
            decimal value = raw, cap = decimal.MaxValue;
            for (int i = 0; i < factors.Count;)
            {
                int end = i + 1;
                while (end < factors.Count && factors[i].MultiplierGroup.Length > 0 &&
                    factors[i].MultiplierGroup == factors[end].MultiplierGroup) end++;
                decimal multiplier = 1;
                for (int j = i; j < end; j++)
                {
                    var f = factors[j];
                    enabled[j] = (bits[j] == 0 || (bits[j] & mask) != 0) &&
                        (f.RequiresIndex is not int p || (p >= 0 && p < j && enabled[p]));
                    if (!enabled[j]) continue;
                    value += f.Additive;
                    multiplier = f.ApplyMultiplier(multiplier);
                    if (f.Ceiling is decimal limit) cap = Math.Min(cap, limit);
                }
                value *= multiplier;
                i = end;
            }
            decimal capped = Math.Max(0, Math.Min(cap, value));
            if (mask == sets - 1 && modified != value && modified != capped) return null;
            values[mask] = outcome(Math.Floor(capped));
        }
        if (values[^1] != observed) return null;
        var result = new List<Contribution>();
        var shares = BattleLedger.MarginalShares(values, n);
        for (int k = 0; k < n; k++)
        {
            decimal share = mitigation ? -shares[k] : shares[k];
            if (share < -0.0000000000001m) return null;
            var factor=factors[varying[k]];
            settled?.Invoke(factor,share);
            if (share > 0) result.AddRange(Split(factor, share));
        }
        return result;
    }

    public static List<Contribution> Split(DamageModifier effect, decimal amount)
    {
        var shares = new List<Contribution>();
        if (amount <= 0) return shares;
        var owners = effect.Owners;
        decimal weight = owners?.Sum(p => p.Amount) ?? 0;
        if (owners == null || weight <= 0)
        {
            shares.Add(new() { PlayerId = effect.PlayerId, Source = effect.Source, EffectSource = effect.Source, Amount = amount });
            return shares;
        }
        shares = BattleLedger.Allocate(owners, amount);
        if(effect.Source.Length>0)foreach (var share in shares) share.EffectSource = effect.Source;
        return shares;
    }
}
