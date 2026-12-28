using MegaCrit.Sts2.Core.Entities.Players;

namespace CombatStatistics.Game;

internal sealed class VanillaResources : IResourceProvider
{
    internal const string Stars="stars";
    public string Id=>Stars;

    public LiveResourceInfo? Read(Player player)
    {
        var state=player.PlayerCombatState;
        if(state==null || (state.Stars<=0 && !player.Character.ShouldAlwaysShowStarCounter))return null;
        // The status window already owns the theme-aware Stars badge.
        return new(Id,GameLabels.Stars,state.Stars,null,null);
    }
}
