using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

public enum HudMetric
{
    None, Damage, Contribution, Absorbed, Block, Assist, GivenBlock, GivenAbsorption, Mitigation,
    Draw, Energy, Heal, CardDamage, CardBlock, CardAbsorbed, CardDraw, CardBonus, Protection
}

internal static class HudRanking
{
    // Saved pane ranges: positive = numbered turn, 0 = fight, -1 = current turn.
    internal const int RunScope=-2;
    internal static bool SupportsRun(this HudMetric metric)=>
        metric is HudMetric.Damage or HudMetric.Contribution or HudMetric.Assist;

    internal static bool IsCard(this HudMetric metric)=>metric is HudMetric.CardDamage or HudMetric.CardBlock
        or HudMetric.CardAbsorbed or HudMetric.CardDraw or HudMetric.CardBonus;
    // Keep the numeric keys in saved layouts. Only the metric changes, never the tab or its scope.
    internal static HudMetric WindowMetric(this HudMetric metric)=>metric switch
    {
        HudMetric.Absorbed=>HudMetric.Block,
        HudMetric.GivenBlock or HudMetric.GivenAbsorption or HudMetric.Mitigation=>HudMetric.Protection,
        _=>metric
    };
    internal static bool TeamOnly(this HudMetric metric)=>metric.WindowMetric() is HudMetric.Assist or HudMetric.Protection;

    internal sealed record Row(PlayerReport Player,decimal? Amount,PlayerScore? Score,Dictionary<string,decimal> Shares,
        decimal? Gained=null,TeamProtection? Defense=null);
    internal sealed record Card(DeckContributions Source,int? Count,int Plays,decimal Amount);

    internal static Dictionary<string,decimal>? Received(BattleReport battle,string kind,int scope)
    {
        if(battle.UtilityCaptureVersion==0 && !battle.Entries.Any(e=>e.Metric==kind))return null;
        var values=new Dictionary<string,decimal>();
        foreach(var e in battle.Entries.Where(e=>e.Metric==kind))
        {
            if(string.IsNullOrEmpty(e.RecipientId) || scope!=0 && e.AppliedByRound?.Values.Sum()!=e.Amount)return null;
            var amount=scope==0?e.Amount:e.AppliedByRound!.GetValueOrDefault(scope);
            values[e.RecipientId]=values.GetValueOrDefault(e.RecipientId)+amount;
        }
        return values;
    }

    internal static List<Row> Players(BattleReport battle,HudMetric metric,int scope,
        IReadOnlyDictionary<string,PlayerScore> scores)
    {
        metric=metric.WindowMetric();
        bool known=RoundTotals.Available(battle,scope);
        bool hasGained=metric==HudMetric.Block && known;
        bool damage=metric.SupportsRun();
        if(damage && scope!=0 && battle.Hits.Exists(h=>h.Round==null))known=false;
        if(metric==HudMetric.Block && (battle.Rounds==null ||
            battle.Rounds.Any(r=>(scope==0 || scope==r.Number) && !r.TracksAbsorption)))known=false;

        var assists=damage && (scope!=0 || metric==HudMetric.Assist)
            ?BattleAssists.ByTeammate(battle,scope,forDamageBar:false):null;
        var split=metric==HudMetric.Damage && battle.Players.Count>1?BattleAssists.ByTeammate(battle,scope):null;
        var shares=new Dictionary<(string Recipient,string Giver),decimal>();
        if(metric==HudMetric.Block && battle.TeamSupportCaptureVersion>=TeamSupportHistory.RequiredVersion("prevented"))
        {
            foreach(var e in battle.TeamSupport)
            {
                if(!e.IsRecorded || e.Kind!="prevented")continue;
                if(scope!=0 && scope!=e.Round)continue;
                var key=(e.RecipientId,e.GiverId);
                shares[key]=shares.GetValueOrDefault(key)+e.Amount;
            }
        }
        var values=metric is HudMetric.Heal or HudMetric.Energy
            ?Received(battle,metric==HudMetric.Heal?"heal":"energy",scope):null;
        var rows=new List<Row>();
        foreach(var p in battle.Players)
        {
            string id=p.Id;
            if(metric==HudMetric.Protection)
            {
                var defense=TeamProtection.For([battle],id,scope);
                rows.Add(new(p,defense?.Total,null,defense?.ByRecipient??new(),Defense:defense));
                continue;
            }
            var totals=metric is HudMetric.Block or HudMetric.Draw || damage && scope>0
                ?RoundTotals.Read(battle,id,scope):null;
            var parts=new Dictionary<string,decimal>();
            var score=scores.GetValueOrDefault(id);
            if(damage && scope!=0)
                score=new(totals?.Damage??0,assists!.Where(x=>x.Key.Giver==id).Sum(x=>x.Value),
                    assists!.Where(x=>x.Key.Recipient==id).Sum(x=>x.Value));
            var byPlayer=metric switch {HudMetric.Damage=>split,HudMetric.Assist=>assists,_=>shares};
            if(byPlayer!=null)
                foreach(var (pair,value) in byPlayer)
                {
                    if(metric.TeamOnly() && pair.Giver==id)parts[pair.Recipient]=value;
                    if(!metric.TeamOnly() && pair.Recipient==id)parts[pair.Giver]=value;
                }
            decimal? valueForRow=metric switch
            {
                HudMetric.Damage=>score.Dealt,HudMetric.Assist=>score.Assist,HudMetric.Contribution=>score.Contribution,
                HudMetric.Block=>totals?.Absorbed,HudMetric.Draw=>totals?.Drawn,
                HudMetric.Heal or HudMetric.Energy=>values?.GetValueOrDefault(id),_=>parts.Values.Sum()
            };
            // Unknown provider shares must never inflate the settled total or become a guessed split.
            if(!known || parts.Values.Sum()>valueForRow)parts.Clear();
            rows.Add(new(p,known?valueForRow:null,known && damage?score:null,parts,hasGained?totals?.Block:null));
        }
        return rows;
    }

