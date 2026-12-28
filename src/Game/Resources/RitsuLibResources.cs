using System;
using System.Collections;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;

namespace CombatStatistics.Game;

internal sealed class RitsuLibResources : IResourceProvider
{
    private const string Prefix="STS2RitsuLib.Combat.SecondaryResources.";
    private readonly string key;
    private readonly Func<Player,bool> visible;
    private readonly Func<Player,string,int> amount;
    private readonly Func<Player,string,int?> maximum;
    private readonly Func<string> title;
    private readonly string? iconPath;
    private Texture2D? art;
    private bool loaded;
    public string Id=>"RitsuLib/"+key;

    internal static void Bind(Assembly assembly,LiveResources target)
    {
        var registry=assembly.GetType(Prefix+"ModSecondaryResourceRegistry",true)!;
        var store=assembly.GetType(Prefix+"SecondaryResourceStateStore",true)!;
        var labels=assembly.GetType(Prefix+"SecondaryResourceText",true)!;
        var definitions=(IEnumerable)registry.GetMethod("GetDefinitionsSnapshot",Type.EmptyTypes)!.Invoke(null,null)!;
        var amount=store.GetMethod("GetAmount",[typeof(Player),typeof(string)])!.CreateDelegate<Func<Player,string,int>>();
        var max=store.GetMethod("GetMaxAmount",[typeof(Player),typeof(string)])!.CreateDelegate<Func<Player,string,int?>>();
        foreach(object definition in definitions)
            target.Add("RitsuLib/"+definition.GetType().Name,()=>new RitsuLibResources(definition,labels,amount,max));
    }

    private RitsuLibResources(object definition,Type labels,Func<Player,string,int> getAmount,Func<Player,string,int?> getMax)
    {
        var type=definition.GetType();
        key=(string)type.GetProperty("Id")!.GetValue(definition)!;
        // Evaluate the framework's combat visibility one definition at a time so a
        // faulty resource cannot hide the other counters on this player.
        visible=type.GetMethod("IsVisibleInCombatUi",[typeof(Player)])!.CreateDelegate<Func<Player,bool>>(definition);
        title=labels.GetMethod("GetTitleText",[type])!.CreateDelegate<Func<string>>(definition);
        amount=getAmount;
        maximum=getMax;
        iconPath=type.GetProperty("SmallIconPath")?.GetValue(definition) as string;
        if(string.IsNullOrWhiteSpace(iconPath))iconPath=type.GetProperty("LargeIconPath")?.GetValue(definition) as string;
    }

    internal void Remember()
    {
        if(!loaded)
        {
            art=LiveResources.LoadIcon(iconPath);
            loaded=true;
        }
        LiveResources.Remember(Id,title(),art);
    }

    public LiveResourceInfo? Read(Player player)
    {
        if(!visible(player))return null;
        if(!loaded)Remember();
        return new(Id,title(),amount(player,key),maximum(player,key),art);
    }
}
