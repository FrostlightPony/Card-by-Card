using CombatStatistics.Application.Contracts;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using static CombatStatistics.Core.ArchiveStorage;

namespace CombatStatistics.Core;

public sealed class ArchiveCatalog : IArchiveCatalog
{
    private readonly ConcurrentDictionary<string,Summary> cache=new();
    private sealed record Summary(FileStamp Stamp,ArchivedRunInfo Info)
    {
        internal bool FromDisk {get;init;}
    }
    private readonly record struct FileStamp(string Name,long Size,DateTime Modified,long ActiveSize,DateTime ActiveModified);
    private sealed record JoinedSummary((ArchivedRunInfo Run,bool Native)[] Parts,ArchivedRunInfo? Summary);
    private readonly ConcurrentDictionary<(string Profile,string Family,string Seed),JoinedSummary> joined=new();

    // Retain the fields used by Describe, WithBattles and MultiplayerRunHistory.
    // Opening a report still reads the complete record with all its migrations.
    private static readonly JsonSerializerOptions SummaryOptions=CreateSummaryOptions();
    private static JsonSerializerOptions CreateSummaryOptions()
    {
        var resolver=new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(type=>
        {
            string[]? keep=type.Type==typeof(BattleReport)
                ?["Id","AttemptId","Completed","Floor","Players","RouteNodeId","RouteRoomIndex","EncounterId","BattleKind"]
                :type.Type==typeof(PlayerReport)?["Id","Name","UsesCharacterName","CharacterId","Vitals"]
                :type.Type==typeof(RouteRoomReport)?["RoomType","ModelId","IsFallback","PlayerVitals","EntryDecks","MonsterIds","TurnsTaken"]
                :type.Type==typeof(RoomEntryDeck)?["Name","UsesCharacterName","CharacterId"]
                :type.Type==typeof(RouteChoiceReport)?["Kind","Key","Chosen"]
                :type.Type==typeof(RouteResultReport)?["Kind","ModelId","RelatedId","Amount","UpgradeLevel"]:null;
            if(keep==null)return;
            // The positional constructor requires Cards, which the history list skips.
            if(type.Type==typeof(RoomEntryDeck))type.CreateObject=()=>new RoomEntryDeck("","",false,[]);
            type.OnDeserialized=null;
            for(int i=type.Properties.Count-1;i>=0;i--)
                if(!keep.Contains(type.Properties[i].Name))type.Properties.RemoveAt(i);
        });
        return new JsonSerializerOptions {TypeInfoResolver=resolver};
    }

    public List<ArchivedRunInfo> List(string profile,string liveKey,IReadOnlySet<string>? nativeHistory=null,
        IReadOnlySet<long>? savedRunStarts=null,CancellationToken cancellation=default,string? summaryPath=null)
        => ListRows(profile,Index(profile,cancellation:cancellation,summaryPath:summaryPath),liveKey,nativeHistory,savedRunStarts,cancellation);

    public ArchivedRunInfo? FindNativeRun(string profile,string key,string seed,IReadOnlySet<string> nativeHistory)
    {
        // Solo saves keep their native key. A co-op resume can also have local archive keys.
        var family=MultiplayerRunHistory.Family(key);
        var candidates=family==null ? Index(profile,DirectoryFor(profile,key)) :
            Index(profile).Where(row=>MultiplayerRunHistory.Family(row.Key)==family);
        var rows=ListRows(profile,candidates.Where(row=>row.Seed.Length==0 || row.Seed==seed),"",nativeHistory,null);
        var matches=rows.Where(row=>row.NativeResumeKey==key || row.Members.Contains(key)).Take(2).ToList();
        return matches.Count==1?matches[0]:null;
    }

