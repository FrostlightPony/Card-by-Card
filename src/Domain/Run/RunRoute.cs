using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace CombatStatistics.Core;

public sealed class RouteNodeReport
{
    public string Id { get; set; } = "";
    public int Act { get; set; }
    public int Floor { get; set; }
    public string MapType { get; set; } = "";
    public bool IsFallback { get; set; }
    public List<RouteRoomReport> Rooms { get; set; } = new();
    public List<RoutePlayerReport> Players { get; set; } = new();
}

public sealed record CommandVisit(string Issuer,string Command)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ExecutionId {get;init;}
}

public sealed class RouteRoomReport
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CommandVisit? CommandVisit {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CommandVisit? CommandAct {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string,RoomEntryDeck>? EntryDecks { get; set; }
    public List<CardChangeReport> RelicCardChanges { get; set; } = new();
    public List<CardChoiceReport> CardChoices { get; set; } = new();
    public List<StatEntry> RelicEffects { get; set; } = new();
    public List<StatEntry> PotionEffects { get; set; } = new();
    public List<PotionUseReport> PotionUses { get; set; } = new();
    public List<CardChangeReport> CardChanges { get; set; } = new();
    public Dictionary<string,DeckCardSnapshot> CardSources {get;set;}=new();
    public List<StatEntry> MapEffects { get; set; } = new();
    public List<StatEntry> CardEffects { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<StatEntry>? CommandEffects { get; set; }
    public ShopSnapshot? Shop { get; set; }
    public Dictionary<string,List<RouteEventPage>> EventPages { get; set; } = new();
    public Dictionary<string,List<RouteRewardReport>> Rewards { get; set; } = new();
    public Dictionary<string,List<RouteRestAction>> RestActions { get; set; } = new();
    public Dictionary<string,List<RouteEventOption>> RestOptions { get; set; } = new();
    public List<RouteRewardReport> TreasureRewards { get; set; } = new();
    public string BattleKind { get; set; } = "";
    public Dictionary<string,PlayerVitals> PlayerVitals { get; set; } = new();
    // A missing owner has no inventory record. Null entries are observed empty slots.
    public Dictionary<string,List<PotionSnapshot?>> PlayerPotions { get; set; } = new();
    public string ActModelId { get; set; } = "";
    public bool IsFallback { get; set; }
    public string TitleTable { get; set; } = "";
    public string TitleKey { get; set; } = "";
    public string TitleText { get; set; } = "";
    public string PortraitPath { get; set; } = "";
    public string PhobiaPortraitPath { get; set; } = "";
    public string RoomType { get; set; } = "";
    public string ModelId { get; set; } = "";
    public int TurnsTaken { get; set; }
    public List<string> MonsterIds { get; set; } = new();
    public List<string> BattleIds { get; set; } = new();
}

public sealed record RoomEntryDeck(string Name,string CharacterId,bool UsesCharacterName,List<RoomDeckCard> Cards)
{
    public PlayerReport ToPlayer(string id) =>
        new() {Id=id,Name=Name,CharacterId=CharacterId,UsesCharacterName=UsesCharacterName};
}
public sealed record RoomDeckCard(DeckCardSnapshot Face,int Count);

public sealed record RouteEventPage(List<RouteEventOption> Options)
{
    public RouteChoiceReport? Description { get; init; }
    public List<RouteResultReport> Results { get; init; } = new();
}

public sealed record RouteEventOption(RouteChoiceReport Title, bool Locked, bool Selected)
{
    public string SourceRelic {get;init;} = "";
    public string SourcePlayer {get;init;} = "";
    public bool AvailabilityUnknown { get; init; }
    public string RelicId { get; init; } = "";
    public string CardId { get; init; } = "";
    public DeckCardSnapshot? Card { get; init; }
    public RouteChoiceReport? Description { get; init; }
    public string OptionId { get; init; } = "";
    public string IconPath { get; init; } = "";
}

public enum RouteRewardStatus { Offered, Claimed, Skipped }

public sealed record RouteRewardReport(string Kind, RouteChoiceReport Label, int Amount, string ModelId,
    RouteRewardStatus Status, List<RouteRewardRound> Rounds)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DeckCardSnapshot? SourceCard {get;init;}
    public string SourceRelic {get;init;} = "";
    public string SourcePlayer {get;init;} = "";
    public string SourceMetric {get;init;} = "rewardOffered";
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public OfferProvider? RerollProvider {get;init;}
    public bool Recovered { get; init; }
    public string RecipientId { get; init; } = "";
}

public sealed record RouteRewardRound(List<RouteRewardCard> Cards, List<RouteRewardAction> Actions);

public sealed record OfferProvider(string Source,string Player,string Metric);
public sealed record RouteRewardCard(DeckCardSnapshot Face, bool Selected = false)
{
    public List<OfferProvider> Generation {get;init;}=new();
    public OfferProvider? Provider {get;init;}
}

public sealed record RouteRewardAction(RouteChoiceReport Label, string Id, bool Selected = false)
{
    public OfferProvider? Provider {get;init;}
}

public sealed record RouteRestAction(string OptionId,List<RouteRestCard> Cards,List<RouteRestHeal> Healing);
public sealed record RouteRestCard(DeckCardSnapshot Before,DeckCardSnapshot? After=null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<UpgradeStat>? UpgradeStats {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? DamageBefore {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? DamageAfter {get;init;}
}
public sealed record RouteRestHeal(string RecipientId,int Amount);

public sealed class RoutePlayerReport
{
    public string PlayerId { get; set; } = "";
    public int CurrentGold { get; set; }
    public int CurrentHp { get; set; }
    public int MaxHp { get; set; }
    public List<RouteChoiceReport> Choices { get; set; } = new();
    public List<RouteResultReport> Results { get; set; } = new();
}

public sealed class RouteChoiceReport
{
    public bool HasUnresolvedVariables { get; set; }
    public string Kind { get; set; } = "";
    public string Table { get; set; } = "";
    public string Key { get; set; } = "";
    public string Text { get; set; } = "";
    public Dictionary<string, JsonElement> Variables { get; set; } = new();
    public bool Chosen { get; set; } = true;
}

public sealed class RouteResultReport
{
    public string Kind { get; set; } = "";
    public string ModelId { get; set; } = "";
    public string RelatedId { get; set; } = "";
    public int Amount { get; set; }
    public int UpgradeLevel { get; set; }
    public DeckCardSnapshot? Card { get; set; }

    internal RouteResultReport WithAmount(int amount) => new()
        {Kind=Kind,ModelId=ModelId,RelatedId=RelatedId,Amount=amount,UpgradeLevel=UpgradeLevel,Card=Card};

    internal static IEnumerable<RouteResultReport> Remaining(IEnumerable<RouteResultReport> results,
        IEnumerable<RouteResultReport> covered)
    {
        static (string,string,string,int) Key(RouteResultReport r)=>(r.Kind,r.ModelId,r.RelatedId,r.UpgradeLevel);
        var amounts=covered.GroupBy(Key).ToDictionary(g=>g.Key,g=>g.Sum(r=>r.Amount));
        foreach(var result in results)
        {
            var key=Key(result);
            int overlap=result.Amount>0?Math.Min(result.Amount,amounts.GetValueOrDefault(key)):0;
            if(overlap>0)amounts[key]-=overlap;
            if(overlap==0)yield return result;
            else if(result.Amount>overlap)yield return result.WithAmount(result.Amount-overlap);
        }
    }
}

public sealed record EncounterGroup(int Act, string Kind);

public sealed class EncounterRange
{
    public HashSet<string> BattleIds { get; } = new(StringComparer.Ordinal);
    public int RouteOnly { get; set; }
    public int Count => BattleIds.Count + RouteOnly;
}

public static class RunRoute
{
    internal static void KeepKnownLabels(List<RouteNodeReport> fresh, List<RouteNodeReport> previous)
    {
        foreach (var node in fresh)
        {
            var old = previous.Find(p=>p.Id==node.Id && p.MapType==node.MapType);
            if (old == null) continue;
            for (int i=0; i<Math.Min(node.Rooms.Count,old.Rooms.Count); i++)
            {
                var room=node.Rooms[i];
                var before=old.Rooms[i];
                if (room.ModelId != before.ModelId || room.RoomType != before.RoomType) continue;
                room.EntryDecks=before.EntryDecks??room.EntryDecks;
                if(room.RelicCardChanges.Count==0)room.RelicCardChanges=before.RelicCardChanges;
                if(room.CardChoices.Count==0)room.CardChoices=before.CardChoices;
                if(room.CardSources.Count==0)room.CardSources=before.CardSources;
                if(room.MapEffects.Count==0)room.MapEffects=before.MapEffects;
                if(room.CardEffects.Count==0)room.CardEffects=before.CardEffects;
                room.CommandEffects??=before.CommandEffects;
                room.CommandVisit??=before.CommandVisit;
                room.CommandAct??=before.CommandAct;
                if(room.CardChanges.Count==0)room.CardChanges=before.CardChanges;
                if(room.RelicEffects.Count==0)room.RelicEffects=before.RelicEffects;
                if(room.PotionEffects.Count==0)room.PotionEffects=before.PotionEffects;
                if(room.PotionUses.Count==0)room.PotionUses=before.PotionUses;
                room.Shop ??= before.Shop;
                if(room.TreasureRewards.Count==0 || room.TreasureRewards.All(r=>r.Status==RouteRewardStatus.Offered) &&
                    before.TreasureRewards.Any(r=>r.Status!=RouteRewardStatus.Offered))
                    room.TreasureRewards=before.TreasureRewards;
                foreach(var (id,pages) in before.EventPages)
                {
                    var captured=room.EventPages.GetValueOrDefault(id);
                    if(captured?.Any(page=>page.Options.Count>0)==true)continue;
                    if(node.MapType=="Ancient" && room.RoomType=="Event" &&
                        pages.LastOrDefault(page=>page.Options.Count>0) is {} choicePage)
                    {
                        // A completed Ancient can resume directly on its closing page.
                        // Only carry the archived choice forward if native history still agrees.
                        var choices=node.Players.Find(p=>p.PlayerId==id)?.Choices.Where(c=>c.Kind=="Ancient").ToList();
                        if(choices is {Count:>0} && !choices.All(c=>choicePage.Options.Any(o=>
                            o.Title.Key==c.Key && o.Title.Table==c.Table && o.Selected==c.Chosen)))continue;
                        if(captured is {Count:>0} && choices?.Any(c=>c.Chosen)==true)
                        {
                            var merged=pages.Take(pages.LastIndexOf(choicePage)+1).ToList();
                            var terminal=captured[^1];
                            if(terminal.Results.Count==0 && pages[^1] is {Options.Count:0,Results.Count:>0} savedTerminal)
                                terminal=terminal with {Results=savedTerminal.Results};
                            merged.Add(terminal);
                            room.EventPages[id]=merged;
                            continue;
                        }
                    }
                    room.EventPages.TryAdd(id,pages);
                }
                foreach(var (id,options) in before.RestOptions) room.RestOptions.TryAdd(id,options);
                foreach(var (id,actions) in before.RestActions)
                {
                    if(!room.RestActions.TryGetValue(id,out var captured) || captured.Count<actions.Count)
                        room.RestActions[id]=actions;
                }
                foreach(var (id,rewards) in before.Rewards)
                {
                    if(!room.Rewards.TryGetValue(id,out var freshRewards) ||
                        freshRewards.Count>0 && freshRewards.All(r=>r.Recovered) && !rewards.Any(r=>r.Recovered))
                        room.Rewards[id]=rewards;
                }
                foreach(var (id,vitals) in before.PlayerVitals) room.PlayerVitals.TryAdd(id,vitals);
                foreach(var (id,slots) in before.PlayerPotions) room.PlayerPotions.TryAdd(id,slots);
                if(room.BattleKind.Length==0) room.BattleKind=before.BattleKind;
                if(room.ActModelId.Length==0) room.ActModelId=before.ActModelId;
                if (room.TitleTable.Length == 0) { room.TitleTable=before.TitleTable; room.TitleKey=before.TitleKey; }
                if (room.TitleText.Length == 0 && room.TitleKey==before.TitleKey) room.TitleText=before.TitleText;
                if (room.PortraitPath.Length == 0) room.PortraitPath = before.PortraitPath;
                if (room.PhobiaPortraitPath.Length == 0) room.PhobiaPortraitPath = before.PhobiaPortraitPath;
            }
            foreach(var player in node.Players)
            {
                var choices=old.Players.Find(p=>p.PlayerId==player.PlayerId)?.Choices;
                if(choices==null) continue;
                for(int i=0;i<Math.Min(choices.Count,player.Choices.Count);i++)
                {
                    var choice=player.Choices[i];
                    if(choice.Text.Length==0 && choice.Table==choices[i].Table && choice.Key==choices[i].Key)
                        choice.Text=choices[i].Text;
                }
            }
        }
    }
    // Floors count visited points across acts. A point can hold several successive rooms.
    public static string NodeId(int act, int floor) => FormattableString.Invariant($"a{act}-f{floor}");

    public static List<RouteNodeReport> WithBattles(IReadOnlyList<RouteNodeReport> native,
        IReadOnlyList<BattleReport> history, BattleReport? current = null)
    {
        var route = native.Where(n => !n.IsFallback).Select(n => new RouteNodeReport
        {
            Id = n.Id, Act = n.Act, Floor = n.Floor, MapType = n.MapType, Players = n.Players,
            Rooms = n.Rooms.Where(r => !r.IsFallback).Select(r => new RouteRoomReport
            {
                RoomType = r.RoomType, ModelId = r.ModelId, MonsterIds = r.MonsterIds, TurnsTaken = r.TurnsTaken,
                TitleTable = r.TitleTable, TitleKey = r.TitleKey, TitleText = r.TitleText,
                PortraitPath = r.PortraitPath, PhobiaPortraitPath = r.PhobiaPortraitPath, Shop=r.Shop, ActModelId=r.ActModelId,
                BattleKind=r.BattleKind,PlayerVitals=r.PlayerVitals,PlayerPotions=r.PlayerPotions,
                EventPages=r.EventPages,Rewards=r.Rewards,RestActions=r.RestActions,
                RestOptions=r.RestOptions,TreasureRewards=r.TreasureRewards,EntryDecks=r.EntryDecks,
                CommandVisit=r.CommandVisit,CommandAct=r.CommandAct,CommandEffects=r.CommandEffects,
                CardChoices=r.CardChoices,RelicCardChanges=r.RelicCardChanges,RelicEffects=r.RelicEffects,PotionEffects=r.PotionEffects,PotionUses=r.PotionUses,CardChanges=r.CardChanges,CardEffects=r.CardEffects,MapEffects=r.MapEffects,CardSources=r.CardSources
            }).ToList()
        }).ToList();
        IEnumerable<BattleReport> reports = history;
        if (current != null) reports = reports.Where(b => b.Id != current.Id).Append(current);
        foreach (var battle in reports)
        {
            var node = route.Find(n => battle.RouteNodeId.Length > 0 ? n.Id == battle.RouteNodeId : n.Floor == battle.Floor);
            if (node == null)
            {
                var act = int.TryParse(battle.Id.Split('-')[0], out var index) ? index + 1 : 0;
                node = new RouteNodeReport { Id = NodeId(act, battle.Floor), Act = act, Floor = battle.Floor,
                    IsFallback = true, MapType = "Unassigned" };
                route.Add(node);
            }
            var position = battle.RouteRoomIndex;
            var room = position is int i && i >= 0 && i < node.Rooms.Count && CombatRoom(node.Rooms[i]) &&
                (node.Rooms[i].ModelId.Length == 0 || Matches(node.Rooms[i].ModelId, battle.EncounterId))
                ? node.Rooms[i] : null;
            // Legacy reports only identify the floor and encounter. Consume repeated encounters in play order.
            room ??= node.Rooms.Find(r => CombatRoom(r) && r.BattleIds.Count == 0 && Matches(r.ModelId, battle.EncounterId));
            if (room == null)
            {
                room = new RouteRoomReport { RoomType = "Unassigned", ModelId = battle.EncounterId, IsFallback = true };
                node.Rooms.Add(room);
            }
            if(room.BattleKind.Length==0) room.BattleKind=battle.BattleKind;
            if(room.ModelId.Length==0 && battle.EncounterId.Length>0) room.ModelId=battle.EncounterId;
            room.BattleIds.Add(battle.Id);
        }
        return route.OrderBy(n => n.Floor).ToList();
    }

    public static bool CombatRoom(RouteRoomReport room) => room.RoomType is "Monster" or "Elite" or "Boss";

    // The route records encounters even when the mod never saw their combat events.
    public static Dictionary<EncounterGroup, EncounterRange> GroupEncounters(IReadOnlyList<RouteNodeReport> route,
        IReadOnlyList<BattleReport> battles, Func<string, string, string> classify)
    {
        var groups = new Dictionary<EncounterGroup, EncounterRange>();
        var byId = battles.ToLookup(b => b.Id);
        foreach (var node in route)
        foreach (var room in node.Rooms)
        {
            if (!CombatRoom(room) && room.BattleIds.Count == 0 && !room.ModelId.StartsWith("ENCOUNTER.", StringComparison.Ordinal)) continue;
            var reports = room.BattleIds.Distinct().SelectMany(id => byId[id]).ToList();
            foreach (var report in reports.DefaultIfEmpty())
            {
                string kind = report?.BattleKind ?? "";
                if (kind.Length == 0) kind = room.BattleKind;
                if (kind.Length == 0) kind = classify(room.RoomType, room.ModelId);
                if (kind.Length == 0 && report != null) kind = classify("", report.EncounterId);
                if (kind.Length == 0) continue;
                var key = new EncounterGroup(node.Act, kind);
                if (!groups.TryGetValue(key, out var range)) groups[key] = range = new EncounterRange();
                if (report != null) range.BattleIds.Add(report.Id);
                else range.RouteOnly++;
            }
        }
        return groups;
    }
    public static bool Matches(string modelId, string encounter) => encounter.Length > 0 &&
        (modelId == encounter || modelId == "ENCOUNTER." + encounter);
}
