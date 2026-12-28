using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using static CombatStatistics.Core.ArchiveStorage;

namespace CombatStatistics.Core;

internal static class ArchiveTransfer
{
    private const int MaxReportBytes = 64 * 1024 * 1024;
    private const long MaxPackageBytes = 1024L * 1024 * 1024;

    internal static ArchiveTransferResult Export(string profile,IReadOnlyList<ArchivedRunInfo> rows,string path)
    {
        CheckZipPath(path);
        if (rows.Count==0) return new(0,0,0);
        var root=Path.Combine(profile,"runs");
        if (!Directory.Exists(root) || IsLink(root)) return new(0,rows.Count,0);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        int written=0,skipped=0,failed=0;
        long bytes=0;
        try
        {
            using (var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using (var zip=new ZipArchive(file,ZipArchiveMode.Create))
            {
                foreach (var row in rows)
                {
                    var reports=new List<(string Name,string Source,RunArchiveData Report)>();
                    try
                    {
                        foreach (var key in row.Members)
                        {
                            string dir=DirectoryFor(profile,key),history=HistoryPath(dir);
                            if (!Directory.Exists(dir) || !IsRunDirectory(dir) || !File.Exists(history) || IsLink(history))
                                throw new InvalidDataException("Archive moved or contains a link.");
                            var run=CheckReport(Read<RunArchiveData>(history),export:true);
                            if (run.RunKey!=key) throw new InvalidDataException("Archive key changed.");
                            if (run.Outcome==RunOutcome.Unknown && row.Outcome is RunOutcome.Victory or RunOutcome.Defeat)
                                run.Outcome=row.Outcome;
                            if(run.RunMode.Length==0)run.RunMode=row.RunMode;
                            run.Ascension??=row.Ascension;
                            if (run.Battles.Count+run.Route.Count==0)
                            {
                                reports.Clear();
                                break;
                            }
                            reports.Add((EntryName(dir),history,run));
                        }
                    }
                    catch (Exception error) when (TransferError(error))
                    {
                        failed++;
                        continue;
                    }
                    if (reports.Count==0)
                    {
                        skipped++;
                        continue;
                    }
                    foreach (var (name,source,report) in reports)
                    {
                        var data=JsonSerializer.SerializeToUtf8Bytes(report);
                        bytes+=data.Length;
                        if (data.Length>MaxReportBytes || bytes>MaxPackageBytes)
                            throw new InvalidDataException("Archive package exceeds its uncompressed size limit.");
                        var entry=zip.CreateEntry(name,CompressionLevel.Fastest);
                        DateTime changed=File.GetLastWriteTime(source);
                        if (changed.Year is >=1980 and <=2107) entry.LastWriteTime=changed;
                        using var output=entry.Open();
                        output.Write(data);
                    }
                    written++;
                }
            }
            if (written>0) CommitMove(()=>File.Move(temp,path,true));
            return new(written,skipped,failed);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static ArchiveTransferResult Import(string profile,string path,Func<RunArchiveData,bool> isProtected)
    {
        CheckZipPath(path);
        using var input=File.OpenRead(path);
        using var zip=new ZipArchive(input,ZipArchiveMode.Read);
        var root=Path.Combine(profile,"runs");
        Directory.CreateDirectory(root);
        if (IsLink(root)) throw new InvalidDataException("Archive root is a link.");
        int written=0,skipped=0,failed=0;
        long budget=MaxPackageBytes;
        foreach (var entry in zip.Entries)
        {
            if (entry.Name.Length==0) continue;
            try
            {
                if (entry.Name!=PlainName || entry.FullName.Length!="runs/".Length+64+1+PlainName.Length ||
                    !entry.FullName.StartsWith("runs/",StringComparison.Ordinal) ||
                    entry.Length<=0 || entry.Length>MaxReportBytes || entry.Length>budget)
                    throw new InvalidDataException("Unexpected or oversized archive entry.");
                budget-=entry.Length;
                var data=new byte[(int)entry.Length];
                using (var stream=entry.Open())
                {
                    stream.ReadExactly(data);
                    if (stream.ReadByte()!=-1) throw new InvalidDataException("Archive entry exceeds its declared size.");
                }
                var run=CheckReport(JsonSerializer.Deserialize<RunArchiveData>(data));
                string dir=DirectoryFor(profile,run.RunKey);
                if (!entry.FullName.Equals(EntryName(dir),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Archive entry does not match its key.");
                if (isProtected(run) || Directory.Exists(dir) || File.Exists(dir))
                {
                    skipped++;
                    continue;
                }
                if (Install(root,dir,run,entry.LastWriteTime.UtcDateTime)) written++;
                else skipped++;
            }
            catch (Exception error) when (TransferError(error)) { failed++; }
        }
        return new(written,skipped,failed);
    }

    private static bool Install(string root,string dir,RunArchiveData run,DateTime updated)
    {
        string staging=Path.Combine(root,".importing-"+Guid.NewGuid().ToString("N"));
        string report=Path.Combine(staging,CompressedName);
        try
        {
            Write(report,run,overwrite:false);
            File.SetLastWriteTimeUtc(report,updated);
            try { CommitMove(()=>Directory.Move(staging,dir)); }
            catch (IOException) when (Directory.Exists(dir) || File.Exists(dir)) { return false; }
            return true;
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                File.Delete(report);
                Directory.Delete(staging);
            }
        }
    }

    private static RunArchiveData CheckReport(RunArchiveData? run,bool export=false)
    {
        if (run==null || string.IsNullOrWhiteSpace(run.RunKey))
            throw new InvalidDataException("Missing archive key.");
        run.Seed??="";
        run.NativeResumeKey??="";
        run.Battles??=[];
        run.Route??=[];
        run.SupersededAttempts??=[];
        if (run.Battles.Any(b=>b==null) || run.Route.Any(n=>n==null))
            throw new InvalidDataException("Invalid report.");
        if (export) run.Battles.RemoveAll(b=>!b.Completed);
        else if (run.Battles.Count+run.Route.Count==0 || run.Battles.Any(b=>!b.Completed))
            throw new InvalidDataException("Report is empty or incomplete.");
        return run;
    }

    private static string EntryName(string dir) => "runs/"+Path.GetFileName(dir)+"/"+PlainName;

    private static void CheckZipPath(string path)
    {
        if (!Path.GetExtension(path).Equals(".zip",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Expected a ZIP archive path.");
    }

    private static bool TransferError(Exception error)
        => error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException;
}
