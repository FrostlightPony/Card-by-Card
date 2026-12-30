using System;
using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Core;

public sealed class DamageModifier
{
    public string PlayerId { get; set; } = "";
    public string Source { get; set; } = "";
    public decimal Additive { get; set; }
    public decimal Multiplier { get; set; } = 1;
    // Equal group IDs combine increases in the same factor (e.g. 1 + .50 + .25).
    public string MultiplierGroup { get; set; } = "";
    public decimal? MultiplierDeltaScale { get; set; }
    internal decimal ApplyMultiplier(decimal current) => MultiplierDeltaScale is decimal scale
        ? 1 + (current - 1) * scale : current + Multiplier - 1;
    public IReadOnlyList<Contribution>? Owners { get; set; }
    public int? RequiresIndex { get; set; }
    public decimal? Ceiling { get; set; }
    internal CardValueHistory.Write[]? GrowthWrites { get; init; }
    internal bool FixedForDefense { get; set; }
}

public sealed partial class BattleLedger
{
    private void AttributeModifiers(HitReport hit, IReadOnlyList<DamageModifier> modifiers, decimal raw,
        decimal? cap, decimal? available, DamageModifier? growth,DamageModifier? upgrade)
    {
        // Bound the work done on the game's UI thread. Preserve observed damage even when
        // a mod supplies too many distinct modifiers for an exact counterfactual.
        int count = modifiers.Count;
        decimal ceiling = Math.Min(cap ?? decimal.MaxValue, available ?? decimal.MaxValue);
        decimal actual = hit.Blocked + hit.HpLoss;
        if (count > 12)
        {
            // Independent, integral additions have exact marginal values without enumeration
            // when no ceiling binds. This also handles long chains contributed by content mods.
            if (raw >= 0 && modifiers.All(m => m.RequiresIndex == null && m.Multiplier == 1 &&
                m.Additive >= 0 && decimal.Truncate(m.Additive) == m.Additive))
            {
                decimal total = raw + modifiers.Sum(m => m.Additive);
                if (total <= ceiling && Math.Floor(total) == actual && (!hit.Modified.HasValue || hit.Modified == total))
                {
                    foreach (var modifier in modifiers) CreditModifier(hit, modifier, modifier.Additive);
                    hit.AttributionStatus = "complete";
                    return;
                }
            }
            hit.AttributionStatus = "limit";
            return;
        }
        var groupEnds = new int[count];
        var seen = new HashSet<string>();
        for (int start = 0; start < count;)
        {
            int end = start + 1;
            string group = modifiers[start].MultiplierGroup;
            if (group.Length > 0)
            {
                if (!seen.Add(group)) return;
                while (end < count && modifiers[end].MultiplierGroup == group) end++;
            }
            groupEnds[start] = end;
            start = end;
        }
        for (int j = 0; j < count; j++)
            if (modifiers[j].RequiresIndex is int prerequisite && (prerequisite < 0 || prerequisite >= j)) return;

        // Growth and the upgrade are already included in raw. Give each a bit
        // before ordinary operations without shifting their prerequisite indices.
        bool split=count<12 && growth is {Additive:>0,Owners.Count:>0} && growth.Additive<=raw;
        int upgradeIndex=count+(split?1:0);
        bool upgraded=upgradeIndex<12 && upgrade is {Additive:>0} &&
            upgrade.Additive<=raw-(split?growth!.Additive:0);
        int factors=upgradeIndex+(upgraded?1:0);
        int combinations = 1 << factors;
        var values = new decimal[combinations];
        for (int mask = 0; mask < combinations; mask++)
        {
            int enabled = mask;
            for (int j = 0; j < count; j++)
            {
                if (modifiers[j].RequiresIndex is int prerequisite && (enabled & (1 << prerequisite)) == 0)
                    enabled &= ~(1 << j);
            }
            decimal value = split && (mask & (1<<count))==0 ? raw-growth!.Additive : raw;
            if(upgraded && (mask & (1<<upgradeIndex))==0)value-=upgrade!.Additive;
            for (int start = 0; start < count; start = groupEnds[start])
            {
                decimal factor = 1;
                for (int j = start; j < groupEnds[start]; j++)
                {
                    if ((enabled & (1 << j)) == 0) continue;
                    value += modifiers[j].Additive;
                    factor = modifiers[j].ApplyMultiplier(factor);
                }
                value *= factor;
            }
            decimal capped = Math.Max(0, Math.Min(value, cap ?? decimal.MaxValue));
            if (mask == combinations - 1 && hit.Modified.HasValue && hit.Modified != value && hit.Modified != capped)
                return;
            values[mask] = Math.Max(0, Math.Min(ceiling, Math.Floor(value)));
        }
        if (values[combinations - 1] != actual) return;
        hit.AttributionStatus = "complete";

        var shares = MarginalShares(values, factors);
        for (int j = 0; j < count; j++) CreditModifier(hit, modifiers[j], shares[j]);
        if(split)CreditModifier(hit,growth!,shares[count]);
        if(upgraded)
        {
            hit.UpgradeCredit=shares[upgradeIndex];
            CreditModifier(hit,upgrade!,shares[upgradeIndex]);
        }
    }

