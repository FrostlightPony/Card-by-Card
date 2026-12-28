using System;
using CombatStatistics.Core;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;

namespace CombatStatistics;

public static partial class GameLabels
{
    public static string Enemies => NativeTerm("map", "LEGEND_ENEMY.hoverTip.title");

    public static string HealthRange(int hp,int maxHp)
    {
        if(maxHp<=0)return "—";
        const string table="run_history",key="MAP_POINT_HISTORY.player_stats_no_gold";
        try
        {
            if(LocManager.Instance!=null && LocString.Exists(table,key))
            {
                var range=new LocString(table,key);
                range.Add("HP",hp);
                range.Add("MaxHP",maxHp);
                return StringHelper.StripBbCode(range.GetFormattedText());
            }
        }
        catch(LocException) { }
        return $"{hp}/{maxHp}";
    }

    public static string ArchivedRoomName(RouteRoomReport room)
    {
        try
        {
            if (room.TitleTable.Length > 0 && LocString.Exists(room.TitleTable,room.TitleKey))
                return new LocString(room.TitleTable,room.TitleKey).GetFormattedText();
        }
        catch (Exception) { }
        if (room.TitleText.Length > 0) return room.TitleText;
        if (room.ModelId.Length == 0) return "";
        var name = Name(room.ModelId);
        if (name.Length > 0 && name != room.ModelId && !room.ModelId.EndsWith("." + name,StringComparison.Ordinal))
            return name;
        int split = room.ModelId.IndexOfAny(['.',':']);
        return (split < 0 ? room.ModelId : room.ModelId[(split+1)..]).Replace('_',' ');
    }
}
