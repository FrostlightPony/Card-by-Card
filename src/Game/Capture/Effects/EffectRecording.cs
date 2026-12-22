using CombatStatistics.Core;

namespace CombatStatistics.Game;

public static partial class GameCapture
{
    // The aggregate and the cross-player detail must share the same origin,
    // recipient, trigger and amount. A missing provider cannot receive team credit.
    internal static void RecordBenefit(EffectOrigin origin,CardEffect effect,decimal amount,string? recipient,
        string subject="")
    {
        if(Current==null || amount<=0)return;
        bool known=origin.PlayerId.Length>0 && SourceIdentity.Known(origin.Source);
        if(!known && recipient!=null)
            origin=origin with {PlayerId=recipient,Source="UNKNOWN",PlayId=""};
        recorder.Record(Current,new(origin,effect,amount,recipient));
        if(!known || recipient==null || origin.PlayerId==recipient)return;
        string kind=effect.Metric;
        if(OrbChannels.IsMetric(kind))
        {
            subject=OrbChannels.Subject(kind);
            kind=OrbChannels.Kind;
        }
        else if(EffectMetrics.IsBuff(kind))kind="buff";
        TeamSupportCapture.RecordTeam(origin.PlayerId,recipient,origin.Source,kind,amount,subject,
            origin.PlayId,triggerPlayId:origin.TriggerPlayId);
    }

    internal static void RecordEffect(string player, string source, string trigger, string metric, decimal amount,
        string triggerOwner = "", string play = "", string triggerPlay = "",
        EffectTiming timing = EffectTiming.Unspecified, string? recipient = null,string? sourceInstanceId=null)
    {
        if (Current == null) return;
        var origin = new EffectOrigin(player, source, play, triggerOwner, trigger, triggerPlay, sourceInstanceId);
        recorder.Record(Current, new(origin, new CardEffect(metric, timing), amount, recipient));
    }
}