    // Average the observed effect of adding each modifier over every possible ordering.
    internal static decimal[] MarginalShares(decimal[] values, int count)
    {
        var sizes = new int[values.Length];
        for (int mask = 1; mask < sizes.Length; mask++) sizes[mask] = sizes[mask >> 1] + (mask & 1);
        var weights = new decimal[count];
        decimal binomial = 1;
        for (int k = 0; k < count; k++)
        {
            weights[k] = 1m / (count * binomial);
            binomial = binomial * (count - 1 - k) / (k + 1);
        }
        decimal allocated = 0;
        var shares = new decimal[count];
        for (int j = 0; j < count; j++)
        {
            decimal share = 0;
            int bit = 1 << j;
            for (int mask = 0; mask < values.Length; mask++)
                if ((mask & bit) == 0)
                    share += (values[mask | bit] - values[mask]) * weights[sizes[mask]];
            // Correct only decimal division residue so credits reconcile to the observed amount.
            if (j == count - 1) share = values[^1] - values[0] - allocated;
            allocated += share;
            shares[j] = share;
        }
        return shares;
    }

    private void CreditModifier(HitReport hit, DamageModifier modifier, decimal share)
    {
        var credited = modifier.Owners != null && modifier.Owners.Count > 0
                ? Allocate(modifier.Owners, Math.Abs(share))
                : new List<Contribution> { new() { PlayerId = modifier.PlayerId, Source = modifier.Source, Amount = Math.Abs(share) } };
        foreach (var part in credited)
        {
            if(modifier.Source.Length>0)part.EffectSource = modifier.Source;
            if (share < 0) part.Amount = -part.Amount;
            hit.Contributions.Add(part);
            if (part.PlayerId.Length == 0 || part.Amount <= 0) continue;
            Add(part.PlayerId, part.Source, hit.Trigger, "bonus", part.Amount, hit.TriggerPlayerId,part.PlayId,hit.TriggerPlayId,sourceInstanceId:part.SourceInstanceId,command:part.CommandAction);
            if (part.PlayerId == hit.PlayerId) continue;
            Add(part.PlayerId, part.Source, hit.Trigger, "assist", part.Amount, hit.TriggerPlayerId,part.PlayId,hit.TriggerPlayId,sourceInstanceId:part.SourceInstanceId,command:part.CommandAction);
            Add(hit.PlayerId, hit.Source, hit.Trigger, "receivedAssist", part.Amount, hit.TriggerPlayerId,hit.PlayId,hit.TriggerPlayId);
        }
    }

