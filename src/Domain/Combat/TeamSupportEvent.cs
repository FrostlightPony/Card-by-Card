namespace CombatStatistics.Core;

public sealed class TeamSupportEvent
{
    internal const string ExtraHpLoss = "extraHpLoss";

    internal string? ContributionMetric => Kind switch
    {
        "bonusDamage"=>"bonus","equivalentBlock"=>"damagePrevented","block"=>"blockGained",
        "prevented"=>"blockAbsorbed","cardCreated"=>"generated","buff" when Subject.Length>0=>"buff:"+Subject,
        OrbChannels.Kind when Subject.Length>0=>OrbChannels.Metric(Subject),
        "draw" or "energy" or "stars" or "summon" or "heal" or "cardGiven" or "legacyPrevented"=>Kind,
        _ when EffectMetrics.IsGain(Kind)=>Kind,
        _=>null
    };

    internal bool IsRecorded => Amount>0 && !string.IsNullOrEmpty(GiverId) && !string.IsNullOrEmpty(RecipientId) &&
        (CommandSource.Issuer(GiverId)!=RecipientId || Kind==ExtraHpLoss);

    public string GiverId { get; set; } = "";
    public string RecipientId { get; set; } = "";
    public string Source { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Subject { get; set; } = "";
    public string SourcePlayId { get; set; } = "";
    // Present when a later play cashed out stacks provided by the source play.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? TriggerPlayId { get; set; }
    public string EnemyId { get; set; } = "";
    // One-based index in this battle's outgoing hits. Older records omit it.
    public int HitNumber { get; set; }
    public decimal Amount { get; set; }
    public int Round { get; set; }
    public string Pile { get; set; } = "";
    public DeckCardSnapshot? Card { get; set; }
    public DeckCardSnapshot? SourceCard { get; set; }
}