    private List<ArchivedRunInfo> ListRows(string profile,IEnumerable<ArchivedRunInfo> index,string liveKey,
        IReadOnlySet<string>? nativeHistory,IReadOnlySet<long>? savedRunStarts,CancellationToken cancellation=default)
    {
        var rows=new List<ArchivedRunInfo>();
        foreach(var family in index.GroupBy(i=>(Family:MultiplayerRunHistory.Family(i.Key)??i.Key,i.Seed)))
        {
            cancellation.ThrowIfCancellationRequested();
            var candidates=family.Select(info=>info with {CanDelete=!info.InProgress && info.Key!=liveKey &&
                !HasSavedRun(info.Key,savedRunStarts) && !HasSavedRun(info.NativeResumeKey,savedRunStarts)}).ToList();
            ArchivedRunInfo? merged=null;
            if(candidates.Count>1)
            {
                // Index replaces the summary object when either file changes. Only
                // reuse a merge if both the inputs and native history matches agree.
                var key=(profile,family.Key.Family,family.Key.Seed);
                var parts=family.Select(i=>(i,HasNativeHistory(i.Key,nativeHistory))).ToArray();
                if(!joined.TryGetValue(key,out var old) || !old.Parts.SequenceEqual(parts))
                {
                    var data=ReadJoined(profile,candidates,nativeHistory,SummaryOptions);
                    old=new(parts,data==null?null:Describe(data,candidates.Max(c=>c.UpdatedUtc),candidates.Sum(c=>c.Bytes)));
                    joined[key]=old;
                }
                merged=old.Summary;
            }
            if(merged!=null)
            {
                if(!candidates.Any(c=>c.Key==liveKey))
                    rows.Add(merged with
                    {
                        Members=candidates.Select(c=>c.Key).ToArray(),
                        NativeResumeKey=candidates.FirstOrDefault(c=>c.NativeResumeKey.Length>0)?.NativeResumeKey??"",
                        CanDelete=candidates.All(c=>c.CanDelete),
                        InProgress=candidates.Any(c=>c.InProgress)
                    });
            }
            else rows.AddRange(candidates.Where(c=>c.Key!=liveKey));
        }
        return rows.OrderByDescending(i=>i.UpdatedUtc).ThenBy(i=>i.Key,StringComparer.Ordinal).ToList();
    }

    private List<ArchivedRunInfo> Index(string profile,string? onlyDirectory=null,CancellationToken cancellation=default,
        string? summaryPath=null,bool openingReport=false)
    {
        var list=new List<ArchivedRunInfo>();
        string root=Path.Combine(profile,"runs");
        if(!Directory.Exists(onlyDirectory??root)) return list;
        // Only browsing supplies a snapshot. Resume, deletion, export and native
        // history matching always recheck entries sourced from this disposable file.
        var saved=summaryPath==null?null:ReadFile<Dictionary<string,Summary>>(summaryPath);
        var next=summaryPath==null?null:new Dictionary<string,Summary>();
        bool changed=false;
        foreach(string dir in onlyDirectory==null?Directory.EnumerateDirectories(root):new[]{onlyDirectory})
        {
            cancellation.ThrowIfCancellationRequested();
            if(!Directory.Exists(dir) || !IsRunDirectory(dir))continue;
            var file=new FileInfo(HistoryPath(dir));
            if(!file.Exists)continue;
            var active=new FileInfo(Path.Combine(dir,CheckpointName));
            var stamp=new FileStamp(file.Name,file.Length,file.LastWriteTimeUtc,active.Exists?active.Length:-1,
                active.Exists?active.LastWriteTimeUtc:default);
            string id=Path.GetFileName(dir);
            var prior=saved?.GetValueOrDefault(id);
            if(!cache.TryGetValue(dir,out var cached) || cached.Stamp!=stamp || (summaryPath==null && !openingReport && cached.FromDisk))
            {
                // Older summaries always omitted the party before the first battle.
                if(prior?.Stamp==stamp && prior.Info is {Key.Length:>0,Players:not null,Seed:not null,NativeResumeKey:not null,RunMode:not null} info &&
                    (info.Battles>0 || info.Players.Count>0) &&
                    StringComparer.OrdinalIgnoreCase.Equals(dir,DirectoryFor(profile,info.Key)) &&
                    info.Players.All(p=>p is {Id:not null,Name:not null,CharacterId:not null}))
                    cached=new(stamp,info with {Members=[info.Key]}) {FromDisk=true};
                else
                {
                    var data=ReadDirectory(dir,SummaryOptions);
                    if(data==null || !StringComparer.OrdinalIgnoreCase.Equals(dir,DirectoryFor(profile,data.RunKey)) ||
                        (data.Battles.Count==0 && data.Route.Count==0)) continue;
                    var updated=stamp.Modified>stamp.ActiveModified?stamp.Modified:stamp.ActiveModified;
                    cached=new(stamp,Describe(data,updated,OwnedFiles(dir).Sum(f=>f.Length)));
                    changed=true;
                }
                cache[dir]=cached;
            }
            if(next!=null)
            {
                next[id]=cached;
                changed|=prior?.Stamp!=stamp;
            }
            list.Add(cached.Info);
        }
        cancellation.ThrowIfCancellationRequested();
        if(next!=null && (changed || next.Count!=(saved?.Count??0)))
        {
            try { ArchiveStorage.Write(summaryPath!,next); }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
        }
        return list;
    }

