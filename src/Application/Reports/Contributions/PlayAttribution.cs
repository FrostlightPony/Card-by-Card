using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// A play has at most one immediate provider. Do not recursively resolve that
// provider's own play. Moving a card does not create a new origin.
internal static class PlayAttribution
{
    internal readonly record struct Source(string Owner,string Id,string Play,string Instance="");
    internal readonly record struct Link(Source Provider,string Kind);
    internal static string Kind(GeneratedCardReport g)=>g.CreatedThroughForge?"own":
        g.CopiedFrom!=null?"copied":"created";

    internal static Dictionary<(string,string,string),Link> Index(BattleReport battle)
    {
        var links=new Dictionary<(string,string,string),Link>();
        var conflicts=new HashSet<(string,string,string)>();
        var played=battle.Plays.Where(p=>p.Id.Length>0).ToLookup(p=>(p.PlayerId,p.Id));
        var legacyForges=battle.GeneratedSourceCaptureVersion<2
            ?battle.Entries.Where(e=>e.Metric=="forge").Select(e=>(e.PlayerId,e.Source)).ToHashSet():null;
        foreach(var creator in battle.GeneratedCards.Select(g=>g.PlayerId).Where(id=>id.Length>0).Distinct())
            foreach(var (key,origin) in GeneratedOutcomes.LinkedPlays(battle,creator))
            {
                if(origin.Created is not {} g || !SourceIdentity.Known(g.Source) || g.CreatedThroughForge)continue;
                if(played[key].Count()!=1)continue;
                var playKey=(key.Owner,key.Play,played[key].First().CardId);
                // Earlier archives do not distinguish a forged creation from
                // another creation by the same effect. Keep its base unassigned.
                var provider=legacyForges?.Contains((creator,g.Source))==true && g.CopiedFrom==null
                    ?new Source(creator,"UNKNOWN",""):new Source(creator,g.Source,g.PlayId,g.SourceInstanceId??"");
                if(!links.TryAdd(playKey,new(provider,Kind(g))))conflicts.Add(playKey);
            }
        foreach(var key in conflicts)links.Remove(key);
        foreach(var (change,play) in ExtraPlay.Confirmed(battle))
            links[(play.PlayerId,play.Id,play.CardId)]=new(new(change.PlayerId,change.Source,change.SourcePlayId,
                change.SourceCard?.InstanceId??""),change.Metric=="cardReplayed"?"replay":"auto");
        return links;
    }

    internal static (Source Provider,string Kind) Resolve(Dictionary<(string,string,string),Link> links,Source source,string kind)
    {
        if(source.Play.Length>0 && links.TryGetValue((source.Owner,source.Play,source.Id),out var link))
            return (link.Provider,link.Kind);
        return (source,kind);
    }
}
