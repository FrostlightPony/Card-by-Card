using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class RoomCapture
{
    internal sealed record RestChoice(Player Actor,MapPointHistoryEntry Point,int Room,string Option)
    {
        internal readonly Dictionary<CardModel,RouteRestCard> Cards=new(System.Collections.Generic.ReferenceEqualityComparer.Instance);
        internal readonly Dictionary<CardModel,decimal> BaseDamage=new(System.Collections.Generic.ReferenceEqualityComparer.Instance);
        internal readonly Dictionary<string,int> Healing=new();
        internal AbstractModel? Continuation,ExtraAction;
        internal readonly Dictionary<Creature,List<RuleContributionCapture.Adjustment>> HealSteps=new();
    }

    internal static readonly AsyncLocal<RestChoice?> Resting=new();
    private static readonly ConditionalWeakTable<MapPointHistoryEntry,Dictionary<int,Dictionary<string,List<RouteRestAction>>>> SeenRest=new();
    private static readonly ConditionalWeakTable<MapPointHistoryEntry,Dictionary<int,Dictionary<string,List<RouteEventOption>>>> SeenRestOptions=new();

    private static Dictionary<string,List<RouteEventOption>> SavedRestOptions(MapPointHistoryEntry point,int room)
        =>SeenRestOptions.TryGetValue(point,out var rooms) && rooms.TryGetValue(room,out var players)
            ?players.ToDictionary(p=>p.Key,p=>p.Value.ToList()):new();

    private static readonly ConditionalWeakTable<RestSiteOption,AbstractModel> RestOptionSources=new();
    internal static void BeforeRestOptions(ICollection<RestSiteOption> __1,out RestSiteOption[] __state)=>__state=__1.ToArray();
    internal static void AfterRestOptions(AbstractModel __instance,ICollection<RestSiteOption> __1,bool __result,RestSiteOption[] __state)
    {
        if(__result)
            foreach(var option in __1.Except(__state))RestOptionSources.AddOrUpdate(option,__instance);
    }

    private static void CaptureRestOptions(RestSiteSynchronizer sync,Player player,MapPointHistoryEntry point,int room)
    {
        var rooms=SeenRestOptions.GetOrCreateValue(point);
        if(!rooms.TryGetValue(room,out var players))rooms[room]=players=new();
        string id=PlayerId(player);
        if(players.ContainsKey(id))return;
        var options=sync.GetOptionsForPlayer(player);
        if(options.Count>0)
            players[id]=options.Select(o=>new RouteEventOption(ReadChoice("RestSite",o.Title),!o.IsEnabled,false)
                {OptionId=o.OptionId,IconPath=o.Icon?.ResourcePath??"",
                    SourceRelic=RestOptionSources.TryGetValue(o,out var source)?SourceId(source):"",
                    SourcePlayer=source==null?"":PlayerId(Owner(source)!)}).ToList();
    }

    [HarmonyPatch(typeof(RestSiteSynchronizer),nameof(RestSiteSynchronizer.BeginRestSite))]
    private static class RestOptionsShown
    {
        private static void Postfix(RestSiteSynchronizer __instance)=>Observe(()=>
        {
            if(RunManager.Instance.DebugOnlyGetState() is not {} run ||
                run.CurrentMapPointHistoryEntry is not {} point || run.CurrentRoom is not RestSiteRoom)return;
            int room=point.Rooms.FindLastIndex(r=>r.RoomType==RoomType.RestSite);
            if(room<0)return;
            foreach(var player in run.Players)CaptureRestOptions(__instance,player,point,room);
            SyncRoute();
        });
    }

    private static Dictionary<string,List<RouteRestAction>> SavedRestActions(MapPointHistoryEntry point,int room)
        =>SeenRest.TryGetValue(point,out var rooms) && rooms.TryGetValue(room,out var players)
            ?players.ToDictionary(p=>p.Key,p=>p.Value.ToList()):new();

    [HarmonyPatch(typeof(RestSiteSynchronizer),"ChooseOption",[typeof(Player),typeof(int)])]
    private static class RestChoiceCapture
    {
        private static void Prefix(RestSiteSynchronizer __instance,Player __0,int __1,out RestChoice? __state)
        {
            __state=Resting.Value;
            Resting.Value=null;
            Observe(()=>
            {
                if(__0.RunState.CurrentMapPointHistoryEntry is not {} point) return;
                int room=point.Rooms.FindLastIndex(r=>r.RoomType==RoomType.RestSite);
                var options=__instance.GetOptionsForPlayer(__0);
                if(room>=0 && __1>=0 && __1<options.Count)
                {
                    CaptureRestOptions(__instance,__0,point,room);
                    Resting.Value=new(__0,point,room,options[__1].OptionId) {ExtraAction=ContinuedRestOptions.TryGetValue(options[__1],out var source)?source:null};
                }
            });
        }

        private static void Postfix(ref Task<bool> __result)
        {
            if(Resting.Value is {} choice)__result=SaveAfter(__result,choice);
            else ObserveRouteTask(__result);
        }

        private static void Finalizer(RestChoice? __state)=>Resting.Value=__state;

        private static async Task<bool> SaveAfter(Task<bool> native,RestChoice choice)
        {
            bool succeeded=await native;
            if(succeeded)Observe(()=>
            {
                string actor=PlayerId(choice.Actor);
                if(choice.ExtraAction is {} previous)RuleContributionCapture.RoomMetric(previous,choice.Actor,"extraRestUsed",1);
                if(choice.Continuation is {} source)
                    foreach(var option in RunManager.Instance.RestSiteSynchronizer.GetOptionsForPlayer(choice.Actor).Where(o=>o.IsEnabled))
                        ContinuedRestOptions.AddOrUpdate(option,source);
                if(SeenRestOptions.TryGetValue(choice.Point,out var menus) && menus.TryGetValue(choice.Room,out var visitors) &&
                    visitors.TryGetValue(actor,out var options))
                {
                    int chosen=options.FindIndex(o=>o.OptionId==choice.Option);
                    if(chosen>=0)options[chosen]=options[chosen] with {Selected=true};
                }
                var rooms=SeenRest.GetOrCreateValue(choice.Point);
                if(!rooms.TryGetValue(choice.Room,out var players))rooms[choice.Room]=players=new();
                if(!players.TryGetValue(actor,out var actions))players[actor]=actions=new();
                actions.Add(new(choice.Option,choice.Cards.Values.ToList(),choice.Healing.Select(p=>new RouteRestHeal(p.Key,p.Value)).ToList()));
                SyncRoute();
            });
            return succeeded;
        }
    }

    [HarmonyPatch(typeof(CardSelectCmd),nameof(CardSelectCmd.FromDeckForUpgrade))]
    private static class RestUpgradeOffers
    {
        private static void Prefix(Player __0)=>Observe(()=>
        {
            if(Resting.Value is not {} choice || !ReferenceEquals(choice.Actor,__0))return;
            // Both supported versions offer the deck's IsUpgradable cards in pile order.
            foreach(var card in PileType.Deck.GetPile(__0).Cards.Where(c=>c.IsUpgradable))
            {
                if(choice.Cards.ContainsKey(card))continue;
                choice.Cards.Add(card,new(DeckCapture.SnapshotCard(card,DeckCapture.Identity(card).Id)));
                if(RestDamage(card) is decimal before)choice.BaseDamage.Add(card,before);
            }
        });
    }

    private static readonly ConditionalWeakTable<RestSiteOption,AbstractModel> ContinuedRestOptions=new();
    internal static void RestContinues(AbstractModel __instance,Player __0,bool __result)
    {
        if(!__result && Resting.Value is {} choice && ReferenceEquals(__0,choice.Actor))
            choice.Continuation=__instance;
    }

    private static decimal? RestDamage(CardModel card)
    {
        decimal? value=null;
        Observe(()=>
        {
            if(card.DynamicVars.TryGetValue("Damage",out var variable) && variable is DamageVar damage)
                value=damage.BaseValue;
        });
        return value;
    }

    internal static void RecordRestUpgrade(CardModel card)
    {
        if(Resting.Value is {} rest && rest.Cards.TryGetValue(card,out var offered) &&
            card.CurrentUpgradeLevel>offered.Before.UpgradeLevel)
            rest.Cards[card]=offered with
            {
                After=DeckCapture.SnapshotCard(card,offered.Before.InstanceId),
                DamageBefore=rest.BaseDamage.TryGetValue(card,out var before)?before:null,
                DamageAfter=RestDamage(card)
            };
    }

    [HarmonyPatch(typeof(CreatureCmd),nameof(CreatureCmd.Heal),[typeof(Creature),typeof(decimal),typeof(bool)])]
    private static class RestHealTarget
    {
        private static void Prefix(Creature __0)
        {
            if(Resting.Value is {} choice && __0.Player is {} player && ReferenceEquals(player.RunState,choice.Actor.RunState))
                choice.Healing.TryAdd(PlayerId(player),0);
        }
    }

    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook),"ModifyRestSiteHealAmount")]
    private static class RestHealQuery
    {
        private static void Prefix(Creature __1)=>Resting.Value?.HealSteps.Remove(__1);
    }
    internal static void RestAmountChanged(AbstractModel __instance,Creature __0,decimal __1,decimal __result)
    {
        if(Resting.Value is not {} rest || __1==__result)return;
        if(!rest.HealSteps.TryGetValue(__0,out var steps))rest.HealSteps[__0]=steps=new();
        steps.Add(new(__instance,(int)__1,(int)__result));
    }

    internal static void RecordRestHeal(Player player,int amount)
    {
        if(Resting.Value is {} choice && ReferenceEquals(player.RunState,choice.Actor.RunState))
        {
            string id=PlayerId(player);
            choice.Healing[id]=choice.Healing.GetValueOrDefault(id)+amount;
            if(choice.HealSteps.Remove(player.Creature,out var steps))
            {
                int capacity=player.Creature.MaxHp-player.Creature.CurrentHp+amount;
                if(Math.Min(steps[^1].After,capacity)==amount)
                    foreach(var step in steps)
                    {
                        int extra=Math.Min(capacity,step.After)-Math.Min(capacity,step.Before);
                        if(extra>0)RuleContributionCapture.RoomMetric(step.Model,player,"restHealBonus",extra);
                    }
            }
        }
    }
}
