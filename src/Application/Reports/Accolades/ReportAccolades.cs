using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Contracts;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// Keep the actual evidence alongside the rule. The presentation layer supplies names and units.
internal sealed record Accolade(string Code,string Metric,decimal Amount,BattleReport? Battle=null,
    decimal? Percent=null,string Peer="",bool Incoming=false,decimal? Reverse=null,string Play="",int? Round=null,int? Floor=null,
    int Active=0,int Held=0,decimal? Total=null,decimal? Absorbed=null,decimal? Energy=null,
    int Fights=0,int Occurrences=0,int? PlayedLevel=null,int PayoutRounds=0,decimal? Prevented=null)
{
    internal bool ResourcePlay=>Code is "C23" or "C24" or "C25" or "C26";
    internal bool Attendance=>Code is "C08" or "R09";
}

internal sealed partial class ReportAccolades
{
    private readonly IReportQuery query;
    private readonly string owner;
    private readonly bool wholeRun;
    private readonly IReadOnlyList<RouteNodeReport> route;
    private readonly IReadOnlyList<(int Floor,RouteRoomReport Room)> rooms;
    private readonly List<Fight> fights;
    private readonly List<Accolade> players=[];
    private readonly List<Accolade> pairs=[];
    private readonly Dictionary<string,List<Accolade>> relics=new();
    private readonly Dictionary<DeckContributions,List<Accolade>> cards=new();

    internal ReportAccolades(IReportQuery query,string owner,IReadOnlyList<BattleReport> range,
        IReadOnlyList<RouteNodeReport> route,IReadOnlyList<(int Floor,RouteRoomReport Room)> rooms,bool finished)
    {
        this.query=query;
        this.owner=owner;
        this.route=route;
        this.rooms=rooms;
        wholeRun=finished && range.Count>0 && range.All(b=>b.Completed && !b.JoinedMidCombat &&
            b.Players.Exists(p=>p.Id==owner));
        fights=range.Where(b=>b.Completed && !b.JoinedMidCombat && b.Players.Exists(p=>p.Id==owner))
            .DistinctBy(b=>b.Id).OrderBy(b=>b.Floor).ThenBy(b=>b.RouteRoomIndex).Select(b=>new Fight(query,b,owner)).ToList();
    }

    // Summaries are projections. Keep every underlying occurrence available for the battle links.
    private static Accolade Highlight(IEnumerable<Accolade> records)
    {
        var list=records.ToList();
        return list.OrderByDescending(a=>a.PayoutRounds).ThenByDescending(a=>a.Amount).ThenByDescending(a=>a.Energy)
            .ThenByDescending(a=>a.Battle?.Floor??a.Floor).First() with {
                Fights=list.Where(a=>a.Battle!=null).Select(a=>a.Battle!.Id).Distinct().Count(),
                Occurrences=list.Count
            };
    }

    internal static IEnumerable<Accolade> Highlights(IEnumerable<Accolade> records) =>
        records.GroupBy(r=>(r.Code,r.Peer,r.Incoming,r.PlayedLevel,Supply:r.Code=="C25"?r.Metric:"")).Select(g=>Highlight(g))
            .OrderBy(r=>r.Attendance).ThenByDescending(r=>r.Battle==null).ThenByDescending(r=>r.Fights)
            .ThenByDescending(r=>r.ResourcePlay).ThenByDescending(r=>r.Code=="C18")
            .ThenByDescending(r=>r.Battle?.Floor??r.Floor);

    internal static string Series(string code)=>code is "O02" or "O03"?"O01":code;

    internal static List<Accolade> Appearances(IEnumerable<Accolade> records,string series)=>
        records.Where(a=>a.Battle!=null && Series(a.Code)==series)
            .GroupBy(a=>a.Battle!.Id).Select(g=>g.MaxBy(a=>a.Amount)!)
            .OrderBy(a=>a.Battle!.Floor).ToList();

    // Compare frequency, never quantities in unrelated units. One-off events stay in the highlights.
    internal static Accolade? Signature(IEnumerable<Accolade> records,bool aggregate,char? category=null)
    {
        var eligible=records.Where(a=>a.Battle!=null && (category==null || a.Code[0]==category));
        if(!aggregate)return eligible.OrderBy(a=>Priority(Series(a.Code))).FirstOrDefault();
        return eligible.GroupBy(a=>Series(a.Code)).Select(g=>Highlight(g) with {Code=g.Key})
            .Where(a=>a.Fights>=2).OrderByDescending(a=>a.Fights).ThenBy(a=>Priority(a.Code)).FirstOrDefault();

        static int Priority(string code)=>code switch
        {
            "O01" or "T01" or "T04" or "S02"=>0,
            "O10" or "T02" or "S10"=>1,
            _ when code[0] is 'O' or 'T' or 'S'=>2,
            _=>3
        };
    }