    private List<Contribution> Balance(string target, string effect)
    {
        var balance = Report.Balances.Find(b => b.Target == target && b.Effect == effect);
        if (balance == null)
        {
            balance = new EffectBalance { Target = target, Effect = effect };
            Report.Balances.Add(balance);
        }
        return balance.Parts;
    }

    private void AddPart(List<Contribution> parts, string playerId, string source, decimal amount,
        string trigger = "", string triggerPlayerId = "", string effectSource = "",string playId="", string triggerPlayId="",
        int orbActivationId=0,int? appliedRound=null,CommandVisit? command=null,string? sourceInstanceId=null)
    {
        command??=Execution(playerId);
        if (trigger.Length > 0 && triggerPlayerId.Length == 0) triggerPlayerId = playerId;
        var part = parts.Find(p => p.PlayerId == playerId && p.Source == source &&
            p.Trigger == trigger && p.TriggerPlayerId == triggerPlayerId && p.EffectSource == effectSource &&
            p.PlayId==playId && p.TriggerPlayId==triggerPlayId && p.OrbActivationId==orbActivationId && p.AppliedRound==appliedRound &&
            p.SourceInstanceId==sourceInstanceId && p.CommandAction?.ExecutionId==command?.ExecutionId);
        if (part == null)
        {
            part = new Contribution { PlayerId = playerId, Source = source, Trigger = trigger, TriggerPlayerId = triggerPlayerId,CommandAction=command,
                EffectSource = effectSource, PlayId=playId, TriggerPlayId=triggerPlayId, SourceInstanceId=sourceInstanceId,
                OrbActivationId=orbActivationId,AppliedRound=appliedRound };
            parts.Add(part);
        }
        part.Amount += amount;
    }

    internal static List<Contribution> Allocate(IReadOnlyList<Contribution> current, decimal total, bool showStacks=false)
    {
        var shares = new List<Contribution>(current.Count);
        decimal weight = current.Sum(p => p.Amount);
        if (weight <= 0 || total <= 0) return shares;
        // Sum in the same order as the next balance read. Repeatedly subtracting
        // rounded fractions can leave a spurious unowned stack on the next sync.
        decimal allocated = 0;
        for (int i = 0; i < current.Count; i++)
        {
            var part = current[i];
            decimal amount = i == current.Count - 1 ? total - allocated : total * part.Amount / weight;
            shares.Add(new Contribution { PlayerId = part.PlayerId, Source = part.Source, Amount = amount,
                StatusStacks=showStacks?part.Amount:null,AppliedRound=part.AppliedRound,CommandAction=part.CommandAction,
                SourceInstanceId=part.SourceInstanceId,
                Trigger = part.Trigger, TriggerPlayerId = part.TriggerPlayerId, EffectSource = part.EffectSource,
                PlayId=part.PlayId, TriggerPlayId=part.TriggerPlayId, OrbActivationId=part.OrbActivationId });
            allocated += amount;
        }
        return shares;
    }

    public void ChangeStatus(string target, string status, string playerId, string source, decimal delta,
        string trigger = "", string triggerPlayerId = "")
        => ChangeStatus(target,status,playerId,source,delta,trigger,triggerPlayerId,"","");

    public void ChangeStatus(string target, string status, string playerId, string source, decimal delta,
        string trigger, string triggerPlayerId, string playId, string triggerPlayId)
        =>ChangeStatus(target,status,playerId,source,delta,trigger,triggerPlayerId,playId,triggerPlayId,null);

    internal void ChangeStatus(string target,string status,string playerId,string source,decimal delta,
        string trigger,string triggerPlayerId,string playId,string triggerPlayId,string? sourceInstanceId)
    {
        var parts = Balance(target, status);
        if (delta > 0)
            AddPart(parts, playerId, source, delta, trigger, triggerPlayerId, playId:playId, triggerPlayId:triggerPlayId,
                appliedRound:EffectMetrics.IsDoom(status)?CurrentRound:null,sourceInstanceId:sourceInstanceId);
        else if (delta < 0)
            SyncStatus(target, status, Math.Max(0, parts.Sum(p => p.Amount) + delta));
    }

