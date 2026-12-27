using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Contracts;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed record ActComparison(int Number,List<BattleReport> Battles,bool Complete)
{
    // A room can contain several fights, and a resumed run can reference a fight more than once.
    internal static List<ActComparison> Read(IEnumerable<RouteNodeReport> route,IEnumerable<BattleReport> battles)
    {
        var reports=battles.DistinctBy(b=>b.Id).ToDictionary(b=>b.Id);
        var seen=new HashSet<string>();
        var result=new List<ActComparison>();
        foreach(var act in route.Where(n=>n.Act>0).GroupBy(n=>n.Act).OrderBy(g=>g.Key))
        {
            var fights=new List<BattleReport>();
            bool complete=true;
            foreach(var room in act.SelectMany(n=>n.Rooms))
            {
                if(room.BattleIds.Count==0 && (RunRoute.CombatRoom(room) || room.ModelId.StartsWith("ENCOUNTER.",StringComparison.Ordinal)))complete=false;
                foreach(string id in room.BattleIds.Where(seen.Add))
                {
                    if(!reports.TryGetValue(id,out var fight)){complete=false;continue;}
                    fights.Add(fight);
                    if(fight.JoinedMidCombat || fight.Players.Count==0)complete=false;
                }
            }
            result.Add(new(act.Key,fights,complete));
        }
        return result;
    }

    internal sealed record Member(int Fights,PlayerScore? Score,decimal? Share,decimal? Block,
        decimal? BonusDamage,TeamProtection? Defense,decimal? Absorbed,decimal? Gained,decimal? Draw,decimal? Energy,decimal? Heal)
    {
        internal decimal? Value(string key)=>key switch
        {
            nameof(HudMetric.Contribution)=>Score?.Contribution,
            nameof(HudMetric.Damage)=>Score?.Dealt,
            "share"=>Share,"mean"=>Score?.Dealt/Fights,
            nameof(HudMetric.Absorbed)=>Absorbed,nameof(HudMetric.Block)=>Gained,"effective"=>Block,
            "out/bonusDamage"=>BonusDamage,"out/protection"=>Defense?.Total,
            nameof(HudMetric.Draw)=>Draw,nameof(HudMetric.Energy)=>Energy,nameof(HudMetric.Heal)=>Heal,
            _=>null
        };
    }

    internal Dictionary<string,Member> Members(IReportQuery query)
    {
        var entries=Battles.SelectMany(b=>b.Entries).ToList();
        var scores=query.PlayerScores(entries);
        var players=Battles.SelectMany(b=>b.Players).Select(p=>p.Id).Distinct().ToList();
        var total=players.Sum(id=>scores.GetValueOrDefault(id).Dealt);
        // Read each recipient's settled results once per battle, just like the HUD.
        // A missing value in any fight must not silently reduce the act total.
        var received=new Dictionary<(string Player,HudMetric Metric),decimal?>();
        void Add(string player,HudMetric metric,decimal? amount)
        {
            var key=(player,metric);
            received[key]=received.GetValueOrDefault(key,0m)+amount;
        }
        if(Complete)
        foreach(var battle in Battles)
        {
            foreach(var metric in new[]{HudMetric.Block,HudMetric.Draw,HudMetric.Energy,HudMetric.Heal})
            foreach(var row in HudRanking.Players(battle,metric,0,scores))
            {
                if(metric==HudMetric.Block)
                {
                    Add(row.Player.Id,HudMetric.Absorbed,row.Amount);
                    Add(row.Player.Id,metric,row.Gained);
                }
                else Add(row.Player.Id,metric,row.Amount);
            }
            // Some archived fights only have the teammate delivery. It describes
            // the same bonus as the assist ledger and cannot be added to it.
            var assists=battle.Entries.Where(e=>e.Metric=="assist").ToLookup(e=>e.PlayerId);
            var support=TeamSupportHistory.Read(battle).Where(e=>e.Kind=="bonusDamage").ToLookup(e=>e.GiverId);
            foreach(var p in battle.Players)
                Add(p.Id,HudMetric.Assist,assists.Contains(p.Id)?assists[p.Id].Sum(e=>e.Amount):
                    TeamSupportHistory.Covers(battle,"bonusDamage")?support[p.Id].Sum(e=>e.Amount):null);
        }
        var members=new Dictionary<string,Member>();
        foreach(string id in players)
        {
            var played=Battles.Where(b=>b.Players.Any(p=>p.Id==id)).ToList();
            var score=scores.GetValueOrDefault(id);
            decimal? Amount(HudMetric metric)=>received.GetValueOrDefault((id,metric));
            members[id]=new(played.Count,Complete?score:null,Complete && total>0?100*score.Dealt/total:null,
                Complete?entries.Where(e=>e.PlayerId==id && e.Metric=="blockAbsorbed").Sum(e=>e.Amount):null,
                Amount(HudMetric.Assist),Complete?TeamProtection.For(played,id):null,
                Amount(HudMetric.Absorbed),Amount(HudMetric.Block),Amount(HudMetric.Draw),Amount(HudMetric.Energy),Amount(HudMetric.Heal));
        }
        return members;
    }

    internal sealed record Card(int Plays,decimal Damage,decimal Block,decimal Gained,decimal Draw,decimal Bonus)
    {
        internal decimal? Value(string metric)=>metric switch
        {
            "plays"=>Plays,"totalBlock"=>Block,"cardTotal"=>Damage,
            nameof(HudMetric.CardBlock)=>Gained,nameof(HudMetric.CardDraw)=>Draw,nameof(HudMetric.CardBonus)=>Bonus,
            _ when Plays==0=>null,"perBlock"=>Block/Plays,"perDamage"=>Damage/Plays,_=>null
        };
    }

    internal static bool Matches(DeckCardRow original,DeckCardRow row,bool deck)
    {
        if(row.Origin!=original.Origin || row.SourceMod!=original.SourceMod || row.GeneratedCreator!=original.GeneratedCreator ||
            !deck && row.GenerationSource!=original.GenerationSource || row.CardId!=original.CardId)return false;
        if(row.Origin=="deck" && original.Visits.Count>0 && row.Visits.Count>0)
            return row.Visits.Any(v=>original.Visits.Any(o=>o.Battle==v.Battle && o.Face==v.Face));
        if(row.Origin=="deck" && row.Played.Any(original.Played.Contains))return true;
        if(!CardIdentity.SameDefinition(original,row))return false;
        if(deck || row.Origin!="deck")return true;
        // A card can still be in the deck at the end of an earlier act.
        return row.Played.Count>0 ? row.Played.Any(original.Played.Contains)
            : row.SourceIndices.Keys.Any(original.SourceIndices.ContainsKey);
    }

    internal Card?[] Cards(IReportQuery query,string owner,IReadOnlyList<DeckContributions> sources,bool deck)
    {
        var result=new Card?[sources.Count];
        if(!Complete || Battles.Count==0 || !Battles.Any(b=>b.Players.Any(p=>p.Id==owner)))return result;
        List<DeckContributions>? cards=null;
        var inAct=Battles.ToHashSet();
        for(int i=0;i<sources.Count;i++)
        {
            var source=sources[i];
            var original=source.Row;
            // An act can merge copies that have different fates later. Slice the
            // run's settled contributions instead of assigning the merged row twice.
            if(original.Origin=="deck")
            {
                if(!original.SourceIndices.Keys.Any(inAct.Contains))continue;
                var samples=ContributionTrend.ReadSource(Battles,UtilitySource.For(owner,original.CardId,original),source,source.Effects)
                    .Where(s=>inAct.Contains(s.Battle)).ToList();
                decimal Amount(HudMetric metric)=>HudRanking.CardEffects(source.Effects.Where(e=>inAct.Contains(e.Battle)),metric).Sum(e=>e.Amount);
                result[i]=new(original.Played.Count(p=>inAct.Contains(p.Battle)),
                    samples.Where(s=>s.Metric==ContributionTrend.TotalDamage).Sum(s=>s.Amount),
                    Amount(HudMetric.CardAbsorbed),Amount(HudMetric.CardBlock),Amount(HudMetric.CardDraw),
                    samples.Where(s=>s.Metric=="bonus").Sum(s=>s.Amount));
                continue;
            }
            cards??=query.Contributions(Battles,owner,visibleDeckOnly:deck,splitGeneratedBySource:!deck);
            var matches=cards.Where(c=>Matches(original,c.Row,deck)).ToList();

            if(matches.Count==0 || matches.All(c=>c.Row.Count==0 && c.Row.Plays==0 && c.Totals.Count==0))continue;
            decimal Total(HudMetric metric)=>HudRanking.CardTotal(matches,metric);
            result[i]=new(matches.Sum(c=>c.Row.Plays),Total(HudMetric.CardDamage),Total(HudMetric.CardAbsorbed),
                Total(HudMetric.CardBlock),Total(HudMetric.CardDraw),Total(HudMetric.CardBonus));
        }
        return result;
    }
}
