using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using CombatStatistics.Core;
using Godot;
using FileAccess = System.IO.FileAccess;

namespace CombatStatistics;

public static partial class GameLabels
{
    private sealed class PortraitRef
    {
        public string Profile = "";
        public Task<string>? Capture;
    }

    private static readonly ConditionalWeakTable<Texture2D,PortraitRef> portraitRefs = new();
    private static readonly Dictionary<string,WeakReference<Texture2D>> recentPortraits = new();
    private static readonly SemaphoreSlim portraitSlots = new(4,4);
    private static readonly TaskScheduler portraitWorker = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default,1).ExclusiveScheduler;
    private static ulong lastAtlasId;
    private static Image? lastAtlasImage;

    internal static void ReleaseCaptureAtlas()
    {
        lastAtlasImage?.Dispose();
        lastAtlasImage=null;
        lastAtlasId=0;
    }

    internal static void SavePortrait(DeckCardSnapshot card, Texture2D? texture)
    {
        if (!GodotObject.IsInstanceValid(texture) || ModRuntime.ProfileId<0) return;
        string path=texture!.ResourcePath;
        if (IsGameResource(path) && ResourceLoader.Exists(path)) card.PortraitPath=path;
        string directory=Path.Combine(ModRuntime.ProfileDirectory,"portraits");
        var cached=portraitRefs.GetOrCreateValue(texture);
        bool stable=texture is AtlasTexture or CompressedTexture2D && IsGameResource(path);
        if (stable && cached.Profile==directory && cached.Capture is {} existing &&
            (!existing.IsCompleted || existing.IsCompletedSuccessfully && existing.Result.Length>0))
        {
            card.UsePortrait(existing);
            return;
        }
        // Snapshot the texture on the game thread. A mutable mod texture can change on the next command.
        var pixels=ReadPortraitImage(texture);
        if(pixels==null)return;
        var capture=QueuePortrait(pixels,directory);
        cached.Profile=directory;
        cached.Capture=capture;
        card.UsePortrait(capture);
    }

    private static Task<string> QueuePortrait(Image pixels,string directory)
    {
        string Store()
        {
            using(pixels)
            {
                try
                {
                    var data=EncodePortrait(pixels);
                    return data.Length==0 ? "" : StorePortrait(directory,data);
                }
                catch(Exception ex)
                {
                    GD.PushWarning($"[CombatStatistics] Could not archive a card portrait: {ex.Message}");
                    return "";
                }
            }
        }
        // Bound the number of native images waiting to encode. Preserve each snapshot under load.
        if(!portraitSlots.Wait(0))return Task.FromResult(Store());
        return Task.Factory.StartNew(()=>
        {
            try {return Store();}
            finally {portraitSlots.Release();}
        },CancellationToken.None,TaskCreationOptions.DenyChildAttach,portraitWorker);
    }

    private static string StorePortrait(string directory,byte[] data)
    {
        string hash=Convert.ToHexString(SHA256.HashData(data));
        Directory.CreateDirectory(directory);
        string destination=Path.Combine(directory,hash+".png");
        if (!File.Exists(destination))
        {
            string tmp=Path.Combine(directory,hash+"-"+Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) f.Write(data);
                try {File.Move(tmp,destination);}
                catch(IOException) when(File.Exists(destination)) { }
            }
            finally {if(File.Exists(tmp)) File.Delete(tmp);}
        }
        return hash;
    }

    private static bool IsGameResource(string path) => path.StartsWith("res://",StringComparison.Ordinal) &&
        !path.Contains("..",StringComparison.Ordinal) && !path.Contains('\\');

    private static byte[] PortraitBytes(Texture2D texture)
    {
        using var image=ReadPortraitImage(texture);
        return image==null ? [] : EncodePortrait(image);
    }

    private static Image? ReadPortraitImage(Texture2D texture)
    {
        // Godot's AtlasTexture.GetImage() can return a completely transparent
        // subimage for a compressed atlas even though the GPU draws the correct
        // sprite. Decompress its source before cropping the native rectangle.
        return texture is AtlasTexture sprite && sprite.Atlas!=null ? ReadRegion(sprite) : texture.GetImage();
    }

    private static byte[] EncodePortrait(Image image)
    {
        if(image.IsEmpty() || image.IsCompressed() && image.Decompress()!=Error.Ok)return [];
        image.Convert(Image.Format.Rgba8);
        if(!image.GetUsedRect().HasArea())return [];
        return image.SavePngToBuffer();
    }

    private static Image? ReadRegion(AtlasTexture sprite)
    {
        var atlas=sprite.Atlas;
        if(lastAtlasId!=atlas.GetInstanceId() || lastAtlasImage==null)
        {
            lastAtlasImage?.Dispose();
            lastAtlasImage=atlas.GetImage();
            lastAtlasId=atlas.GetInstanceId();
            if(lastAtlasImage==null || lastAtlasImage.IsEmpty() || lastAtlasImage.IsCompressed() && lastAtlasImage.Decompress()!=Error.Ok)
            { ReleaseCaptureAtlas();return null; }
            lastAtlasImage.Convert(Image.Format.Rgba8);
        }
        var region=(Rect2I)sprite.Region;
        if(!region.HasArea())region=new Rect2I(Vector2I.Zero,lastAtlasImage.GetSize());
        using var cropped=lastAtlasImage.GetRegion(region);
        var result=Image.CreateEmpty(sprite.GetWidth(),sprite.GetHeight(),false,Image.Format.Rgba8);
        result.BlitRect(cropped,new Rect2I(Vector2I.Zero,cropped.GetSize()),(Vector2I)sprite.Margin.Position);
        return result;
    }

    public static Texture2D? ArchivedPortrait(DeckCardSnapshot card)
    {
        try
        {
            // Paths in the game's built-in image directory refer to the original
            // picture, not a generated card slot reused by a later seed.
            string path=card.PortraitPath;
            bool stored=card.PortraitHash.Length==64 && Array.TrueForAll(card.PortraitHash.ToCharArray(),Uri.IsHexDigit);
            if(ModRuntime.ProfileId<0)return null;
            string cacheKey=Path.Combine(ModRuntime.ProfileDirectory,stored?card.PortraitHash:path.Replace('/','_').Replace(':','_'));
            if(recentPortraits.TryGetValue(cacheKey,out var weak) && weak.TryGetTarget(out var last) && GodotObject.IsInstanceValid(last))return last;
            Texture2D? result=null;
            if (IsGameResource(path) && ResourceLoader.Exists(path) && GD.Load<Texture2D>(path) is {} original)
            {
                if (!stored) result=original;
                else
                {
                    string? hash=portraitRefs.TryGetValue(original,out var capture)?capture.Capture?.GetAwaiter().GetResult():null;
                    if(string.IsNullOrEmpty(hash))hash=Convert.ToHexString(SHA256.HashData(PortraitBytes(original)));
                    if(hash.Equals(card.PortraitHash,StringComparison.OrdinalIgnoreCase))result=original;
                }
            }
            if (result==null && stored)
            {
                string png=Path.Combine(ModRuntime.ProfileDirectory,"portraits",card.PortraitHash+".png");
                if (File.Exists(png))
                {
                    byte[] bytes=File.ReadAllBytes(png);
                    if (Convert.ToHexString(SHA256.HashData(bytes)).Equals(card.PortraitHash,StringComparison.OrdinalIgnoreCase))
                    {
                        using var image=new Image();
                        if(image.LoadPngFromBuffer(bytes)==Error.Ok) result=ImageTexture.CreateFromImage(image);
                    }
                }
            }
            if(result!=null)
            {
                if(recentPortraits.Count>=256)recentPortraits.Clear();
                recentPortraits[cacheKey]=new(result);
            }
            return result;
        }
        catch(Exception) { return null; }
    }

    public static bool HasPortraitConflict(DeckCardSnapshot card,Texture2D? current)
    {
        if(!card.ExternalModel || !GodotObject.IsInstanceValid(current) ||
            card.PortraitHash.Length==0 && card.PortraitPath.Length==0)return false;
        try
        {
            if(current!.ResourcePath.Length>0 && current.ResourcePath==card.PortraitPath)return false;
            if(card.PortraitHash.Length!=64)return current.ResourcePath.Length>0 && card.PortraitPath.Length>0;
            var bytes=PortraitBytes(current);
            return bytes.Length>0 && !Convert.ToHexString(SHA256.HashData(bytes)).Equals(card.PortraitHash,StringComparison.OrdinalIgnoreCase);
        }
        catch(Exception){return false;}
    }
}
