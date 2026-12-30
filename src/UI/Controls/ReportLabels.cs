using CombatStatistics.Application.Reports;
using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using MegaCrit.Sts2.Core.Localization;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

internal static class ReportLabels
{
    internal static string Display(List<BattleReport> battles, string playerId, string source)
    {
        if(SourceIdentity.ModId(source) is {} mod)return mod;
        if(source==CommandSource.Id)return ModText.Get("origin.console");
        string? recordedName=null;
        foreach (var battle in battles)
        {
            var definition = battle.Sources.Find(s => s.PlayerId == playerId && s.Id == source);
            var face = battle.Plays.Find(p=>p.PlayerId==playerId && p.CardId==source &&
                p.Card?.ExternalModel==true && p.Card.NameLanguage==LocManager.Instance?.Language)?.Card;
            if (!string.IsNullOrWhiteSpace(face?.Name)) return face.Name;
            if (!string.IsNullOrWhiteSpace(definition?.Name))
            {
                recordedName=definition.ExternalModel && definition.NameLanguage==LocManager.Instance?.Language ? definition.Name :
                    ModelLabel(definition.Kind.ToUpperInvariant(), definition.Id, definition.Name);
                break;
            }
        }
        string name=EffectName(source,recordedName);
        if(!IsCapabilitySource(source))return name;

        string entry=source[(source.IndexOfAny(['.', ':'])+1)..];
        bool IsRawName(string value)=>string.Equals(value,source,StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value,entry,StringComparison.OrdinalIgnoreCase);
        if(!IsRawName(name))return name;
        string localized=Name(source);
        return IsRawName(localized)?ModText.Get("common.modEffect"):localized;
    }

    internal static bool IsCapabilitySource(string source) =>
        source.StartsWith("MODEL_CAPABILITY.",StringComparison.OrdinalIgnoreCase) ||
        source.StartsWith("MODEL_CAPABILITY:",StringComparison.OrdinalIgnoreCase);

    // A modifier or support entry can identify a monster model without identifying
    // which creature applied it. The target's HP belongs only to the recorded target.
    internal static string EffectName(string id,string? label=null)
    {
        if(SourceIdentity.ModId(id) is {} mod)return mod;
        if(id==CommandSource.Id)return ModText.Get("origin.console");
        if(id.Equals("ORB.PLASMA",StringComparison.OrdinalIgnoreCase) ||
            id.Equals("ORB:PLASMA",StringComparison.OrdinalIgnoreCase))
            return GameLabels.OrbName(Name("ORB.PLASMA_ORB"));
        if(id.Equals("POWER.ENFEEBLING_TOUCH_POWER",StringComparison.OrdinalIgnoreCase) ||
            id.Equals("ENFEEBLING_TOUCH_POWER",StringComparison.OrdinalIgnoreCase))
            return Name("CARD.ENFEEBLING_TOUCH");
        string name=label??Name(id);
        if(id.StartsWith("ORB.",StringComparison.OrdinalIgnoreCase) || id.StartsWith("ORB:",StringComparison.OrdinalIgnoreCase))
            return GameLabels.OrbName(name);
        return id.StartsWith("MONSTER.",StringComparison.OrdinalIgnoreCase) || id.StartsWith("MONSTER:",StringComparison.OrdinalIgnoreCase)
            ? EnemyVitalsText.Missing(name) : name;
    }

