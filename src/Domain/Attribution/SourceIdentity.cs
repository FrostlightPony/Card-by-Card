using System;

namespace CombatStatistics.Core;

// Keep source resolution independent of the page that consumes an archived effect.
internal static class SourceIdentity
{
    private const string ModPrefix="MOD_MECHANIC.";
    internal static string ModMechanic(string id)=>ModPrefix+id;
    internal static string? ModId(string source)=>source.Length>ModPrefix.Length &&
        source.StartsWith(ModPrefix,StringComparison.Ordinal)?source[ModPrefix.Length..]:null;

    internal static bool Known(string? source)=>!string.IsNullOrEmpty(source) && source!="UNKNOWN";

    internal static string CanonicalRelic(string id)
    {
        if(id.StartsWith("RELIC.",StringComparison.OrdinalIgnoreCase) || id.StartsWith("RELIC:",StringComparison.OrdinalIgnoreCase))
            return "RELIC."+id[6..];
        return id.IndexOfAny(['.',':'])<0?"RELIC."+id:id;
    }

    internal static string? Relic(BattleReport battle,string player,string source)
    {
        if(!Known(source))return null;
        if(source.StartsWith("RELIC.",StringComparison.OrdinalIgnoreCase) || source.StartsWith("RELIC:",StringComparison.OrdinalIgnoreCase))
            return CanonicalRelic(source);
        var definition=battle.Sources.Find(s=>s.PlayerId==player && s.Id==source);
        if(definition!=null)
        {
            if(definition.Kind=="relic")return CanonicalRelic(source);
            // An ambiguous power remains its own source. Its measured per-hit shares
            // can still identify specific relics, even in older archives.
            if(!battle.JoinedMidCombat && definition is {Kind:"power",OriginRelicIds.Count:1,OriginCardIds.Count:0,HasOtherPowerOrigin:false})
                return CanonicalRelic(definition.OriginRelicIds[0]);
            return null;
        }
        var relic=battle.Players.Find(p=>p.Id==player)?.Relics.Find(r=>r.ModelId==source || CanonicalRelic(r.ModelId)==CanonicalRelic(source));
        return relic==null?null:CanonicalRelic(relic.ModelId);
    }

    internal static string CardSource(BattleReport battle,string player,string source)
    {
        if(!source.StartsWith("POWER.",StringComparison.OrdinalIgnoreCase)) return source;
        var definition=battle.Sources.Find(s=>s.PlayerId==player && s.Id==source);
        return definition is { OriginCardIds.Count:1,OriginRelicIds.Count:0,HasOtherPowerOrigin:false }
            ? definition.OriginCardIds[0]:source;
    }
}
