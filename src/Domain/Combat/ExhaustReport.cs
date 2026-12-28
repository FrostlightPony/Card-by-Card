using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Core;

public sealed class ExhaustReport
{
    public int Sequence { get; set; }
    public string PlayerId { get; set; } = "";
    public string CardId { get; set; } = "";
    public string InstanceId { get; set; } = "";
    public string DeckInstanceId { get; set; } = "";
    public DeckCardSnapshot? Card { get; set; }
    public int UpgradeLevel { get; set; }
    public int Round { get; set; }
    public string Side { get; set; } = "";
    public string FromPile { get; set; } = "";
    public string Reason { get; set; } = "unknown";
    public string Source { get; set; } = "UNKNOWN";
    public string SourcePlayerId { get; set; } = "";
    public string Trigger { get; set; } = "";
    public string TriggerPlayerId { get; set; } = "";
    public string PlayId { get; set; } = "";
    public string Origin { get; set; } = "unknown";
    public string GeneratedBy { get; set; } = "";
    public string GeneratedByPlayerId { get; set; } = "";
}

public static class ExhaustProjection
{
    private static IEnumerable<(BattleReport Battle, ExhaustReport Event)> Events(IReadOnlyList<BattleReport> battles) =>
        battles.SelectMany(b => b.Exhausts.Select(e => (b, e)));

    public static IReadOnlyList<(BattleReport Battle, ExhaustReport Event)> For(IReadOnlyList<BattleReport> battles, string playerId) =>
        Events(battles).Where(p => p.Event.PlayerId == playerId).ToList();

    public static IReadOnlyList<(BattleReport Battle, ExhaustReport Event)> BySource(IReadOnlyList<BattleReport> battles, string playerId) =>
        Events(battles).Where(p => p.Event.SourcePlayerId == playerId ||
            (p.Event.SourcePlayerId.Length == 0 && p.Event.PlayerId == playerId)).ToList();
}

public sealed partial class BattleLedger
{
    public bool RecordExhaust(ExhaustReport item, bool succeeded, string destination)
    {
        if (!succeeded || destination != "Exhaust" || item.FromPile == destination ||
            item.Sequence <= 0 || Report.Exhausts.Exists(e => e.Sequence == item.Sequence)) return false;
        // Instance IDs span the whole battle, also when the physical card is passed to another player.
        var created = item.InstanceId.Length == 0 ? null : Report.GeneratedCards.FindLast(g => g.InstanceId == item.InstanceId);
        if (created != null)
        {
            item.Origin = "generated";
            item.GeneratedBy = created.Source;
            item.GeneratedByPlayerId = created.PlayerId;
        }
        else if (item.DeckInstanceId.Length > 0) item.Origin = "deck";
        Report.Exhausts.Add(item);
        Add(item.PlayerId, item.CardId, "", "exhausted", 1);
        if (item.SourcePlayerId.Length > 0)
            Add(item.SourcePlayerId, item.Source, item.Trigger, "exhaust", 1, item.TriggerPlayerId);
        return true;
    }
}
