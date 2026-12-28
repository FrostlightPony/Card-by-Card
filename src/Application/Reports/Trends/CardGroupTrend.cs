using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using static CombatStatistics.Application.Reports.ContributionTrend;

namespace CombatStatistics.Application.Reports;

// Build only the selected group. Its members keep their own plays and attribution.
internal sealed class CardGroupTrend
{
    private readonly string owner;
    private readonly bool projected;
    internal readonly IReadOnlyList<DeckContributions> Cards;
    internal readonly List<Sample> Samples;
    private readonly Dictionary<DeckContributions,List<Sample>> members=[];

    internal CardGroupTrend(IReadOnlyList<BattleReport> battles,string owner,IReadOnlyList<DeckContributions> cards,string ranking,
        IReadOnlyDictionary<DeckContributions,SourceResults>? results=null,bool credit=false)
    {
        projected=results!=null;
        this.owner=owner;
        Cards=cards;
        foreach(var card in cards)
        {
            var source=UtilitySource.For(owner,card.Row.CardId,card.Row);
            var rows=members[card]=ReadSource(battles,source,card,card.Effects);
            // A ranked component includes the same bonuses and generated effects as its badge.
            var block=BlockContribution.Trend(source,card.Effects,ranking).ToList();
            if(block.Any(s=>s.Metric==ranking))rows.RemoveAll(s=>s.Metric==ranking);
            rows.AddRange(block);
            if(results!=null && results.TryGetValue(card,out var settled))settled.Project(rows,credit);
            rows.RemoveAll(s=>s.Metric=="plays");
            rows.AddRange(card.Row.Played.Select(p=>new Sample(p.Battle,p.Play.Round,"plays",1)));
        }
        Samples=Combine(cards,includeOverlap:true).ToList();
    }

    private IEnumerable<Sample> Combine(IReadOnlyList<DeckContributions> cards,bool includeOverlap)
    {
        if(cards.Count==1)return members[cards[0]];
        var samples=cards.SelectMany(c=>members[c]);
        if(projected || !includeOverlap)return samples;
        var overlaps=new List<Sample>();
        OrbProjection.Overlap(cards,onOverlap:(battle,hit,amount)=>
            overlaps.Add(new(battle,hit.Round,TotalDamage,-amount)));
        return samples.Concat(overlaps);
    }

    internal decimal? Amount(IReadOnlyList<DeckContributions>? subset,string metric,BattleReport? fight,int? round,DoomTimeline? byApplication)
    {
        var samples=subset==null?Samples:Combine(subset,metric==TotalDamage);
        var rows=samples.Where(s=>s.Metric==metric && (fight==null || s.Battle==fight));
        if(fight==null || round==null)return rows.Sum(s=>s.Amount);
        decimal shift=0;
        if(metric==TotalDamage && byApplication!=null && byApplication[fight].Moved)
        {
            var timeline=subset==null?byApplication:DoomTimeline.ForSources([fight],
                UtilitySource.For(owner,subset[0].Row.CardId,subset[0].Row),subset,[]);
            shift=timeline[fight].Shift(round.Value);
        }
        return RoundAmount(rows,round.Value,fight.Rounds?.Any(r=>r.Number==round && !r.Partial)==true,shift);
    }
}
