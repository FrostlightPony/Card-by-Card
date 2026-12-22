using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Helpers;
using CombatStatistics.Core;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using System;
using System.Globalization;

namespace CombatStatistics;

public static partial class GameLabels
{
    public static string Term(string table,string key,string zh,string en,string? variable=null,object? value=null)
        => TryNativeTerm(table, key, variable, value) ?? (English ? en : zh);

    internal static string NativeTerm(string table, string key, string? variable = null, object? value = null)
        => TryNativeTerm(table, key, variable, value) ?? value?.ToString() ?? "—";

    internal static string? TryNativeTerm(string table, string key, string? variable = null, object? value = null)
    {
        try
        {
            if(LocManager.Instance!=null && LocString.Exists(table,key))
            {
                var text=new LocString(table,key);
                if(variable!=null && value!=null) text.AddObj(variable,value);
                return StringHelper.StripBbCode(text.GetFormattedText());
            }
        }
        catch(LocException) { /* A content mod may remove a table or formatted entry. */ }
        return null;
    }

    public static string Exhaust => NativeTerm("card_keywords", "EXHAUST.title");
    public static string Block => NativeTerm("static_hover_tips", "BLOCK.title");
    public static string BlockGained => ModText.Get("metric.resourceGained", Block);
    public static string BlockAbsorbed => ModText.Get("terms.blockAbsorbed", Block);
    public static string Health => NativeTerm("static_hover_tips", "HIT_POINTS.title");
    public static string Gold => NativeTerm("static_hover_tips", "MONEY_POUCH.title");
    public static string Energy => NativeTerm("static_hover_tips", "ENERGY.title");
    public static string Stars => NativeTerm("static_hover_tips", "STAR_COUNT.title");
    public static string Summon => NativeTerm("static_hover_tips", "SUMMON_STATIC.title");
    internal static string SummonAmount => ModText.Get("follow.short.summon", Summon);
    internal static string Osty => Name("MONSTER.OSTY");
    internal static string Poison => Name("POWER.POISON_POWER");
    internal static string Arrow => TryNativeTerm("static_hover_tips", "ARROW.title") ?? ModText.Get("terms.arrow");
    internal static string Doom => Name("POWER.DOOM_POWER");
    internal static string DoomExecution => ModText.Get("damage.doomExecution", Doom);
    internal static string Weak => Name("POWER.WEAK_POWER");
    internal static string Strength => Name("POWER.STRENGTH_POWER");
    internal static string Vulnerable => Name("POWER.VULNERABLE_POWER");
    internal static string Forge => NativeTerm("static_hover_tips", "FORGE.title");
    internal static string Channel => NativeTerm("static_hover_tips", "CHANNELING.title");
    internal static string Evoke => NativeTerm("static_hover_tips", "EVOKE.title");
    internal static string ChannelSource => ModText.Get("common.channelSource", Channel);
    internal static string OrbSlot => NativeTerm("orbs", "EMPTY_SLOT.title");
    internal static string OrbNoun => ModText.Get("terms.orbNoun");
    internal static string OrbDetails => ModText.Get("orbs.orbDetails", OrbNoun);
    internal static string DarkOrb => OrbName(Name("ORB.DARK_ORB"));
    public static string OrbsChanneled => ModText.Get("terms.orbsChanneled", Channel, OrbNoun);
    internal static string OrbName(string name)
    {
        string noun = OrbNoun;
        return name.EndsWith(noun, StringComparison.OrdinalIgnoreCase) ? name : ModText.Get("terms.orbName", name, noun);
    }
    internal static string OrbsChanneledOfType(string name) =>
        ModText.Get("terms.orbsChanneled", Channel, OrbName(name));
    public static string CardsExhausted => ModText.Get("terms.cardsExhausted", Exhaust);
    public static string Ethereal => NativeTerm("card_keywords", "ETHEREAL.title");
    public static string Deck => TryNativeTerm("static_hover_tips", "DECK.title", "Hotkey", "None") ?? "—";
    public static string Floor(int floor) => NativeTerm("run_history", "MAP_POINT_HISTORY.header", "FloorNum", floor);
    public static string Turn(int round) => NativeTerm("gameplay_ui", "TURN_COUNT", "turnNumber", round);
    public static string Act(int act) => NativeTerm("gameplay_ui", "ACT_NUMBER", "actNumber", act);
    public static string CardCount(int count) => NativeTerm("card_library", "CARD_COUNT", "Amount", count);
    public static string SeedText(string seed) => NativeTerm("run_history", "INFO.SEED", "Seed", seed);
    internal static string RunOutcomeText(RunOutcome outcome) => outcome switch
    {
        RunOutcome.Victory => TryNativeTerm("game_over_screen","BANNER.trueWin")??ModText.Get("history.victory"),
        RunOutcome.Defeat when LocManager.Instance?.Language is "zhs" or "zht" => ModText.Get("history.defeat"),
        RunOutcome.Defeat => TryNativeTerm("game_over_screen","BANNER.lose2")??ModText.Get("history.defeat"),
        _ => ModText.Get("history.inProgress")
    };
    public static string ClassifyEncounter(string roomType,EncounterModel? model)
    {
        if(roomType==nameof(RoomType.Boss) || model?.RoomType==RoomType.Boss) return "boss";
        if(roomType==nameof(RoomType.Elite) || model?.RoomType==RoomType.Elite) return "elite";
        return model?.RoomType==RoomType.Monster ? model.IsWeak?"weak":"strong" : "";
    }
    public static string ClassifyEncounter(string roomType,string modelId)
    {
        if(string.IsNullOrWhiteSpace(modelId)) return ClassifyEncounter(roomType,(EncounterModel?)null);
        var entry=modelId[(modelId.LastIndexOfAny(['.',':'])+1)..];
        return ClassifyEncounter(roomType,ModelDb.GetByIdOrNull<EncounterModel>(new ModelId("ENCOUNTER",entry)));
    }
    public static string EncounterClass(string kind) => kind switch
    {
        "weak"=>ModText.Get("terms.weakEncounter"), "strong"=>ModText.Get("terms.strongEncounter"),
        "elite"=>ModText.Get("terms.encounterOfType", NativeTerm("map", "LEGEND_ELITE.hoverTip.title")),
        "boss"=>ModText.Get("terms.encounterOfType", NativeTerm("map", "LEGEND_BOSS.hoverTip.title")),
        _=>""
    };
    public static string HistoryTime(DateTime utc)
    {
        var local=utc.ToLocalTime();
        var culture=LocManager.Instance?.CultureInfo ?? CultureInfo.CurrentCulture;
        if(LocManager.Instance==null) return local.ToString("g",culture);
        var stamp=new LocString("run_history","INFO.DATE_TIME");
        try
        {
            stamp.Add("Date",local.ToString(new LocString("run_history","INFO.DATE_FORMAT").GetRawText(),culture));
            stamp.Add("Time",local.ToString(new LocString("run_history","INFO.TIME_FORMAT").GetRawText(),culture));
            return StringHelper.StripBbCode(stamp.GetFormattedText());
        }
        catch(FormatException) { return local.ToString("g",culture); }
        catch(LocException) { return local.ToString("g",culture); }
    }

