using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// Source rankings measure resources supplied. Absorption is a separate result.
internal readonly record struct BlockContribution(decimal Gained,decimal Absorbed,decimal Summoned,
    decimal Prevented,decimal Sacrificed,decimal Bonus=0,decimal BonusAbsorbed=0)
{
    internal const string Total="totalBlock";
    internal decimal Equivalent=>Gained+Summoned+Prevented-Sacrificed;
    internal bool SingleGain=>Sacrificed==0 && (Gained>0?1:0)+(Summoned>0?1:0)+(Prevented>0?1:0)==1;
    internal bool HasTotal=>Gained!=0 || Summoned!=0 || Prevented!=0 || Sacrificed!=0;

    internal static BlockContribution Read(string id,IReadOnlyDictionary<string,decimal> totals,bool separateBonuses=false)
    {
        decimal gained=0,absorbed=0,summon=0,prevented=0,lost=0,orbGained=0,orbAbsorbed=0,bonus=0,usedBonus=0;
        foreach(var (key,value) in totals)
            switch(GeneratedOutcomes.OriginalMetric(key)??key)
            {
                case "blockGained":gained+=value;break;
                case "blockAbsorbed":absorbed+=value;break;
                case "blockBonus":bonus+=value;break;
                case "blockBonusAbsorbed":usedBonus+=value;break;
                case "summon":summon+=value;break;
                case "weakPrevented" or "damagePrevented":prevented+=value;break;
                case "summonLost":lost+=value;break;
                case OrbProjection.Gained:orbGained+=value;break;
                case OrbProjection.Absorbed:orbAbsorbed+=value;break;
            }
        // Native orb rows and their activations may describe the same settlement.
        bool orb=id.StartsWith("ORB.",StringComparison.OrdinalIgnoreCase) || id.StartsWith("ORB:",StringComparison.OrdinalIgnoreCase);
        decimal Merge(decimal ledger,decimal activation)=>orb?Math.Max(ledger,activation):ledger+activation;
        gained=Merge(gained,orbGained);
        absorbed=Merge(absorbed,orbAbsorbed);
        // Without the individual plays, do not add a bonus to a gain that can already include it.
        if(!separateBonuses && gained>0)bonus=0;
        if(!separateBonuses && absorbed>0)usedBonus=0;
        return new(gained+bonus,absorbed+usedBonus,summon,prevented,lost,bonus,usedBonus);
    }

    // Generating and automatically playing the same card can expose two links
    // to its one play. Preserve both in details, credit that play only once.
    internal static IEnumerable<UtilityEffect> Credited(IEnumerable<UtilityEffect> effects)
    {
        var seen=new HashSet<(BattleReport,CardPlayReport,int?,string)>();
        var rows=effects as IReadOnlyList<UtilityEffect>??effects.ToList();
        // The direct record contains the whole settlement, including any later
        // absorption rounds. Its follow-up links can already be split by round.
        var directOrbs=rows.Where(e=>e.Orb?.Settlement!=null)
            .Select(e=>(e.Battle,e.Orb!.Settlement!.Activation.Id,e.Metric)).ToHashSet();
        foreach(var e in OrbProjection.Unique(rows,combineOutcomes:true))
        {
            // A provider's own grant includes its bonus. Bonuses it supplied
            // to other plays still belong to the provider in the source ranking.
            var metric=GeneratedOutcomes.OriginalMetric(e.Metric)??e.Metric;
            if(e.OutcomeActivationId>0 && directOrbs.Contains((e.Battle,e.OutcomeActivationId,metric)))continue;
            if(metric is "blockBonus" or "blockBonusAbsorbed")
            {
                string direct=metric=="blockBonus"?"blockGained":"blockAbsorbed";
                if(rows.Any(r=>r.Battle==e.Battle && (GeneratedOutcomes.OriginalMetric(r.Metric)??r.Metric)==direct &&
                    (e.OutcomePlay!=null?r.OutcomePlay==e.OutcomePlay:
                        r.OutcomePlay==null && e.TriggerOwner==r.TriggerOwner && e.Trigger==r.Trigger &&
                        e.TriggerPlayId==r.TriggerPlayId)))continue;
            }
            if(e.OutcomeActivationId==0 && e.OutcomePlay!=null && GeneratedOutcomes.OriginalMetric(e.Metric) is {} kind &&
                !seen.Add((e.Battle,e.OutcomePlay,e.RecordedRound,kind)))continue;
            yield return e;
        }
    }

    internal static BlockContribution For(UtilitySource source,List<UtilityEffect> effects,Dictionary<string,decimal> totals)
        =>effects.Exists(e=>e.OutcomePlay!=null || e.Metric is "blockBonus" or "blockBonusAbsorbed")
            ?Read(source.Id,OrbProjection.Totals(Credited(effects)),separateBonuses:true):Read(source.Id,totals);

    internal static IEnumerable<ContributionTrend.Sample> Trend(UtilitySource source,IEnumerable<UtilityEffect> effects)
    {
        foreach(var battle in Credited(effects).GroupBy(e=>e.Battle))
        foreach(var round in ContributionTrend.ByRound(battle))
        {
            var result=Read(source.Id,OrbProjection.Totals(round),separateBonuses:true);
            if(result.HasTotal)yield return new(battle.Key,round.Key,Total,result.Equivalent);
        }
    }
}
