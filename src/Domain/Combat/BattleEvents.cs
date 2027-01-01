using System;
using System.Collections.Generic;

namespace CombatStatistics.Core;

public sealed partial class BattleLedger
{
    private readonly Dictionary<(string Player, string Play), CardPlayReport> playsById = new();
    private readonly Dictionary<EntryKey, StatEntry> entriesByKey = new();

    internal Func<string,CommandVisit?>? ActiveCommand;
    private CommandVisit? Execution(string player)=>CommandSource.IsAccount(player)?ActiveCommand?.Invoke(player):null;

    private readonly record struct EntryKey(string Player, string Source, string Trigger, string Metric,
        string TriggerPlayer, string Play, string TriggerPlay, EffectTiming Timing, string? Recipient, string? Instance,
        string? ExecutionId,bool? FromSummon)
    {
        internal static EntryKey From(StatEntry row) => new(row.PlayerId, row.Source, row.Trigger, row.Metric,
            row.TriggerPlayerId, row.PlayId, row.TriggerPlayId, row.Timing, row.RecipientId, row.SourceInstanceId,row.CommandAction?.ExecutionId,row.FromSummon);
    }

    internal void RemoveEmptyEntry(StatEntry row)
    {
        if (row.Amount != 0 || !Report.Entries.Remove(row)) return;
        var key = EntryKey.From(row);
        // Old or imported reports can contain multiple rows matching the same key.
        if (!ReferenceEquals(entriesByKey.GetValueOrDefault(key), row)) return;
        if (Report.Entries.Find(other => EntryKey.From(other) == key) is {} next) entriesByKey[key] = next;
        else entriesByKey.Remove(key);
    }

    public void SetSource(string playerId, string source, string name, string kind,
        string nameLanguage="", bool externalModel=false)
    {
        if (string.IsNullOrEmpty(source)) return;
        var definition = Report.Sources.Find(s => s.PlayerId == playerId && s.Id == source);
        if (definition == null)
        {
            definition = new SourceReport { PlayerId = playerId, Id = source };
            Report.Sources.Add(definition);
        }
        definition.Kind = kind;
        definition.Name = name;
        definition.NameLanguage = nameLanguage;
        definition.ExternalModel = externalModel;
    }

    internal CardPlayReport? FindPlay(string playerId, string playId) =>
        playsById.GetValueOrDefault((playerId, playId));

    public CardPlayReport RecordPlay(string playerId, string cardId, string playId)
    {
        ArgumentException.ThrowIfNullOrEmpty(playId);
        if (FindPlay(playerId, playId) is {} existing) return existing;
        var play = new CardPlayReport { Id = playId, PlayerId = playerId, CardId = cardId };
        Report.Plays.Add(play);
        playsById.Add((playerId, playId), play);
        Add(playerId, cardId, "", "plays", 1);
        return play;
    }

    public HitReport RecordHit(string playerId, string targetId, string source, string trigger,
        decimal blocked, decimal hpLoss, decimal? raw = null, decimal? modified = null, string formula = "",
        IReadOnlyList<DamageModifier>? modifiers = null, decimal? cap = null, decimal? available = null,
        string triggerPlayerId = "", string playId="", string triggerPlayId="")
        => RecordHit(playerId,targetId,source,trigger,blocked,hpLoss,raw,modified,formula,modifiers,cap,available,
            triggerPlayerId,playId,triggerPlayId,null);

