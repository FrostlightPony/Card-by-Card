using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class RoomCapture
{
    private static readonly ConditionalWeakTable<MapPointRoomHistoryEntry,Dictionary<string,RoomEntryDeck>> EntryDecks=new();
    internal static MapPointRoomHistoryEntry? restoredVisit;

    // The native visit is the key: repeats, nested rooms and two shops on a route
    // are distinct, while reopening the report can never replace the snapshot.
    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook),nameof(MegaCrit.Sts2.Core.Hooks.Hook.BeforeRoomEntered))]
    private static class CaptureEntryDeck
    {
        private static void Prefix(IRunState __0,AbstractRoom __1)=>Observe(()=>
        {
            if(__1 is MapRoom || __0.CurrentMapPointHistoryEntry?.Rooms.LastOrDefault() is not {} visit ||
                ReferenceEquals(visit,restoredVisit) || visit.RoomType!=__1.RoomType)return;
            CommandCapture.Enter(__0,visit);
            if(__1 is CombatRoom || EntryDecks.TryGetValue(visit,out _))return;
            var decks=new Dictionary<string,RoomEntryDeck>();
            foreach(var player in __0.Players)
            {
                string name=player.Creature.Name;
                var cards=player.Deck.Cards.Select(card=>DeckCapture.SnapshotCard(card,DeckCapture.Identity(card).Id)).GroupBy(CombatStatistics.Core.CardIdentity.Definition)
                    .Select(group=>new RoomDeckCard(group.First(),group.Count())).ToList();
                decks[PlayerId(player)]=new(name,player.Character.Id.ToString(),
                    RunManager.Instance.IsSingleplayerOrFakeMultiplayer || string.IsNullOrWhiteSpace(name),cards);
            }
            EntryDecks.Add(visit,decks);
        });
    }
    // The native portrait path accessors are not public.
    private static readonly Func<EventModel,string>? PortraitPath =
        AccessTools.PropertyGetter(typeof(EventModel), "InitialPortraitPath")?.CreateDelegate<Func<EventModel,string>>();
    private static readonly Func<EventModel,string>? PhobiaPortraitPath =
        AccessTools.PropertyGetter(typeof(EventModel), "InitialPhobiaModePortraitPath")?.CreateDelegate<Func<EventModel,string>>();
    internal static string EventPortraitPath(EventModel model,bool phobia)=>
        (phobia?PhobiaPortraitPath:PortraitPath)?.Invoke(model)??"";

    internal static void SelectAndSyncRoute(RunState run) => Observe(() =>
    {
        RunIdentity.SelectArchive(run);
        foreach(var player in run.Players)
            {
                foreach(var relic in player.Relics)ResourceCapture.WatchModel(relic);
                foreach(var card in player.Deck.Cards)ResourceCapture.WatchModel(card);
            }
        SyncRoute();
    });

    internal static void SyncRoute(SerializableRun? save=null) => Observe(() =>
    {
        if (RunManager.Instance.DebugOnlyGetState() is not { } run || !ReferenceEquals(run,RunIdentity.selectedRun) ||
            ModRuntime.SelectedRunKey!=RunIdentity.archiveKey || RunIdentity.selectedProfile!=ModRuntime.ProfileId) return;
        // Clients build a replay snapshot even when only the host writes a save.
        if(save!=null && RunManager.Instance.NetService.Type==NetGameType.Client)
            Observe(()=>ModRuntime.SetPartyCheckpoint(RunIdentity.Checkpoint(save)));
        if(save!=null)Observe(()=>DeckCapture.SaveConsoleDeck(run,save));
        ModRuntime.SetRoute(ReadRoute(run));
    });

    internal static AbstractModel? DeckChangeSource(CardModel card) =>
        !card.IsCanonical && card.Pile?.Type is (null or MegaCrit.Sts2.Core.Entities.Cards.PileType.Deck) &&
        RoomSource(card.RunState) is {} source ? source : null;

    internal static AbstractModel? RoomSource(IRunState? run,bool includePotions=false)
    {
        var source=ResourceCapture.RoomEffectSource.Value;
        return run!=null && (source is RelicModel || source is CardModel && state==null || includePotions && source is PotionModel) &&
            ReferenceEquals(Owner(source)?.RunState,run)?source:null;
    }

    internal static void SaveRoomEffect(AbstractModel source,Action<RouteRoomReport> append)
    {
        if(Owner(source)?.RunState is not {} run)return;
        SaveRoomEffect(run,append,source);
    }

    internal static void SaveRoomEffect(IRunState run,Action<RouteRoomReport> append,AbstractModel? source=null)
    {
        if(!ReferenceEquals(RunIdentity.selectedRun,run) || ModRuntime.SelectedRunKey!=RunIdentity.archiveKey ||
            RunIdentity.selectedProfile!=ModRuntime.ProfileId || run.CurrentMapPointHistoryEntry==null)return;
        var route=ReadRoute(run);
        var node=route.LastOrDefault();
        if(node?.Rooms.LastOrDefault() is not {} room)return;
        var previous=ModRuntime.Route.LastOrDefault(n=>n.Id==node.Id && n.MapType==node.MapType)
            ?.Rooms.ElementAtOrDefault(node.Rooms.Count-1);
        if(previous!=null && previous.ModelId==room.ModelId && previous.RoomType==room.RoomType)
        {
            room.RelicCardChanges=new(previous.RelicCardChanges);
            room.CardChoices=new(previous.CardChoices);
            room.RelicEffects=new(previous.RelicEffects);
            room.PotionEffects=new(previous.PotionEffects);
            room.PotionUses=new(previous.PotionUses);
            room.CardChanges=new(previous.CardChanges);
            room.CardEffects=new(previous.CardEffects);
            if(previous.CommandEffects!=null)room.CommandEffects=new(previous.CommandEffects);
            room.CardSources=new(previous.CardSources);
        }
        if(source is CardModel provider)
        {
            var instance=DeckCapture.Identity(provider).Id;
            if(!room.CardSources.ContainsKey(instance))room.CardSources[instance]=DeckCapture.SnapshotCard(provider,instance);
        }
        append(room);
        ModRuntime.SetRoute(route);
    }

    internal static void SaveDeckChange(AbstractModel source,CardModel card,string metric,int before,int after,
        string subject="",DeckCardSnapshot? original=null,RouteRestCard? upgrade=null)
    {
        var face=DeckCapture.SnapshotCard(card,DeckCapture.Identity(card).Id);
        if(upgrade?.After?.RunInstanceId!=face.RunInstanceId || face.UpgradeLevel!=after)upgrade=null;
        SaveRoomEffect(source,room=>(source is CardModel?room.CardChanges:room.RelicCardChanges).Add(new() {
            Source=SourceId(source),PlayerId=PlayerId(Owner(source)!),SourceCard=source is CardModel c?DeckCapture.SnapshotCard(c,DeckCapture.Identity(c).Id):null,
            RecipientId=PlayerId(card.Owner),Card=face,DeckInstanceId=face.InstanceId,Origin="deck",
            BeforeCard=original??upgrade?.Before,Metric=metric,Before=before,After=after,Subject=subject,
            UpgradeStats=upgrade?.UpgradeStats,UpgradeDamage=upgrade is {DamageBefore:{} start,DamageAfter:{} end} && end>start?
                new(start,end):null}));
    }

    internal static List<RouteNodeReport> ReadRoute(IRunState run)
    {
        var route = new List<RouteNodeReport>();
        for (int act = 0; act < run.MapPointHistory.Count; act++)
        {
            foreach (var native in run.MapPointHistory[act])
            {
                var floor = route.Count + 1;
                var node = new RouteNodeReport { Id = RunRoute.NodeId(act + 1, floor), Act = act + 1,
                    Floor = floor, MapType = native.MapPointType.ToString() };
                foreach (var room in native.Rooms)
                {
                    var savedRoom = new RouteRoomReport { RoomType = room.RoomType.ToString(), ModelId = room.ModelId?.ToString() ?? "",
                        CommandVisit=CommandCapture.Visit(room),CommandAct=CommandCapture.Act(room),
                        MonsterIds = room.MonsterIds?.Select(id => id.ToString()).ToList() ?? new(),
                        TurnsTaken = room.TurnsTaken,Shop=SavedShop(native,node.Rooms.Count),
                        EventPages=SavedEventPages(native,node.Rooms.Count),Rewards=SavedRewards(native,node.Rooms.Count),
                        RestActions=SavedRestActions(native,node.Rooms.Count),
                        RestOptions=SavedRestOptions(native,node.Rooms.Count),
                        TreasureRewards=SavedTreasureRewards(native,node.Rooms.Count),
                        ActModelId=run.Acts.ElementAtOrDefault(act)?.Id.ToString()??"" };
                    if(EntryDecks.TryGetValue(room,out var deck))savedRoom.EntryDecks=deck;
                    if(node.Rooms.Count==0 && ReferenceEquals(native,run.MapPointHistory[act].FirstOrDefault()) &&
                        SettledRuleCapture.MapChanges.TryGetValue(run,out var maps) && maps.TryGetValue(act,out var map))
                        savedRoom.MapEffects=map.Settled;
                    if(RunRoute.CombatRoom(savedRoom))
                        savedRoom.BattleKind=GameLabels.ClassifyEncounter(savedRoom.RoomType,savedRoom.ModelId);
                    if(ReferenceEquals(native,run.CurrentMapPointHistoryEntry) && ReferenceEquals(room,native.Rooms.LastOrDefault()))
                        foreach(var visitor in run.Players)
                        {
                            var owner=PlayerId(visitor);
                            savedRoom.PlayerVitals[owner]=RoundStateCapture.ReadPlayerVitals(visitor);
                            if(state==null)savedRoom.PlayerPotions[owner]=PotionCapture.ReadInventory(visitor);
                        }
                    if (room.ModelId != null && room.RoomType == MegaCrit.Sts2.Core.Rooms.RoomType.Event)
                        Observe(() =>
                        {
                            if (ModelDb.GetByIdOrNull<EventModel>(room.ModelId) is not { } model) return;
                            var label = model.Title;
                            savedRoom.TitleTable = label.LocTable;
                            savedRoom.TitleKey = label.LocEntryKey;
                            if (label.Exists()) savedRoom.TitleText = label.GetFormattedText();
                            savedRoom.PortraitPath = EventPortraitPath(model,false);
                            if (model.HasPhobiaModePortrait) savedRoom.PhobiaPortraitPath = EventPortraitPath(model,true);
                        });
                    node.Rooms.Add(savedRoom);
                }
                bool eventOnly=node.Rooms.Count==1 && node.Rooms[0].RoomType=="Event";
                foreach (var entry in native.PlayerStats) node.Players.Add(ReadRoutePlayer(entry,eventOnly));
                if(!ReferenceEquals(native,run.CurrentMapPointHistoryEntry)) HistoricalRewards.Restore(node,native);
                route.Add(node);
            }
        }
        return route;
    }

    private static RoutePlayerReport ReadRoutePlayer(PlayerMapPointHistoryEntry entry,bool eventOnly)
    {
        var player = new RoutePlayerReport { PlayerId = entry.PlayerId.ToString(CultureInfo.InvariantCulture),
            CurrentGold = entry.CurrentGold, CurrentHp = entry.CurrentHp, MaxHp = entry.MaxHp };
        foreach (var choice in entry.EventChoices) player.Choices.Add(ReadChoice("Event", choice.Title, choice.Variables));
        foreach (var choice in entry.AncientChoices)
        {
            var report = ReadChoice("Ancient", choice.Title);
            report.Chosen = choice.WasChosen;
            player.Choices.Add(report);
        }
        foreach (var choice in entry.RestSiteChoices)
            player.Choices.Add(ReadChoice("RestSite", new LocString("rest_site_ui", "OPTION_" + choice + ".name")));

        void Amount(string kind, int amount)
        {
            if (amount != 0) player.Results.Add(new() { Kind = kind, Amount = amount });
        }
        void Model(string kind, ModelId? model, ModelId? related = null, int upgradeLevel = 0)
        {
            if (model != null) player.Results.Add(new() { Kind = kind, Amount = 1, ModelId = model.ToString(),
                RelatedId = related?.ToString() ?? "", UpgradeLevel = upgradeLevel });
        }
        void Models(string kind, IEnumerable<ModelId> ids)
        {
            foreach (var id in ids) Model(kind, id);
        }
        void Cards(string kind, IEnumerable<SerializableCard> cards)
        {
            foreach (var card in cards)
                if(card.Id!=null)player.Results.Add(new() {Kind=kind,ModelId=card.Id.ToString(),Amount=1,
                    UpgradeLevel=card.CurrentUpgradeLevel,Card=eventOnly && HistoricalRewards.HasVariant(card)?HistoricalRewards.Face(card):null});
        }
        Amount(nameof(entry.GoldGained), entry.GoldGained);
        Amount(nameof(entry.GoldSpent), entry.GoldSpent);
        Amount(nameof(entry.GoldLost), entry.GoldLost);
        Amount(nameof(entry.GoldStolen), entry.GoldStolen);
        Amount(nameof(entry.StolenLoot), entry.StolenLoot);
        Amount(nameof(entry.DamageTaken), entry.DamageTaken);
        Amount(nameof(entry.HpHealed), entry.HpHealed);
        Amount(nameof(entry.MaxHpLost), entry.MaxHpLost);
        Amount(nameof(entry.MaxHpGained), entry.MaxHpGained);
        Cards(nameof(entry.CardsGained), entry.CardsGained);
        if(eventOnly) Cards("CardsSkipped",entry.CardChoices.Where(c=>!c.wasPicked).Select(c=>c.Card));
        Cards(nameof(entry.CardsRemoved), entry.CardsRemoved);
        Models(nameof(entry.RelicsRemoved), entry.RelicsRemoved);
        Models(nameof(entry.UpgradedCards), entry.UpgradedCards);
        Models(nameof(entry.DowngradedCards), entry.DowngradedCards);
        Models(nameof(entry.PotionUsed), entry.PotionUsed);
        Models(nameof(entry.PotionDiscarded), entry.PotionDiscarded);
        Models(nameof(entry.BoughtRelics), entry.BoughtRelics);
        Models(nameof(entry.BoughtPotions), entry.BoughtPotions);
        Models(nameof(entry.BoughtColorless), entry.BoughtColorless);
        Models(nameof(entry.CompletedQuests), entry.CompletedQuests);
        foreach (var change in entry.CardsEnchanted) Model(nameof(entry.CardsEnchanted), change.Card.Id, change.Enchantment);
        foreach (var change in entry.CardsTransformed) Model(nameof(entry.CardsTransformed), change.OriginalCard.Id, change.FinalCard.Id);
        foreach (var relic in entry.RelicChoices) if (eventOnly || relic.wasPicked) Model(relic.wasPicked?"RelicsGained":"RelicsSkipped",relic.choice);
        foreach (var potion in entry.PotionChoices) if (eventOnly || potion.wasPicked) Model(potion.wasPicked?"PotionsGained":"PotionsSkipped",potion.choice);
        return player;
    }

    private static RouteChoiceReport ReadChoice(string kind, LocString? label, IReadOnlyDictionary<string, object>? variables = null)
    {
        var choice = new RouteChoiceReport { Kind = kind };
        if (label == null) return choice;
        choice.Table = label.LocTable;
        choice.Key = label.LocEntryKey;
        var values = variables is { Count: > 0 } ? variables : label.Variables;
        var snapshot = new LocString(choice.Table, choice.Key);
        if (values != null) foreach (var pair in values)
        {
            if (GameLabels.TryStoreChoiceVariable(pair.Value, out var saved)) choice.Variables[pair.Key] = saved;
            else choice.HasUnresolvedVariables = true;
            try { snapshot.AddObj(pair.Key,pair.Value); }
            catch (Exception) { choice.HasUnresolvedVariables = true; }
        }
        try { if (snapshot.Exists()) choice.Text = GameLabels.FormatChoiceText(snapshot); }
        catch (Exception) { }
        return choice;
    }

    [HarmonyPatch(typeof(EventSynchronizer), "SaveEventOptionToHistory")]
    private static class RouteOptionSaved { private static void Postfix() => SyncRoute(); }

    [HarmonyPatch(typeof(OneOffSynchronizer),"DoTreasureRoomRewards")]
    private static class RouteTreasureGold
    {
        private static void Postfix(Task __result)=>ObserveRouteTask(__result);
    }

    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Commands.RelicCmd),"Obtain",
        [typeof(RelicModel),typeof(MegaCrit.Sts2.Core.Entities.Players.Player),typeof(int)])]
    private static class RouteTreasureRelic
    {
        private static void Prefix(RelicModel __0)=>Observe(()=>ResourceCapture.WatchModel(__0));

        private static void Postfix(MegaCrit.Sts2.Core.Entities.Players.Player __1,Task __result)
        {
            if(__1.RunState.CurrentRoom is MegaCrit.Sts2.Core.Rooms.TreasureRoom)ObserveRouteTask(__result);
        }
    }

    private static async void ObserveRouteTask(Task native)
    {
        try { await native; }
        catch { return; }
        SyncRoute();
    }

    [HarmonyPatch(typeof(RunManager), nameof(RunManager.OnEnded))]
    private static class RouteRunEnded
    {
        // Older builds signal completion via OnEnded alone.
        private static readonly Func<RunManager,bool>? Ended=AccessTools.PropertyGetter(typeof(RunManager),"HasRunEnded")
            ?.CreateDelegate<Func<RunManager,bool>>();
        private static void Prefix(RunManager __instance,out bool __state)=>__state=Ended?.Invoke(__instance)==true;
        private static void Postfix(RunManager __instance,bool __0,bool __state)=>Observe(()=>
        {
            SyncRoute();
            if(!__state && Ended?.Invoke(__instance)!=false && CommandCapture.Outcome(__0) is {} action &&
                ModRuntime.SelectedRunKey==RunIdentity.archiveKey && RunIdentity.selectedProfile==ModRuntime.ProfileId)
            {
                FinishCommandRoom();
                ModRuntime.RecordCommandOutcome(__0,action);
            }
        });
    }

    [HarmonyPatch(typeof(RunManager), nameof(RunManager.ToSave))]
    private static class RouteSaved { private static void Postfix(SerializableRun __result) => SyncRoute(__result); }
}
