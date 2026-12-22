using System;
using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Core;

/// <summary>Only the extra cards or energy actually received can be credited to modifiers.</summary>
internal sealed class TurnAllowance
{
    private readonly List<Contribution> providers = [];
    private readonly List<Contribution> reductions = [];
    internal int Baseline { get; set; }
    internal int Modified { get; set; }

    internal void Add(DamageModifier provider, decimal increase)
    {
        if (increase > 0) providers.AddRange(DefenseAttribution.Split(provider, increase));
        if (increase < 0) reductions.AddRange(DefenseAttribution.Split(provider, -increase));
    }

    internal IReadOnlyList<Contribution> ReducedDraw(int requested,int received,int available)
    {
        // Do not credit a shortfall caused by hand capacity, an empty deck, or a refused draw.
        int missing=Math.Min(Baseline,available)-requested;
        if(missing<=0 || received!=requested || reductions.Count==0)return [];
        return BattleLedger.Allocate(reductions,Math.Min(missing,reductions.Sum(p=>p.Amount)));
    }

    internal IReadOnlyList<Contribution> Settle(int received)
    {
        int bonus = Math.Max(0, Math.Min(received, Modified) - Baseline);
        if (bonus == 0 || providers.Count == 0) return [];
        return BattleLedger.Allocate(providers, Math.Min(bonus, providers.Sum(part => part.Amount)));
    }
}
