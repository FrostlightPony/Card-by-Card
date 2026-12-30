using System.Collections.Generic;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Contracts;

public interface IRunArchive
{
    RunArchiveData Data { get; }
    void Select(string profileDirectory, string runKey, string? legacyReport = null, string? seed = null, string? nativeResumeKey = null);
    void ResumeAtCheckpoint(int settledFloors);
    void Begin(BattleReport battle);
    void Finish(BattleReport battle);
    void Abort(BattleReport battle);
    bool SetRoute(List<RouteNodeReport> nodes);
    void SetConsoleDeck(List<ConsoleDeckCard>? cards,List<ConsoleItem>? items);
    void SetOutcome(RunOutcome outcome,string runMode="",int? ascension=null);
    void SaveActive();
    void Close();
}

internal interface IArchiveCatalog
{
    List<ArchivedRunInfo> List(string profile, string liveKey, IReadOnlySet<string>? nativeHistory, IReadOnlySet<long>? savedRunStarts,
        System.Threading.CancellationToken cancellation=default,string? summaryPath=null);
    ArchivedRunInfo? FindNativeRun(string profile, string key, string seed, IReadOnlySet<string> nativeHistory);
    RunArchiveData? Read(string profile, string key, IReadOnlySet<string>? nativeHistory);
    string ResolveResume(string profile, RunArchiveData live, IReadOnlySet<string>? nativeHistory, string? localCheckpointKey);
    ArchiveDeletion Delete(string profile, string liveKey, IReadOnlyList<ArchivedRunInfo> selected,
        IReadOnlySet<string>? nativeHistory, IReadOnlySet<long>? savedRunStarts, IReadOnlySet<string>? approvedProtected);
    ArchiveTransferResult Export(string profile, string liveKey, IReadOnlyList<ArchivedRunInfo> selected,
        IReadOnlySet<string> nativeHistory, IReadOnlySet<long> savedRunStarts, string path);
    ArchiveTransferResult Import(string profile, string liveKey, IReadOnlySet<long> savedRunStarts, string path);
}
