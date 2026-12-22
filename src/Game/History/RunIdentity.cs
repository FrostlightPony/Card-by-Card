using System;
using System.Linq;
using System.Text.Json;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class RunIdentity
{
    internal static IRunState? resumedRun,selectedRun;
    private static long resumedStart;
    private static int? settledFloorsAtResume;
    private static string? localCheckpointKey;
    internal static string archiveKey="";
    internal static int selectedProfile=-1;

    [HarmonyPatch(typeof(SaveManager),nameof(SaveManager.SaveRunHistory))]
    private static class RunOutcomeSaved
    {
        private static void Postfix(RunHistory __0) => Observe(()=>ModRuntime.RecordRunOutcome(__0));
    }

    [HarmonyPatch(typeof(RunManager),nameof(RunManager.SetUpSavedSingleplayer))]
    private static class RestoringSolo
    {
        private static void Prefix(RunState __0,SerializableRun __1)
        {
            resumedRun=__0;
            RoomCapture.restoredVisit=__0.CurrentMapPointHistoryEntry?.Rooms.LastOrDefault();
            resumedStart=__1.StartTime;
            settledFloorsAtResume=__1.MapPointHistory.Sum(act=>act.Count);
            localCheckpointKey=null;
        }
    }

    [HarmonyPatch(typeof(RunManager),nameof(RunManager.SetUpSavedMultiplayer))]
    private static class RestoringParty
    {
        private static void Prefix(RunState __0,LoadRunLobby __1)
        {
            resumedRun=__0;
            RoomCapture.restoredVisit=__0.CurrentMapPointHistoryEntry?.Rooms.LastOrDefault();
            resumedStart=__1.Run.StartTime;
            settledFloorsAtResume=__1.Run.MapPointHistory.Sum(act=>act.Count);
            localCheckpointKey=null;
            Observe(()=>
            {
                var manager=SaveManager.Instance;
                if(!manager.IsProfileInitialized || !manager.HasMultiplayerRunSave)return;
                var result=manager.LoadAndCanonicalizeMultiplayerRunSave(__1.NetService.NetId);
                if(result.Success && result.SaveData is {} local && local.StartTime!=resumedStart &&
                    SameCheckpoint(local,__1.Run))
                    localCheckpointKey=NativeKey(__0,local.StartTime);
            });
        }
    }

    private static bool SameCheckpoint(SerializableRun a,SerializableRun b)
    {
        if(a.SerializableRng.Seed!=b.SerializableRng.Seed || a.CurrentActIndex!=b.CurrentActIndex ||
            a.Ascension!=b.Ascension || a.GameMode!=b.GameMode || !a.VisitedMapCoords.SequenceEqual(b.VisitedMapCoords) ||
            !a.MapPointHistory.SelectMany(act=>act).Any(n=>n.Rooms.Any(r=>r.TurnsTaken>0) ||
                n.PlayerStats.Any(p=>p.AncientChoices.Any(c=>c.WasChosen) || p.EventChoices.Count>0)))return false;
        // Map history, deck instances, relics and synchronized RNG counters describe the actual saved
        // checkpoint, including early resumes. Local timestamps and translated display text do not.
        static string State(SerializableRun s) => JsonSerializer.Serialize(new {
            Rooms=s.MapPointHistory.Select(act=>act.Select(n=>n.Rooms.Select(r=>new {r.RoomType,Model=r.ModelId?.ToString(),r.TurnsTaken}))),
            Rng=s.SerializableRng.Rngs.OrderBy(k=>k.Key).Select(k=>new {k.Key,k.Value.counter}),
            Players=s.Players.OrderBy(p=>p.NetId).Select(p=>new {p.NetId,Character=p.CharacterId?.ToString(),
                p.CurrentHp,p.MaxHp,p.Gold,Deck=JsonSerializer.Serialize(p.Deck,JsonSerializationUtility.Options),
                Relics=JsonSerializer.Serialize(p.Relics,JsonSerializationUtility.Options),
                Rng=p.Rng.Rngs.OrderBy(k=>k.Key).Select(k=>new {k.Key,k.Value.counter})})
        });
        return State(a)==State(b);
    }

    internal static string SelectArchive(IRunState run)
    {
        int profile=ModRuntime.ProfileId;
        if(profile==selectedProfile && ReferenceEquals(selectedRun,run) && ModRuntime.SelectedRunKey==archiveKey)
            return archiveKey;
        bool resumed=ReferenceEquals(run,resumedRun);
        long start=resumed?resumedStart:(long)(StartTime?.GetValue(RunManager.Instance)??0L);
        string native=NativeKey(run,start);
        string key=native;
        RunArchiveData? live=null;
        if(resumed && run.Players.Count>1)
        {
            live=new RunArchiveData {RunKey=native,Seed=run.Rng.StringSeed,Route=RoomCapture.ReadRoute(run)};
            key=ModRuntime.ResolveResume(live,localCheckpointKey);
        }
        ModRuntime.SelectRun(key,run.Rng.StringSeed,resumed?native:null);
        if(resumed && ModRuntime.SelectedRunKey==key && settledFloorsAtResume is int settled)
        {
            ModRuntime.ResumeAtCheckpoint(settled);
            settledFloorsAtResume=null;
        }
        if(live!=null && ModRuntime.SelectedRunKey==key)ModRuntime.RecoverMissingBattles(live);
        selectedRun=run;
        selectedProfile=profile;
        return archiveKey=key;
    }
}
