using System;
using System.Collections.Generic;
using Godot;

namespace CombatStatistics.UI;

internal static class NumberedDetails
{
    internal static Label Summary(string text,string? hint=null)
    {
        var label=new Label {Text=text,HorizontalAlignment=HorizontalAlignment.Right,
            VerticalAlignment=VerticalAlignment.Center};
        label.AddThemeColorOverride("font_color",ReportPalette.Accent);
        if(hint!=null)ReportHints.Set(label,hint);
        return label;
    }

    internal static void Draw<T>(VBoxContainer host,IReadOnlyList<T> items,int selected,
        Action<VBoxContainer,T> draw,Func<T,string>? hint=null,Action<T>? select=null)
    {
        if(items.Count==0)return;
        int current=Math.Clamp(selected,0,items.Count-1);
        if(items.Count==1)
        {
            draw(host,items[0]);
            return;
        }
        var buttons=new List<Button>();
        var line=new HFlowContainer {Name="NumberedChoices"};
        host.AddChild(line);
        var body=new VBoxContainer();
        host.AddChild(body);
        for(int i=0;i<items.Count;i++)
        {
            int index=i;
            var button=CombatReportOverlay.ActionButton("#"+(i+1),()=>Pick(index));
            button.ClipText=false;
            button.ToggleMode=true;
            button.SetPressedNoSignal(i==current);
            if(hint!=null)ReportHints.Set(button,hint(items[i]));
            buttons.Add(button);
            line.AddChild(button);
        }
        draw(body,items[current]);

        void Pick(int index)
        {
            if(select!=null)
            {
                select(items[index]);
                return;
            }
            for(int i=0;i<buttons.Count;i++)buttons[i].SetPressedNoSignal(i==index);
            foreach(var child in body.GetChildren())
            {
                body.RemoveChild(child);
                child.QueueFree();
            }
            draw(body,items[index]);
        }
    }
}
