using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace CombatStatistics.Core;

public class RunArchiveData
{
    public string RunKey { get; set; } = "";
    public string NativeResumeKey { get; set; } = "";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? PartyCheckpoint { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<ConsoleDeckCard>? ConsoleDeck { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<ConsoleItem>? ConsoleItems {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CommandVisit? CommandEnd {get;set;}
    public string RunMode { get; set; } = "";
    public int? Ascension { get; set; }
    public string Seed { get; set; } = "";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public RunOutcome Outcome { get; set; }
    public List<BattleReport> Battles { get; set; } = new();
    public List<RouteNodeReport> Route { get; set; } = new();
    // These two identifiers also deserialize legacy complete attempt objects. Nothing
    // from the discarded combat can enter a report when a peer archive is recovered.
    public List<DiscardedAttempt> SupersededAttempts { get; set; } = new();
}

public enum RunOutcome { Unknown, Victory, Defeat }

public sealed record DiscardedAttempt(string Id,string AttemptId);

public sealed record ConsoleDeckCard(string PlayerId,string DeckFingerprint,int Slot,string Command)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CommandVisit? Action {get;init;}
}

public sealed record ConsoleItem(string PlayerId,string Inventory,int Slot,string InstanceId,CommandVisit Action);
