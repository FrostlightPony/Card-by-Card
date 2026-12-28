using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// Grouping belongs to the report. Never coalesce the underlying plays, hits, sources or saved cards.
internal static class CardPerformance
{
    internal sealed record PlayedSource(DeckCardRow Row,int Plays,decimal Created);

    // Old Block bonuses may identify the card but not its play. Show the plays from
    // those fights as context only. Never distribute their total by play count.
    internal static List<PlayedSource> SharedBlockSources(UtilitySource source,List<UtilityEffect> effects,
        IEnumerable<DeckContributions> cards)
    {
        if(source.Variant!=null || !source.Id.StartsWith("CARD.",System.StringComparison.Ordinal))return [];
        var fights=effects.Where(e=>e.Source==source && e.PlayId.Length==0 &&
            e.Metric is "blockBonus" or "blockBonusAbsorbed").Select(e=>e.Battle).ToHashSet();
        if(fights.Count==0)return [];
        var rows=cards.Select(c=>c.Row).Where(r=>r.CardId==source.Id && r.Origin is "generated" or "deck")
            .Select(r=>new PlayedSource(r,r.Played.Count(p=>fights.Contains(p.Battle)),
                r.CreationDetails.Where(d=>fights.Contains(d.Battle)).Sum(d=>d.Count)))
            .Where(s=>s.Plays>0).OrderBy(s=>s.Row.Origin=="deck"?0:1).ToList();
        return rows.Count>1?rows:[];
    }

    internal readonly record struct Family(string Model,string Mod,CardIdentity.FaceKey? Definition);

    internal static Family Identity(DeckCardRow row)
    {
        if(!row.ExternalModel && row.UpgradeLevel>=0)return new(row.CardId,"",null);
        if(row.UpgradeFamily is {} upgraded)return new(row.CardId,row.SourceMod??"",upgraded);
        var identity=!row.AmbiguousFace && row.OriginalFace is {} original && row.DefinitionId==null
            ?original:CardIdentity.Definition(row);
        return new(row.CardId,row.SourceMod??"",identity);
    }

    internal static string Origin(DeckCardRow row,string owner)
    {
        if(row.Origin=="deck")return "deck";
        if(row.GeneratedCreator.StartsWith("transfer:"))return "transfer";
        if(row.GeneratedCreator=="player:"+owner)return "created";
        if(row.GeneratedCreator.StartsWith("player:"))return "gift";
        return "other";
    }

    internal static string Peer(DeckCardRow row,string owner)=>Origin(row,owner) switch
    {
        "transfer"=>row.GeneratedCreator["transfer:".Length..],
        "gift"=>row.GeneratedCreator["player:".Length..],
        _=>""
    };

    internal static int? HeldTurns(IEnumerable<DeckCardRow> cards)
    {
        int total=0;
        HashSet<(BattleReport,GeneratedCardReport)>? counted=null;
        foreach(var row in cards)
        {
            if(row.Origin is not ("deck" or "generated") || row.TurnsUncertain || row.MissingGeneratedTurns!=null ||
                row.Origin=="deck" && row.IsFallback || row.SourceIndices.Keys
                .Any(b=>b.JoinedMidCombat || b.TurnCaptureVersion<=0))return null;
            if(row.Played.Any(e=>!row.Turns.ContainsKey(e.Battle)))return null;
            total+=row.CopyTurns;
            // Different played faces of one generated instance share its lifetime.
            if(row.GeneratedCopyTurns!=null)
                foreach(var (copy,turns) in row.GeneratedCopyTurns)
                    if((counted??=[]).Add(copy))total+=turns;
        }
        return total>0?total:null;
    }

    internal static decimal? Rate(decimal amount,int? denominator)=>denominator is >0?amount/denominator.Value:null;
}
