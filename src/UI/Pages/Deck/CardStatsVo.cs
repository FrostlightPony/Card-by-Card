using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;

namespace CombatStatistics.UI;

internal sealed record CardStatsVo(IReadOnlyList<(string Kind, decimal Amount)> Metrics, int? EligibleTurns)
{
    private static readonly string[] MetricPriority=[
        "cardUpgraded","selfDamage","selfDamageUnblocked","damage","summon","damagePrevented","blockGained",OrbChannels.Kind,"generated",GeneratedOutcomes.Metric("damage"),"retrieve","returnToDraw","stun","exhaust","heal","draw","energy","stars",
        "cardRetained","receivedTransform","receivedExhaust","selfExhaust","triggeredDamage","bonus","cardReplayed","cardAutoPlayed","blockAbsorbed"
    ];

    private static readonly HashSet<string> CommonStatusIds=new(StringComparer.OrdinalIgnoreCase)
    {
        "STRENGTH_POWER","DEXTERITY_POWER","FOCUS_POWER","ARTIFACT_POWER","INTANGIBLE_POWER",
        "REGEN_POWER","PLATED_ARMOR_POWER","THORNS_POWER","VULNERABLE_POWER","WEAK_POWER",
        "FRAIL_POWER","POISON_POWER","DOOM_POWER"
    };

    internal static bool IsPreviewMetric(string metric) =>
        (GeneratedOutcomes.OriginalMetric(metric)??metric) is not ("petAdded" or "summonLost") &&
        StatusPreviewPriority(metric)!=1;

    internal static int RelicSummaryOrder(string metric)=>metric switch
    {
        "playLimitTurn" or "energySaved" or "energySurcharge" or "starsSaved" or "starsSurcharge"=>0,
        "energy" or "summon"=>1,
        "playBlocked" or "relicFlashes"=>3,
        _=>2
    };

    internal static int? StatusPreviewPriority(string metric)
    {
        string original=GeneratedOutcomes.OriginalMetric(metric)??metric;
        if(!EffectMetrics.IsBuff(original) && !EffectMetrics.IsDebuff(original))return null;
        string status=original[(original.IndexOf(':')+1)..];
        if(status.StartsWith("POWER.",StringComparison.OrdinalIgnoreCase) ||
            status.StartsWith("POWER:",StringComparison.OrdinalIgnoreCase))status=status[6..];
        return CommonStatusIds.Contains(status)?0:1;
    }

    internal static bool IsSelfDamage(string metric)=>metric is "selfDamage" or "selfDamageUnblocked" or "selfHpLoss";

    internal static bool IsCost(string metric,decimal amount)
    {
        string kind=GeneratedOutcomes.OriginalMetric(metric)??metric;
        return amount<0 || IsSelfDamage(kind) || EffectMetrics.IsPayment(kind) || kind is "summonLost" or "cardCostIncrease" or "starCostIncrease" or "energySurcharge" or "starsSurcharge" or
            "cardReplayDecrease" or "drawReduced" or "cardDamageDecrease" or "cardBlockDecrease" or "receivedExhaust" or "selfExhaust";
    }

    internal static CardStatsVo From(DeckContributions card, int? eligibleTurns)
    {
        var totals=card.Totals.Where(p=>p.Value!=0 && IsPreviewMetric(p.Key)).ToDictionary(p=>p.Key,p=>p.Value);
        foreach(var key in totals.Keys.Where(k=>k is "damage" or "triggeredDamage" or OrbProjection.Damage ||
            GeneratedOutcomes.OriginalMetric(k)=="damage").ToList())totals.Remove(key);
        if(card.TotalDamage>0)totals["damage"]=card.TotalDamage;
        if(card.Provided>0)totals["bonus"]=card.Provided;
        else totals.Remove("bonus");
        if(totals.ContainsKey("selfDamage"))totals.TryAdd("selfDamageUnblocked",0);
        var orbs=totals.Keys.Where(OrbChannels.IsMetric).ToArray();
        var counts=orbs.OrderByDescending(k=>totals[k]).ThenBy(k=>k,StringComparer.Ordinal).ToArray();
        string[] outcomes=[OrbProjection.Damage,OrbProjection.Absorbed,OrbProjection.Energy,OrbProjection.Charge,OrbProjection.Gained];
        string[] triggers=[OrbProjection.Evoke,OrbProjection.Passive];
        // Prefer the result of the displayed orb type. A channeling card can also push a different orb out of a full queue.
        HashSet<string> matchingResults=counts.Length==0?[]:card.Effects.Where(e=>e.Orb is {Settlement:not null,Orb:{} orb} evidence &&
            orb.ModelId==OrbChannels.Subject(counts[0]) && ReferenceEquals(evidence.Cause,orb.Generator)).Select(e=>e.Metric).ToHashSet();
        var primary=counts.Length>0?counts.Take(1):triggers.Where(totals.ContainsKey).Take(1);
        var priority=primary.Concat(outcomes.Where(matchingResults.Contains)).Concat(outcomes).Concat(counts.Skip(1)).Concat(triggers)
            .Concat([OrbProjection.SlotsGained,OrbProjection.SlotsLost]);
        var candidates=priority.Select(m=>m==OrbProjection.Damage?"damage":m).Concat(MetricPriority)
            .Concat(totals.Keys.OrderBy(k=>k,StringComparer.Ordinal)).Distinct().Where(totals.ContainsKey);
        var ordered=card.PreviewOrder(candidates.OrderBy(k=>IsCost(k,totals[k]))).Select(k=>(k,totals[k])).ToArray();
        return new(ordered, eligibleTurns);
    }
}
