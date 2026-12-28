namespace CombatStatistics.Core;

internal readonly record struct PlayerScore(decimal Dealt, decimal Assist, decimal Received)
{
    public decimal Contribution => Dealt + Assist - Received;
}
