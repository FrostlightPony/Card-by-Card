using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// Query-local so mutable live reports and restored archives use the same lookup rules.
internal sealed class BattleReportIndex
{
    private readonly Dictionary<(string Player,string Play,string Card),CardPlayReport> plays;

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
}
