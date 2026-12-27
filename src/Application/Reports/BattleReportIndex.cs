using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// Query-local so mutable live reports and restored archives use the same lookup rules.
internal sealed class BattleReportIndex
{
    private readonly Dictionary<(string Player,string Play,string Card),CardPlayReport> plays;
    private ILookup<(string Player,string Card,string Instance,int? Round),CardPlayReport>? instancePlays;

    private readonly BattleReport report;
    private List<ExtraPlay>? extra;
    internal List<ExtraPlay> ExtraPlays=>extra??=ExtraPlay.Confirmed(report).ToList();

    internal BattleReportIndex(BattleReport battle)
    {
        report=battle;
        plays=new(battle.Plays.Count);
        // Find previously selected the first matching row, including in legacy archives.
        foreach(var play in battle.Plays)plays.TryAdd((play.PlayerId,play.Id,play.CardId),play);
    }

    internal DeckCardSnapshot? Face(string player,string play,string card) =>
        plays.GetValueOrDefault((player,play,card))?.Card;

    internal string ExhaustPlay(ExhaustReport e)
    {
        if(e.PlayId.Length>0 || e is not {Reason:"self",FromPile:"Play",InstanceId.Length:>0,Round:>0})
            return e.PlayId;
        // A saved self-exhaust without a play ID is ambiguous if the same card was replayed.
        instancePlays??=report.Plays.ToLookup(p=>(p.PlayerId,p.CardId,p.InstanceId,p.Round));
        var matches=instancePlays[(e.PlayerId,e.CardId,e.InstanceId,e.Round)];
        return matches.Count()==1?matches.First().Id:"";
    }
}
