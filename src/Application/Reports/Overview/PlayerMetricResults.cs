using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// The overview uses the same settlements as Contributions. The two team
// rankings break down by recipient, the others by the source of the result.
internal sealed class PlayerMetricResults(HudMetric metric)
{
    internal sealed record Part(BattleReport Battle,int? Round,UtilitySource Source,string Kind,decimal Amount);
    internal readonly Dictionary<string,List<Part>> Rows=new();
    private readonly HashSet<(BattleReport,string)> missing=[];
    internal bool Team=>metric is HudMetric.Protection or HudMetric.Assist;
    internal string Key=>metric switch
    {
        HudMetric.Assist=>"bonusDamage",HudMetric.Protection or HudMetric.EquivalentBlock=>BlockContribution.Total,
        _=>throw new InvalidOperationException()
    };
    internal decimal? Amount(string player,BattleReport? fight=null,int? round=null)
    {
        if(!Rows.TryGetValue(player,out var rows) || missing.Any(m=>m.Item2==player && (fight==null || m.Item1==fight)))return null;
        if(round!=null && rows.Any(r=>r.Battle==fight && r.Round==null))return null;
        return rows.Where(r=>(fight==null || r.Battle==fight) && (round==null || r.Round==round)).Sum(r=>r.Amount);
    }

    internal static PlayerMetricResults? Read(List<BattleReport> battles,HudMetric mode)
    {
        if(mode is not (HudMetric.EquivalentBlock or HudMetric.Assist or HudMetric.Protection))return null;
        var data=new PlayerMetricResults(mode);
        var key=data.Key;
        foreach(var battle in battles)
        {
            var support=data.Team?TeamSupportHistory.Read(battle).ToLookup(e=>e.GiverId):null;
            foreach(var player in battle.Players)
            {
                var id=player.Id;
                if(!data.Rows.TryGetValue(id,out var rows))data.Rows[id]=rows=[];
                if(battle.JoinedMidCombat)data.missing.Add((battle,id));
                if(support!=null)
                {
                    foreach(var e in support[id].Where(e=>mode==HudMetric.Assist?e.Kind==key:BlockContribution.TeamPart(e.Kind)))
                        rows.Add(new(battle,e.Round>0?e.Round:null,new(e.RecipientId,e.Source),e.Kind,e.Amount));
                    if(!TeamSupportHistory.Covers(battle,key))data.missing.Add((battle,id));
                    continue;
                }
                foreach(var (source,results) in SourceResults.Read([battle],id,[]))
                foreach(var line in results.Lines)
                {
                    if(!BlockContribution.CountsTowardTotal(line.Metric))continue;
                    decimal amount=line.Credit;
                    if(amount!=0)rows.Add(new(battle,line.Round,source.Source,line.Metric,line.Metric=="summonLost"?-amount:amount));
                }
            }
        }
        return data;
    }
}
