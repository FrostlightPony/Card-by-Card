using System.Linq;

namespace CombatStatistics.Core;

internal static class GeneratedCardHistory
{
    internal static string CreatorGroup(GeneratedCardReport card)
    {
        if(card.Card?.FromConsole==true)return "console";
        // Older archives captured the effect ID but not the side of its owner.
        if(card.CreatedByEnemy || card.Source is "POWER.AEONGLASS_DOMINION_POWER" or
            "POWER.WITHERING_PRESENCE_POWER" or "POWER.AEONGLASS_DOMINION" or "POWER.WITHERING_PRESENCE")
            return "enemy";
        if(card.PlayerId.Length==0 && SourceIdentity.ModId(card.Source)!=null)return "mechanism";
        return card.PlayerId.Length==0 || card.Source is "" or "UNKNOWN"?"unknown":"player:"+card.PlayerId;
    }

    internal static void Restore(BattleReport battle)
    {
        if (battle.GeneratedSourceCaptureVersion > 0 || battle.GeneratedCards is not { Count: > 0 } ||
            battle.Plays == null || battle.Entries == null || battle.Exhausts == null) return;
        var plays = battle.Plays.ToLookup(p => p.Id);
        var ledger = new BattleLedger(battle);
        foreach (var batch in battle.GeneratedCards.Where(g => g.PlayId.Length > 0)
                     .GroupBy(g => (g.PlayId, g.CardId)))
        {
            var matching = plays[batch.Key.PlayId];
            if (matching.Count() != 1) continue;
            var play = matching.First();
            // These native OnPlay bodies directly create these exact cards and counts. A
            // trigger alone cannot distinguish an unrelated relic or power acting on play.
            int expected = (play.CardId,batch.Key.CardId) switch
            {
                ("CARD.SEVERANCE","CARD.SOUL") => 3,
                ("CARD.GRAVE_WARDEN","CARD.SOUL") => 1,
                ("CARD.CAPTURE_SPIRIT","CARD.SOUL") => 3 + play.UpgradeLevel,
                ("CARD.RUMMAGE","CARD.SADNESS") => 1,
                _ => 0
            };
            if (expected == 0 || play.Card?.ExternalModel == true || batch.Count() != expected ||
                batch.Select(g => g.InstanceId).Distinct().Count() != expected ||
                batch.Any(g => g.InstanceId.Length == 0 || g.Amount != 1 || g.PlayerId != play.PlayerId ||
                    g.RecipientId != play.PlayerId || g.Trigger != play.CardId || SourceIdentity.Known(g.Source) && g.Source != play.CardId))
                continue;
            foreach (var card in batch.Where(g => !SourceIdentity.Known(g.Source)))
            {
                var row = battle.Entries.Find(e => e.Metric == "generated" && e.Source == card.Source &&
                    e.PlayerId == card.PlayerId && e.Trigger == card.Trigger && e.Amount >= card.Amount &&
                    (e.TriggerPlayerId.Length == 0 || e.TriggerPlayerId == play.PlayerId) &&
                    (e.PlayId.Length == 0 || e.PlayId == play.Id) && (e.TriggerPlayId.Length == 0 || e.TriggerPlayId == play.Id));
                card.Source = play.CardId;
                if (row == null) continue;
                row.Amount -= card.Amount;
                ledger.RecordResource(row.PlayerId, card.Source, row.Trigger, row.Metric, card.Amount,
                    row.TriggerPlayerId, row.PlayId, row.TriggerPlayId);
                ledger.RemoveEmptyEntry(row);
            }
        }

        var instances = battle.GeneratedCards.Where(g => g.InstanceId.Length > 0).ToLookup(g => g.InstanceId);
        foreach (var item in battle.Exhausts.Where(e => e.InstanceId.Length > 0 && !SourceIdentity.Known(e.GeneratedBy)))
        {
            var matches = instances[item.InstanceId];
            if (matches.Count() != 1) continue;
            var card = matches.First();
            item.Origin = "generated";
            if (!SourceIdentity.Known(card.Source)) continue;
            item.GeneratedBy = card.Source;
            item.GeneratedByPlayerId = card.PlayerId;
        }
    }
}
