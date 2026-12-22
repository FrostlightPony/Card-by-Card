using Godot;
using MegaCrit.Sts2.Core.Entities.Players;

namespace CombatStatistics.Game;

internal sealed record LiveResourceInfo(string Id,string Name,int Amount,int? Maximum,Texture2D? Icon);

// Each reader represents one resource. Missing or hidden amounts have no badge.
internal interface IResourceProvider
{
    string Id { get; }
    LiveResourceInfo? Read(Player player);
}
