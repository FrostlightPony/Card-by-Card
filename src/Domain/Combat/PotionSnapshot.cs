namespace CombatStatistics.Core;

// Text is captured with the inventory so historical tooltips do not use current-run modifiers.
public sealed record PotionSnapshot(string Id,string Name,string Description)
{
    public string InstanceId { get; init; }="";
}
