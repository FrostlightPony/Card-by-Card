using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Modding;

namespace CombatStatistics.Game;

internal sealed class LiveResources
{
    private static readonly List<Action<LiveResources>> Bindings=[];
    private static readonly ConditionalWeakTable<PlayerCombatState,LiveResources> ByState=new();
    private static readonly HashSet<string> Warned=new();
    private static readonly Dictionary<string,(string Name,Texture2D? Icon)> Known=new();
    private readonly List<IResourceProvider> readers=[new VanillaResources()];
    private readonly List<BaseLibResources> baseResources=[];

    internal static void Initialize()
    {
        Bindings.Clear();
        ByState.Clear();
        Known.Clear();
        Register("BaseLib","BaseLib",BaseLibResources.Bind);
        Register("STS2-RitsuLib","STS2-RitsuLib.Runtime",RitsuLibResources.Bind);
    }

    private static void Register(string modId,string assemblyName,Action<Assembly,LiveResources> bind)
    {
        try
        {
            if(!ModManager.GetLoadedMods().Any(mod=>mod.manifest?.id==modId))return;
            var assembly=AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a=>a.GetName().Name==assemblyName);
            if(assembly==null)return;
            Bindings.Add(target=>
            {
                try { bind(assembly,target); }
                catch(Exception error) { Warn(modId,error); }
            });
            SecondaryResourceCapture.InstallResourceObservers(modId,assembly);
        }
        catch(Exception error) { Warn(modId,error); }
    }

    // Bind after the character mods have registered their resources. A new combat state
    // gets fresh readers, including after a fault or a return to the main menu.
    private LiveResources()
    {
        foreach(var bind in Bindings)bind(this);
    }

    internal void Add(string origin,Func<IResourceProvider> create)
    {
        try
        {
            var reader=create();
            if(readers.Any(r=>r.Id==reader.Id))return;
            readers.Add(reader);
            if(reader is BaseLibResources resource)baseResources.Add(resource);
        }
        catch(Exception error) { Warn(origin,error); }
    }

    internal static IReadOnlyList<LiveResourceInfo> Read(Player player)
    {
        if(player.PlayerCombatState is not {} state)return [];
        var sources=ByState.GetValue(state,static _=>new LiveResources()).readers;
        var result=new List<LiveResourceInfo>(sources.Count);
        for(int i=0;i<sources.Count;i++)
        {
            var source=sources[i];
            try
            {
                if(source.Read(player) is {} value && !string.IsNullOrWhiteSpace(value.Name))
                {
                    result.Add(value);
                    if(source is not VanillaResources)Remember(value.Id,value.Name,value.Icon);
                }
            }
            catch(Exception error)
            {
                sources.RemoveAt(i--);
                Warn(source.Id,error);
            }
        }
        return result;
    }

    internal static void Remember(string id,string name,Texture2D? icon)
    {
        if(!string.IsNullOrWhiteSpace(name))Known[id]=(name,icon??Icon(id));
    }

    internal static string? Name(string id)=>Known.GetValueOrDefault(id).Name;
    internal static Texture2D? Icon(string id)=>Known.GetValueOrDefault(id).Icon;

    internal static void Watch(Player player)
    {
        if(Bindings.Count==0 || player.PlayerCombatState is not {} state)return;
        var sources=ByState.GetValue(state,static _=>new LiveResources());
        foreach(var resource in sources.baseResources)
            try { resource.Watch(player); }
            catch(Exception error) { Warn(resource.Id,error); }
        foreach(var resource in sources.readers.OfType<RitsuLibResources>())
            try { resource.Remember(); }
            catch(Exception error) { Warn(resource.Id,error); }
    }

    internal static void Warn(string id,Exception error)
    {
        if(Warned.Add(id))
            GD.PushWarning($"[CombatStatistics] Skipping live resource {id}: {error.GetBaseException().Message}");
    }

    internal static Texture2D? LoadIcon(string? path)
    {
        if(string.IsNullOrWhiteSpace(path) || !path.StartsWith("res://",StringComparison.Ordinal))return null;
        return ResourceLoader.Exists(path)?ResourceLoader.Load(path) as Texture2D:null;
    }
}
