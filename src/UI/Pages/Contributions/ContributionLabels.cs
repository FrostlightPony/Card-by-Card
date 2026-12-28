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

    // Only move a base change to the upgrade section if the same provider play
    // upgraded the same target. Independent growth remains visible on the main row.
    private static Dictionary<string,decimal>? UpgradeBasis(ContributionSource row)
    {
        if(!row.Totals.ContainsKey("cardUpgraded") ||
            !row.Totals.ContainsKey("cardDamageIncrease") && !row.Totals.ContainsKey("cardBlockIncrease"))return null;
        static (BattleReport,string,string,string,string,string,string) Key(BattleReport b,CardChangeReport c)=>
            (b,c.PlayerId,c.Source,c.PlayId,c.RecipientId,c.Card.CardId,c.Card.InstanceId);
        var upgrades=row.Effects.Where(e=>e.Metric=="cardUpgraded" && e.Change is {} c && c.After>c.Before &&
            c.PlayId.Length>0 && c.RecipientId.Length>0 && c.Card.InstanceId.Length>0)
            .Select(e=>Key(e.Battle,e.Change!)).ToHashSet();
        return row.Effects.Where(e=>e.Metric is "cardDamageIncrease" or "cardBlockIncrease" &&
                e.Change is {} c && c.After>c.Before && upgrades.Contains(Key(e.Battle,c)))
            .DistinctBy(e=>e.Change).GroupBy(e=>e.Metric).ToDictionary(g=>g.Key,g=>g.Sum(e=>e.Amount));
    }
}
