using System.Collections.Generic;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Contracts;

internal interface IReportQuery
{
    List<DeckContributions> Contributions(IReadOnlyList<BattleReport> battles, string player, bool visibleDeckOnly = false, bool splitGeneratedByCreator = false, bool splitGeneratedBySource = false);
    List<UtilityEffect> Effects(IReadOnlyList<BattleReport> battles, string player);
    IReadOnlyList<DeckCardRow> CardDamage(BattleReport battle, string player);
    Dictionary<string, PlayerScore> PlayerScores(IEnumerable<StatEntry> entries);
    int? TeamTurns(IReadOnlyList<BattleReport> battles);
    int? CardTurns(IReadOnlyList<BattleReport> battles, string player, IEnumerable<DeckCardRow> cards);
}
