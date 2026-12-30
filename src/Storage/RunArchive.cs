using CombatStatistics.Application.Contracts;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static CombatStatistics.Core.ArchiveStorage;

namespace CombatStatistics.Core;

public sealed class RunArchive : IRunArchive
{
    private string? folder;
    private BattleReport? checkpoint;
    private readonly Action<Action>? scheduleHistorySave;
    private object? pendingHistorySave;
    private bool historyDirty;
    private byte[]? routeSnapshot;

    public RunArchive() { }
    internal RunArchive(Action<Action> scheduleHistorySave) => this.scheduleHistorySave=scheduleHistorySave;
    public BattleReport? Active { get; private set; }
    public RunArchiveData Data { get; private set; } = new();

    public void Select(string profileDirectory, string runKey, string? legacyReport = null,string? seed=null,string? nativeResumeKey=null)
    {
        string path = DirectoryFor(profileDirectory,runKey);
        if (folder == path)
        {
            UpdateIdentity(seed,nativeResumeKey,false);
            return;
        }
        Close();
        var file = HistoryPath(path);
        var saved = Read<RunArchiveData>(file);
        bool imported = false;
        if (saved == null && legacyReport != null && File.Exists(legacyReport))
        {
            var candidate = Read<RunArchiveData>(legacyReport);
            if (candidate?.RunKey == runKey && ClaimLegacyProfile(legacyReport, path))
            {
                saved = candidate;
                imported = true;
            }
        }
        Data = saved?.RunKey == runKey ? saved : new RunArchiveData { RunKey = runKey };
        Data.Battles ??= new();
        Data.Route ??= new();
        Data.SupersededAttempts ??= new();
        checkpoint = Read<BattleReport>(Path.Combine(path, CheckpointName));
        folder = path;
        UpdateIdentity(seed,nativeResumeKey,imported);
    }

    private void UpdateIdentity(string? seed,string? nativeResumeKey,bool changed)
    {
        if(!string.IsNullOrEmpty(seed) && Data.Seed!=seed) { Data.Seed=seed; changed=true; }
        if(!string.IsNullOrEmpty(nativeResumeKey) && nativeResumeKey!=Data.RunKey && Data.NativeResumeKey!=nativeResumeKey)
        { Data.NativeResumeKey=nativeResumeKey; changed=true; }
        if(changed)SaveHistory();
    }

    private void Discard(BattleReport battle)
    {
        var marker=new DiscardedAttempt(battle.Id,battle.AttemptId);
        if(!Data.SupersededAttempts.Contains(marker))Data.SupersededAttempts.Add(marker);
    }

    // The native save contains the route through the last settled floor. The
    // game re-enters its next room from scratch, even if its encounter changes.
    public void ResumeAtCheckpoint(int settledFloors)
    {
        if(folder==null)return;
        var previous=Active??checkpoint;
        if(previous!=null && !Data.Battles.Any(b=>b.AttemptId==previous.AttemptId))Discard(previous);
        foreach(var battle in Data.Battles.Where(b=>b.Floor>settledFloors))Discard(battle);
        bool changed=Data.Battles.RemoveAll(b=>b.Floor>settledFloors)>0;
        changed|=Data.Route.RemoveAll(n=>n.Floor>settledFloors)>0;
        routeSnapshot=null;
        Active=checkpoint=null;
        if(changed || previous!=null)SaveHistory();
        if(previous!=null)Write<BattleReport?>(Path.Combine(folder,"active.json"),null);
    }

    public void Begin(BattleReport battle)
    {
        if (folder == null || ReferenceEquals(Active, battle)) return;
        // A stale checkpoint may outlive a successfully committed attempt if the
        // process exited between the history write and the checkpoint clear.
        var previous = Active ?? checkpoint;
        if (previous != null && previous.AttemptId.Length != 0 &&
            !Data.Battles.Exists(b => b.AttemptId == previous.AttemptId)) Discard(previous);
        int rewind = Data.Battles.FindIndex(b => b.Id == battle.Id ||
            (b.Floor > 0 && battle.Floor > 0 && b.Floor > battle.Floor));
        if (rewind >= 0)
        {
            foreach(var replaced in Data.Battles.GetRange(rewind,Data.Battles.Count-rewind))Discard(replaced);
            Data.Battles.RemoveRange(rewind, Data.Battles.Count - rewind);
        }
        if (battle.AttemptId.Length == 0) battle.AttemptId = Guid.NewGuid().ToString("N");
        Active = battle;
        checkpoint = null;
        // A late registration goes straight to Finish. Never checkpoint a completed battle.
        if (battle.Completed) return;
        SaveHistory();
        SaveActive();
    }