    public IReadOnlyList<Contribution> SourceParts(string target, string status)
        => Report.Balances.Find(b => b.Target == target && b.Effect == status)?.Parts ??
            (IReadOnlyList<Contribution>)Array.Empty<Contribution>();

    public void SyncStatus(string target, string status, decimal total)
    {
        var parts = Balance(target, status);
        var previous = parts.Sum(p => p.Amount);
        if (total == previous) return;
        if (EffectMetrics.Uncovered(total,previous)>0)
        {
            // Unobserved gain (e.g. attaching mid-fight) has no evidence of a player source.
            AddPart(parts, "", "", total - previous);
            return;
        }
        var scaled = Allocate(parts, total);
        parts.Clear();
        parts.AddRange(scaled);
    }

    public HitReport RecordStatusHit(string target, string status, decimal blocked, decimal hpLoss,
        string fallbackPlayer = "", string fallbackSource = "", string trigger = "", string triggerPlayerId = "",
        IReadOnlyList<Contribution>? paidStacks = null, bool triggeredByCurrentPlay = false,
        string triggerPlayId="",bool showStacks=true)
    {
        var parts = paidStacks ?? Balance(target, status);
        if (parts.Count == 0)
            return RecordHit(fallbackPlayer,target,fallbackSource.Length==0?status:fallbackSource,trigger,blocked,hpLoss,
                triggerPlayerId:triggerPlayerId,triggerPlayId:triggerPlayId);
        var hit = new HitReport { Round=CurrentRound, TargetId = target, Source = status, Trigger = trigger, TriggerPlayerId = triggerPlayerId,
            HpLoss = hpLoss, Blocked = blocked, ExactTriggerPlayId=triggerPlayId };
        Report.Hits.Add(hit);
        hit.DamageOwners = Allocate(parts, blocked + hpLoss,showStacks);
        if(showStacks)hit.TotalStatusStacks = parts.Sum(p => p.Amount);
        bool isDoom = status.Equals("DOOM", StringComparison.OrdinalIgnoreCase) ||
            status.EndsWith(".DOOM", StringComparison.OrdinalIgnoreCase) ||
            status.EndsWith(".DOOM_POWER", StringComparison.OrdinalIgnoreCase);
        foreach (var share in hit.DamageOwners)
        {
            if (triggeredByCurrentPlay)
            {
                share.Trigger = trigger;
                share.TriggerPlayerId = triggerPlayerId;
                share.TriggerPlayId = triggerPlayId;
            }
            BookDamage(hit,share,isDoom,triggeredByCurrentPlay);
        }
        return hit;
    }

    // Keep one settlement. Trigger credit never enters player damage, assists or the status balance.
    internal static void CreditExtraTriggers(HitReport hit,IReadOnlyList<Contribution> origins)
    {
        var shares=Allocate(origins,hit.Blocked+hit.HpLoss,showStacks:true);
        if(shares.Count>0)hit.TriggerShares=shares;
    }

    // Book exactly the same settled unit that the report will read back.
    private void BookDamage(HitReport hit,Contribution? share=null,bool doom=false,bool triggeredByPlay=false)
    {
        var origin=EffectOrigin.FromHit(hit,share);
        decimal amount=share?.Amount??hit.Blocked+hit.HpLoss;
        void Record(string metric)=>Add(origin.PlayerId,origin.Source,origin.Trigger,metric,amount,
                origin.TriggerPlayerId,origin.PlayId,origin.TriggerPlayId,sourceInstanceId:origin.SourceInstanceId,command:share?.CommandAction??hit.CommandAction);
        Record("damage");
        if(doom || triggeredByPlay || origin.HasSeparateTrigger())Record("triggeredDamage");
        if(doom)Record("effectiveDoom");
    }
}
