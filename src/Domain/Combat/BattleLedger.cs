using System;

namespace CombatStatistics.Core;

public sealed partial class BattleLedger
{
    public BattleReport Report { get; }

    public BattleLedger() : this(new BattleReport()) { }

    public BattleLedger(BattleReport report)
    {
        Report = report ?? throw new ArgumentNullException(nameof(report));
        foreach (var play in report.Plays) playsById.TryAdd((play.PlayerId, play.Id), play);
        foreach (var row in report.Entries) entriesByKey.TryAdd(EntryKey.From(row), row);
    }

    public PlayerReport SetPlayer(string id, string name, string characterId)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        var player = Report.Players.Find(p => p.Id == id);
        if (player == null)
        {
            player = new PlayerReport { Id = id };
            Report.Players.Add(player);
        }
        player.Name = name;
        player.CharacterId = characterId;
        return player;
    }

    public EnemyReport SetEnemy(string id, string name, string modelId, int currentHp = 0, int maxHp = 0)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        var enemy = Report.Enemies.Find(e => e.Id == id);
        if (enemy == null)
        {
            enemy = new EnemyReport { Id = id };
            Report.Enemies.Add(enemy);
        }
        enemy.Name = name;
        enemy.ModelId = modelId;
        if(modelId==EnemyReport.TestSubject && enemy.MaxHp>0 && enemy.CurrentHp==0 && maxHp>enemy.MaxHp)
            (enemy.DefeatedFormMaxHp??=[]).Add(enemy.MaxHp);
        enemy.CurrentHp = currentHp;
        enemy.MaxHp = maxHp;
        return enemy;
    }

    public RelicReport SetRelic(string playerId, string modelId, string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(modelId);
        var player = Report.Players.Find(p => p.Id == playerId)
            ?? throw new ArgumentException("Register the relic owner first.", nameof(playerId));
        var relic = player.Relics.Find(r => r.ModelId == modelId);
        if (relic == null)
        {
            relic = new RelicReport { ModelId = modelId };
            player.Relics.Add(relic);
        }
        relic.Name = name;
        return relic;
    }
}