    internal static IEnumerable<Accolade> Moments(IEnumerable<Accolade> records)
    {
        // Feature one moment per battle and prefer different kinds of performance.
        var candidates=records.Where(a=>a.Battle!=null).OrderBy(a=>a.Code switch
        {
            "O10" or "S09" or "S12"=>0,
            "S02" or "T01" or "O03"=>1,
            "O04" or "O02" or "P08"=>2,
            _=>3
        }).ThenByDescending(a=>a.Battle!.Floor).DistinctBy(a=>a.Battle!.Id).ToList();
        if(candidates.Count==0)yield break;
        yield return candidates[0];
        var next=candidates.Skip(1).FirstOrDefault(a=>a.Code[0]!=candidates[0].Code[0])??candidates.ElementAtOrDefault(1);
        if(next!=null)yield return next;
    }

    internal IReadOnlyList<Accolade> Players { get { ReadPlayers();return players; } }
    internal IReadOnlyList<Accolade> Pairs { get { ReadPlayers();return pairs; } }
    internal IReadOnlyDictionary<string,List<Accolade>> Relics { get { ReadRelics();return relics; } }
    internal IReadOnlyDictionary<DeckContributions,List<Accolade>> Cards { get { ReadCards();return cards; } }

    internal IEnumerable<Accolade> ForCard(DeckCardRow row) => Cards
        .Where(k=>k.Key.Row.Origin==row.Origin && k.Key.Row.BattleId==row.BattleId &&
            (row.Origin!="deck" || (row.Count>0)==(k.Key.Row.Count>0)) &&
            CardIdentity.SameDefinition(k.Key.Row,row) &&
            (row.GeneratedCreator.Length==0 || row.GeneratedCreator==k.Key.Row.GeneratedCreator) &&
            (row.GenerationSource.Length==0 || row.GenerationSource==k.Key.Row.GenerationSource))
        .SelectMany(k=>k.Value).Where(a=>a.PlayedLevel==null || a.PlayedLevel==row.UpgradeLevel);

    private static decimal? Share(decimal value,decimal total)=>total>0?100m*value/total:null;

    private sealed class Fight
    {
        internal readonly BattleReport Battle;
        internal readonly PlayerReport Player;
        internal readonly Dictionary<string,PlayerScore> Scores;
        internal readonly List<CardPlayReport> Plays;
        internal readonly List<TeamSupportEvent> Team;
        internal readonly List<CombatRound> Rounds;
        internal readonly Dictionary<string,decimal> Entries;
        private Dictionary<string,List<StatEntry>>? relics;
        internal Dictionary<string,List<StatEntry>> Relics=>relics??=RelicProjection.Entries(Battle,Player.Id);
        internal readonly List<HitReport> Direct;
        internal readonly decimal Total;
        internal decimal Damage=>Scores[Player.Id].Dealt;
        internal decimal Average=>Total/Scores.Count;
        internal decimal Metric(string key)=>Entries.GetValueOrDefault(key);
        internal int? MaxHp(string id)=>Rounds.FirstOrDefault(r=>r.Number==1)?.StartingVitals.GetValueOrDefault(id)?.MaxHp;
        internal decimal? HealthShare(decimal value,string id)=>Share(value,MaxHp(id)??0);

        internal Fight(IReportQuery query,BattleReport battle,string owner)
        {
            Battle=battle;
            Player=battle.Players.First(p=>p.Id==owner);
            Scores=query.PlayerScores(battle.Entries);
            foreach(var p in battle.Players)Scores.TryAdd(p.Id,default);
            foreach(var id in Scores.Keys.Where(id=>!battle.Players.Exists(p=>p.Id==id)).ToList())Scores.Remove(id);
            Total=Scores.Values.Sum(s=>s.Dealt);
            Plays=battle.Plays.Where(p=>p.PlayerId==owner && p.Id.Length>0).DistinctBy(p=>p.Id).ToList();
            Team=TeamSupportHistory.Read(battle).Where(e=>e.GiverId!=e.RecipientId &&
                !CommandSource.IsAccount(e.GiverId) && !CommandSource.IsAccount(e.RecipientId) &&
                (e.GiverId==owner || e.RecipientId==owner)).ToList();
            Rounds=(battle.Rounds??[]).OrderBy(r=>r.Number).ToList();
            if(Rounds.Where((r,i)=>r.Partial || r.Number!=i+1).Any())Rounds.Clear();
            Entries=battle.Entries.Where(e=>e.PlayerId==owner).GroupBy(e=>e.Metric)
                .ToDictionary(g=>g.Key,g=>g.Sum(e=>e.Amount));
            Direct=battle.Hits.Where(h=>h.PlayerId==owner && h.DamageOwners.Count==0 &&
                h.Blocked+h.HpLoss>0 && h.PlayId.Length>0 && RoomContributions.IsCard(h.Source) &&
                DetailGroups.IsDirectCardHit(h,owner,h.Source)).ToList();
        }
    }
}