    internal static string MetricName(string key) => key switch
    {
        "damage" => ModText.Get("metric.damage"), "assist" => ModText.Get("metric.assist"),
        "receivedAssist" => ModText.Get("metric.receivedAssist"), "plays" => ModText.Get("metric.plays"),
        "triggeredDamage" => ModText.Get("metric.triggeredDamage"),
        "effectiveDoom" => ModText.Get("metric.effectiveDoom",GameLabels.Doom), "bonus" => ModText.Get("metric.bonus"),
        "relicFlashes" => ModText.Get("metric.relicFlashes"),
        "stun" => GameLabels.NativeTerm("static_hover_tips","STUN.title"),
        "cardCopied" => ModText.Get("metric.cardCopied"),
        "generated" => GameLabels.CardsGenerated, "draw" => ModText.Get("metric.draw"),
        "retrieve" => ModText.Get("metric.retrieve"),
        "returnToDraw" => ModText.Get("metric.returnToDraw"),
        _ when GeneratedOutcomes.OriginalMetric(key) is {} original =>
            ContributionPage.CardOutcomeLabel(key,original,original=="damage"?GameLabels.Damage:MetricName(original)),
        "exhaust" => GameLabels.CardsExhausted, "exhausted" => ModText.Get("metric.exhausted"),
        "energy" => ModText.Get("metric.resourceGained", GameLabels.Energy),
        "stars" => ModText.Get("metric.resourceGained", GameLabels.Stars),
        "starsSpent" => ModText.Get("metric.resourceSpent",GameLabels.Stars),
        _ when EffectMetrics.IsResource(key)=>ResourceMetricName(key,[]),
        _ when OrbChannels.IsMetric(key) => GameLabels.OrbsChanneledOfType(EffectName(OrbChannels.Subject(key))),
        OrbProjection.Evoke=>ModText.Get("metric.evocations",GameLabels.Evoke),
        OrbProjection.Passive=>ModText.Get("metric.passiveActivations"),
        OrbProjection.Damage=>ModText.Get("metric.orbDamage",GameLabels.OrbNoun),
        OrbProjection.Gained=>ModText.Get("metric.blockFromOrbs",GameLabels.OrbNoun,GameLabels.Block),
        OrbProjection.Absorbed=>ModText.Get("metric.damageBlockedByOrbBlock",GameLabels.OrbNoun,GameLabels.Block),
        OrbProjection.Energy=>ModText.Get("metric.energyFromOrbs",GameLabels.OrbNoun,GameLabels.Energy),
        OrbProjection.Charge=>ModText.Get("metric.darkOrbChargeGained",GameLabels.DarkOrb),
        OrbProjection.SlotsGained=>ModText.Get("metric.orbSlotsGained",GameLabels.OrbSlot),
        OrbProjection.SlotsLost=>ModText.Get("metric.orbSlotsLost",GameLabels.OrbSlot),
        "summon" => ModText.Get("metric.summon", GameLabels.Summon),
        "summonLost" => ModText.Get("metric.summonLost", GameLabels.Summon,GameLabels.Osty),
        "forge" => ModText.Get("metric.forge",GameLabels.Forge),
        "arrowShot" or "arrowImpaled" or "arrowDislodged" => ModText.Get("metric."+key,GameLabels.Arrow),
        "starsSaved" or "energySaved" => ModText.Get("metric.resourceSaved",key=="starsSaved"?GameLabels.Stars:GameLabels.Energy),
        "starsSurcharge" or "energySurcharge" => ModText.Get("metric.resourceSurcharge",key=="starsSurcharge"?GameLabels.Stars:GameLabels.Energy),
        "starCostIncrease" or "starCostDecrease" => ModText.Get("metric."+key,GameLabels.Stars),
        "substituteStars" or "substitutedEnergy" => ModText.Get("metric."+key,GameLabels.Stars,GameLabels.Energy),
        "selfDamage" => ModText.Get("metric.selfDamage"),
        "selfDamageUnblocked" => ModText.Get("metric.selfDamageUnblocked"),
        "selfHpLoss" => ModText.Get("metric.selfHpLoss"),
        "heal" => ModText.Get("metric.healing"),
        "cardGiven" or "legacyPrevented" => TeamPage.SupportName(key),
        _ when EffectMetrics.IsDebuff(key) => BuffStacksLabel(EffectName(key["debuff:".Length..])),
        _ when EffectMetrics.IsBuff(key) => BuffStacksLabel(EffectName(key["buff:".Length..])),
        BlockContribution.Total => ModText.Get("metric.totalBlock"),
        "blockGained" => GameLabels.BlockGained,
        "blockAbsorbed" => GameLabels.BlockAbsorbed,
        "weakPrevented" or "damagePrevented" => ModText.Get("metric.damagePrevented"),
        "blockBonus" => ModText.Get("metric.blockBonus"), "blockBonusAbsorbed" => ModText.Get("metric.blockBonusAbsorbed"),
        "receivedExhaust" => ModText.Get("metric.receivedExhaust"),
        "selfExhaust" => ModText.Get("metric.selfExhaust", GameLabels.Exhaust),
        "receivedTransform" => ModText.Get("metric.receivedTransform"),
        "cardRetained" => GameLabels.TryNativeTerm("powers","RETAIN_HAND_POWER.title")??ModText.Get("metric.cardRetained"),
        _ when EffectMetrics.IsKeyword(key) => CardDetails.ChangedKeywordName(key),
        "cardReplay" => ModText.Get("metric.cardReplay"),
        "cardReplayed" => ModText.Get("metric.cardReplayed"),
        "cardAutoPlayed" => ModText.Get("metric.cardAutoPlayed"),
        "cardReplayDecrease" => ModText.Get("metric.cardReplayDecrease"),
        "cardCostIncrease" => ModText.Get("metric.cardCostIncrease"),
        "cardCostDecrease" => ModText.Get("metric.cardCostDecrease"),
        "cardUpgraded" => ModText.Get("metric.cardUpgraded"),
        "cardEnchanted" => ModText.Get("metric.cardEnchanted"),
        "cardAfflicted" or "cardRemoved"=>ModText.Get("metric."+key),
        "cardTransformed" => ModText.Get("metric.cardTransformed"),
        "cardDamageIncrease" => ModText.Get("metric.cardDamageIncrease"),
        "cardDamageDecrease" => ModText.Get("metric.cardDamageDecrease"),
        "cardBlockIncrease" => ModText.Get("metric.cardBlockIncrease"),
        "cardBlockDecrease" => ModText.Get("metric.cardBlockDecrease"),
        "cardAimIncrease" => ModText.Get("metric.cardAimIncrease",GameLabels.Name("POWER.AIM_POWER")),
        "enchantmentBlockGrowth" => ModText.Get("metric.enchantmentBlockGrowth"),
        "receivedGenerated" => ModText.Get("metric.receivedGenerated"),
        "receivedCard" => ModText.Get("metric.receivedCard"),
        "blockRetained" => ModText.Get("metric.blockRetained"), "retainedAbsorbed" => ModText.Get("metric.retainedAbsorbed"),
        _ when EffectMetrics.IsEnemyBenefit(key) || EffectMetrics.RuleMetrics.Contains(key) => ModText.Get("metric."+key),
        _ => key
    };

}
