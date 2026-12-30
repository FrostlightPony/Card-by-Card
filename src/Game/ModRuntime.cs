using CombatStatistics.Application.Contracts;
using CombatStatistics.Application.Recording;
using CombatStatistics.Bootstrap;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Runs;

namespace CombatStatistics;

public static class ModRuntime
{
    public sealed class RunReport : RunArchiveData { }
    private static string directory = "";
    private static RunSession session = ModComposition.Session;
    private static IArchiveCatalog catalog = ModComposition.Catalog;
    private static bool initialized;
    public static int ProfileId => SaveManager.Instance.IsProfileInitialized ? SaveManager.Instance.CurrentProfileId : -1;
    public static string CurrentSeed => session.Data.Seed;
    internal static string ProfileDirectory => Path.Combine(ProjectSettings.GlobalizePath(
        UserDataPathProvider.GetProfileScopedBasePath(SaveManager.Instance.CurrentProfileId)),"CombatStatistics");
    internal static int? CurrentAscension => session.Data.Ascension;
    internal static string SelectedRunKey => session.Data.RunKey;
    private static BattleReport? pendingCheckpoint;
    private static ulong lastBattleChange;
    public static BattleReport? Current => session.Current;
    public static IReadOnlyList<BattleReport> History => session.History;
    public static IReadOnlyList<RouteNodeReport> Route => session.Route;
    internal static RunOutcome Outcome => session.Data.Outcome;
    public static long Revision { get; private set; }
    internal static long RouteRevision { get; private set; }

    public static void Initialize() => Initialize(ModComposition.Session, ModComposition.Catalog);

    internal static void Initialize(RunSession runSession, IArchiveCatalog archiveCatalog)
    {
        if (initialized) return;
        session = runSession;
        catalog = archiveCatalog;
        directory = ProjectSettings.GlobalizePath("user://CombatStatistics");
        SaveManager.Instance.ProfileIdChanged += _ => CloseRun();
        if(Engine.GetMainLoop() is SceneTree tree)tree.Root.TreeExiting+=CloseRun;
        initialized = true;
    }

    public static List<ArchivedRunInfo> ListArchivedRuns()
    {
        if(ProfileId<0) return new();
        var query=new ArchiveQuery();
        var runs=query.Read(default);
        query.Complete(runs,0,runs.Count);
        return runs;
    }

    internal sealed class ArchiveQuery
    {
        // Resolve the game profile and native filenames on the game thread. Read
        // only plain archive files on the worker, never SaveManager or Godot.
        private readonly string profile=ProfileDirectory,liveKey=SelectedRunKey;
        private readonly HashSet<string> names=SaveManager.Instance.GetAllRunHistoryNames().ToHashSet(StringComparer.Ordinal);
        private readonly HashSet<string> resolved=new(StringComparer.Ordinal);

        internal List<ArchivedRunInfo> Read(CancellationToken cancellation)
        {
            var checkpoints=SavedRunStarts(profile);
            var runs=catalog.List(profile,liveKey,names,checkpoints,cancellation,Path.Combine(profile,"history-index-v1.json"));
            if(checkpoints==null)foreach(var run in runs)run.CanDelete=false;
            return runs;
        }

        // Native history access stays on the game thread, limited to visible rows.
        internal void Complete(List<ArchivedRunInfo> runs,int start,int count)
        {
            for(int i=start;i<Math.Min(start+count,runs.Count);i++)
            {
                var run=runs[i];
                bool hasOutcome=run.Outcome is RunOutcome.Victory or RunOutcome.Defeat;
                if(hasOutcome && run.Seed.Length>0 && run.RunMode.Length>0 && run.Ascension.HasValue)continue;
                if(!resolved.Add(run.Key))continue;
                var history=MatchedNativeHistory(run.NativeResumeKey,names)??MatchedNativeHistory(run.Key,names);
                if(history==null)continue;
                runs[i]=run with { Seed=run.Seed.Length>0?run.Seed:history.Seed,
                    Outcome=hasOutcome?run.Outcome:HistoryOutcome(history),
                    RunMode=run.RunMode.Length>0?run.RunMode:HistoryMode(history),
                    Ascension=run.Ascension??history.Ascension };
            }
        }
    }

