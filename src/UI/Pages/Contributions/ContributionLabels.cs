using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

internal sealed partial class ContributionPage
{
    // Keep the underlying metric key for sorting, icons and click-through.
    private static string SummaryValue(string kind,string value,bool rate=false)
    {
        if(GeneratedOutcomes.OriginalMetric(kind)=="damage")
        {
            string origin=GeneratedOutcomes.IsCreatedOutcome(kind)?"badge.byCreation":
                GeneratedOutcomes.IsTransformedOutcome(kind)?"badge.byTransform":
                GeneratedOutcomes.IsReplayOutcome(kind)?"badge.byReplay":"badge.byAuto";
            return ModText.Get(origin,value);
        }
        return kind switch
        {
            "cardUpgraded" when !rate=>ModText.Get("upgrade.grouped",value),
            "cardDamageIncrease" or "cardDamageDecrease"=>ModText.Get("upgrade.otherDamage",Signed(kind,value)),
            "cardBlockIncrease" or "cardBlockDecrease"=>ModText.Get("upgrade.otherBlock",Signed(kind,value)),
            "petAdded" when !rate=>ModText.Get("badge.summoned",value),
            "maxHpGained" or "maxHpLost"=>ModText.Get("badge.healthLimit",Signed(kind,value)),
            _=>value
        };
    }

    private static string Signed(string kind,string value)
    {
        if(value.Length==0 || !char.IsDigit(value[0]))return value;
        return (kind is "cardDamageDecrease" or "cardBlockDecrease" or "maxHpLost"?"−":"+")+value;
    }

    internal static string RelicSummaryValue(string kind,decimal amount,bool hasMaxHp,bool hasSummonCount)
    {
        string value=UtilityAmount(kind,amount);
        if(kind=="summon" && hasSummonCount)return ModText.Get("follow.summonTotal",value,GameLabels.SummonAmount);
        return kind=="heal" && hasMaxHp?ModText.Get("badge.restored",value):SummaryValue(kind,value);
    }

    private static Dictionary<string,decimal>? UpgradeBasis(ContributionSource row)=>
        UpgradeOutcomes.Basis(row.Totals,row.Effects);
}