    internal HitReport RecordHit(string playerId,string targetId,string source,string trigger,
        decimal blocked,decimal hpLoss,decimal? raw,decimal? modified,string formula,
        IReadOnlyList<DamageModifier>? modifiers,decimal? cap,decimal? available,
        string triggerPlayerId,string playId,string triggerPlayId,DamageModifier? growth,DamageModifier? upgrade=null,string? sourceInstanceId=null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(blocked);
        ArgumentOutOfRangeException.ThrowIfNegative(hpLoss);
        var hit = new HitReport { Round=CurrentRound, PlayerId = playerId, TargetId = targetId, Source = source,
            CommandAction=Execution(playerId),SourceInstanceId=sourceInstanceId,
            Trigger = trigger, Blocked = blocked, HpLoss = hpLoss, Raw = raw, Modified = modified, Formula = formula,
            AttributionStatus = "unresolved",PlayId=playId,ExactTriggerPlayId=triggerPlayId };
        hit.TriggerPlayerId = trigger.Length == 0 ? "" : triggerPlayerId.Length == 0 ? playerId : triggerPlayerId;
        Report.Hits.Add(hit);
        BookDamage(hit);
        if (modifiers != null && raw.HasValue)
            AttributeModifiers(hit, modifiers, raw.Value, cap, available, growth,upgrade);
        return hit;
    }

    public void RecordResource(string playerId, string source, string trigger, string metric, decimal amount)
        => RecordResource(playerId, source, trigger, metric, amount, "", "", "");

    public void RecordResource(string playerId, string source, string trigger, string metric, decimal amount,
        string triggerPlayerId, string playId, string triggerPlayId)
    {
        ArgumentException.ThrowIfNullOrEmpty(metric);
        Add(playerId, source, trigger, metric, amount, triggerPlayerId, playId, triggerPlayId);
    }

    internal void RecordOutcome(EffectOrigin origin, CardEffect effect, decimal amount, string? recipient)
    {
        ArgumentException.ThrowIfNullOrEmpty(effect.Metric);
        Add(origin.PlayerId, origin.Source, origin.Trigger, effect.Metric, amount, origin.TriggerPlayerId,
            origin.PlayId, origin.TriggerPlayId, effect.Timing, recipient, origin.SourceInstanceId,fromSummon:effect.FromSummon);
    }

    public void RecordGenerated(string playerId, string source, string trigger, string generatedCardId, decimal count = 1)
        =>RecordGenerated(new GeneratedCardReport { PlayerId=playerId, Source=source, Trigger=trigger,
            CardId=generatedCardId, Amount=count, Round=CurrentRound });

    internal void RecordGenerated(GeneratedCardReport card)
    {
        if (card.Amount <= 0) return;
        Report.GeneratedCards.Add(card);
        Add(card.PlayerId, card.Source, card.Trigger, "generated", card.Amount,sourceInstanceId:card.SourceInstanceId);
    }

    private void Add(string playerId, string source, string trigger, string metric, decimal amount, string triggerPlayerId = "",string playId="", string triggerPlayId="",
        EffectTiming timing = EffectTiming.Unspecified, string? recipient = null,string? sourceInstanceId=null,
        CommandVisit? command=null,bool? fromSummon=null)
    {
        if (amount == 0) return;
        if(metric=="damage" && RoundFor(playerId) is {} round)round.Damage+=amount;
        if (trigger.Length > 0 && triggerPlayerId.Length == 0) triggerPlayerId = playerId;
        command??=Execution(playerId);
        var key = new EntryKey(playerId, source, trigger, metric, triggerPlayerId, playId, triggerPlayId,
            timing, recipient, sourceInstanceId,command?.ExecutionId,fromSummon);
        if (!entriesByKey.TryGetValue(key, out var row))
        {
            row = new StatEntry { PlayerId = playerId, Metric = metric, Source = source,CommandAction=command,FromSummon=fromSummon,
                Trigger = trigger, TriggerPlayerId = triggerPlayerId, PlayId=playId, TriggerPlayId=triggerPlayId, Timing=timing, RecipientId=recipient, SourceInstanceId=sourceInstanceId };
            Report.Entries.Add(row);
            entriesByKey.Add(key, row);
        }
        // Hits already carry their own round. Other ledger entries may combine many settlements.
        if(CurrentRound is int roundNumber && metric is not
            ("damage" or "bonus" or "triggeredDamage" or "effectiveDoom" or "assist" or "receivedAssist" or "plays"))
        {
            var applied=row.AppliedByRound??=new();
            applied[roundNumber]=applied.GetValueOrDefault(roundNumber)+amount;
        }
        row.Amount += amount;
    }
}
