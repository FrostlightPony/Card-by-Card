using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Contracts;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Recording;

internal sealed class RunSession(IRunArchive archive)
{
    private List<BattleReport>? combinedHistory;
    private readonly List<BattleReport> recovered = [];
    private (BattleReport Battle, Func<bool> Select)? pendingStart;

    internal RunArchiveData Data => archive.Data;
    internal BattleReport? Current { get; private set; }
    internal IReadOnlyList<BattleReport> History => combinedHistory ?? Data.Battles;
    internal IReadOnlyList<RouteNodeReport> Route => RunRoute.WithBattles(Data.Route, History, Current);

    internal void Select(string profile, string key, string legacyFile, string? seed, string? resumeKey)
    {
        var previous = Data;
        try { archive.Select(profile, key, legacyFile, seed, resumeKey); }
        finally { if (!ReferenceEquals(previous, Data)) Reset(); }
    }

    internal void ResumeAtCheckpoint(int settledFloors)
    {
        try { archive.ResumeAtCheckpoint(settledFloors); }
        finally { Reset(); }
    }

    internal void Recover(RunArchiveData live, Func<RunArchiveData?> readSibling)
    {
        ForgetRecovered();
        if (readSibling() is not {} sibling) return;
        var known = Data.Battles.Select(b => b.Id).Concat(Data.SupersededAttempts.Select(b => b.Id)).ToHashSet();
        MultiplayerRunHistory.IncludeBattles(live, sibling);
        recovered.AddRange(live.Battles.Where(b => !known.Contains(b.Id)));
        if (recovered.Count > 0)
        {
            combinedHistory = [];
            RefreshHistory();
        }
    }

    internal bool Owns(BattleReport battle) =>
        ReferenceEquals(Current, battle) || ReferenceEquals(pendingStart?.Battle, battle);

    internal void Begin(BattleReport battle, Func<bool> select)
    {
        Current = null;
        pendingStart = null;
        if (select()) Register(battle);
        else pendingStart = (battle, select);
    }

    private void Register(BattleReport battle)
    {
        Current = battle;
        try { archive.Begin(battle); }
        finally
        {
            if (combinedHistory != null)
            {
                recovered.RemoveAll(b => b.Id == battle.Id || b.Floor > battle.Floor);
                RefreshHistory();
            }
        }
    }

    internal void Finish(BattleReport battle)
    {
        if (!Owns(battle)) return;
        try
        {
            if (pendingStart is {} pending)
            {
                pendingStart = null;
                if (!pending.Select()) return;
                Register(battle);
            }
            archive.Finish(battle);
        }
        finally { Current = null; RefreshHistory(); }
    }

    internal void Abort(BattleReport battle)
    {
        if (ReferenceEquals(pendingStart?.Battle, battle)) pendingStart = null;
        if (!ReferenceEquals(Current, battle)) return;
        try { archive.Abort(battle); }
        finally { Current = null; }
    }

    internal void Close()
    {
        Reset();
        archive.Close();
    }

    private void Reset()
    {
        pendingStart = null;
        Current = null;
        ForgetRecovered();
    }

    internal bool SetRoute(List<RouteNodeReport> nodes) => archive.SetRoute(nodes);
    internal void SetConsoleDeck(List<ConsoleDeckCard>? cards,List<ConsoleItem>? items) => archive.SetConsoleDeck(cards,items);
    internal void SetOutcome(RunOutcome outcome,string runMode="",int? ascension=null) => archive.SetOutcome(outcome,runMode,ascension);
    internal void SaveActive() => archive.SaveActive();

    private void ForgetRecovered()
    {
        combinedHistory = null;
        recovered.Clear();
    }

    private void RefreshHistory()
    {
        if (combinedHistory == null) return;
        combinedHistory.Clear();
        combinedHistory.AddRange(Data.Battles.Concat(recovered).OrderBy(b => b.Floor).ThenBy(b => b.RouteRoomIndex));
    }
}
