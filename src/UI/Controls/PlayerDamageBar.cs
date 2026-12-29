using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

// A player's color follows their original seat, independently of rank and perspective.
internal sealed class PlayerDamageBar(CombatReportOverlay overlay,List<PlayerReport> players,IReadOnlyDictionary<string,int> seats)
{
    private readonly PlayerReport[] ordered=players.OrderBy(p=>seats.GetValueOrDefault(p.Id,-1)).ToArray();
    internal string Name(PlayerReport p)=>MemberName(players,p,seats.GetValueOrDefault(p.Id,-1));
    private Color ColorOf(string id)=>ReportPalette.Player(seats.GetValueOrDefault(id,-1));

    internal static ColorRect Marker(Color color)=>new()
    {
        Name="PlayerColor",Color=color,CustomMinimumSize=new(4,17),
        SizeFlagsVertical=Control.SizeFlags.ShrinkCenter,MouseFilter=Control.MouseFilterEnum.Ignore
    };

    internal List<SegmentedBar.Segment> Segments(string id,bool outgoing,decimal total,
        IReadOnlyDictionary<string,decimal> shares,PlayerScore score,Func<decimal,string>? format=null)
    {
        var parts=new List<SegmentedBar.Segment>();
        if(total<=0)return parts;
        format??=N;
        var owner=ordered.FirstOrDefault(p=>p.Id==id);
        decimal known=shares.Values.Sum();
        decimal assisted=outgoing?score.Assist:score.Received;
        void Part(Color color,decimal amount,string label,Texture2D? icon)
        {
            if(amount<=0)return;
            string value=format(amount);
            string hint=amount==total?label:label+"  ("+N(100*amount/total)+"%)";
            parts.Add(new(color,amount,Icon:icon,Hint:icon!=null?hint:hint+"  "+value,BadgeValue:value));
        }
        // A marginal can exceed the settled hit. Never stretch the bar or assign
        // an unidentified teammate's share to the owner.
        if(owner==null || assisted<0 || assisted>total || assisted==0 && known>0)
        {
            parts.Add(new(ReportPalette.Unowned,total));
            return parts;
        }
        if(assisted==0)
        {
            parts.Add(new(ColorOf(id),total));
            return parts;
        }
        bool matched=known<=total && Math.Abs(assisted-known)<.00001m &&
            shares.Keys.All(key=>key!=id && ordered.Any(p=>p.Id==key));
        if(matched)assisted=known;
        string name=Name(owner);
        Part(ColorOf(id),total-assisted,name+"  "+ModText.Get("overview.ownDamage"),overlay.CharacterPortrait(owner.CharacterId));
        if(!matched)
        {
            Part(ReportPalette.Unowned,assisted,MetricName(outgoing?"assist":"receivedAssist"),ReportIcons.Metric("damage"));
            return parts;
        }
        foreach(var other in ordered)
        {
            if(!shares.TryGetValue(other.Id,out decimal amount) || amount<=0)continue;
            string peer=Name(other);
            string direction=outgoing?name+" → "+peer:peer+" → "+name;
            Part(ColorOf(other.Id),amount,direction,overlay.CharacterPortrait(other.CharacterId));
        }
        return parts;
    }
}
