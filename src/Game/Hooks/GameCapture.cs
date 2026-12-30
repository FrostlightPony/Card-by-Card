using CombatStatistics.Application.Contracts;
using CombatStatistics.Bootstrap;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using CombatStatistics.Core;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace CombatStatistics.Game;

public static partial class GameCapture
{
    // New multiplayer peers timestamp their own starts. Restoring a lobby loads the host's timestamp.
    internal static readonly FieldInfo? StartTime = typeof(RunManager).GetField("_startTime",
        BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly Dictionary<Creature, Action<int, int>> EnemyHealth = new();
    private static readonly HashSet<Player> Players = new();
    internal static CombatState? state;
    internal static int observedPlayerRound;
    internal static bool recordingPlayerRound;
    internal static HashSet<Player>? extraTurnPlayers;
    private static bool installed;

    public static BattleLedger? Current { get; private set; }
    public static bool InCombat => state != null && (CombatManager.Instance.IsInProgress ||
        ReferenceEquals(CombatManager.Instance.DebugOnlyGetState(), state));

    internal static ICombatRecorder recorder = ModComposition.Recorder;

    public static void Install() => Install(ModComposition.Recorder);

    internal static void Install(ICombatRecorder combatRecorder)
    {
        if (installed) return;
        recorder = combatRecorder;
        InstallCombatObservers();
        installed = true;
        var manager = CombatManager.Instance;
        manager.CombatSetUp += OnSetup;
        manager.CombatBegan += OnCreaturesChanged;
        manager.CreaturesChanged += OnCreaturesChanged;
        manager.CombatEnded += OnEnded;
        manager.TurnStarted += OnTurnStarted;
        manager.TurnEnded += OnTurnEnded;
        RunManager.Instance.RoomExited += OnRoomExited;
        RunManager.Instance.RoomEntered += RoomCapture.OnRoomEntered;
        RunManager.Instance.RunStarted += RoomCapture.SelectAndSyncRoute;
        if (RunManager.Instance.DebugOnlyGetState() is { } loaded) RoomCapture.SelectAndSyncRoute(loaded);
        if (manager.IsInProgress && manager.DebugOnlyGetState() is { } active)
        {
            SetUpBattle(active,late:true);
            if (Current != null)
            {
                // A late-attaching client can recover history entries, but not the model hook
                // contexts and intermediate damage modifiers of actions it didn't observe.
                foreach (var entry in manager.History.Entries.ToArray()) Observe(() => ReadEntry(entry,recovering:true));
                ModRuntime.Touch();
            }
        }
    }

    internal static string NativeKey(IRunState run,long started)
    {
        string players = string.Join("-", run.Players.Select(p => p.NetId).OrderBy(id => id));
        return FormattableString.Invariant($"{run.Rng.Seed}-{started}-{players}");
    }

    [HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
    private static class RunClosed
    {
        private static void Prefix() => RoomCapture.SyncRoute();
        private static void Postfix() => Observe(() =>
        {
            Abort();
            ModRuntime.CloseRun();
            RunIdentity.selectedRun=RunIdentity.resumedRun=null;
            RoomCapture.restoredVisit=null;
        });
    }

    private static void OnSetup(CombatState next)=>SetUpBattle(next,late:false);

    private static void SetUpBattle(CombatState next,bool late) => Observe(() =>
    {
        if (ReferenceEquals(next, state)) return;
        Detach();
        state = next;
        Current = recorder.StartBattle();
        Current.Report.JoinedMidCombat=late;
        Current.Report.TracksCardDamage=true;
        Current.Report.PotionCaptureVersion=1;
        Current.Report.ReplayCaptureVersion=1;
        Current.Report.RetentionCaptureVersion=1;
        if(late)observedPlayerRound=Math.Max(1,next.RoundNumber);
        Current.StartRound(late?observedPlayerRound:1,partial:late);
        var run = next.RunState;
        // Room IDs restart at each map location and distinguish successive event fights.
        string battleKey = FormattableString.Invariant($"{run.CurrentActIndex}-{run.TotalFloor}-{run.CurrentRoom?.Id}-{run.CurrentRoomCount}-{next.Encounter?.Id.Entry}");
        Current.Report.Id = battleKey;
        Current.Report.EncounterId = next.Encounter?.Id.Entry ?? "";
        Current.Report.BattleKind = GameLabels.ClassifyEncounter(run.CurrentRoom?.RoomType.ToString()??"",next.Encounter);
        Current.Report.Floor = run.TotalFloor;
        if (run.CurrentMapPointHistoryEntry is { } point && point.Rooms.Count > 0)
        {
            Current.Report.RouteNodeId = RunRoute.NodeId(run.CurrentActIndex + 1, run.TotalFloor);
            Current.Report.RouteRoomIndex = point.Rooms.Count - 1;
        }
        Current.Report.Name = next.Encounter?.Title.GetFormattedText() ?? ModText.Get("common.battle");
        Refresh(next);
        watchedHistory=CombatManager.Instance.History;
        watchedHistory.Changed+=OnHistoryChanged;
        RoundStateCapture.CaptureRoundState();
        ModRuntime.BeginBattle(Current.Report,()=>RunIdentity.SelectArchive(run));
        RoomCapture.SyncRoute();
    });

    private static void OnCreaturesChanged(CombatState current) => Observe(() =>
    {
        if (!ReferenceEquals(current, state)) return;
        Refresh(current);
        ModRuntime.Touch();
    });

    private static void Refresh(CombatState current)
    {
        foreach (var creature in current.Allies) ResourceCapture.WatchBlock(creature);
        foreach (Player player in current.RunState.Players)
        {
            LiveResources.Watch(player);
            string playerId = PlayerId(player);
            string name = player.Creature.Name;
            var playerReport = Current!.SetPlayer(playerId, string.IsNullOrWhiteSpace(name) ? player.Character.Title.GetFormattedText() : name,
                player.Character.Id.ToString());
            playerReport.UsesCharacterName = RunManager.Instance.IsSingleplayerOrFakeMultiplayer || string.IsNullOrWhiteSpace(name);
            if (!Players.Add(player)) continue;
            DeckCapture.WatchPlayer(player,playerReport);
            foreach (var power in player.Creature.Powers) ResourceCapture.WatchModel(power);
            if(player.PlayerCombatState?.OrbQueue is {} queue)
                foreach(var orb in queue.Orbs)OrbCapture.WatchOrb(orb);
            foreach (RelicModel relic in player.Relics) RegisterRelic(relic);
            player.RelicObtained += OnRelicObtained;
        }
        foreach (var enemy in current.Enemies)
        {
            if (enemy.CombatId == null || enemy.Monster == null) continue;
            UpdateEnemy(enemy);
            if (EnemyHealth.ContainsKey(enemy)) continue;
            foreach (var power in enemy.Powers) ResourceCapture.WatchModel(power);
            void Changed(int before, int after) => Observe(() =>
            {
                StatusTracking.HealthChanged(enemy, before, after);
                UpdateEnemy(enemy);
                ModRuntime.Touch();
            });
            EnemyHealth.Add(enemy, Changed);
            enemy.CurrentHpChanged += Changed;
            enemy.Died += StatusTracking.OnEnemyDied;
        }
    }

    internal static string PlayerId(Player player) => player.NetId.ToString(CultureInfo.InvariantCulture);
    internal static string EnemyId(Creature enemy) => "e" + enemy.CombatId!.Value.ToString(CultureInfo.InvariantCulture);

    private static void UpdateEnemy(Creature enemy)
    {
        if (enemy.CombatId.HasValue && enemy.Monster != null)
            Current!.SetEnemy(EnemyId(enemy), enemy.Name, enemy.Monster.Id.ToString(), enemy.CurrentHp, enemy.MaxHp);
    }

    private static void RegisterRelic(RelicModel relic)
    {
        ResourceCapture.RelicFlashed.Watch(relic);
        var record=Current!.SetRelic(PlayerId(relic.Owner),SourceId(relic),relic.Title.GetFormattedText());
        record.HeldTurns??=[];
        if(recordingPlayerRound && Current.Report.TeamTurns is {Count:>0} turns && turns[^1].Last==observedPlayerRound)
            TurnSpan.Include(record.HeldTurns,observedPlayerRound);
        ResourceCapture.WatchModel(relic);
    }

    // Record possession even when a relic never fires. Team turns stay the
    // unit of time for non-card sources, including native extra turns.
    private static void RecordHeldRelics()
    {
        if(Current?.Report.TeamTurns is not {Count:>0} turns || turns[^1].Last!=observedPlayerRound)return;
        foreach(var player in Players)
        {
            var owner=Current.Report.Players.Find(p=>p.Id==PlayerId(player));
            if(owner==null)continue;
            var held=player.Relics.Select(SourceId).ToHashSet();
            foreach(var relic in owner.Relics)
                if(held.Contains(relic.ModelId))TurnSpan.Include(relic.HeldTurns??=[],observedPlayerRound);
        }
    }

    private static void OnRelicObtained(RelicModel relic) => Observe(() =>
    {
        RegisterRelic(relic);
        ModRuntime.Touch();
    });

    // Forced run endings can bypass CombatEnded entirely. Only close the
    // active, matching room after RunManager has confirmed the outcome.
    internal static void FinishCommandRoom()
    {
        if(Current is {Report.Completed:false} && state?.RunState.CurrentRoom is CombatRoom room)OnEnded(room);
    }

    private static void OnEnded(CombatRoom room) => Observe(() =>
    {
        if (Current == null || !ReferenceEquals(room.CombatState, state)) return;
        StatusTracking.FlushHealth();
        foreach (var enemy in EnemyHealth.Keys) UpdateEnemy(enemy);
        DeckCapture.SnapshotBattleEnd();
        RoundStateCapture.CaptureRoundState();
        Current.Report.Completed = true;
        Current.Report.CommandEnd=CommandCapture.End();
        Current.Report.RestoreWaterfallHealth();
        Detach();
        ModRuntime.Finish(Current);
        RoomCapture.SyncRoute();
    });

    private static void OnTurnStarted(CombatState current) => Observe(() =>
    {
        if(ReferenceEquals(state,current))
        {
            StatusTracking.FlushHealth();
            if(RoundStateCapture.CaptureRoundState())ModRuntime.Touch();
            if(current.CurrentSide==CombatSide.Player && RoundStateCapture.CaptureRoundStart())ModRuntime.Touch();
        }
    });

    private static void OnTurnEnded(CombatState current)
    {
        if(ReferenceEquals(state,current))
        {
            Observe(()=>{if(RoundStateCapture.CaptureRoundState())ModRuntime.Touch();});
            recordingPlayerRound=false;
        }
    }

    [HarmonyPatch(typeof(Hook),nameof(Hook.BeforeSideTurnStart))]
    private static class PlayerRoundStart
    {
        // This runs before start-of-turn effects and also sees native extra turns.
        private static void Prefix(ICombatState __0,CombatSide __1) => Observe(() =>
        {
            if(!ReferenceEquals(state,__0) || __1!=CombatSide.Player)return;
            if(observedPlayerRound>0)StatusTracking.FlushHealth();
            RoundStateCapture.CaptureRoundState();
            observedPlayerRound++;
            Current!.StartRound(observedPlayerRound);
            RoundStateCapture.CaptureRoundState();
            recordingPlayerRound=true;
            var extra=CombatManager.Instance.PlayersTakingExtraTurn;
            extraTurnPlayers=extra.Count>0?extra.ToHashSet():null;
            DeckCapture.RefreshTurnDefinitions();
            RecordHeldRelics();
            ModRuntime.Touch();
        });
    }

    private static void OnRoomExited() => Observe(() =>
    {
        RoomCapture.SyncRoute();
        if (state != null && !ReferenceEquals(state, CombatManager.Instance.DebugOnlyGetState())) Abort();
    });

    internal static void Abort()
    {
        if (state == null || Current == null) return;
        StatusTracking.FlushHealth();
        Detach();
        ModRuntime.Abort(Current);
        Current = null;
    }

    private static void Detach()
    {
        SecondaryResourceCapture.ClearResourceObservers();
        ResourceCapture.ClearBlockObservers();
        ResourceCapture.RelicFlashed.Detach();
        DeckCapture.DetachPlayers();
        RetrievedCards.Clear();
        CardCapture.ClearCardHistory();
        foreach (var (enemy, changed) in EnemyHealth)
        {
            enemy.CurrentHpChanged -= changed;
            enemy.Died -= StatusTracking.OnEnemyDied;
        }
        foreach (var player in Players) player.RelicObtained -= OnRelicObtained;
        EnemyHealth.Clear();
        Players.Clear();
        ClearCombatObservers();
        observedPlayerRound=0;
        recordingPlayerRound=false;
        extraTurnPlayers=null;
        state = null;
    }

    internal static void Observe(Action collect)
    {
        try { collect(); }
        catch (Exception ex) { GD.PushWarning($"[CombatStatistics] {ex}"); }
    }
}
