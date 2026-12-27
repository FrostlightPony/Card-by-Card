using Godot;

namespace CombatStatistics.UI;

internal static class ReportColumns
{
    // Put the gap inside the scroller so the last value stays clear of its thumb.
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

    internal static VBoxContainer AddHelp(Container parent,string name)
    {
        var panel=new PanelContainer {Name=name+"Panel",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
            SizeFlagsVertical=Control.SizeFlags.ShrinkBegin};
        var plate=CombatReportOverlay.Plate(ReportPalette.EdgeBackground,ReportPalette.Rule,6);
        plate.ContentMarginLeft=plate.ContentMarginRight=20;
        plate.ContentMarginTop=plate.ContentMarginBottom=16;
        panel.AddThemeStyleboxOverride("panel",plate);
        parent.AddChild(panel);
        var help=new VBoxContainer {Name=name+"Help",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        help.AddThemeConstantOverride("separation",7);
        panel.AddChild(help);
        return help;
    }

    internal static (VBoxContainer Left,VBoxContainer Chart,VBoxContainer Details) Statistics(CombatReportOverlay overlay,
        string name,string leftName,string chartName,string detailsName,int leftWeight,int chartWeight,bool hideEmptyChart=false)
    {
        bool wide=overlay.Overview.SplitOverview;
        bool separate=overlay.ReportWidth>=1080;
        overlay.scroll.VerticalScrollMode=wide?ScrollContainer.ScrollMode.Disabled:ScrollContainer.ScrollMode.Auto;
        var layout=Layout(overlay.content,name,wide,wide?0:12,wide);
        static StyleBoxFlat Pane(Color color,bool divider)
        {
            var plate=CombatReportOverlay.Plate(color,ReportPalette.Rule,0);
            plate.SetBorderWidthAll(0);
            plate.BorderWidthRight=divider?1:0;
            plate.ContentMarginLeft=12;
            plate.ContentMarginRight=0;
            plate.ContentMarginTop=plate.ContentMarginBottom=10;
            return plate;
        }
        var metrics=Column(layout,leftName,separate?leftWeight:32,wide,out overlay.leftScroll,
            background:Pane(ReportPalette.EdgeBackground.Lerp(ReportPalette.MidBackground,.5f),true));
        metrics.AddThemeConstantOverride("separation",4);
        var trend=Column(layout,chartName,separate?chartWeight:68,wide,out overlay.rightScroll,
            background:Pane(ReportPalette.MidBackground,separate),hideEmpty:separate && hideEmptyChart);
        if(!separate)return(metrics,trend,trend);
        trend.SizeFlagsVertical=Control.SizeFlags.ExpandFill;
        var details=Column(layout,detailsName,100-leftWeight-chartWeight,true,out overlay.chartScroll,
            background:Pane(ReportPalette.Paper,false));
        return(metrics,trend,details);
    }

    internal static void StatisticsHeading(Container host,CombatReportOverlay overlay)=>
        Heading(host,overlay.scope switch
        {
            CombatReportOverlay.Scope.Run=>ModText.Get("team.runStats"),
            CombatReportOverlay.Scope.Act=>ModText.Get("team.actStats"),
            CombatReportOverlay.Scope.Rooms=>overlay.Route.RangeCaption,
            _=>ModText.Get("team.battleStats")
        });

    internal static void Heading(Container host,string text,string suffix="")
    {
        var row=new HBoxContainer {CustomMinimumSize=new(0,42)};
        row.AddThemeConstantOverride("separation",9);
        host.AddChild(row);
        var diamond=HudRankings.HudText("◆",13);
        diamond.AddThemeColorOverride("font_color",ReportPalette.Accent);
        row.AddChild(diamond);
        row.AddChild(HudRankings.HudText(text,22));
        row.AddChild(new ColorRect {Color=ReportPalette.Rule,CustomMinimumSize=new(0,1),
            SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,SizeFlagsVertical=Control.SizeFlags.ShrinkCenter});
        if(suffix.Length>0)row.AddChild(HudRankings.HudText(suffix,17));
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
        out ScrollContainer? scroll,bool gapAfter=false,StyleBox? background=null,bool hideEmpty=false)
    {
        var body=new VBoxContainer {Name=columnName,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
            SizeFlagsStretchRatio=weight};
        scroll=null;
        if(!independentScroll)
        {
            layout.AddChild(body);
            return body;
        }
        Container frame=background==null?new MarginContainer():new PanelContainer();
        frame.Name=columnName;
        frame.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        frame.SizeFlagsStretchRatio=weight;
        if(background!=null)frame.AddThemeStyleboxOverride("panel",background);
        if(hideEmpty)
        {
            frame.Hide();
            body.ChildOrderChanged+=()=>frame.Visible=body.GetChildCount()>0;
        }
        if(gapAfter)frame.AddThemeConstantOverride("margin_right",-ScrollGap);
        layout.AddChild(frame);
        scroll=new ScrollContainer {Name="Scroll",HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled,FollowFocus=true};
        frame.AddChild(scroll);
        if(background is StyleBoxFlat pane)
        {
            scroll.VerticalScrollMode=ScrollContainer.ScrollMode.Reserve;
            var bar=scroll.GetVScrollBar();
            float halfWidth=bar.GetCombinedMinimumSize().X/2;
            // Centre internal dividers on the thumb. The outer thumb occupies its own gutter.
            pane.ExpandMarginRight=pane.BorderWidthRight>0?-halfWidth:-2*halfWidth;
            var track=new StyleBoxEmpty {ContentMarginLeft=halfWidth,ContentMarginRight=halfWidth};
            bar.AddThemeStyleboxOverride("scroll",track);
            bar.AddThemeStyleboxOverride("scroll_focus",track);
        }
        body.Name="Sections";
        body.AddThemeConstantOverride("separation",12);
        if(gapAfter || background!=null)
        {
            var inset=new MarginContainer {Name="ScrollInset",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
                SizeFlagsVertical=Control.SizeFlags.ExpandFill,MouseFilter=Control.MouseFilterEnum.Ignore};
            inset.AddThemeConstantOverride("margin_right",ScrollGap);
            scroll.AddChild(inset);
            inset.AddChild(body);
        }
        else scroll.AddChild(body);
        return body;
    }
}
