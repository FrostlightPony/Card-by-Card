using System;
using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Core;

internal static class EffectSourceTracker
{
    internal static (string Player,string Source,string Play)? SingleProvider(IReadOnlyList<Contribution>? parts)
    {
        if(parts is not {Count:>0})return null;
        var first=parts[0];
        if(first.PlayerId.Length==0 || !SourceIdentity.Known(first.Source) ||
            parts.Any(p=>p.PlayerId!=first.PlayerId || p.Source!=first.Source))return null;
        return (first.PlayerId,first.Source,parts.All(p=>p.PlayId==first.PlayId)?first.PlayId:"");
    }

    // The game may remove a one-shot power before its deferred command settles.
    internal static List<Contribution>? Snapshot(BattleLedger ledger, string target, string status, decimal stacks)
    {
        var parts = ledger.SourceParts(target, status);
        if (parts.Count == 0) return null;
        var known = parts.Sum(part => part.Amount);
        decimal missing=EffectMetrics.Uncovered(stacks,known);
        var snapshot = BattleLedger.Allocate(parts,missing==0 && stacks>0?stacks:known);
        if (missing>0) snapshot.Add(new Contribution { Amount=missing });
        return snapshot;
    }
}
