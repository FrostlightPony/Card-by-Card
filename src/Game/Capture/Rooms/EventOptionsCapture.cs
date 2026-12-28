using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs.History;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class RoomCapture
{
    // The original game takes only the text. Later versions also require the event's pronoun hint.
    private static readonly System.Reflection.PropertyInfo? EventPronoun=typeof(EventModel).GetProperty("FoolPronounGuess");
    private static readonly System.Reflection.MethodInfo? AddCharacterDetails=typeof(CharacterModel).GetMethod("AddDetailsTo",
        EventPronoun==null?[typeof(MegaCrit.Sts2.Core.Localization.LocString)]:[typeof(MegaCrit.Sts2.Core.Localization.LocString),EventPronoun.PropertyType]);

    private sealed record EventPageCapture(Player Player,MapPointHistoryEntry Point,EventOption[] Native,RouteEventPage Page);
    private sealed record EventChoiceCapture(Player Player,MapPointHistoryEntry Point,RouteEventPage Page,
        List<RouteResultReport> Before);

    private static readonly ConditionalWeakTable<EventModel,EventPageCapture> CurrentEventPages=new();
    private static readonly ConditionalWeakTable<MapPointHistoryEntry,Dictionary<int,Dictionary<string,List<EventPageCapture>>>> SeenEvents=new();
    private static readonly ConditionalWeakTable<EventOption,EventPageCapture> OptionPages=new();

    private static Dictionary<string,List<RouteEventPage>> SavedEventPages(MapPointHistoryEntry point,int room)
    {
        if(SeenEvents.TryGetValue(point,out var rooms) && rooms.TryGetValue(room,out var players))
            return players.ToDictionary(p=>p.Key,p=>p.Value.Select(p=>p.Page with
                {Options=p.Page.Options.ToList(),Results=p.Page.Results.ToList()}).ToList());
        return new();
    }

    private static readonly ConditionalWeakTable<EventOption,AbstractModel> EventOptionSources=new();
    private static EventPageCapture? CaptureEventPage(EventModel model)
    {
        var player=model.Owner;
        if(player?.RunState.CurrentMapPointHistoryEntry is not {} point) return null;
        var options=model.CurrentOptions.Where(o=>!o.IsProceed).ToArray();
        if(options.Length==0 && model.Description==null)return null;
        if(CurrentEventPages.TryGetValue(model,out var current) && ReferenceEquals(point,current.Point) &&
            options.SequenceEqual(current.Native)) return current;
        int room=point.Rooms.FindLastIndex(r=>r.ModelId==model.Id);
        if(room<0)return null;
        RouteChoiceReport Text(MegaCrit.Sts2.Core.Localization.LocString? source)
        {
            if(source==null)return ReadChoice("Event",null);
            var copy=new MegaCrit.Sts2.Core.Localization.LocString(source.LocTable,source.LocEntryKey);
            AddCharacterDetails?.Invoke(player.Character,EventPronoun==null?[copy]:[copy,EventPronoun.GetValue(model)]);
            copy.Add("IsMultiplayer",player.RunState.Players.Count>1);
            copy.Add("energyPrefix",player.Character.CardPool.EnergyColorName);
            model.DynamicVars.AddTo(copy);
            copy.AddVariablesFrom(source);
            return ReadChoice("Event",copy);
        }
        var saved=new RouteEventPage(options.Select(o=>
        {
            var cards=o.HoverTips.OfType<CardHoverTip>().Select(t=>t.Card).Distinct().Take(2).ToList();
            var card=cards.Count==1?cards[0]:null;
            var description=Text(o.Description);
            if(o.Relic is {} relic && (description.Text.Length==0 || description.Text.Contains('{')))
                description=Text(relic.DynamicEventDescription);
            return new RouteEventOption(Text(o.Title),o.IsLocked,false)
                {SourceRelic=EventOptionSources.TryGetValue(o,out var source)?SourceId(source):"",
                 SourcePlayer=source==null?"":PlayerId(Owner(source)!),RelicId=o.Relic?.Id.ToString()??"",CardId=card?.Id.ToString()??"",OptionId=o.TextKey,
                 Card=card is {IsCanonical:false}?DeckCapture.SnapshotCard(card,""):null,Description=description};
        }).ToList()) {Description=Text(model.Description)};
        var page=new EventPageCapture(player,point,options,saved);
        foreach(var option in options)OptionPages.AddOrUpdate(option,page);
        var rooms=SeenEvents.GetOrCreateValue(point);
        if(!rooms.TryGetValue(room,out var players))rooms[room]=players=new();
        var id=PlayerId(player);
        if(!players.TryGetValue(id,out var pages))players[id]=pages=new();
        pages.Add(page);
        CurrentEventPages.AddOrUpdate(model,page);
        SyncRoute();
        return page;
    }

    [HarmonyPatch(typeof(EventModel),"SetEventState")]
    private static class EventPageShown
    {
        private static void Prefix(EventModel __instance,out EventOption[]? __state)=>
            __state=__instance.Owner is {} owner && RoomSource(owner.RunState)!=null?__instance.CurrentOptions.ToArray():null;
        private static void Postfix(EventModel __instance,EventOption[]? __state)=>Observe(()=>
        {
            if(__state!=null && RoomSource(__instance.Owner?.RunState) is {} source)
                foreach(var option in __instance.CurrentOptions.Except(__state))EventOptionSources.AddOrUpdate(option,source);
            CaptureEventPage(__instance);
        });
    }

    [HarmonyPatch(typeof(EventSynchronizer),"ChooseOptionForEvent")]
    private static class EventPageChosen
    {
        private static void Prefix(EventSynchronizer __instance,Player __0,int __1,
            out (EventPageCapture? Page,int Index) __state)
        {
            (EventPageCapture? Page,int Index) selected=default;
            Observe(()=>
            {
                var model=__instance.GetEventForPlayer(__0);
                if(model.IsFinished || __1<0 || __1>=model.CurrentOptions.Count)return;
                var option=model.CurrentOptions[__1];
                if(option.IsProceed || option.IsLocked || CaptureEventPage(model) is not {} page)return;
                selected=(page,Array.IndexOf(page.Native,option));
            });
            __state=selected;
        }

        private static void Postfix((EventPageCapture? Page,int Index) __state) => Observe(()=>
        {
            if(__state.Page is not {} page || __state.Index<0)return;
            page.Page.Options[__state.Index]=page.Page.Options[__state.Index] with {Selected=true};
            SyncRoute();
        });
    }

    [HarmonyPatch(typeof(EventOption),nameof(EventOption.Chosen))]
    private static class EventChoiceSettled
    {
        private static void Prefix(EventOption __instance,out EventChoiceCapture? __state)
        {
            EventChoiceCapture? capture=null;
            Observe(()=>
            {
                if(!OptionPages.TryGetValue(__instance,out var page))return;
                var player=page.Player;
                capture=new(player,page.Point,page.Page,ReadRoutePlayer(page.Point.GetEntry(player.NetId),false).Results);
            });
            __state=capture;
        }

        private static void Postfix(Task __result,EventChoiceCapture? __state)
        {
            if(__state is {} choice)RecordOutcome(__result,choice);
            else ObserveRouteTask(__result);
        }

        private static async void RecordOutcome(Task original,EventChoiceCapture choice)
        {
            try { await original; }
            catch { return; }
            Observe(()=>
            {
                var after=ReadRoutePlayer(choice.Point.GetEntry(choice.Player.NetId),false).Results;
                choice.Page.Results.AddRange(RouteResultReport.Remaining(after,choice.Before));
                SyncRoute();
            });
        }
    }
}
