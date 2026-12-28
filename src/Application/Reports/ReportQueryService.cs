using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Contracts;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed class ReportQueryService(Func<long> currentRevision) : IReportQuery
{
    private sealed record ContributionQuery(long Revision,string Player,bool SplitGeneratedByCreator,bool SplitGeneratedBySource,
        BattleReport[] Battles,List<DeckContributions> Rows);
    private ContributionQuery? recentContributions;
    private (long Revision,BattleReport Battle,string Player,IReadOnlyList<DeckCardRow> Rows)? recentDamage;

    public IReadOnlyList<DeckCardRow> CardDamage(BattleReport battle,string player)
    {
        long revision=currentRevision();
        if(recentDamage is not {} cached || cached.Revision!=revision || cached.Battle!=battle || cached.Player!=player)
            recentDamage=(revision,battle,player,DeckProjection.For([battle],player,exactDefinitions:true));
        return recentDamage.Value.Rows;
    }

    public List<DeckContributions> Contributions(IReadOnlyList<BattleReport> battles, string player, bool visibleDeckOnly = false, bool splitGeneratedByCreator = false, bool splitGeneratedBySource = false)
    {
        long revision=currentRevision();
        bool split=visibleDeckOnly || splitGeneratedByCreator || splitGeneratedBySource;
        var query=recentContributions;
        if(query==null || query.Revision!=revision || query.Player!=player || query.SplitGeneratedByCreator!=split ||
            query.SplitGeneratedBySource!=splitGeneratedBySource || !query.Battles.SequenceEqual<BattleReport>(battles,ReferenceEqualityComparer.Instance))
        {
            var range=battles.ToArray();
            query=new(revision,player,split,splitGeneratedBySource,range,DeckContributions.For(range,player,split,splitGeneratedBySource));
            recentContributions=query;
        }
        // Contribution views can replace or append a focused row in their result list.
        return visibleDeckOnly?query.Rows.Where(DeckContributions.IsVisibleDeckCard).ToList():new(query.Rows);
    }

    public List<UtilityEffect> Effects(IReadOnlyList<BattleReport> battles, string player)
        => UtilityProjection.For(battles, player);

    public Dictionary<string, PlayerScore> PlayerScores(IEnumerable<StatEntry> entries)
        => entries.Where(e => e.Metric is "damage" or "assist" or "receivedAssist")
            .GroupBy(e => e.PlayerId)
            .ToDictionary(g => g.Key, g => new PlayerScore(
                g.Where(e => e.Metric == "damage").Sum(e => e.Amount),
                g.Where(e => e.Metric == "assist").Sum(e => e.Amount),
                g.Where(e => e.Metric == "receivedAssist").Sum(e => e.Amount)));

    public int? TeamTurns(IReadOnlyList<BattleReport> battles) => TurnRates.Team(battles);

    public int? CardTurns(IReadOnlyList<BattleReport> battles, string player, IEnumerable<DeckCardRow> cards)
        => TurnRates.Card(battles, player, cards);
}
