using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal static class ReportPages
{
    internal const int PageSize=12;

    internal static void Position(HBoxContainer host,int index,int count,Action<int> pick,bool sequence=false)
    {
        bool editable=sequence || count>PageSize;
        if(editable)
        {
            string current=index<0?"":(index+1).ToString();
            var number=new LineEdit {Name="PageNumber",Text=current,PlaceholderText="—",MaxLength=count.ToString().Length,
                CustomMinimumSize=new(42+count.ToString().Length*10,0),Alignment=HorizontalAlignment.Center,
                SizeFlagsVertical=Control.SizeFlags.ShrinkCenter,AccessibilityName=ModText.Get(sequence?"details.jump":"inspection.jump")};
            if(sequence)
            {
                number.CustomMinimumSize=new(Math.Max(58,18+count.ToString().Length*12),34);
                if(index<0)
                {
                    number.CustomMinimumSize+=new Vector2(60,0);
                    number.PlaceholderText=ModText.Get("details.total",count);
                    number.AddThemeColorOverride("font_placeholder_color",ReportPalette.Muted);
                }
                number.AddThemeStyleboxOverride("normal",index<0?new StyleBoxEmpty():Plate(ReportPalette.Selected,ReportPalette.GoldLine,5));
                number.AddThemeStyleboxOverride("focus",Plate(ReportPalette.Paper,ReportPalette.GoldLine,5));
                number.AddThemeColorOverride("font_color",ReportPalette.Accent);
            }
            number.FocusEntered+=number.SelectAll;
            number.FocusExited+=()=>number.Text=current;
            number.TextSubmitted+=value=>
            {
                if(int.TryParse(value,out int page) && page>=1 && page<=count)pick(page-1);
                else number.Text=current;
            };
            ReportHints.Set(number,number.AccessibilityName);
            host.AddChild(number);
            if(sequence && index<0)return;
        }
        var position=HudRankings.HudText((editable?"":(index+1)+" ")+"/ "+count,18);
        if(sequence)
        {
            position.CustomMinimumSize=new(57,0);
            position.AddThemeColorOverride("font_color",ReportPalette.Muted);
        }
        position.VerticalAlignment=VerticalAlignment.Center;
        host.AddChild(position);
    }

    internal static HBoxContainer Sequence(string name,int index,int count,Action<int> pick,string? all=null,string? caption=null)
    {
        var line=new HBoxContainer {Name=name,Alignment=all==null?BoxContainer.AlignmentMode.Center:BoxContainer.AlignmentMode.Begin};
        line.AddThemeConstantOverride("separation",3);
        if(caption!=null)line.AddChild(HudRankings.HudText(caption,18));
        if(all!=null)
        {
            var selector=RoomPage.RoomMenuButton(line,"SelectAll",all,index<0,()=>pick(-1));
            selector.CustomMinimumSize=new(110,36);
            selector.AddThemeFontSizeOverride("font_size",18);
            selector.Flat=index>=0;
        }
        Move(line,"‹","inspection.previous",index<0?count-1:index-1,index,count,pick);
        Position(line,index,count,pick,sequence:true);
        Move(line,"›","inspection.next",index+1,index,count,pick);
        return line;
    }

    internal static void StyleArrow(Button button,int size=25)
    {
        button.Flat=true;
        button.ClipText=false;
        button.CustomMinimumSize=new(34,36);
        button.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        button.AddThemeFontSizeOverride("font_size",size);
    }

    private static void Move(HBoxContainer row,string caption,string label,int target,int index,int count,Action<int> pick)
    {
        var button=ActionButton(caption,()=>pick(target),clipText:false);
        button.Disabled=target==index || target<0 || target>=count;
        StyleArrow(button);
        button.AccessibilityName=ModText.Get(label);
        ReportHints.Set(button,button.AccessibilityName);
        row.AddChild(button);
    }

    internal static void Rows<T>(VBoxContainer host,List<T> items,Action<VBoxContainer,T> draw) =>
        Draw(host,items,0,(body,page)=>
        {
            foreach(var item in page)draw(body,item);
        });

    internal static void Draw<T>(VBoxContainer host,List<T> items,int selected,Action<VBoxContainer,IEnumerable<T>> draw,
        Action<int>? remember=null)
    {
        if(items.Count<=PageSize){draw(host,items);return;}
        var navigation=new HBoxContainer {Name="ReportPages",Alignment=BoxContainer.AlignmentMode.Center};
        var body=new VBoxContainer();
        host.AddChild(navigation);
        host.AddChild(body);
        int count=(items.Count-1)/PageSize+1;
        Pick(Math.Clamp(selected,0,items.Count-1)/PageSize);
        void Pick(int index)
        {
            remember?.Invoke(index*PageSize);
            HudRankings.ClearHudRows(navigation);
            HudRankings.ClearHudRows(body);
            void Arrow(string caption,string label,int page)=>Move(navigation,caption,label,page,index,count,Pick);
            if(count>PageSize)Arrow("«","inspection.first",0);
            Arrow("‹","inspection.previous",index-1);
            Position(navigation,index,count,Pick);
            Arrow("›","inspection.next",index+1);
            if(count>PageSize)Arrow("»","inspection.last",count-1);
            draw(body,items.Skip(index*PageSize).Take(PageSize));
        }
    }
}
