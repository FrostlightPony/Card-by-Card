using System;
using System.Threading.Tasks;

namespace CombatStatistics.Core;

public class DeckCardSnapshot
{
    public string InstanceId { get; set; } = "";
    public string RunInstanceId { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ConsoleCommand { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CommandVisit? CommandAction {get;set;}
    internal bool FromConsole=>ConsoleCommand is {Length:>0};
    public int? FloorAddedToDeck { get; set; }
    public string CardId { get; set; } = "";
    public string Name { get; set; } = "";
    public string NameLanguage { get; set; } = "";
    public bool ExternalModel { get; set; }
    public string DescriptionText { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? RecordedEnergyCost { get; set; }
    public string PortraitPath { get; set; } = "";
    private string portraitHash = "";
    private Task<string>? pendingPortrait;
    public string PortraitHash
    {
        get => pendingPortrait?.GetAwaiter().GetResult() ?? portraitHash;
        set { pendingPortrait = null; portraitHash = value; }
    }

    // Copies and archive serialization can use the hash only after its image is durable.
    internal void UsePortrait(Task<string> capture) => pendingPortrait = capture;
    public string Type { get; set; } = "";
    public int UpgradeLevel { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int DisplayLevel { get; set; }
    public string NativeCardJson { get; set; } = "";
    public string VariantKey { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? DefinitionId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceMod { get; set; }

    public bool HasTitleConflict(string? language, string? nativeTitle) =>
        ExternalModel && Name.Length>0 && NameLanguage.Length>0 &&
        string.Equals(NameLanguage,language,StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(Name,nativeTitle,StringComparison.Ordinal);

    public bool HasFaceConflict(string? language,string? nativeTitle,string? nativeDescription) =>
        HasTitleConflict(language,nativeTitle) || ExternalModel && NameLanguage.Length>0 &&
        string.Equals(NameLanguage,language,StringComparison.OrdinalIgnoreCase) && DescriptionText.Length>0 &&
        !string.Equals(DescriptionText,nativeDescription,StringComparison.Ordinal) ||
        ExternalModel && NameLanguage.Length==0 && Name.Length>0 && (PortraitHash.Length>0 || PortraitPath.Length>0) &&
        !string.Equals(Name,nativeTitle,StringComparison.Ordinal);
}
