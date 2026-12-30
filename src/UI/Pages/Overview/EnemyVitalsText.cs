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

    // A provider identifies the monster model, not necessarily a particular
    // enemy. Never give it an instance number or the victim's HP.
    internal static string Provider(BattleReport battle,string player,string source)
    {
        if(!source.StartsWith("MONSTER.",System.StringComparison.OrdinalIgnoreCase) &&
            !source.StartsWith("MONSTER:",System.StringComparison.OrdinalIgnoreCase))
            return ReportLabels.Display([battle],player,source);
        var enemy=battle.Enemies.Find(e=>e.ModelId==source || "MONSTER."+e.ModelId==source);
        return CombatReportOverlay.ModelLabel("MONSTER",source,enemy?.Name??source);
    }

    internal static string Target(BattleReport battle,string? id)=>
        Name(battle,battle.Enemies.Find(e=>e.Id==id));

    internal static string Name(BattleReport battle, EnemyReport? enemy)
    {
        if(enemy==null)return ModText.Get("common.targetUnrecorded");
        string name=MonsterName(enemy);
        int index=0, count=0;
        foreach(var other in battle.Enemies)
        {
            if(MonsterName(other)!=name)continue;
            count++;
            if(other.Id==enemy.Id)index=count;
        }
        return count>1 && index>0 ? name+" "+index : name;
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
        string name=Name(battle,enemy);
        if(hit.TargetHpAfter is int hp && hit.TargetMaxHp is >0)
            return name+(ModText.Get("enemy.afterHit"))+GameLabels.HealthRange(hp,hit.TargetMaxHp.Value);
        if(enemy is {MaxHp:>0})
            return name+(ModText.Get("enemy.lastRecorded"))+Health(enemy);
        return enemy==null?name:Missing(name);
    }
}
