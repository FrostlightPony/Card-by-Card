using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal static class AutoPlayOutcomes
{
    internal static IEnumerable<UtilityEffect> Read(BattleReport battle,string owner,
        Func<string,IEnumerable<UtilityEffect>> observed,BattleReportIndex index)
    {
        var changes=index.ExtraPlays.Where(e=>e.Change.PlayerId==owner).ToDictionary(e=>e.Play,e=>e.Change);
        if(changes.Count==0)yield break;
        var providers=observed(owner).Where(e=>ExtraPlay.IsMetric(e.Metric) && e.Change!=null)
            .ToDictionary(e=>e.Change!,e=>e.Source);
        foreach(var result in PlayOutcomes.Read(battle,changes.Keys,observed,PlayLink.Extra))
        {
            var change=changes[result.Play];
            var prefix=change.Metric=="cardReplayed"?GeneratedOutcomes.ReplayPrefix:GeneratedOutcomes.AutoPrefix;
            yield return new(battle,providers[change],change.Source,prefix+result.Metric,result.Amount,
                change.Trigger,change.TriggerPlayerId,change.SourcePlayId,"",Change:change,
                RecordedRound:result.Round,OutcomeHit:result.Hit,OutcomeShare:result.Share,OutcomePlay:result.Play,
                OutcomeActivationId:result.Activation,ChargePart:result.Charge,OutcomeBlock:result.Block);
        }
    }
}