    private static IEnumerable<PlayerReport> Roster(RunArchiveData data) =>
        data.Battles.Count>0 ? data.Battles.SelectMany(b=>b.Players) :
        data.Route.SelectMany(n=>n.Rooms).SelectMany(r=>r.EntryDecks?.AsEnumerable()??[])
            .Select(entry=>entry.Value.ToPlayer(entry.Key));

    private static ArchivedRunInfo Describe(RunArchiveData data,DateTime updated,long bytes) =>
        new() {
            Key=data.RunKey, NativeResumeKey=data.NativeResumeKey, Seed=data.Seed, RunMode=data.RunMode, Ascension=data.Ascension, UpdatedUtc=updated,
            Battles=data.Battles.Count+data.Route.Sum(n=>n.Rooms.Count(r=>RunRoute.CombatRoom(r) && r.BattleIds.Count==0)),
            Floors=data.Route.Select(n=>n.Floor).Concat(data.Battles.Select(b=>b.Floor)).DefaultIfEmpty(0).Max(),
            InProgress=data.Battles.Any(b=>!b.Completed), Bytes=bytes, Members=[data.RunKey],
            Outcome=data.Outcome is RunOutcome.Victory or RunOutcome.Defeat?data.Outcome:RunOutcome.Unknown,
            Players=Roster(data).GroupBy(p=>p.Id).Select(g=>
            {
                var p=g.Last();
                var end=data.Route.LastOrDefault();
                var room=end?.Rooms.LastOrDefault();
                var vitals=room?.PlayerVitals.GetValueOrDefault(p.Id);
                // Once the run ends, the native floor HP survives cleanup of the live player.
                if((vitals==null || data.Outcome is RunOutcome.Victory or RunOutcome.Defeat) &&
                    end?.Players.Find(r=>r.PlayerId==p.Id) is {MaxHp:>0} last)
                    vitals=new(last.CurrentHp,last.MaxHp,vitals?.Gold??last.CurrentGold);
                if(vitals==null && data.Battles.LastOrDefault() is {} battle && (end==null || room?.BattleIds.Contains(battle.Id)==true))
                    vitals=p.Vitals;
                return new PlayerReport { Id=p.Id,Name=p.Name,UsesCharacterName=p.UsesCharacterName,CharacterId=p.CharacterId,Vitals=vitals };
            }).ToList()
        };

    public RunArchiveData? Read(string profile,string key,IReadOnlySet<string>? nativeHistory=null)
    {
        var family=MultiplayerRunHistory.Family(key);
        if(family==null)return ReadSingle(profile,key);
        // The selected family's complete records are checked again by ReadJoined.
        var index=Index(profile,openingReport:true);
        var entry=index.Find(i=>i.Key==key);
        if(entry==null)return null;
        var candidates=index.Where(i=>i.Seed==entry.Seed && MultiplayerRunHistory.Family(i.Key)==family).ToList();
        return ReadJoined(profile,candidates,nativeHistory)??ReadSingle(profile,key);
    }

    private static RunArchiveData? ReadJoined(string profile,List<ArchivedRunInfo> group,IReadOnlySet<string>? nativeHistory,
        JsonSerializerOptions? options=null)
    {
        if(group.Count<2)return null;
        var identities=group.SelectMany(i=>new[]{HasNativeHistory(i.Key,nativeHistory)?i.Key:"",i.NativeResumeKey})
            .Where(id=>!string.IsNullOrEmpty(id)).Distinct();
        if(identities.Skip(1).Any())return null;
        // Require mutual agreement. A shared early checkpoint can fit independent later branches.
        var fragments=new List<RunArchiveData>();
        foreach(var info in group.OrderByDescending(i=>i.Floors).ThenByDescending(i=>HasNativeHistory(i.Key,nativeHistory))
            .ThenByDescending(i=>i.UpdatedUtc))
        {
            var data=ReadSingle(profile,info.Key,options);
            if(data==null || fragments.Any(other=>!MultiplayerRunHistory.Matches(data,other)))return null;
            fragments.Add(data);
        }
        var target=fragments[0];
        foreach(var fragment in fragments.Skip(1))MultiplayerRunHistory.IncludeBattles(target,fragment);
        var outcomes=fragments.Select(f=>f.Outcome).Where(o=>o is RunOutcome.Victory or RunOutcome.Defeat).Distinct().ToArray();
        target.Outcome=outcomes.Length==1?outcomes[0]:RunOutcome.Unknown;
        var modes=fragments.Select(f=>f.RunMode).Where(m=>m.Length>0).Distinct().ToArray();
        target.RunMode=modes.Length==1?modes[0]:"";
        var ascensions=fragments.Select(f=>f.Ascension).Where(a=>a.HasValue).Distinct().ToArray();
        target.Ascension=ascensions.Length==1?ascensions[0]:null;
        return target;
    }

