namespace CombatStatistics.Core;

public sealed class PotionUseReport
{
    public string PlayerId { get; set; }="";
    public string PotionId { get; set; }="";
    public int Round { get; set; }
    public string TargetName { get; set; }="";
    public string? TargetPlayerId { get; set; }
    public PotionSnapshot? Potion { get; set; }
    public int? SlotIndex { get; set; }
}