    internal static ArchivedRunInfo? FindNativeArchive(RunHistory history)
    {
        if(ProfileId<0 || string.IsNullOrEmpty(history.Seed) || history.Players.Count==0)return null;
        var names=SaveManager.Instance.GetAllRunHistoryNames().ToHashSet(StringComparer.Ordinal);
        return catalog.FindNativeRun(ProfileDirectory,HistoryKey(history),history.Seed,names);
    }

    private static HashSet<long>? SavedRunStarts(string? profile=null)
    {
        var result=new HashSet<long>();
        string saves=Path.Combine(Path.GetDirectoryName(profile??ProfileDirectory)!,"saves");
        foreach(string name in new[]{"current_run.save","current_run_mp.save"})
        {
            try
            {
                using var input=File.OpenRead(Path.Combine(saves,name));
                using var data=JsonDocument.Parse(input);
                if(!data.RootElement.TryGetProperty("start_time",out var start) || !start.TryGetInt64(out long time))
                    return null;
                result.Add(time);
            }
            catch(FileNotFoundException) { }
            catch(DirectoryNotFoundException) { }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                return null;
            }
        }
        return result;
    }

    internal static ArchiveDeletion DeleteArchivedRuns(int profile,IReadOnlyList<ArchivedRunInfo> selected,
        IReadOnlySet<string> approvedProtected)
    {
        var result=new ArchiveDeletion(0,selected.Count,0);
        if(profile<0 || profile!=ProfileId || SavedRunStarts() is not {} checkpoints)return result;
        Guard(()=>result=catalog.Delete(ProfileDirectory,SelectedRunKey,selected,
            SaveManager.Instance.GetAllRunHistoryNames().ToHashSet(StringComparer.Ordinal),checkpoints,approvedProtected));
        return result;
    }

    internal static ArchiveTransferResult? ExportArchivedRuns(int profile,IReadOnlyList<ArchivedRunInfo> selected,string path)
    {
        if(profile<0 || profile!=ProfileId || SavedRunStarts() is not {} checkpoints)return null;
        ArchiveTransferResult? result=null;
        Guard(()=>result=catalog.Export(ProfileDirectory,SelectedRunKey,selected,
            SaveManager.Instance.GetAllRunHistoryNames().ToHashSet(StringComparer.Ordinal),checkpoints,path));
        return result;
    }

    internal static ArchiveTransferResult? ImportArchivedRuns(int profile,string path)
    {
        if(profile<0 || profile!=ProfileId || SavedRunStarts() is not {} checkpoints)return null;
        ArchiveTransferResult? result=null;
        Guard(()=>result=catalog.Import(ProfileDirectory,SelectedRunKey,checkpoints,path));
        return result;
    }

    public static RunArchiveData? ReadArchivedRun(string key)
    {
        if(ProfileId<0 || string.IsNullOrEmpty(key)) return null;
        var names=SaveManager.Instance.GetAllRunHistoryNames().ToHashSet(StringComparer.Ordinal);
        var run=catalog.Read(ProfileDirectory,key,names);
        if(run!=null && run.Seed.Length==0)
            run.Seed=LegacySeed(run.RunKey,names);
        if(run!=null)
        {
            var native=new Lazy<RunHistory?>(()=>MatchedNativeHistory(run.NativeResumeKey,names)??MatchedNativeHistory(run.RunKey,names));
            if(run.Route.Any(n=>n.Rooms.Count==1 && (n.Rooms[0].RoomType=="Event" || RunRoute.CombatRoom(n.Rooms[0]) &&
                n.Players.Any(p=>!n.Rooms[0].Rewards.ContainsKey(p.PlayerId)))))
                Guard(()=> { if(native.Value is {} history)Game.HistoricalRewards.Restore(run,history); });
            if((run.RunMode.Length==0 || !run.Ascension.HasValue) && native.Value is {} modeHistory)
            {
                if(run.RunMode.Length==0)run.RunMode=HistoryMode(modeHistory);
                run.Ascension??=modeHistory.Ascension;
            }
            Game.CommunityCardHistory.Restore(run,()=>native.Value);
            Guard(()=>Game.HistoricalRewards.RestoreConfiguredCards(run));
        }
        return run;
    }

    private static string LegacySeed(string key,HashSet<string> names)
        => MatchedNativeHistory(key,names)?.Seed??"";

    private static RunHistory? MatchedNativeHistory(string key,HashSet<string> names)
    {
        // Older releases saved the numeric RNG seed, start time and sorted player IDs.
        // Recover the shareable string only when all three match a native history record.
        var parts=key.Split('-');
        if(parts.Length<3 || !long.TryParse(parts[1],out _) || !names.Contains(parts[1]+".run")) return null;
        var result=SaveManager.Instance.LoadRunHistory(parts[1]+".run");
        if(!result.Success || result.SaveData is not {} run || string.IsNullOrEmpty(run.Seed)) return null;
        return HistoryKey(run)==key?run:null;
    }

    private static string HistoryKey(RunHistory run)
    {
        string players=string.Join("-",run.Players.Select(p=>p.Id).OrderBy(id=>id));
        return FormattableString.Invariant($"{new RunRngSet(run.Seed).Seed}-{run.StartTime}-{players}");
    }

    // Older builds encode Custom in GameMode. Newer builds flag it separately on
    // both the live run and the saved history, so neither getter is a hard dependency.
    private static string ArchiveMode(object run,GameMode mode)=>
        run.GetType().GetProperty("IsCustomGame")?.GetValue(run) is true
            ?"custom":mode.ToString().ToLowerInvariant();

    private static string HistoryMode(RunHistory history)=>ArchiveMode(history,history.GameMode);

    private static RunOutcome HistoryOutcome(RunHistory history) => history.Win?RunOutcome.Victory:RunOutcome.Defeat;

    internal static void RecordCommandOutcome(bool won,CommandVisit action)
    {
        if(session.Data.CommandEnd!=null)return;
        session.Data.CommandEnd=action;
        session.SetOutcome(won?RunOutcome.Victory:RunOutcome.Defeat);
        Revision++;
    }

    internal static void RecordRunOutcome(RunHistory history)
    {
        var key=HistoryKey(history);
        if(key!=SelectedRunKey && key!=session.Data.NativeResumeKey)return;
        Guard(()=>
        {
            var outcome=HistoryOutcome(history);
            if(outcome!=RunOutcome.Unknown)session.Data.CommandEnd??=Game.CommandCapture.Outcome(outcome==RunOutcome.Victory);
            session.SetOutcome(outcome,HistoryMode(history),history.Ascension);
        });
        Revision++;
    }

    internal static string ResolveResume(RunArchiveData live,string? localCheckpointKey)
    {
        string key=live.RunKey;
        if(ProfileId>=0)Guard(()=>key=catalog.ResolveResume(ProfileDirectory,live,
            SaveManager.Instance.GetAllRunHistoryNames().ToHashSet(StringComparer.Ordinal),localCheckpointKey));
        return key;
    }

    internal static bool SelectRun(string key,string? seed=null,string? nativeResumeKey=null)
    {
        if (!SaveManager.Instance.IsProfileInitialized) return false;
        bool selected=false;
        Guard(() =>
        {
            session.Select(ProfileDirectory,key,Path.Combine(directory,"run.json"),seed,nativeResumeKey);
            selected=true;
            if(RunManager.Instance.DebugOnlyGetState() is {} run)
                session.SetOutcome(session.Data.Outcome,ArchiveMode(run,run.GameMode),run.AscensionLevel);
        });
        Revision++;
        return selected;
    }

    internal static void ResumeAtCheckpoint(int settledFloors)
    {
        Guard(()=>session.ResumeAtCheckpoint(settledFloors));
        Revision++;
    }

    internal static void RecoverMissingBattles(RunArchiveData live) =>
        Guard(() => session.Recover(live, () => catalog.Read(ProfileDirectory, SelectedRunKey,
            SaveManager.Instance.GetAllRunHistoryNames().ToHashSet(StringComparer.Ordinal))));

    internal static void CloseRun()
    {
        GameLabels.ReleaseCaptureAtlas();
        Guard(session.Close);
        Revision++;
    }

    internal static void SetPartyCheckpoint(string? checkpoint) => session.Data.PartyCheckpoint=checkpoint;
    internal static IReadOnlyList<ConsoleItem>? ConsoleItems => session.Data.ConsoleItems;
    internal static CommandVisit? CommandEnd => session.Data.CommandEnd;
    internal static IReadOnlyList<ConsoleDeckCard>? ConsoleDeck => session.Data.ConsoleDeck;
    internal static void SetConsoleDeck(List<ConsoleDeckCard>? cards,List<ConsoleItem>? items) => Guard(()=>session.SetConsoleDeck(cards,items));

    internal static void SetRoute(List<RouteNodeReport> route) =>
        Guard(() => { if (session.SetRoute(route)) { Revision++; RouteRevision++; } });

    public static void Begin(BattleLedger ledger, string runKey, string battleKey,string? seed=null)
    {
        ledger.Report.Id=battleKey;
        BeginBattle(ledger.Report,()=>SelectRun(runKey,seed));
    }

    internal static void BeginBattle(BattleReport battle,Func<bool> select)
    {
        int profile=ProfileId;
        var run=RunManager.Instance.DebugOnlyGetState();
        bool SelectSameRun()=>profile==ProfileId && ReferenceEquals(run,RunManager.Instance.DebugOnlyGetState()) && select();
        Guard(()=>session.Begin(battle,SelectSameRun));
        Touch();
    }

    public static void Finish(BattleLedger ledger)
    {
        if (!session.Owns(ledger.Report)) return;
        Guard(() => session.Finish(ledger.Report));
        GameLabels.ReleaseCaptureAtlas();
        Touch();
    }
    public static void Abort(BattleLedger ledger)
    {
        if (!session.Owns(ledger.Report)) return;
        Guard(() => session.Abort(ledger.Report));
        Touch();
    }
    public static void Touch()
    {
        Revision++;
        if (Current is not {} battle) return;
        lastBattleChange = Time.GetTicksMsec();
        if (ReferenceEquals(pendingCheckpoint, battle) || Engine.GetMainLoop() is not SceneTree tree) return;
        pendingCheckpoint = battle;
        ScheduleCheckpoint(tree, battle, lastBattleChange);
    }

    private static void ScheduleCheckpoint(SceneTree tree, BattleReport battle, ulong firstChange)
    {
        const ulong quietMs = 750, maxDelayMs = 3000;
        Schedule(quietMs);

        void Schedule(ulong delay) => tree.CreateTimer(delay / 1000.0, true, false, true).Timeout += Checkpoint;
        void Checkpoint()
        {
            if (!ReferenceEquals(pendingCheckpoint, battle)) return;
            if (!ReferenceEquals(Current, battle)) { pendingCheckpoint = null; return; }
            ulong now = Time.GetTicksMsec();
            ulong due = Math.Min(lastBattleChange + quietMs, firstChange + maxDelayMs);
            if (now < due) { Schedule(due - now); return; }
            pendingCheckpoint = null;
            Guard(session.SaveActive);
        }
    }

    internal static void ScheduleHistorySave(Action save)
    {
        if(Engine.GetMainLoop() is SceneTree tree)
            tree.CreateTimer(.1,true,false,true).Timeout+=()=>Guard(save);
        else save();
    }

    private static void Guard(Action action)
    {
        try { action(); }
        catch (Exception ex) { GD.PushWarning("[CombatStatistics] Battle archive: " + ex.Message); }
    }
    public static T LoadPreferences<T>() where T : class, new()
    {
        try { return PreferenceStorage.Read<T>(directory); }
        catch (Exception ex) { GD.PushWarning("[CombatStatistics] Reading view.json: " + ex.Message); return new T(); }
    }

    public static void SavePreferences<T>(T value) =>
        Guard(() => PreferenceStorage.Write(directory, value));
}