    private static bool HasNativeHistory(string key,IReadOnlySet<string>? names) =>
        names!=null && key.Split('-') is {Length:>=4} parts && names.Contains(parts[1]+".run");

    private static bool HasSavedRun(string key,IReadOnlySet<long>? starts) =>
        starts!=null && key.Split('-') is {Length:>=3} parts && long.TryParse(parts[1],out var time) && starts.Contains(time);

    private IEnumerable<ArchivedRunInfo> ConfirmedRows(string profile,string liveKey,IReadOnlyList<ArchivedRunInfo> selected,
        IReadOnlySet<string>? nativeHistory,IReadOnlySet<long>? savedRunStarts,bool export=false,
        IReadOnlySet<string>? approvedProtected=null)
    {
        var confirmed=selected.ToDictionary(r=>r.Key,r=>(r.CanDelete,r.Members),StringComparer.Ordinal);
        return List(profile,liveKey,nativeHistory,savedRunStarts).Where(r=>confirmed.TryGetValue(r.Key,out var choice) &&
            (r.CanDelete || export && !choice.CanDelete || approvedProtected?.Contains(r.Key)==true) &&
            new HashSet<string>(choice.Members,StringComparer.Ordinal).SetEquals(r.Members));
    }

    ArchiveTransferResult IArchiveCatalog.Export(string profile,string liveKey,IReadOnlyList<ArchivedRunInfo> selected,
        IReadOnlySet<string> nativeHistory,IReadOnlySet<long> savedRunStarts,string path)
    {
        var outcomes=selected.ToDictionary(r=>r.Key,r=>r.Outcome,StringComparer.Ordinal);
        var modes=selected.ToDictionary(r=>r.Key,r=>r.RunMode,StringComparer.Ordinal);
        var ascensions=selected.ToDictionary(r=>r.Key,r=>r.Ascension,StringComparer.Ordinal);
        var rows=ConfirmedRows(profile,liveKey,selected,nativeHistory,savedRunStarts,export:true)
            .Select(r=>r with {Outcome=r.Outcome==RunOutcome.Unknown?outcomes[r.Key]:r.Outcome,
                RunMode=r.RunMode.Length==0?modes[r.Key]:r.RunMode,Ascension=r.Ascension??ascensions[r.Key]}).ToList();
        var result=ArchiveTransfer.Export(profile,rows,path);
        return result with { Skipped=result.Skipped+selected.Count-rows.Count };
    }

    ArchiveTransferResult IArchiveCatalog.Import(string profile,string liveKey,IReadOnlySet<long> savedRunStarts,string path)
        => ArchiveTransfer.Import(profile,path,run=>run.RunKey==liveKey ||
            HasSavedRun(run.RunKey,savedRunStarts) || HasSavedRun(run.NativeResumeKey,savedRunStarts));

    ArchiveDeletion IArchiveCatalog.Delete(string profile, string liveKey, IReadOnlyList<ArchivedRunInfo> selected,
        IReadOnlySet<string>? nativeHistory, IReadOnlySet<long>? savedRunStarts, IReadOnlySet<string>? approvedProtected)
        => Delete(profile, liveKey, selected, nativeHistory, savedRunStarts, approvedProtected);

