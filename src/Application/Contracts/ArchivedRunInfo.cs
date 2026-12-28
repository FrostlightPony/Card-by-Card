using System;
using System.Collections.Generic;

namespace CombatStatistics.Core;

public sealed record ArchivedRunInfo
{
    public string Key { get; init; } = "";
    public string NativeResumeKey { get; init; } = "";
    public string RunMode { get; set; } = "";
    public int? Ascension { get; set; }
    public string Seed { get; set; } = "";
    public DateTime UpdatedUtc { get; init; }
    public int Floors { get; init; }
    public int Battles { get; init; }
    public List<PlayerReport> Players { get; init; } = new();
    public bool InProgress { get; init; }
    public RunOutcome Outcome { get; init; }
    public long Bytes { get; init; }
    public bool CanDelete { get; internal set; }
    internal string[] Members { get; init; } = [];
}

internal sealed record ArchiveDeletion(int Removed,int Failed,int CleanupPending);
internal sealed record ArchiveTransferResult(int Written,int Skipped,int Failed);
