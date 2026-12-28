using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal static class GeneratedOutcomes
{
    internal const string AutoPrefix="autoPlayOutcome:";
    internal const string ReplayPrefix="replayOutcome:";
    internal static bool IsReplayOutcome(string metric)=>metric.StartsWith(ReplayPrefix,StringComparison.Ordinal);
    internal static bool IsExtraPlayOutcome(string metric)=>metric.StartsWith(AutoPrefix,StringComparison.Ordinal) || IsReplayOutcome(metric);
    private const string Prefix="generatedOutcome:";
    private const string TransformPrefix="transformedOutcome:";
    internal static string Metric(string metric)=>Prefix+metric;
    internal static string TransformMetric(string metric)=>TransformPrefix+metric;
    internal static bool IsCreatedOutcome(string metric)=>metric.StartsWith(Prefix,StringComparison.Ordinal);
    internal static bool IsTransformedOutcome(string metric)=>metric.StartsWith(TransformPrefix,StringComparison.Ordinal);
    internal static DeckCardSnapshot? CreatedFace(GeneratedCardReport card)=>
        card.FinalCard is {} final && final.CardId==card.CardId &&
        (card.InstanceId.Length==0 || final.InstanceId==card.InstanceId)?final:card.Card;
    internal static string? OriginalMetric(string metric) =>
        IsReplayOutcome(metric)?metric[ReplayPrefix.Length..]:metric.StartsWith(AutoPrefix,StringComparison.Ordinal)?metric[AutoPrefix.Length..]:
        IsCreatedOutcome(metric)?metric[Prefix.Length..]:IsTransformedOutcome(metric)?metric[TransformPrefix.Length..]:null;

    // Usage and settled results must follow exactly the same replacement and ownership rules.
    internal static Dictionary<(string Owner,string Play),(GeneratedCardReport? Created,CardChangeReport? Transformed)>
        LinkedPlays(BattleReport battle,string creator)
    {
        var origins=battle.GeneratedCards.Where(g=>g.PlayerId==creator && GeneratedCardHistory.CreatorGroup(g)!="enemy" && g.Amount>0 && g.Source.Length>0 &&
            (g.InstanceId.Length>0 || g.Card?.InstanceId.Length>0 || g.Card?.RunInstanceId.Length>0))
            .ToList();
        var transformed=battle.CardChanges.Where(c=>c.Metric=="cardTransformed" && c.Before!=c.After &&
            c.RecipientId.Length>0 && c.Card.InstanceId.Length>0 && c.BeforeCard is {} before &&
            before.InstanceId!=c.Card.InstanceId)
            .ToLookup(c=>(c.RecipientId,c.Card.InstanceId));
        if(origins.Count==0 && !transformed.Any(g=>g.Any(c=>c.PlayerId==creator)))return new();

        var byInstance=new Dictionary<(string Owner,string Instance),GeneratedCardReport?>();
        foreach(var origin in origins)
        {
            string recipient=origin.RecipientId.Length>0?origin.RecipientId:creator;
            Index(recipient,origin.InstanceId,origin);
            IndexFace(recipient,origin.Card,origin);
            IndexFace(recipient,origin.FinalCard,origin);
        }

        var plays=new Dictionary<(string Owner,string Play),(GeneratedCardReport? Created,CardChangeReport? Transformed)>();
        foreach(var play in battle.Plays.Where(p=>p.Id.Length>0))
        {
            // Transformations preserve the run identity but replace the combat instance.
            // Only the replacement receives the new attribution, even across repeated transforms.
            var replacements=transformed[(play.PlayerId,play.InstanceId)];
            if(replacements.LastOrDefault() is {} change)
            {
                if(change.PlayerId==creator)plays[(play.PlayerId,play.Id)]=(null,change);
                continue;
            }
            var origin=Find(play.PlayerId,play.InstanceId)??Find(play.PlayerId,play.Card?.InstanceId??"")
                ??Find(play.PlayerId,play.Card?.RunInstanceId is {Length:>0} run?"run:"+run:"");
            if(origin!=null)plays[(play.PlayerId,play.Id)]=(origin,null);
        }

        return plays;

        void Index(string recipient,string id,GeneratedCardReport origin)
        {
            if(id.Length==0)return;
            var key=(recipient,id);
            if(!byInstance.TryAdd(key,origin) && byInstance[key] is {} earlier &&
                (earlier.Source!=origin.Source || earlier.PlayId!=origin.PlayId))byInstance[key]=null;
        }
        void IndexFace(string recipient,DeckCardSnapshot? face,GeneratedCardReport origin)
        {
            if(face==null)return;
            Index(recipient,face.InstanceId,origin);
            if(face.RunInstanceId.Length>0)Index(recipient,"run:"+face.RunInstanceId,origin);
        }
        GeneratedCardReport? Find(string recipient,string id)=>byInstance.GetValueOrDefault((recipient,id));
    }

    internal static IEnumerable<UtilityEffect> Read(BattleReport battle,string creator,
        Func<string,IEnumerable<UtilityEffect>> observedEffects,BattleReportIndex? index=null)
    {
        var linked=LinkedPlays(battle,creator);
        index??=new BattleReportIndex(battle);
        var targets=battle.Plays.Where(p=>linked.ContainsKey((p.PlayerId,p.Id)));
        foreach(var outcome in PlayOutcomes.Read(battle,targets,observedEffects,PlayLink.Created))
        {
            var play=outcome.Play;
            var origin=linked[(play.PlayerId,play.Id)];
            var change=origin.Transformed;
            string source=change?.Source??origin.Created!.Source;
            string playId=change?.PlayId??origin.Created!.PlayId;
            string id=RelicProjection.Id(battle,creator,source)??DeckProjection.CardSource(battle,creator,source);
            var face=change?.SourceCard??index.Face(creator,playId,id);
            yield return new(battle,UtilitySource.For(creator,id,face),source,
                change==null?Metric(outcome.Metric):TransformMetric(outcome.Metric),outcome.Amount,
                change?.Trigger??origin.Created!.Trigger,creator,playId,"",Generated:origin.Created,Change:change,
                RecordedRound:outcome.Round,OutcomeHit:outcome.Hit,OutcomeShare:outcome.Share,OutcomePlay:play,
                OutcomeActivationId:outcome.Activation,ChargePart:outcome.Charge,OutcomeBlock:outcome.Block);
        }

    }
}
