namespace CombatStatistics.Core;

/// <summary>The provider and the triggering play can belong to different players.</summary>
internal readonly record struct EffectOrigin(string PlayerId, string Source, string PlayId,
    string TriggerPlayerId, string Trigger, string TriggerPlayId, string? SourceInstanceId=null)
{
    // An applying play and the play that settles the effect can differ. Select
    // the whole trigger together, including a deliberately unknown play ID.
    internal static EffectOrigin FromHit(HitReport hit,Contribution? share=null)
    {
        var origin=share is {Trigger.Length:>0} ? From(share) :
            new(share?.PlayerId??hit.PlayerId,share?.Source??hit.Source,share?.PlayId??hit.PlayId,
                hit.TriggerPlayerId,hit.Trigger,hit.TriggerPlayId,share==null?hit.SourceInstanceId:share.SourceInstanceId);
        return origin.Trigger.Length>0 && origin.TriggerPlayerId.Length==0
            ? origin with { TriggerPlayerId=origin.PlayerId } : origin;
    }

    internal bool HasSeparateTrigger(string? mappedSource=null) =>
        Trigger.Length>0 && (Trigger!=(mappedSource??Source) || TriggerPlayerId!=PlayerId ||
            PlayId.Length>0 && TriggerPlayId.Length>0 && PlayId!=TriggerPlayId);

    internal static EffectOrigin From(Contribution part,string triggerOwner="",string trigger="",string triggerPlay="") =>
        trigger.Length>0
            ?new(part.PlayerId,part.Source,part.PlayId,triggerOwner,trigger,triggerPlay,part.SourceInstanceId)
            :new(part.PlayerId,part.Source,part.PlayId,part.TriggerPlayerId,part.Trigger,part.TriggerPlayId,part.SourceInstanceId);
}
