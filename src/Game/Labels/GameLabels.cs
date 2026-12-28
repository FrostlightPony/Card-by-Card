using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;
using CombatStatistics.Core;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;

namespace CombatStatistics;

public static partial class GameLabels
{
    public static bool English => LocManager.Instance?.Language is not ("zhs" or "zht");
    private static readonly Dictionary<string,string> Tables = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CARD"]="cards", ["RELIC"]="relics", ["POWER"]="powers", ["MONSTER"]="monsters",
        ["CHARACTER"]="characters", ["ENCOUNTER"]="encounters", ["POTION"]="potions", ["ORB"]="orbs",
        ["ENCHANTMENT"]="enchantments", ["EVENT"]="events", ["ANCIENT"]="ancients"
    };
    private static readonly Dictionary<string,string> Cache = new();
    private static string? language;
    internal static readonly JsonSerializerOptions RouteVariableOptions = new() { IncludeFields = true };

    internal static bool TryStoreChoiceVariable(object? value, out JsonElement saved)
    {
        saved=default;
        try
        {
            // Native network history has typed dynamic vars, while mods and old saves
            // also supply ordinary CLR integers or already-decoded JSON scalars.
            if(value is JsonElement json) value=json.ValueKind switch
            {
                JsonValueKind.Number when json.TryGetDecimal(out var number)=>number,
                JsonValueKind.String=>json.GetString(), JsonValueKind.True=>true, JsonValueKind.False=>false,
                JsonValueKind.Object when json.TryGetProperty("type",out _)=>json.Deserialize<SerializableDynamicVar>(RouteVariableOptions),
                _=>null
            };
            if(value is sbyte or byte or short or ushort or int or uint or long or ulong or float or double)
                value=Convert.ToDecimal(value,System.Globalization.CultureInfo.InvariantCulture);
            var native=value is SerializableDynamicVar stored ? stored : SerializableDynamicVar.FromDynamicVar(value!);
            if(native is not {} typed || !Enum.IsDefined(typed.type) || (int)typed.type==0) return false;
            saved=JsonSerializer.SerializeToElement(typed,RouteVariableOptions);
            return true;
        }
        catch(Exception){return false;}
    }

    public static string Choice(RouteChoiceReport choice)=>Choice(choice,null,true);

    internal static string Choice(RouteChoiceReport choice,Action<LocString>? defaults,bool useKeyFallback)
    {
        try
        {
            if (!choice.HasUnresolvedVariables && choice.Table.Length > 0 && LocString.Exists(choice.Table, choice.Key))
            {
                var text = new LocString(choice.Table, choice.Key);
                defaults?.Invoke(text);
                foreach (var pair in choice.Variables)
                {
                    // Use the same typed representation used by the game for multiplayer event history.
                    var variable = pair.Value.Deserialize<SerializableDynamicVar>(RouteVariableOptions);
                    text.AddObj(pair.Key, variable.ToDynamicVar(pair.Key));
                }
                string formatted=FormatChoiceText(text);
                if(!formatted.Contains('{') || useKeyFallback && choice.Text.Length==0)return formatted;
            }
        }
        catch (Exception) { }
        if(choice.Text.Length>0) return choice.Text;
        if(!useKeyFallback)return "";
        var segments=choice.Key.Split('.',StringSplitOptions.RemoveEmptyEntries);
        if(segments.Length==0) return "";
        string last=segments[^1];
        if(segments.Length>1 && last is "title" or "name" or "description") last=segments[^2];
        return last.Replace('_',' ');
    }

    internal static string FormatChoiceText(LocString text)
    {
        string template=text.GetRawText();
        if(template.Contains(":energyIcons(",StringComparison.Ordinal))
        {
            // History can restore a generic DynamicVar. The native icon formatter
            // accepts a numeric value or an EnergyVar, but rejects a generic var.
            foreach(Match field in Regex.Matches(template,@"\{(\w+):energyIcons\("))
            {
                string key=field.Groups[1].Value;
                if(text.Variables?.TryGetValue(key,out var value)!=true || value is not DynamicVar amount)continue;
                if(key=="energyPrefix")text.Add(key,"colorless");
                else if(value is not (EnergyVar or CalculatedVar))text.Add(key,amount.PreviewValue);
            }
        }
        return text.GetFormattedText();
    }

    public static string Name(string modelId)
    {
        if (string.IsNullOrEmpty(modelId) || LocManager.Instance == null) return modelId ?? "";
        var currentLanguage = LocManager.Instance.Language;
        if (language != currentLanguage) { Cache.Clear(); language = currentLanguage; }
        if (Cache.TryGetValue(modelId, out var text)) return text;
        int separator = modelId.IndexOfAny(['.', ':']);
        var entry = separator < 0 ? modelId : modelId[(separator + 1)..];
        if (separator > 0)
        {
            try
            {
                var model=ModelDb.GetByIdOrNull<AbstractModel>(new ModelId(modelId[..separator],entry));
                if(model!=null && model.GetType().Assembly!=typeof(ModelDb).Assembly)
                {
                    if(model is CardModel card && !string.IsNullOrWhiteSpace(card.Title)) return card.Title;
                    LocString? title=model switch
                    {
                        PowerModel p=>p.Title, RelicModel r=>r.Title, EventModel e=>e.Title,
                        CharacterModel c=>c.Title, EncounterModel e=>e.Title, MonsterModel m=>m.Title,
                        PotionModel p=>p.Title, EnchantmentModel e=>e.Title, OrbModel o=>o.Title, _=>null
                    };
                    if(title?.Exists()==true) return title.GetFormattedText();
                }
            }
            catch(Exception) { }
        }
        string[] tables = separator >= 0 && Tables.TryGetValue(modelId[..separator], out var table)
            ? table == "events" ? ["events","ancients"] : [table]
            : ["cards","relics","powers","monsters","characters","encounters","potions","orbs","enchantments","events","ancients"];
        foreach (var candidate in tables)
        {
            var key = entry + (candidate == "monsters" ? ".name" : ".title");
            if (LocString.Exists(candidate,key)) return Cache[modelId] = new LocString(candidate,key).GetFormattedText();
        }
        // Some native powers share a title with their parent instead of defining ID.title.
        if(separator>0 && modelId[..separator].Equals("POWER",StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var power=ModelDb.GetByIdOrNull<PowerModel>(new ModelId("POWER",entry));
                if(power?.Title is {} title && title.Exists())return Cache[modelId]=title.GetFormattedText();
            }
            catch(Exception) { }
        }
        return entry;
    }
}
