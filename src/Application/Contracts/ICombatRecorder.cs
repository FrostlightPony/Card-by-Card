using CombatStatistics.Application.Recording;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Contracts;

internal interface ICombatRecorder
{
    BattleLedger StartBattle();
    void Record(BattleLedger battle, ResolvedEffect effect);
    void RecordSupport(BattleLedger battle, TeamSupportEvent delivery);
}
