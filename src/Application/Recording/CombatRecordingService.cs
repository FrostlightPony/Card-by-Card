using CombatStatistics.Application.Contracts;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Recording;

internal sealed class CombatRecordingService : ICombatRecorder
{
    public BattleLedger StartBattle() => new(new BattleReport
    {
        TeamCardCaptureVersion = 1,
        TurnCaptureVersion = 1,
        TeamSupportCaptureVersion = TeamSupportHistory.Version,
        ExhaustCaptureVersion = 1,
        GeneratedSourceCaptureVersion = 2,
        UtilityCaptureVersion = UpgradeModifier.CaptureVersion,
        OrbCaptureVersion = OrbHistory.Version
    });

    public void Record(BattleLedger battle, ResolvedEffect effect)
    {
        battle.RecordOutcome(effect.Origin, effect.Effect, effect.Amount, effect.RecipientId);
    }

    public void RecordSupport(BattleLedger battle, TeamSupportEvent delivery)
    {
        if (delivery.IsRecorded)
            battle.Report.TeamSupport.Add(delivery);
    }
}
