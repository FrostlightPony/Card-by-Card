using System;
using Godot;

namespace CombatStatistics.UI;

internal static class ReportMeter
{
    internal static ProgressBar Create(string name,int height)=>new()
    {
        Name=name,ShowPercentage=false,MaxValue=1,Step=0,CustomMinimumSize=new Vector2(0,height),
        MouseFilter=Control.MouseFilterEnum.Ignore
    };

    internal static void SetAmount(ProgressBar meter,decimal amount,decimal maximum)=>
        meter.Value=maximum>0?(double)(Math.Clamp(amount,0,maximum)/maximum):0;

    internal static void Add(Container host,string name,decimal amount,decimal maximum,Color color)
    {
        var meter=Create(name,6);
        meter.AddThemeStyleboxOverride("background",new StyleBoxFlat {BgColor=ReportPalette.Track});
        meter.AddThemeStyleboxOverride("fill",new StyleBoxFlat {BgColor=color});
        host.AddChild(meter);
        SetAmount(meter,amount,maximum);
    }
}
