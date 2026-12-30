namespace CombatStatistics.Core;

// Text is captured with the inventory so historical tooltips do not use current-run modifiers.
public sealed record PotionSnapshot(string Id,string Name,string Description)
{
    public string InstanceId { get; init; }="";
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CommandIssuer { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CommandVisit? CommandAction {get;init;}
}
