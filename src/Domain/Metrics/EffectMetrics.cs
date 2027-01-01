using System;
using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Core;

internal static class EffectMetrics
{
    // Per-hit fractions and their aggregate may differ in the last decimal places.
    // A standalone small event has no matching total and must remain visible.
    internal const decimal RoundingTolerance=0.0000000000001m;
    internal static decimal Uncovered(decimal observed,decimal covered)
    {
        decimal difference=observed-covered;
        if(covered>0 && Math.Abs(difference)<RoundingTolerance)return 0;
        return difference;
    }

    internal static readonly string[] RuleMetrics=["goldGained","goldLost","maxHpGained","maxHpLost","potionSlotsGained","potionSlotsLost",
        "deckAdded","deckRemoved","rewardOffered","rewardClaimed","shopSaved","energySaved",
        "rewardReroll","rewardRerolled","cardFetched","cardDiscarded","drawReduced",
        "hpLossPreventedHits","hpLossLimitTurn","petIntercepted","petInterceptHits",
        "starsSaved","freeTravel","drawBlocked","extraHit","extraTargets","extraTargetDamage","extraX","combatCardAdded",
        "goldBonus","goldDenied","retainedEnergy","potionGained","potionRefused",
        "relicGained","relicRemoved","relicMelted","petAdded","energyLost",
        "hpSetUp","hpSetDown","blockRemoved","eventOption","eventOptionUsed",
        "rewardPool","rewardOdds","questVisit","roomTypeAdded","roomTypeRemoved",
        "extraRestUsed",
        "restHealBonus","powerStacksAdded","powerStacksReduced","hpLossBonus","playBlocked","shuffle","shuffleOrder","eventReplaced","treasureBlocked","potionGuaranteed","rewardOption","rewardOptionUsed",
        "energySurcharge","starsSurcharge","substituteStars","substitutedEnergy","shopSurcharge","playLimitTurn","starCostIncrease","starCostDecrease",
        "restock","restockBought","restOption","restUsed","rewardReplacement",
        "rewardCardReplaced","rewardCardAdded","petHeal","deathPrevented","extraTurn",
        "forge","arrowShot","arrowImpaled","arrowDislodged","melodyCho",
        "melodyWah","melodyKi","questComplete","mapRoomAdded","mapRoomChanged",
        "mapRoomRemoved","mapLinkAdded","mapLinkRemoved"];
    internal static readonly string[] StandardMetrics=["blockGained","blockAbsorbed","blockBonus","blockBonusAbsorbed",
        "damagePrevented","blockRetained","retainedAbsorbed","generated","cardCopied","exhaust","retrieve","returnToDraw","draw","stun","energy","stars","starsSpent","summon",
        "enemyBlock","enemyHeal","summonLost","selfHpLoss","selfDamage","selfDamageUnblocked","heal","cardGiven","legacyPrevented","receivedExhaust","selfExhaust","receivedTransform","cardRetained","receivedGenerated","receivedCard",
        "cardReplay","cardReplayDecrease","cardReplayed","cardAutoPlayed","cardCostIncrease","cardCostDecrease","cardUpgraded","cardEnchanted","cardAfflicted","cardRemoved","cardTransformed",
        "cardDamageIncrease","cardDamageDecrease","cardBlockIncrease","cardBlockDecrease","cardAimIncrease","enchantmentBlockGrowth",..RuleMetrics];

    // The same definitions govern selection, result badges and team projections.
    // A payment belongs to a payer and may precede the play. Never infer it from a gain.
    private static readonly string[] DirectResults=["damage","blockGained","blockAbsorbed","draw","energy","stars",
        "bonus","damagePrevented","summon","petHeal","heal","generated","retrieve","exhaust"];
    private static readonly string[] SupportKinds=["bonusDamage","block","prevented","equivalentBlock","heal","draw",
        "energy","stars","summon",OrbChannels.Kind,"buff","cardGiven","cardCreated","cardReplayed","cardAutoPlayed",
        TeamSupportEvent.ExtraHpLoss,"enemyBlock","enemyHeal","legacyPrevented",..RuleMetrics];

    internal static string ResultMetric(string metric)=>metric=="weakPrevented"?"damagePrevented":metric;
    // These are the recorded actions themselves. Giving a player a buff, a slot or
    // a forged weapon is distinct from the results that it produces later.
    internal static bool IsGrant(string metric)=>IsBuff(metric) || OrbChannels.IsMetric(metric) || metric is
        "orbSlotsGained" or "forge" or "petAdded" or "extraTurn" or "cardRetained" or "potionGained" or
        "relicGained" or "goldGained" or "maxHpGained" or "potionSlotsGained";
    internal static bool HasBeneficiary(string metric)=>IsGain(metric) || IsGrant(metric) || metric is
        "blockGained" or "blockAbsorbed" or "damagePrevented" or "draw" or "energy" or "stars" or "heal" or "summon" or "petHeal";
    internal static bool IsGain(string metric)=>metric.Length>ResourceGain.Length && metric.StartsWith(ResourceGain,StringComparison.Ordinal);
    internal static bool IsDirectResult(string metric)=>IsGain(metric) || DirectResults.Contains(metric);
    internal static IEnumerable<string> DirectKeys(IEnumerable<string> keys)=>WithGains(DirectResults,keys);
    internal static IEnumerable<string> TeamKeys(IEnumerable<string> keys)=>WithGains(SupportKinds,keys);
    private static IEnumerable<string> WithGains(string[] order,IEnumerable<string> keys)
    {
        var present=keys.ToHashSet(StringComparer.Ordinal);
        return order.Where(present.Contains).Concat(present.Where(IsGain).OrderBy(k=>k,StringComparer.Ordinal));
    }

    internal static bool IsEnemyBenefit(string metric)=>metric is "enemyBlock" or "enemyHeal";
    internal static bool IsBuff(string metric) => metric.StartsWith("buff:",StringComparison.Ordinal);
    internal static bool IsDebuff(string metric) => metric.StartsWith("debuff:", StringComparison.Ordinal);
    internal const string DoomStacks="debuff:POWER.DOOM_POWER";
    internal static bool IsAppliedStacks(string metric)=>IsBuff(metric) || IsDebuff(metric);
    internal static bool IsDoom(string source)=>source is "DOOM" or "POWER.DOOM" or "POWER.DOOM_POWER";
    internal static bool IsKeyword(string metric) => metric.StartsWith("keyword:",StringComparison.Ordinal) ||
        metric.StartsWith("removedKeyword:",StringComparison.Ordinal) || metric.StartsWith("turnKeyword:",StringComparison.Ordinal);
    internal const string ResourceGain="resourceGain:", ResourceSpend="resourceSpend:";
    internal static bool IsPayment(string metric)=>metric=="starsSpent" || metric.StartsWith(ResourceSpend,StringComparison.Ordinal);
    internal static bool IsResource(string metric)=>IsGain(metric) ||
        metric.StartsWith(ResourceSpend,StringComparison.Ordinal);
    internal static bool IsNamedMetric(string metric)=>IsBuff(metric) || IsDebuff(metric) || IsKeyword(metric) ||
        OrbChannels.IsMetric(metric) || IsResource(metric);
}