    internal ArchiveDeletion Delete(string profile,string liveKey,IReadOnlyList<ArchivedRunInfo> selected,
        IReadOnlySet<string>? nativeHistory=null,IReadOnlySet<long>? savedRunStarts=null,IReadOnlySet<string>? approvedProtected=null)
    {
        var root=Path.Combine(profile,"runs");
        if(!Directory.Exists(root) || IsLink(root))return new(0,selected.Count,0);
        var rows=ConfirmedRows(profile,liveKey,selected,nativeHistory,savedRunStarts,approvedProtected:approvedProtected);
        int removed=0,pending=0;
        foreach(var row in rows)
        {
            var detached=new List<(string Source,string Discarded)>();
            try
            {
                foreach(string key in row.Members)
                {
                    string dir=DirectoryFor(profile,key);
                    if(!Directory.Exists(dir) || !IsRunDirectory(dir))throw new IOException("Archive directory moved.");
                    var files=OwnedFiles(dir).ToList();
                    if(Directory.EnumerateFileSystemEntries(dir).Count()!=files.Count ||
                        files.Any(f=>(f.Attributes&FileAttributes.ReadOnly)!=0))
                        throw new IOException("Archive contains unrelated or read-only files.");
                    var report=ReadSingle(profile,key);
                    if(report==null || approvedProtected?.Contains(row.Key)!=true && report.Battles.Any(b=>!b.Completed))
                        throw new IOException("Archive changed.");
                }
                foreach(string key in row.Members)
                {
                    string dir=DirectoryFor(profile,key);
                    string discarded=Path.Combine(root,".deleting-"+Guid.NewGuid().ToString("N"));
                    Directory.Move(dir,discarded);
                    detached.Add((dir,discarded));
                    cache.TryRemove(dir,out _);
                }
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            {
                foreach(var (source,discarded) in detached)
                    try {Directory.Move(discarded,source);}
                    catch(Exception rollback) when(rollback is IOException or UnauthorizedAccessException) {pending++;}
                continue;
            }
            removed++;
            bool incomplete=false;
            foreach(var (_,discarded) in detached)
            {
                try
                {
                    foreach(var file in OwnedFiles(discarded))File.Delete(file.FullName);
                    Directory.Delete(discarded);
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException) {incomplete=true;}
            }
            if(incomplete)pending++;
        }
        return new(removed,selected.Count-removed,pending);
    }

    public string ResolveResume(string profile,RunArchiveData live,IReadOnlySet<string>? nativeHistory=null,string? localCheckpointKey=null)
    {
        string? family=MultiplayerRunHistory.Family(live.RunKey);
        if(family==null)return live.RunKey;
        var index=Index(profile);
        if(index.Any(i=>i.Key==live.RunKey))return live.RunKey;
        var eligible=index.Where(i=>i.Seed==live.Seed && MultiplayerRunHistory.Family(i.Key)==family &&
                !HasNativeHistory(i.Key,nativeHistory) && !HasNativeHistory(i.NativeResumeKey,nativeHistory)).ToList();
        var identified=eligible.Where(i=>i.NativeResumeKey==live.RunKey || i.Key==localCheckpointKey).Take(2).ToArray();
        if(identified.Length>0)return identified.Length==1?identified[0].Key:live.RunKey;
        var matching=eligible
            .Where(i=>ReadSingle(profile,i.Key) is {} archive &&
                (MultiplayerRunHistory.MatchesInterrupted(archive,live) || MultiplayerRunHistory.Matches(archive,live)))
            .Take(2).ToArray();
        return matching.Length==1?matching[0].Key:live.RunKey;
    }

    private static RunArchiveData? ReadSingle(string profile,string key,JsonSerializerOptions? options=null)
    {
        var data=ReadDirectory(DirectoryFor(profile,key),options);
        return data?.RunKey==key ? data:null;
    }

    private static T? ReadFile<T>(string path,JsonSerializerOptions? options=null) where T:class
    {
        try { return ArchiveStorage.Read<T>(path,options); }
        catch(IOException) { return null; }
        catch(UnauthorizedAccessException) { return null; }
        catch(InvalidDataException) { return null; }
        catch(JsonException) { return null; }
    }

    private static RunArchiveData? ReadDirectory(string dir,JsonSerializerOptions? options=null)
    {
        var data=ReadFile<RunArchiveData>(HistoryPath(dir),options);
        if(data==null || string.IsNullOrEmpty(data.RunKey)) return null;
        data.Battles??=new();
        data.SupersededAttempts??=new();
        data.Route??=new();
        var active=ReadFile<BattleReport>(Path.Combine(dir,CheckpointName),options);
        if(active!=null && !data.Battles.Any(b=>b.Id==active.Id) &&
            !data.SupersededAttempts.Any(b=>active.AttemptId.Length>0 && b.AttemptId==active.AttemptId))
            data.Battles.Add(active);
        data.Route=RunRoute.WithBattles(data.Route,data.Battles);
        return data;
    }
}
