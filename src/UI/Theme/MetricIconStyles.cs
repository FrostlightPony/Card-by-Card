using System;
using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.UI;

internal static class MetricIconStyles
{
    internal sealed record Group(string Key,string[] Icons);
    internal static readonly string[] Styles=["line","flat","color"];

    // Use canonical artwork IDs after resolving aliases. The first four are the row preview.
    internal static readonly Group[] Groups=[
        new("damage",["damage","bonus","assist","receivedAssist","averageDamage","cardDamage","cardDamageDecrease",
            "cardDamageIncrease","damageShare","effectiveDoom","extraHit","hitCount","hpLossBonus",
            "indirectDamage","personalContribution","triggeredDamage","upgradeGain"]),
        new("block",["totalBlock","blockGained","blockAbsorbed","damagePrevented","blockBonus","blockBonusAbsorbed",
            "blockRemoved","blockRetained","cardBlockDecrease","cardBlockIncrease","enchantmentBlockGrowth",
            "retainedAbsorbed"]),
        new("cards",["draw","generated","plays","exhaust","cardAimIncrease","cardAutoPlayed","cardEnchanted",
            "cardGiven","cardReplay","cardReplayDecrease","cardReplayed","cardRetained","cardTransformed",
            "cardUpgraded","cards","changes","combatCardAdded","deck","deckAdded","deckRemoved",
            "drawBlocked","hand","keyword","playBlocked","receivedCard","removedKeyword","retrieve",
            "returnToDraw","shuffle","shuffleOrder","turnKeyword","typeAttack","typeOther","typePower",
            "typeSkill","unknownCopy","used"]),
        new("energy",["energy","stars","cardCostDecrease","energySurcharge","cardCostIncrease","energyLost",
            "energySaved","energyUnit","extraX","retainedEnergy","starCostDecrease","starCostIncrease",
            "starsSaved","starsSurcharge","starsUnit","substituteStars","substitutedEnergy",
            "resourceUnit","resourceGain","resourceSpend"]),
        new("health",["heal","maxHpGained","summon","petHeal","deathPrevented","hpSetDown","hpSetUp","hudStatus",
            "loss","maxHpLost","petAdded","restHealBonus","revives","summonLost"]),
        new("effects",["stun","extraTurn","orbDamage","orbPassive","appliedStacks","arrowDislodged","arrowImpaled",
            "arrowShot","forge","melodyCho","melodyKi","melodyWah","orbBlockAbsorbed","orbBlockGained",
            "orbChanneled","orbCharge","orbEnergy","orbEvoke","orbSlotsGained","orbSlotsLost",
            "playLimitTurn","powerStacksAdded","powerStacksReduced"]),
        new("items",["relicFlashes","relicGained","potionGained","potionSlotsGained","potion","potionGuaranteed",
            "potionGainMark","potionUseMark","potionRefused","potionSlotsLost","relicMelted","relicRemoved"]),
        new("rewards",["goldGained","shopSaved","rewardClaimed","rewardCardAdded","goldBonus","goldDenied","goldLost",
            "restock","restockBought","rewardCardReplaced","rewardOdds","rewardOffered","rewardOption",
            "rewardOptionUsed","rewardPool","rewardReplacement","shopSurcharge","treasureBlocked"]),
        new("route",["rooms","mapRoomAdded","mapLinkAdded","restUsed","eventOption","eventOptionUsed","eventReplaced",
            "extraRestUsed","freeTravel","mapLinkRemoved","mapRoomChanged","mapRoomRemoved","questComplete",
            "questVisit","restOption","roomTypeAdded","roomTypeRemoved"]),
        new("encounters",["weakMonster","strongMonster","eliteMonster","bossMonster"]),
        new("stats",["accolades","teammates","targets","growth","effects","kills","rounds","statistics","unknownSource","command"])
    ];

    private static readonly Dictionary<string,string> GroupOf=Groups
        .SelectMany(g=>g.Icons.Select(id=>(id,g.Key))).ToDictionary(x=>x.id,x=>x.Key);

    internal static string StyleFor(ReportThemePreferences theme,string id)=>
        GroupOf.TryGetValue(id,out var key)?theme.IconOverrides.GetValueOrDefault(key,theme.IconStyle):theme.IconStyle;

    internal static void Normalize(ReportThemePreferences theme)
    {
        if(!Styles.Contains(theme.IconStyle))theme.IconStyle="line";
        theme.IconOverrides??=new();
        foreach(var (key,style) in theme.IconOverrides.ToArray())
            if(style==theme.IconStyle || !Styles.Contains(style) || !Groups.Any(g=>g.Key==key))
                theme.IconOverrides.Remove(key);
        if(theme.IconOverrides.Count==Groups.Length && theme.IconOverrides.Values.Distinct().Count()==1)
        {
            theme.IconStyle=theme.IconOverrides.Values.First();
            theme.IconOverrides.Clear();
        }
    }

    internal static void Select(ReportThemePreferences theme,string style,string? group=null)
    {
        if(group==null)
        {
            theme.IconStyle=style;
            theme.IconOverrides.Clear();
        }
        else theme.IconOverrides[group]=style;
        Normalize(theme);
    }
}
