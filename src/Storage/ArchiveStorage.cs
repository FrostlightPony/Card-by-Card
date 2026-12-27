using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace CombatStatistics.Core;

internal static class ArchiveStorage
{
    internal const string PlainName="run.json", CompressedName="run.json.gz", CheckpointName="active.json";
    private static readonly string[] OwnedNames=[PlainName,CompressedName,CheckpointName,"portrait-recovery.json"];

    internal static string DirectoryFor(string profile,string key) =>
        Path.Combine(profile,"runs",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))));

    internal static bool IsRunDirectory(string dir)
    {
        var name=Path.GetFileName(dir);
        return name.Length==64 && name.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F' or >= 'a' and <= 'f') && !IsLink(dir);
    }

    internal static bool IsLink(string path) => (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;

    internal static string HistoryPath(string dir)
    {
        var compressed=Path.Combine(dir,CompressedName);
        return File.Exists(compressed)?compressed:Path.Combine(dir,PlainName);
    }

    internal static T? Read<T>(string path,JsonSerializerOptions? options=null) where T:class
    {
        if(!File.Exists(path))return null;
        // A background history read can finish on the old file after a save replaces it.
        using var input=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        if(!path.EndsWith(".gz",StringComparison.Ordinal))return JsonSerializer.Deserialize<T>(input,options);
        using var bytes=new GZipStream(input,CompressionMode.Decompress);
        return JsonSerializer.Deserialize<T>(bytes,options);
    }

    internal static void Write<T>(string path,T value,bool overwrite=true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                if(path.EndsWith(".gz",StringComparison.Ordinal))
                {
                    using var compressed=new GZipStream(file,CompressionLevel.Fastest);
                    JsonSerializer.Serialize(compressed,value);
                }
                else JsonSerializer.Serialize(file,value);
            }
            // Move cannot overwrite an open Windows file, even when the reader shares deletion.
            if(overwrite && OperatingSystem.IsWindows() && File.Exists(path))
                CommitMove(()=>File.Replace(temp,path,null));
            else CommitMove(()=>File.Move(temp,path,overwrite));
        }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }

    // Windows can briefly deny a rename while a handle is closing. Retry only the
    // final move, yielding once and then waiting 1 ms. Persistent errors propagate.
    internal static void CommitMove(Action move)
    {
        const uint accessDenied=0x80070005, sharingViolation=0x80070020, lockViolation=0x80070021,
            unableToRemoveReplaced=0x80070497;
        for (int attempt=0;;attempt++)
        {
            try { move(); return; }
            catch (Exception error) when (attempt<2 && OperatingSystem.IsWindows() &&
                error is IOException or UnauthorizedAccessException &&
                unchecked((uint)error.HResult) is accessDenied or sharingViolation or lockViolation or unableToRemoveReplaced)
            {
                Thread.Sleep(attempt);
            }
        }
    }

    internal static void SaveHistory(string dir,RunArchiveData data)
    {
        Write(Path.Combine(dir,CompressedName),data);
        // Retire the older JSON only after committing the replacement.
        try {File.Delete(Path.Combine(dir,PlainName));}
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
    }

    internal static IEnumerable<FileInfo> OwnedFiles(string dir) =>
        new DirectoryInfo(dir).EnumerateFiles().Where(f=>IsOwned(f.Name) && (f.Attributes&FileAttributes.ReparsePoint)==0);

    private static bool IsOwned(string name) => OwnedNames.Contains(name,StringComparer.Ordinal) ||
        OwnedNames.Any(baseName=>name.Length==baseName.Length+37 && name.StartsWith(baseName+".",StringComparison.Ordinal) &&
            name.EndsWith(".tmp",StringComparison.Ordinal) &&
            Guid.TryParseExact(name.AsSpan(baseName.Length+1,name.Length-baseName.Length-5),"N",out _));
}