    public void SaveActive()
    {
        if (folder != null && Active != null)
            Write(Path.Combine(folder, "active.json"), Active);
    }

    public void SetOutcome(RunOutcome outcome,string runMode="",int? ascension=null)
    {
        if(folder==null || Data.Outcome==outcome && (runMode.Length==0 || Data.RunMode==runMode) && (!ascension.HasValue || Data.Ascension==ascension))return;
        if(runMode.Length>0)Data.RunMode=runMode;
        if(ascension.HasValue)Data.Ascension=ascension;
        Data.Outcome=outcome;
        SaveHistory();
    }

    public void SetConsoleDeck(List<ConsoleDeckCard>? cards,List<ConsoleItem>? items)
    {
        if(folder==null || (Data.ConsoleDeck??[]).SequenceEqual(cards??[]) && (Data.ConsoleItems??[]).SequenceEqual(items??[]))return;
        Data.ConsoleDeck=cards;
        Data.ConsoleItems=items;
        historyDirty=true;
        RequestHistorySave();
    }

    public bool SetRoute(List<RouteNodeReport> nodes)
    {
        if (folder == null) return false;
        RunRoute.KeepKnownLabels(nodes,Data.Route);
        var linked = RunRoute.WithBattles(nodes, Data.Battles, Active);
        var snapshot=JsonSerializer.SerializeToUtf8Bytes(linked);
        routeSnapshot??=JsonSerializer.SerializeToUtf8Bytes(Data.Route);
        if(snapshot.AsSpan().SequenceEqual(routeSnapshot))
        {
            if(historyDirty)RequestHistorySave();
            return false;
        }
        Data.Route = linked;
        routeSnapshot=snapshot;
        historyDirty=true;
        RequestHistorySave();
        return true;
    }

    public void Finish(BattleReport battle)
    {
        if (folder == null || !ReferenceEquals(Active, battle)) return;
        battle.Completed = true;
        Data.Battles.RemoveAll(b => b.Id == battle.Id);
        Data.Battles.Add(battle);
        SaveHistory();
        Active = null;
        checkpoint = null;
        Write<BattleReport?>(Path.Combine(folder, "active.json"), null);
    }

    public void Abort(BattleReport battle)
    {
        if (!ReferenceEquals(Active, battle)) return;
        SaveActive();
        checkpoint = Active;
        Active = null;
    }

    public void Close()
    {
        SaveActive();
        if(historyDirty)SaveHistory();
        folder = null;
        Active = null;
        checkpoint = null;
        routeSnapshot=null;
        pendingHistorySave=null;
        Data = new();
    }

    // Old reports carried a run key but no profile ID. Once a matching live run adopts
    // one, a copied save in another slot must not import the same account's history.
    private static bool ClaimLegacyProfile(string file, string destination)
    {
        string claim = file + ".profile";
        string owner = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(destination)));
        if (!File.Exists(claim))
        {
            try
            {
                using var stream = new FileStream(claim, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var writer = new StreamWriter(stream);
                writer.Write(owner);
                return true;
            }
            catch (IOException) when (File.Exists(claim)) { }
        }
        return File.ReadAllText(claim) == owner;
    }

    private void RequestHistorySave()
    {
        if(scheduleHistorySave==null){SaveHistory();return;}
        if(pendingHistorySave!=null)return;
        var ticket=new object();
        pendingHistorySave=ticket;
        try { scheduleHistorySave(()=>
        {
            if(!ReferenceEquals(ticket,pendingHistorySave))return;
            pendingHistorySave=null;
            if(historyDirty)SaveHistory();
        }); }
        catch
        {
            if(ReferenceEquals(ticket,pendingHistorySave))pendingHistorySave=null;
            throw;
        }
    }

    private void SaveHistory()
    {
        // Keep immediate changes pending for Close if the write fails.
        historyDirty=true;
        ArchiveStorage.SaveHistory(folder!,Data);
        historyDirty=false;
        pendingHistorySave=null;
    }
}
