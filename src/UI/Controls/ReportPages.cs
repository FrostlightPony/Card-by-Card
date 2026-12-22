using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal static class ReportPages
{
    private const int PageSize=12;

    internal static void Position(HBoxContainer host,int index,int count,Action<int> pick)
    {
        bool editable=count>PageSize;
        if(editable)
        {
            var number=new LineEdit {Name="PageNumber",Text=(index+1).ToString(),MaxLength=count.ToString().Length,
                CustomMinimumSize=new(42+count.ToString().Length*10,0),Alignment=HorizontalAlignment.Center,
                SizeFlagsVertical=Control.SizeFlags.ShrinkCenter,AccessibilityName=ModText.Get("inspection.jump")};
            number.FocusEntered+=number.SelectAll;
            number.FocusExited+=()=>number.Text=(index+1).ToString();
            number.TextSubmitted+=value=>
            {
                if(int.TryParse(value,out int page) && page>=1 && page<=count)pick(page-1);
                else number.Text=(index+1).ToString();
            };
            ReportHints.Set(number,number.AccessibilityName);
            host.AddChild(number);
        }
        var position=HudRankings.HudText((editable?"":(index+1)+" ")+"/ "+count,18);
        position.VerticalAlignment=VerticalAlignment.Center;
        host.AddChild(position);
    }

    internal static void Draw<T>(VBoxContainer host,List<T> items,int selected,Action<VBoxContainer,IEnumerable<T>> draw)
    {
        if(items.Count<=PageSize){draw(host,items);return;}
        var navigation=new HBoxContainer {Name="ReportPages",Alignment=BoxContainer.AlignmentMode.Center};
        var body=new VBoxContainer();
        host.AddChild(navigation);
        host.AddChild(body);
        int count=(items.Count-1)/PageSize+1;
        Pick(Math.Max(0,selected)/PageSize);
        void Pick(int index)
        {
            HudRankings.ClearHudRows(navigation);
            HudRankings.ClearHudRows(body);
            var previous=ActionButton("‹",()=>Pick(index-1));
            previous.Disabled=index==0;
            previous.AccessibilityName=ModText.Get("inspection.previous");
            navigation.AddChild(previous);
            Position(navigation,index,count,Pick);
            var next=ActionButton("›",()=>Pick(index+1));
            next.Disabled=index==count-1;
            next.AccessibilityName=ModText.Get("inspection.next");
            navigation.AddChild(next);
            draw(body,items.Skip(index*PageSize).Take(PageSize));
        }
    }
}
