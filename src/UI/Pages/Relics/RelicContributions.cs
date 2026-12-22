using CombatStatistics.Application.Reports;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.UI;

internal sealed partial class RelicPage
{
    internal static Dictionary<string,(decimal Direct,decimal Bonus)> DamageRelicTotals(List<BattleReport> battles,string player)
    {
        var totals=new Dictionary<string,(decimal Direct,decimal Bonus)>();
        foreach(var battle in battles)
        foreach(var (id,entries) in RelicProjection.Entries(battle,player))
        {
            if(!entries.Any(e=>e.Metric is "damage" or "bonus"))continue;
            var share=CardBreakdown.ForRelic(battle,player,id,entries);
            if(share.Direct<=0 && share.Provided<=0)continue;
            var previous=totals.GetValueOrDefault(id);
            totals[id]=(previous.Direct+share.Direct,previous.Bonus+share.Provided);
        }
        return totals;
    }
}
