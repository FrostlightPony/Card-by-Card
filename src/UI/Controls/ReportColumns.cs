using Godot;

namespace CombatStatistics.UI;

internal static class ReportColumns
{
    // Use part of the inter-column gap for the scrollbar without narrowing
    // the content or moving the next column. Outer and inner margins cancel.
    private const int ScrollGap=8;

    internal static (VBoxContainer Left,VBoxContainer Right,ScrollContainer? LeftScroll,ScrollContainer? RightScroll)
        Add(VBoxContainer host,string name,string leftName,string rightName,bool wide,int gap,
            float rightWeight=1f,bool independentScroll=false)
    {
        if(!wide && independentScroll)return(host,host,null,null);
        var layout=Layout(host,name,wide,gap,independentScroll);
        var left=Column(layout,leftName,1f,independentScroll,out var leftScroll,gapAfter:wide);
        var right=Column(layout,rightName,rightWeight,independentScroll,out var rightScroll);
        return(left,right,leftScroll,rightScroll);
    }

    internal static (VBoxContainer Form,VBoxContainer Help) AddForm(VBoxContainer host,string name,string formName,string helpName)
    {
        // Wrap only when the two columns' measured minimum widths no longer fit.
        var layout=new HFlowContainer {Name=name};
        layout.AddThemeConstantOverride("h_separation",28);
        layout.AddThemeConstantOverride("v_separation",28);
        host.AddChild(layout);
        return (Column(layout,formName,1f,false,out _),Column(layout,helpName,.9f,false,out _));
    }

    internal static BoxContainer Layout(VBoxContainer host,string name,bool wide,int gap,bool independentScroll)
    {
        BoxContainer layout=wide?new HBoxContainer():new VBoxContainer();
        layout.Name=name;
        layout.AddThemeConstantOverride("separation",gap);
        if(independentScroll)layout.SizeFlagsVertical=Control.SizeFlags.ExpandFill;
        host.AddChild(layout);
        return layout;
    }

    internal static VBoxContainer Column(Container layout,string columnName,float weight,bool independentScroll,
        out ScrollContainer? scroll,bool gapAfter=false)
    {
        var body=new VBoxContainer {Name=columnName,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
            SizeFlagsStretchRatio=weight};
        scroll=null;
        if(!independentScroll)
        {
            layout.AddChild(body);
            return body;
        }
        var frame=new MarginContainer {Name=columnName,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
            SizeFlagsStretchRatio=weight};
        if(gapAfter)frame.AddThemeConstantOverride("margin_right",-ScrollGap);
        layout.AddChild(frame);
        scroll=new ScrollContainer {Name="Scroll",HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled,FollowFocus=true};
        frame.AddChild(scroll);
        body.Name="Sections";
        body.AddThemeConstantOverride("separation",12);
        if(gapAfter)
        {
            var inset=new MarginContainer {Name="ScrollInset",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
                MouseFilter=Control.MouseFilterEnum.Ignore};
            inset.AddThemeConstantOverride("margin_right",ScrollGap);
            scroll.AddChild(inset);
            inset.AddChild(body);
        }
        else scroll.AddChild(body);
        return body;
    }
}
