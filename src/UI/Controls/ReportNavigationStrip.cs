using Godot;

namespace CombatStatistics.UI;

internal sealed class ReportNavigationStrip
{
    internal PanelContainer Root { get; } = new();
    internal ScrollContainer Scroll { get; } = new()
    {
        SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
        VerticalScrollMode=ScrollContainer.ScrollMode.Disabled,
        HorizontalScrollMode=ScrollContainer.ScrollMode.Auto,
        FollowFocus=true
    };
    private readonly HBoxContainer nodes = new();
    private readonly bool connectNodes=true;

    internal ReportNavigationStrip(string name,int gap=6,bool showScrollbar=false)
    {
        Root.Name=name;
        Root.AddThemeStyleboxOverride("panel",new StyleBoxEmpty());
        Root.AddChild(Scroll);
        Scroll.HorizontalScrollMode=showScrollbar?ScrollContainer.ScrollMode.Auto:ScrollContainer.ScrollMode.ShowNever;
        AllowWheel();
        Scroll.AddChild(nodes);
        nodes.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        nodes.AddThemeConstantOverride("separation",gap);
        connectNodes=false;
        Root.Ready+=()=>SetScrollbarThickness();
    }

    private void AllowWheel()
    {
        Scroll.GuiInput+=input=>
        {
            if(input is not InputEventMouseButton {Pressed:true} wheel)return;
            int direction=wheel.ButtonIndex switch
            {
                MouseButton.WheelDown or MouseButton.WheelRight=>1,
                MouseButton.WheelUp or MouseButton.WheelLeft=>-1,
                _=>0
            };
            if(direction==0 || Scroll.GetHScrollBar().MaxValue<=Scroll.GetHScrollBar().Page)return;
            Scroll.ScrollHorizontal+=direction*60;
            Scroll.AcceptEvent();
        };
    }

    internal ReportNavigationStrip(string name,Label title,Label subtitle,Button? previous,Button? next,bool stacked=false)
        :this(name,Heading(title,subtitle,stacked),previous,next,stacked) { }

    private static Control Heading(Label title,Label subtitle,bool stacked)
    {
        BoxContainer heading=stacked?new HBoxContainer():new VBoxContainer();
        heading.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        if(stacked)heading.SizeFlagsHorizontal=title.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        heading.AddThemeConstantOverride("separation",stacked?8:0);
        title.AddThemeFontSizeOverride("font_size",stacked?20:24);
        subtitle.AddThemeFontSizeOverride("font_size",18);
        heading.AddChild(title);
        heading.AddChild(subtitle);
        return heading;
    }

    internal ReportNavigationStrip(string name,Control heading,Button? previous=null,Button? next=null,bool stacked=false)
    {
        Root.Name=name;
        var line=new HBoxContainer();
        line.AddThemeConstantOverride("separation",13);
        if(stacked)
        {
            var column=new VBoxContainer();
            Root.AddChild(column);
            column.AddChild(line);
            column.AddChild(Scroll);
        }
        else
        {
            Root.AddChild(line);
            line.AddChild(heading);
        }
        if(previous!=null)AddArrow(previous);
        line.AddChild(stacked?heading:Scroll);
        Scroll.AddChild(nodes);
        // Let connectors distribute the viewport remainder. The minimum width still drives overflow.
        nodes.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        nodes.AddThemeConstantOverride("separation",0);
        if(next!=null)AddArrow(next);
        if(previous==null && next==null)
        {
            AllowWheel();
            Root.Ready+=()=>SetScrollbarThickness();
            var bar=Scroll.GetHScrollBar();
            var fade=new Control {MouseFilter=Control.MouseFilterEnum.Ignore};
            Root.AddChild(fade);
            bar.ValueChanged+=_=>fade.QueueRedraw();
            bar.Changed+=fade.QueueRedraw;
            fade.Draw+=()=>
            {
                if(bar.MaxValue<=bar.Page)return;
                for(int i=0;i<14;i++)
                {
                    var tint=new Color(ReportPalette.Route,1-i/14f);
                    if(bar.Value>0)fade.DrawRect(new Rect2(Scroll.Position.X+i,0,1,Scroll.Size.Y-bar.Size.Y),tint);
                    if(bar.Value+bar.Page<bar.MaxValue)fade.DrawRect(new Rect2(Scroll.Position.X+Scroll.Size.X-1-i,0,1,Scroll.Size.Y-bar.Size.Y),tint);
                }
            };
        }

        void AddArrow(Button button)
        {
            ReportPages.StyleArrow(button,31);
            line.AddChild(button);
        }
    }


    internal void SetBackground(StyleBoxFlat background)
    {
        background.ContentMarginLeft=background.ContentMarginRight=18;
        background.ContentMarginTop=background.ContentMarginBottom=6;
        Root.AddThemeStyleboxOverride("panel",background);
    }

    internal void SetScrollbarThickness(int height=2)
    {
        var bar=Scroll.GetHScrollBar();
        foreach(string name in new[]{"scroll","scroll_focus","grabber","grabber_highlight","grabber_pressed"})
        {
            bar.RemoveThemeStyleboxOverride(name);
            if(bar.GetThemeStylebox(name) is not StyleBoxFlat inherited)continue;
            var style=(StyleBoxFlat)inherited.Duplicate();
            style.ContentMarginTop=style.ContentMarginBottom=(height+2)*.5f;
            style.ExpandMarginTop=style.ExpandMarginBottom=-1;
            if(name is "scroll" or "grabber")style.BgColor=new Color(style.BgColor,style.BgColor.A*.65f);
            style.SetCornerRadiusAll(height/2);
            bar.AddThemeStyleboxOverride(name,style);
        }
    }

    internal void AddNode(Control item)
    {
        if(connectNodes && nodes.GetChildCount()>0)
        {
            var link=new HSeparator {CustomMinimumSize=new Vector2(12,1),
                MouseFilter=Control.MouseFilterEnum.Ignore,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
            link.AddThemeStyleboxOverride("separator",new StyleBoxLine {Color=ReportPalette.Rule,Thickness=2});
            nodes.AddChild(link);
        }
        nodes.AddChild(item);
    }

    internal void UpdateConnections(bool range)
    {
        for(int i=1;i+1<nodes.GetChildCount();i+=2)
        {
            var link=nodes.GetChild<HSeparator>(i);
            bool active=range && nodes.GetChild<Button>(i-1).ButtonPressed && nodes.GetChild<Button>(i+1).ButtonPressed;
            var line=(StyleBoxLine)link.GetThemeStylebox("separator");
            line.Color=active?ReportPalette.GoldLine:ReportPalette.WithOpacity(ReportPalette.Muted,.52f);
            line.Thickness=active?4:2;
        }
    }

    internal void ClearNodes()
    {
        foreach(var child in nodes.GetChildren())
        {
            nodes.RemoveChild(child);
            child.QueueFree();
        }
    }

    internal void AddEndNode(Control item)
    {
        nodes.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        nodes.AddChild(new Control {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
            MouseFilter=Control.MouseFilterEnum.Ignore});
        nodes.AddChild(item);
    }
}
