using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// Grouping belongs to the report. Never coalesce the underlying plays, hits, sources or saved cards.
internal static class CardPerformance
{
    internal sealed record PlayedSource(DeckCardRow Row,int Plays,decimal Created);

    internal readonly record struct PlaySummary(int? Count,bool EffectsKnown);

    // A recorded play survives gaps. Zero plays and an absence of effects each need evidence.
    internal static PlaySummary SummarizePlays(IEnumerable<DeckCardRow> cards,bool rangeIncomplete,BattleReport? current)
    {
        int count=0;
        bool complete=!rangeIncomplete, effectsKnown=true;
        foreach(var row in cards)
        {
            count+=row.Plays;
            if(row.FamilyOnly || row.IsFallback || row.SourceIndices.Count==0)complete=false;
            foreach(var battle in row.SourceIndices.Keys)
            {
                if(!FollowUpPlays.TrackedThroughNow(battle,current))complete=false;
                // Legacy reports may have only aggregate plays. Replay tracking also records
                // individual plays, so a complete fight can legitimately have none.
                if(battle.Plays.Count==0 && !ReferenceEquals(battle,current) &&
                    (battle.ReplayCaptureVersion<=0 || battle.Entries.Exists(e=>e.Metric=="plays" && e.Amount>0)))
                    complete=false;
                if(battle.UtilityCaptureVersion<=0)effectsKnown=false;
            }
        }
        return new(count>0 || complete?count:null,complete && effectsKnown);
    }

    // Old Block bonuses may identify the card but not its play. Show the plays from
    // those fights as context only. Never distribute their total by play count.
    internal static List<PlayedSource> SharedBlockSources(UtilitySource source,List<UtilityEffect> effects,
        IEnumerable<DeckContributions> cards)
    {
        if(source.Variant!=null || !source.Id.StartsWith("CARD.",System.StringComparison.Ordinal))return [];
        var fights=effects.Where(e=>e.Source==source && e.PlayId.Length==0 &&
            e.Metric is "blockBonus" or "blockBonusAbsorbed").Select(e=>e.Battle).ToHashSet();
        if(fights.Count==0)return [];
        var rows=cards.Select(c=>c.Row).Where(r=>r.CardId==source.Id && r.TracksTurns)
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
        if(row.FromConsole)return "console";
        if(row.Origin is "deck" or "combatTransform" or "combatAdded")return row.Origin;
        if(row.GeneratedCreator.StartsWith("transfer:"))return "transfer";
        if(row.GeneratedCreator=="player:"+owner || row.GeneratedCreator=="mechanism")return "created";
        if(row.GeneratedCreator.StartsWith("player:"))return "gift";
        return "other";
    }

    internal static string Peer(DeckCardRow row,string owner)=>Origin(row,owner) switch
    {
        "transfer"=>row.GeneratedCreator["transfer:".Length..],
        "gift" or "combatTransform" or "combatAdded" when row.GeneratedCreator.StartsWith("player:") &&
            row.GeneratedCreator!="player:"+owner=>row.GeneratedCreator["player:".Length..],
        _=>""
    };

    internal static int? HeldTurns(IEnumerable<DeckCardRow> cards)
    {
        int total=0;
        HashSet<DeckCardRow.TemporaryCopy>? counted=null;
        foreach(var row in cards)
        {
            if(!row.TracksTurns || row.TurnsUncertain ||
                row.Origin=="deck" && row.IsFallback || row.SourceIndices.Keys
                .Any(b=>b.JoinedMidCombat || b.TurnCaptureVersion<=0))return null;
            if(row.Played.Any(e=>!row.Turns.ContainsKey(e.Battle)))return null;
            total+=row.CopyTurns;
            // Different played faces of one temporary instance share its lifetime.
            if(row.TemporaryCopies==null)continue;
            foreach(var copy in row.TemporaryCopies)
            {
                if(copy.HeldTurns is not int turns)return null;
                if((counted??=[]).Add(copy))total+=turns;
            }
        }
        return total>0?total:null;
    }

    internal static decimal? Rate(decimal amount,int? denominator)=>denominator is >0?amount/denominator.Value:null;
}
