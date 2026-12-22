using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;

namespace CombatStatistics.Game;

internal sealed class BaseLibResources : IResourceProvider
{
    private const BindingFlags Static=BindingFlags.NonPublic|BindingFlags.Static;
    private readonly FieldInfo storage,table;
    private readonly MethodInfo find,visible;
    private readonly PropertyInfo owner,amount,icon;
    private readonly PropertyInfo? maximum,texture;
    private readonly string key;
    private readonly Type resourceType;
    private string? lastPath;
    private Texture2D? art;
    public string Id=>"BaseLib/"+key;

    internal static void Bind(Assembly assembly,LiveResources target)
    {
        var patches=assembly.GetType("BaseLib.Abstracts.CustomResourcePatches",true)!;
        if(patches.GetField("RegisteredResources",Static)?.GetValue(null) is not IEnumerable handlers)return;
        foreach(object handler in handlers)
            target.Add("BaseLib/"+handler.GetType().Name,()=>new BaseLibResources(handler));
    }

    private BaseLibResources(object handler)
    {
        var type=handler.GetType();
        key=(string)type.GetProperty("Id")!.GetValue(handler)!;
        // In BaseLib 3.4 even TryGet indexes NotNullSpireField, which creates a default
        // instance. Use the registered getter only to identify its closed generic type.
        var getter=(Delegate)type.GetProperty("GetResource")!.GetValue(handler)!;
        var resources=getter.Method.DeclaringType!;
        storage=resources.GetField("_resource",Static)??throw new MissingFieldException(resources.Name,"_resource");
        table=storage.FieldType.GetField("_table",BindingFlags.NonPublic|BindingFlags.Instance)
            ??throw new MissingFieldException(storage.FieldType.Name,"_table");
        var resource=resourceType=resources.GetGenericArguments()[0];
        if(table.FieldType!=typeof(ConditionalWeakTable<,>).MakeGenericType(typeof(PlayerCombatState),resource))
            throw new NotSupportedException("Unknown BaseLib resource storage");
        find=table.FieldType.GetMethod("TryGetValue",[typeof(PlayerCombatState),resource.MakeByRefType()])!;
        visible=resource.GetMethod("ShouldShowDisplay",Type.EmptyTypes)!;
        owner=resource.GetProperty("Owner")!;
        amount=resource.GetProperty("Amount")!;
        icon=resource.GetProperty("IconPath")!;
        var basic=type.Assembly.GetType("BaseLib.Abstracts.BasicCustomResource");
        if(basic?.IsAssignableFrom(resource)==true)
        {
            maximum=basic.GetProperty("Max");
            texture=basic.GetProperty("TexturePath");
        }
    }

    private object? Existing(Player player)
    {
        if(storage.GetValue(null) is not {} field || table.GetValue(field) is not {} instances)return null;
        object?[] args=[player.PlayerCombatState,null];
        if(find.Invoke(instances,args) is not true || args[1] is not {} resource ||
            !ReferenceEquals(owner.GetValue(resource),player))return null;
        return resource;
    }

    private string Title=>GameLabels.TryNativeTerm("static_hover_tips",key+".title")??key;

    internal void Watch(Player player)
    {
        if(Existing(player) is not {} resource)return;
        if(SecondaryResourceCapture.WatchBaseResource(resource,resourceType,player,Id))
            LiveResources.Remember(Id,Title,Artwork(resource));
    }

    private Texture2D? Artwork(object resource)
    {
        string? path=icon.GetValue(resource) as string;
        if(string.IsNullOrWhiteSpace(path))path=texture?.GetValue(resource) as string;
        if(path!=lastPath)
        {
            art=LiveResources.LoadIcon(path);
            lastPath=path;
        }
        return art;
    }

    public LiveResourceInfo? Read(Player player)
    {
        if(Existing(player) is not {} resource || visible.Invoke(resource,null) is not true)return null;
        int? max=maximum?.GetValue(resource) as int?;
        return new(Id,Title,(int)amount.GetValue(resource)!,max>0?max:null,Artwork(resource));
    }
}
