using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat.History;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class SecondaryResourceCapture
{
    private static readonly HashSet<Assembly> ResourceObservers=[];
    private static readonly Dictionary<object,Action> ResourceDetach=new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<Type,string> BaseResourceIds=[];
    private static readonly AsyncLocal<int> ResettingResources=new();
    private static Type? baseSpentEntry;

    internal static void InstallResourceObservers(string framework,Assembly assembly)
    {
        if(!ResourceObservers.Add(assembly))return;
        if(framework=="BaseLib")
        {
            baseSpentEntry=assembly.GetType("BaseLib.Hooks.CustomResourceSpentEntry`1");
            var reset=assembly.GetType("BaseLib.Abstracts.CustomResourcePatches")?.GetMethod(
                "BeforeEnergyResetHook",BindingFlags.Static|BindingFlags.NonPublic);
            if(reset!=null)
                ResourceCapture.ModelObservers.Patch(reset,prefix:new HarmonyMethod(typeof(SecondaryResourceCapture),nameof(StartingResourceReset)),
                    finalizer:new HarmonyMethod(typeof(SecondaryResourceCapture),nameof(EndingResourceReset)));
            return;
        }

        // The framework reports both a change and a committed payment for one spend.
        // Count only positive Gain changes here and use AfterSpent for the payment.
        var hooks=assembly.GetType("STS2RitsuLib.Combat.SecondaryResources.SecondaryResourceHook",true)!;
        foreach(string name in new[]{"AfterChanged","AfterSpent"})
        {
            var method=hooks.GetMethod(name,BindingFlags.Static|BindingFlags.Public);
            if(method?.GetParameters().Length!=1)continue;
            ResourceCapture.ModelObservers.Patch(method,prefix:new HarmonyMethod(typeof(SecondaryResourceCapture),nameof(OnSecondarySettlement)));
        }
    }

    private static void StartingResourceReset(out int __state)
    {
        __state=ResettingResources.Value;
        ResettingResources.Value=__state+1;
    }

    private static void EndingResourceReset(int __state)=>ResettingResources.Value=__state;

    private static void OnSecondarySettlement(MethodBase __originalMethod,object[] __args)
    {
        if(Current==null || state==null)return;
        try
        {
            var context=__args[0];
            object? Get(string property)=>context.GetType().GetProperty(property)?.GetValue(context);
            if(Get("Player") is not Player player || !ReferenceEquals(player.Creature.CombatState,state) ||
                !ReferenceEquals(Get("CombatState"),state) || Get("Definition") is not {} definition ||
                definition.GetType().GetProperty("Id")?.GetValue(definition) is not string key)return;
            bool spent=__originalMethod.Name=="AfterSpent";
            if(!spent && Get("Reason")?.ToString()!="Gain")return;
            if(Get(spent?"Amount":"Delta") is not int amount || amount<=0)return;
            var source=(spent?Get("Card") as CardModel:null)??Get("Source") as AbstractModel;
            RecordSecondaryResource(player,"RitsuLib/"+key,amount,spent,source);
        }
        catch(Exception error){LiveResources.Warn("RitsuLib/"+__originalMethod.Name,error);}
    }

    internal static bool WatchBaseResource(object resource,Type type,Player player,string id)
    {
        if(ResourceDetach.ContainsKey(resource))return false;
        var changed=type.GetEvent("AmountChanged");
        if(changed?.EventHandlerType!=typeof(Action<int,int>))return false;
        var battle=Current;
        Action<int,int> handler=(before,after)=>
        {
            if(after<=before || ResettingResources.Value!=0 || !ReferenceEquals(Current,battle))return;
            try { RecordSecondaryResource(player,id,after-before,false,null); }
            catch(Exception error){LiveResources.Warn(id,error);}
        };
        changed.AddEventHandler(resource,handler);
        ResourceDetach.Add(resource,()=>changed.RemoveEventHandler(resource,handler));
        BaseResourceIds[type]=id;
        return true;
    }

    internal static void ClearResourceObservers()
    {
        foreach(var remove in ResourceDetach.Values)Observe(remove);
        ResourceDetach.Clear();
        BaseResourceIds.Clear();
    }

    // The native history observer already deduplicates Changed and Add by entry identity.
    internal static void ReadResourcePayment(CombatHistoryEntry entry)
    {
        var type=entry.GetType();
        if(baseSpentEntry==null || !type.IsGenericType || type.GetGenericTypeDefinition()!=baseSpentEntry ||
            !BaseResourceIds.TryGetValue(type.GetGenericArguments()[0],out var id))return;
        var source=RuleContributionCapture.Paying.Value?.Card??Frame?.Model;
        if((entry.Actor?.Player??Owner(source)) is {} player && type.GetProperty("Amount")?.GetValue(entry) is int amount)
            RecordSecondaryResource(player,id,amount,true,source);
    }

    private static void RecordSecondaryResource(Player player,string id,int amount,bool spent,AbstractModel? source)
    {
        if(Current==null || state==null || amount<=0 || !ReferenceEquals(player.Creature.CombatState,state))return;
        var names=Current.Report.ResourceNames??=new();
        if(LiveResources.Name(id) is {} title)names[id]=title;
        if(spent)RecordPayment(player,source??RuleContributionCapture.Paying.Value?.Card??Frame?.Model,EffectMetrics.ResourceSpend+id,amount);
        else ResourceCapture.Resource(player,EffectMetrics.ResourceGain+id,amount,source);
    }

    internal static void RecordPayment(Player player,AbstractModel? source,string metric,int amount)
    {
        if(Current==null || state==null || !ReferenceEquals(player.Creature.CombatState,state))return;
        string owner=PlayerId(player);
        if(Owner(source) is {} actual && !ReferenceEquals(actual,player))source=null;
        // Card payment precedes CardPlayStarted. Never attach it to the previous play
        // of this physical card, even when it has already been played this round.
        RecordEffect(owner,source==null?"UNKNOWN":Register(player,source),"",metric,amount,
            recipient:owner,sourceInstanceId:source is CardModel card?Instance(card):null);
        ModRuntime.Touch();
    }
}