    internal static bool CardMetric(HudMetric metric,string key)
    {
        var direct=GeneratedOutcomes.OriginalMetric(key)??key;
        return metric switch
        {
            HudMetric.CardBlock=>direct is "blockGained" or "blockBonus" or OrbProjection.Gained,
            HudMetric.CardAbsorbed=>direct is "blockAbsorbed" or "blockBonusAbsorbed" or OrbProjection.Absorbed,
            HudMetric.CardDraw=>direct=="draw",
            _=>false
        };
    }

    internal static IEnumerable<UtilityEffect> CardEffects(IEnumerable<UtilityEffect> effects,HudMetric metric)
    {
        var rows=effects.Where(e=>CardMetric(metric,e.Metric));
        return metric is HudMetric.CardBlock or HudMetric.CardAbsorbed?BlockContribution.Credited(rows):rows;
    }

    internal static decimal CardTotal(IReadOnlyList<DeckContributions> cards,HudMetric metric)=>metric switch
    {
        HudMetric.CardDamage=>cards.Sum(c=>c.TotalDamage)-OrbProjection.Overlap(cards),
        HudMetric.CardBonus=>cards.Sum(c=>c.Provided),
        _=>CardEffects(cards.SelectMany(c=>c.Effects),metric).Sum(e=>e.Amount)
    };

    internal static List<Card>? Cards(BattleReport battle,string player,HudMetric metric,int scope,
        IReadOnlyList<DeckContributions> sources)
    {
        if(!RoundTotals.Available(battle,scope))return null;
        var rows=new List<Card>();
        foreach(var family in sources.GroupBy(c=>CardIdentity.Definition(c.Row)))
        {
            var items=family.ToList();
            int plays=scope==0?items.Sum(c=>c.Row.Plays):
                items.Sum(c=>c.Row.Played.Count(p=>p.Play.Round==scope));
            int? count=items.All(c=>c.Row.CountKnown)?items.Sum(c=>c.Row.Count):null;
            void Add(decimal amount)
            {
                if(amount>0)rows.Add(new(items[0],count,plays,amount));
            }
            if(scope==0)
            {
                Add(CardTotal(items,metric));
                continue;
            }
            decimal amount=0;
            if(metric is HudMetric.CardDamage or HudMetric.CardBonus)
            {
                foreach(var card in items)
                {
                    string key=metric==HudMetric.CardDamage?ContributionTrend.TotalDamage:"bonus";
                    var points=ContributionTrend.ReadSource([battle],UtilitySource.For(player,card.Row.CardId,card.Row),
                        card,card.Effects).Where(s=>s.Metric==key);
                    foreach(var point in points)
                    {
                        if(point.Round==null)return null;
                        if(scope==point.Round)amount+=point.Amount;
                    }
                }
                if(metric==HudMetric.CardDamage)amount-=OrbProjection.Overlap(items,scope);
            }
            else foreach(var round in ContributionTrend.ByRound(CardEffects(items.SelectMany(c=>c.Effects),metric)))
            {
                decimal value=round.Sum(e=>e.Amount);
                if(value!=0 && round.Key==null)return null;
                if(scope==round.Key)amount+=value;
            }
            Add(amount);
        }
        return rows;
    }
}
