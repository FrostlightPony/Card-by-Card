using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace CombatStatistics.Core;

public readonly record struct TurnSpan(int First,int Last)
{
    internal static bool Include(List<TurnSpan> spans,int round)
    {
        if(spans.Count==0 || round>spans[^1].Last+1)spans.Add(new(round,round));
        else if(round==spans[^1].Last+1)spans[^1]=spans[^1] with {Last=round};
        else return false;
        return true;
    }

    internal static int Count(IEnumerable<TurnSpan> spans)
    {
        int count=0, last=0;
        foreach(var span in spans.OrderBy(s=>s.First))
        {
            count+=Math.Max(0,span.Last-Math.Max(span.First-1,last));
            last=Math.Max(last,span.Last);
        }
        return count;
    }
}

public sealed class CardTurnHistory
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int PlayableDraws {get;set;}
    public List<TurnSpan> Turns { get; set; } = [];
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<CardDefinitionTurns>? Definitions { get; set; }
    // A card added and removed in one fight can be absent from both deck snapshots.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public DeckCardSnapshot? RemovedFace { get; set; }

    internal bool RecordDefinition(DeckCardSnapshot face,int round)
    {
        Definitions??=[];
        var definition=Definitions.Find(d=>CardIdentity.SameDefinition(d.Face,face));
        if(definition==null)
        {
            definition=new CardDefinitionTurns {Face=face};
            Definitions.Add(definition);
        }
        return TurnSpan.Include(definition.Turns,round);
    }
}

public sealed class CardDefinitionTurns
{
    public required DeckCardSnapshot Face { get; set; }
    public List<TurnSpan> Turns { get; set; } = [];
}

internal static class TurnRates
{
    private static bool Recorded(BattleReport battle) => battle.TurnCaptureVersion>0 && !battle.JoinedMidCombat;

    internal static int? Team(IReadOnlyList<BattleReport> battles) =>
        battles.Any(b=>!Recorded(b))?null:battles.Sum(b=>TurnSpan.Count(b.TeamTurns??[]));

    internal static List<TurnSpan>? Player(BattleReport battle,PlayerReport player)
    {
        if(!Recorded(battle))return null;
        if(player.EligibleTurns!=null)return player.EligibleTurns;
        // Older captures recorded the same eligibility on each permanent copy.
        // A teammate's turn alone is never evidence that the recipient could act.
        if(battle.Players.Count==1 && battle.TeamTurns!=null)return battle.TeamTurns;
        if(player.DeckTurns is not {Count:>0})return null;
        return player.DeckTurns.Values.SelectMany(history=>history.Turns).Distinct().ToList();
    }

    internal static int? Card(IReadOnlyList<BattleReport> battles,string owner,IEnumerable<DeckCardRow> matches)
    {
        var rows=matches.ToList();
        var relevant=battles.Where(b=>b.Players.Any(p=>p.Id==owner)).ToList();
        if(relevant.Any(b=>!Recorded(b)))return null;
        if(rows.Any(r=>r.TurnsUncertain || r.Origin is not ("deck" or "generated") && (r.Plays>0 || r.Damage!=0)))
            return null;
        // Another copy's turns cannot fill a gap in a played permanent card's history.
        if(rows.Any(r=>r.Origin=="deck" && r.Played.Any(p=>!r.Turns.ContainsKey(p.Battle) && relevant.Contains(p.Battle))))
            return null;
        if(rows.Any(r=>r.Origin=="generated" && (r.Turns.Count==0 ||
            relevant.Any(b=>r.MissingGeneratedTurns?.Contains(b)==true))))return null;
        return relevant.Sum(b=>TurnSpan.Count(rows.SelectMany(r=>r.Turns.GetValueOrDefault(b)??[])));
    }
}