    public static string? HistoryResult(RouteResultReport result,string model,string related)
    {
        var key=result.Kind switch
        {
            "DamageTaken"=>"MAP_POINT_HISTORY.damageTaken", "HpHealed"=>"MAP_POINT_HISTORY.healed",
            "MaxHpGained"=>"MAP_POINT_HISTORY.maxHpGained", "MaxHpLost"=>"MAP_POINT_HISTORY.maxHpLost",
            "GoldGained"=>"HISTORY_ENTRY.goldGained", "GoldLost"=>"HISTORY_ENTRY.goldLost",
            "GoldSpent"=>"HISTORY_ENTRY.goldSpent", "GoldStolen"=>"HISTORY_ENTRY.goldStolen",
            "CardsRemoved" or "RelicsRemoved"=>"HISTORY_ENTRY.removed",
            "UpgradedCards"=>"HISTORY_ENTRY.upgraded", "DowngradedCards"=>"HISTORY_ENTRY.downgraded",
            "CardsEnchanted"=>"HISTORY_ENTRY.enchanted", "CardsTransformed"=>"HISTORY_ENTRY.transformed",
            "PotionUsed"=>"HISTORY_ENTRY.used", "CompletedQuests"=>"MAP_POINT_HISTORY.questCompleted",
            _=>""
        };
        if(key.Length==0 || LocManager.Instance==null || !LocString.Exists("run_history",key)) return null;
        var line=new LocString("run_history",key);
        line.Add("Icon","");
        line.Add("Amount",result.Amount);
        line.Add("HP",result.Amount);
        line.Add("Damage",result.Amount);
        line.Add("Title",model);
        line.Add("Title1",model);
        line.Add("Title2",related);
        line.Add("Quest",model);
        return StringHelper.StripBbCode(line.GetFormattedText());
    }
    // The base game has an orb Channel keyword and a Token rarity. Neither describes
    // cards created for a player. Mods can supply a dedicated translated metric.
    public static string CardsGenerated => TryNativeTerm("gameplay_ui", "COMBAT_STATISTICS.CARDS_GENERATED") ?? ModText.Get("metric.cardsCreated");
    public static string Damage => TryNativeTerm("gameplay_ui", "COMBAT_STATISTICS.DAMAGE") ?? ModText.Get("terms.damage");
    public static string Transform => Term("static_hover_tips","TRANSFORM.title","变化","Transform");
    internal static string Transformation(string before,string after)
    {
        const string key="HISTORY_ENTRY.transformed";
        if(LocManager.Instance==null || !LocString.Exists("run_history",key))return before+" → "+after;
        var text=new LocString("run_history",key);
        text.Add("Icon","");
        text.Add("Title1",before);
        text.Add("Title2",after);
        return StringHelper.StripBbCode(text.GetFormattedText());
    }
    public static string Pile(string pile) => pile switch
    {
        "Draw"=>NativeTerm("gameplay_ui", "DRAW_PILE"),
        "Discard"=>NativeTerm("gameplay_ui", "DISCARD_PILE"),
        "Exhaust"=>TryNativeTerm("static_hover_tips", "EXHAUST_PILE.title", "Hotkey", "None") ?? "—",
        "Hand"=>ModText.Get("terms.hand"), "Play"=>ModText.Get("terms.playArea"), _=>""
    };
}
