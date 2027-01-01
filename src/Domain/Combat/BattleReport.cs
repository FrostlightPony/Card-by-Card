using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace CombatStatistics.Core;

public sealed class BattleReport : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        RestoreSegmentHealth();
        RestoreWaterfallHealth();
        GeneratedCardHistory.Restore(this);
        TeamSupportHistory.RestorePotionOwner(this);
    }
    // Legacy reports counted the segment's initial HP reassignment as an unowned hit.
    // Only repair the identifiable opening clamp. Later hits are referenced by 1-based number.
    private void RestoreSegmentHealth()
    {
        if(EncounterId!="DECIMILLIPEDE_ELITE" || JoinedMidCombat || !Completed)return;
        while(Hits.Count>0 && Hits[0] is {Round:1,Source:"UNKNOWN",PlayerId:"",PlayId:"",Trigger:"",
            Blocked:0,HpLoss:>0,Raw:null,Modified:null,TargetHpAfter:>0,DamageOwners.Count:0,
            Contributions.Count:0,Steps.Count:0} first && first.TargetHpAfter==first.TargetMaxHp &&
            Enemies.Exists(e=>e.Id==first.TargetId && e.MaxHp==first.TargetHpAfter && EnemyReport.IsSegment(e.ModelId)))
        {
            if(!RemoveUnownedHit(0))return;
        }
    }

    // After defeat the giant gets a temporary HP pool, then kills itself.
    // Keep actual hits during the countdown. Only its final reset is not damage.
    internal void RestoreWaterfallHealth()
    {
        const int temporaryHp=999_999_999;
        if(EncounterId!="WATERFALL_GIANT_BOSS" || JoinedMidCombat || !Completed)return;
        var giant=Enemies.Find(e=>e.ModelId=="MONSTER.WATERFALL_GIANT" && e.MaxHp==temporaryHp && e.CurrentHp==0);
        if(giant==null)return;
        if(EnemyHpChanges?.FindLast(c=>c.TargetId==giant.Id) is {After:0,MaxHp:temporaryHp} &&
            Hits.FindLast(h=>h.TargetId==giant.Id && h.TargetHpAfter==0 && h.TargetMaxHp is >0 and <temporaryHp)
                ?.TargetMaxHp is int original)
        {
            giant.MaxHp=original;
            return;
        }
        int last=Hits.FindLastIndex(h=>h.TargetId==giant.Id);
        if(last<1 || Hits[last] is not {Source:"UNKNOWN",PlayerId:"",PlayId:"",Trigger:"",TriggerPlayerId:"",
            TriggerPlayId:"",Blocked:0,HpLoss:>0,Raw:null,Modified:null,TargetHpAfter:0,TargetMaxHp:temporaryHp,
            DamageOwners.Count:0,Contributions.Count:0,Steps.Count:0} reset)return;
        decimal before=reset.HpLoss;
        for(int i=last-1;i>=0;i--)
        {
            var hit=Hits[i];
            if(hit.TargetId!=giant.Id)continue;
            if(hit.TargetMaxHp==temporaryHp)
            {
                if(hit.TargetHpAfter!=before)return;
                before+=hit.HpLoss;
                continue;
            }
            if(hit.TargetHpAfter==0 && hit.TargetMaxHp is >0 and <temporaryHp &&
                before==temporaryHp && RemoveUnownedHit(last))giant.MaxHp=hit.TargetMaxHp.Value;
            return;
        }
    }

    private bool RemoveUnownedHit(int index)
    {
        if(TeamSupport.Exists(e=>e.HitNumber==index+1))return false;
        var hit=Hits[index];
        var entry=Entries.Find(e=>e.Metric=="damage" && e.Source=="UNKNOWN" && e.PlayerId=="" &&
            e.Trigger=="" && e.PlayId=="" && e.TriggerPlayerId=="" && e.TriggerPlayId=="" && e.Amount>=hit.HpLoss);
        if(entry==null)return false;
        entry.Amount-=hit.HpLoss;
        if(entry.Amount==0)Entries.Remove(entry);
        Hits.RemoveAt(index);
        foreach(var effect in TeamSupport)
            if(effect.HitNumber>index+1)effect.HitNumber--;
        return true;
    }

    public string Id { get; set; } = "";
    public string AttemptId { get; set; } = "";
    public bool JoinedMidCombat { get; set; }
    public string Name { get; set; } = "";
    public string EncounterId { get; set; } = "";
    public string BattleKind { get; set; } = "";
    public int Floor { get; set; }
    public string RouteNodeId { get; set; } = "";
    public int? RouteRoomIndex { get; set; }
    public bool Completed { get; set; }
    public List<PlayerReport> Players { get; set; } = new();
    public List<EnemyReport> Enemies { get; set; } = new();
    public List<StatEntry> Entries { get; set; } = new();
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string,string>? ResourceNames { get; set; }
    public int PotionCaptureVersion { get; set; }
    public List<PotionUseReport> PotionUses { get; set; } = new();
    public List<CardChoiceReport> CardChoices { get; set; } = new();
    public List<PotionGainReport> PotionGains { get; set; } = new();
    public List<SourceReport> Sources { get; set; } = new();
    public List<HitReport> Hits { get; set; } = new();
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<EnemyHpChange>? EnemyHpChanges { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CommandVisit? CommandEnd {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<CommandPowerChange>? CommandPowers {get;set;}
    public List<CardPlayReport> Plays { get; set; } = new();
    public List<GeneratedCardReport> GeneratedCards { get; set; } = new();
    public List<CardChangeReport> CardChanges { get; set; } = new();
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int ReplayCaptureVersion { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int RetentionCaptureVersion { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<HandRetentionReport>? Retentions { get; set; }
    public int OrbCaptureVersion { get; set; }
    public List<OrbInstanceReport> Orbs { get; set; } = new();
    public List<OrbActivationReport> OrbActivations { get; set; } = new();
    public List<OrbSlotChangeReport> OrbSlotChanges { get; set; } = new();
    public int GeneratedSourceCaptureVersion { get; set; }
    public int UtilityCaptureVersion { get; set; }
    public int TeamSupportCaptureVersion { get; set; }
    public int TeamCardCaptureVersion { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool TracksCardDamage { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int TurnCaptureVersion { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<TurnSpan>? TeamTurns { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<CombatRound>? Rounds { get; set; }
    public List<TeamSupportEvent> TeamSupport { get; set; } = new();
    // Zero identifies reports from releases that did not observe exhausts.
    public int ExhaustCaptureVersion { get; set; }
    public List<ExhaustReport> Exhausts { get; set; } = new();
    public List<EffectBalance> Balances { get; set; } = new();
}

public sealed class PlayerReport
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CombatLife? Life { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string CharacterId { get; set; } = "";
    public bool UsesCharacterName { get; set; }
    public PlayerVitals? Vitals { get; set; }
    public List<RelicReport> Relics { get; set; } = new();
    public List<DeckCardSnapshot>? StartingDeck { get; set; }
    public List<DeckCardSnapshot>? Deck { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string,CardTurnHistory>? DeckTurns { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<TurnSpan>? EligibleTurns { get; set; }
}

public sealed record PlayerVitals(int Hp,int MaxHp,int Gold);

// Round snapshots cannot distinguish damage followed by healing from an untouched turn.
public sealed class CombatLife
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<CommandHealthChange>? Commands {get;set;}
    public int Lost {get;set;}
    public int Healed {get;set;}
    public int DeathsPrevented {get;set;}
    public List<int> RevivedRounds {get;set;} = new();
}

public sealed record CommandHealthChange(string Issuer,string Command,int? Round,int Before,int After)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CommandVisit? CommandAction {get;set;}
}

// Health transitions without a matching damage result. Never add these to damage or hit counts.
public sealed record EnemyHpChange(string TargetId,int? Round,int Before,int After,int MaxHp)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CommandVisit? CommandAction {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? CommandIssuer { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Command { get; init; }
}

public sealed class EnemyReport
{
    internal const string TestSubject="MONSTER.TEST_SUBJECT";
    internal static bool IsSegment(string model)=>model is "MONSTER.DECIMILLIPEDE_SEGMENT_FRONT" or
        "MONSTER.DECIMILLIPEDE_SEGMENT_MIDDLE" or "MONSTER.DECIMILLIPEDE_SEGMENT_BACK";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<int>? DefeatedFormMaxHp { get; set; }
    // Id identifies this creature in this combat. ModelId is shared by monsters of the same kind.
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ModelId { get; set; } = "";
    public int CurrentHp { get; set; }
    public int MaxHp { get; set; }
}

public sealed class RelicReport
{
    public string ModelId { get; set; } = "";
    public string Name { get; set; } = "";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<TurnSpan>? HeldTurns { get; set; }
}

public enum EffectTiming { Unspecified = 0, OnPlay = 1, TurnStart = 2, Deferred = 3 }

public sealed record CommandPowerChange(CommandVisit Action,string Power,string Instance,string Recipient,bool Enemy,
    int? Round,int Before,int After);

public sealed class StatEntry
{
    // Older reports recorded both HP changes without their relationship.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public bool? FromSummon {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CommandVisit? CommandAction {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? RelicId { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public PotionSnapshot? Potion { get; set; }
    // Amount settled per turn. The archive field originally covered applied status stacks.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int,decimal>? AppliedByRound { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceInstanceId { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public EffectTiming Timing { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? RecipientId { get; set; }
    public string TriggerPlayId { get; set; } = "";
    public string PlayId { get; set; } = "";
    public string PlayerId { get; set; } = "";
    public string Metric { get; set; } = "";
    public string Source { get; set; } = "";
    public string Trigger { get; set; } = "";
    public string TriggerPlayerId { get; set; } = "";
    public decimal Amount { get; set; }
}

public sealed class SourceReport
{
    public string PlayerId { get; set; } = "";
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string NameLanguage { get; set; } = "";
    public bool ExternalModel { get; set; }
    public string Kind { get; set; } = "";
    public List<string> OriginCardIds { get; set; } = new();
    public List<string> OriginRelicIds { get; set; } = new();
    public bool HasOtherPowerOrigin { get; set; }
}

public sealed class HitReport
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceInstanceId { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CommandVisit? CommandAction {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool EnemyEffect { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? Round { get; set; }
    // Reference to the actual settlement, scoped to this combat attempt.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int OrbActivationId { get; set; }
    // Empty also permits older archives and payouts that do not use hit modifiers.
    public string AttributionStatus { get; set; } = "";
    public string PlayerId { get; set; } = "";
    public string TargetId { get; set; } = "";
    public int? TargetHpAfter { get; set; }
    public int? TargetMaxHp { get; set; }
    public string PlayId { get; set; } = "";
    public string Source { get; set; } = "";
    public string Trigger { get; set; } = "";
    public string TriggerPlayerId { get; set; } = "";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? ExactTriggerPlayId { get; set; }
    [JsonIgnore]
    public string TriggerPlayId => ExactTriggerPlayId ?? PlayId;
    public decimal Blocked { get; set; }
    public decimal HpLoss { get; set; }
    public decimal? Raw { get; set; }
    // Raw still contains gains already written to the card. Only direct reads
    // of the main damage variable can support a later upgrade comparison.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public decimal? CardDamageBase { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public decimal? UpgradeCredit { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<CardGrowthStep>? GrowthSteps { get; set; }
    public decimal? Modified { get; set; }
    public string Formula { get; set; } = "";
    public List<Contribution> Contributions { get; set; } = new();
    public List<Contribution> DamageOwners { get; set; } = new();
    // Shares of this hit credited to extra triggers, independent of damage ownership.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<Contribution>? TriggerShares { get; set; }
    public decimal? TotalStatusStacks { get; set; }
    public List<FormulaStep> Steps { get; set; } = new();
}

public sealed class FormulaStep
{
    public string Source { get; set; } = "";
    public string Operation { get; set; } = "";
    public decimal Value { get; set; }
}

public sealed class Contribution
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceInstanceId { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CommandVisit? CommandAction {get;set;}
    // On a block balance this identifies the settlement that produced this shield.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int OrbActivationId { get; set; }
    public string TriggerPlayId { get; set; } = "";
    public string PlayId { get; set; } = "";
    public decimal? StatusStacks { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? AppliedRound { get; set; }
    public string EffectSource { get; set; } = "";
    public string PlayerId { get; set; } = "";
    public string Source { get; set; } = "";
    public string Trigger { get; set; } = "";
    public string TriggerPlayerId { get; set; } = "";
    public decimal Amount { get; set; }
}

public sealed class GeneratedCardReport
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceInstanceId { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? ConsolePile { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool CreatedThroughForge { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? CopiedFrom { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? Round { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool CreatedByEnemy { get; set; }
    public string RecipientId { get; set; } = "";
    public DeckCardSnapshot? Card { get; set; }
    public DeckCardSnapshot? FinalCard { get; set; }
    public string PlayerId { get; set; } = "";
    public string Source { get; set; } = "";
    public string Trigger { get; set; } = "";
    public string CardId { get; set; } = "";
    public string InstanceId { get; set; } = "";
    public string PlayId { get; set; } = "";
    public decimal Amount { get; set; }
}

public sealed class CardChangeReport
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CommandVisit? CommandAction {get;set;}
    internal bool IsCombatTransform=>Metric=="cardTransformed" && Before!=After &&
        RecipientId.Length>0 && Card.InstanceId.Length>0 && BeforeCard is {} before &&
        before.InstanceId!=Card.InstanceId;

    internal static bool IsBaseValue(string metric)=>metric is "cardDamageIncrease" or "cardDamageDecrease"
        or "cardBlockIncrease" or "cardBlockDecrease";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public DamageUpgrade? UpgradeDamage { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? PlaysAtUpgrade { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<UpgradeStat>? UpgradeStats { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? Paid { get; set; }
    public string SourcePlayId { get; set; } = "";
    public int ReplayIndex { get; set; }
    public List<Contribution>? ReplayOrigins { get; set; }
    public string PlayerId { get; set; } = "";
    public string Source { get; set; } = "";
    public DeckCardSnapshot? SourceCard { get; set; }
    public string Trigger { get; set; } = "";
    public string TriggerPlayerId { get; set; } = "";
    public string PlayId { get; set; } = "";
    public int Round { get; set; }
    public string RecipientId { get; set; } = "";
    public DeckCardSnapshot Card { get; set; } = new();
    public DeckCardSnapshot? BeforeCard { get; set; }
    public string Subject { get; set; } = "";
    public string DeckInstanceId { get; set; } = "";
    public string Origin { get; set; } = "";
    public string Metric { get; set; } = "";
    public decimal Before { get; set; }
    public decimal After { get; set; }
}

public sealed record DamageUpgrade(decimal Before,decimal After);
public sealed record UpgradeStat(string Field,decimal Before,decimal After);
public sealed record CardGrowthStep(string Field,decimal Amount,int Count);
public sealed record CardBlockGrant(decimal Base,decimal Modified,decimal Multiplier,decimal Gained)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public decimal? UpgradeCredit { get; init; }
}
public sealed record AdditionalTargets(int Count,decimal? Damage);

public sealed class EffectBalance
{
    public string Target { get; set; } = "";
    public string Effect { get; set; } = "";
    public List<Contribution> Parts { get; set; } = new();
}

public sealed class CardPlayReport
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<AdditionalTargets>? ExpandedHits { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<CardBlockGrant>? BlockGrants { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? PaidEnergy { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? PaidStars { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool Retrieved { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? Round { get; set; }
    public string DeckInstanceId { get; set; } = "";
    public DeckCardSnapshot? Card { get; set; }
    public string Id { get; set; } = "";
    public string PlayerId { get; set; } = "";
    public string CardId { get; set; } = "";
    public string InstanceId { get; set; } = "";
    public int UpgradeLevel { get; set; }
}
