using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;

namespace CombatStatistics.UI;

internal static class EnemyVitalsText
{
    private static string Unknown => ModText.Get("enemy.hpNotRecorded");
    internal static string Missing(string name) => name+"  "+Unknown;

    private static string MonsterName(EnemyReport enemy) =>
        CombatReportOverlay.ModelLabel("MONSTER",enemy.ModelId,enemy.Name);

    internal static string Name(BattleReport battle, EnemyReport enemy)
    {
        string name=MonsterName(enemy);
        int index=0, count=0;
        foreach(var other in battle.Enemies)
        {
            if(MonsterName(other)!=name)continue;
            count++;
            if(other.Id==enemy.Id)index=count;
        }
        return count>1 && index>0 ? name+" #"+index : name;
    }

    internal static string Health(EnemyReport enemy) =>
        enemy.MaxHp>0 ? GameLabels.HealthRange(enemy.CurrentHp,enemy.MaxHp) : Unknown;

    internal static string Health(BattleReport battle, EnemyReport enemy)
    {
        string health=Health(enemy);
        if(enemy.ModelId==EnemyReport.TestSubject && enemy.MaxHp>0)
        {
            var forms=EnemyHealth.Forms(battle,enemy);
            health=GameLabels.HealthRange(enemy.CurrentHp,forms.Sum(f=>f.Maximum));
        }
        return health;
    }

    internal static string ForEnemy(BattleReport battle,EnemyReport enemy) => Name(battle,enemy)+"  "+Health(battle,enemy);

    internal static string ForBattle(BattleReport battle) =>
        string.Join("    ",battle.Enemies.Select(enemy=>ForEnemy(battle,enemy)));

    internal static string ForHit(BattleReport battle, HitReport hit)
    {
        var enemy=battle.Enemies.Find(e=>e.Id==hit.TargetId);
        string name=enemy==null ? hit.TargetId : Name(battle,enemy);
        if(name.Length==0)return "";
        if(hit.TargetHpAfter is int hp && hit.TargetMaxHp is >0)
            return name+(ModText.Get("enemy.afterHit"))+GameLabels.HealthRange(hp,hit.TargetMaxHp.Value);
        if(enemy is {MaxHp:>0})
            return name+(ModText.Get("enemy.lastRecorded"))+Health(enemy);
        return Missing(name);
    }
}
