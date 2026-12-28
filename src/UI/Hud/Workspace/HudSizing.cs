using System;
using Godot;

namespace CombatStatistics.UI;

internal sealed partial class HudWorkspace
{
    internal static ScrollContainer HudContentScroll(string name)=>new()
    {
        Name=name,HorizontalScrollMode=ScrollContainer.ScrollMode.Auto,
        VerticalScrollMode=ScrollContainer.ScrollMode.Auto,MouseFilter=Control.MouseFilterEnum.Pass
    };

    // Dimensions describe the unscaled frame. Content keeps its normal font/art sizes.
    // Retain enough room for the title controls; constrain fixed frames to the viewport.
    private static float HudDimension(float? requested,float automatic,float minimum,float available)=>
        requested is {} value?Math.Clamp(value,minimum,Math.Max(minimum,available)):Math.Max(minimum,automatic);

    internal void SizeHudWindow(HudWindow id,Control root,ScrollContainer scroll,Control contents,Vector2 viewport,
        float autoWidth=0,float autoBodyHeight=float.PositiveInfinity)
    {
        var group=Group(id);
        if(group.Collapsed){SizeCollapsedHud(id,viewport);return;}
        // The resting header can hide the scroll before data arrives without changing Group.Collapsed.
        scroll.Show();
        if(contents.SizeFlagsHorizontal!=Control.SizeFlags.ExpandFill)contents.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        var frame=root.GetThemeStylebox("panel").GetMinimumSize();
        var column=scroll.GetParent<Container>();
        float titleWidth=0;
        int children=column.GetChildCount();
        for(int i=0;i<children;i++)
            if(column.GetChild(i) is Control control && control!=scroll && control.Visible)
                titleWidth=Math.Max(titleWidth,control.GetCombinedMinimumSize().X);
        // Subtract the existing content viewport rather than clearing/restoring its
        // minimum on every HUD tick, which would unnecessarily invalidate layout.
        var chrome=new Vector2(frame.X+Math.Max(titleWidth,scroll.GetMinimumSize().X),
            frame.Y+column.GetCombinedMinimumSize().Y-scroll.GetCombinedMinimumSize().Y);
        var contentSize=contents.Visible?contents.GetCombinedMinimumSize():Vector2.Zero;
        float barWidth=scroll.GetVScrollBar().GetCombinedMinimumSize().X;
        float barHeight=scroll.GetHScrollBar().GetCombinedMinimumSize().Y;
        var available=(viewport-new Vector2(8,8))/group.Zoom;
        bool fixedSize=group.Width!=null || group.Height!=null;
        float minimumBody=fixedSize?24:0;
        float naturalHeight=chrome.Y+Math.Min(contentSize.Y,autoBodyHeight);
        if(fixedSize)naturalHeight=Math.Min(naturalHeight,available.Y);
        float height=HudDimension(group.Height,naturalHeight,chrome.Y+minimumBody,available.Y);
        bool vertical=contentSize.Y>height-chrome.Y;
        float naturalWidth=Math.Max(autoWidth,contentSize.X+frame.X+(vertical?barWidth:0));
        if(fixedSize)naturalWidth=Math.Min(naturalWidth,available.X);
        float width=HudDimension(group.Width,naturalWidth,chrome.X,available.X);
        bool horizontal=contentSize.X>width-frame.X-(vertical?barWidth:0);
        // An automatic height must also accommodate a horizontal scrollbar.
        if(group.Height==null && horizontal)height=fixedSize?Math.Min(height+barHeight,available.Y):height+barHeight;
        var bodySize=new Vector2(Math.Max(0,width-frame.X),Math.Max(minimumBody,height-chrome.Y));
        if(!scroll.CustomMinimumSize.IsEqualApprox(bodySize))scroll.CustomMinimumSize=bodySize;
        var size=new Vector2(width,height);
        if(!root.Size.IsEqualApprox(size))root.Size=size;
    }

    internal void SizeStatusWindow(Vector2 viewport,float zoom)
    {
        if(HudCollapsed(HudWindow.Status)){SizeCollapsedHud(HudWindow.Status,viewport);return;}
        overlay.Roster.statusScroll.Show();
        var group=Group(HudWindow.Status);
        var layout=overlay.Roster.statusScroll.GetParent<Container>();
        float natural=HudRoster.StatusWidth;
        foreach(var child in layout.GetChildren())
            if(child is Control control && control!=overlay.Roster.statusScroll && control.Visible)
                natural=Math.Max(natural,control==overlay.Roster.statusTopRow?overlay.Roster.statusHeading.GetMinimumSize().X:control.GetMinimumSize().X);
        bool attachedHands=false;
        foreach(var row in overlay.Roster.statusPlayers)
        {
            natural=Math.Max(natural,row.MinimumMemberWidth);
            attachedHands|=row.HasAttachedHand;
        }
        float minimum=natural+2*HudRoster.RosterInset;
        float chrome=layout.GetCombinedMinimumSize().Y-overlay.Roster.statusScroll.GetCombinedMinimumSize().Y+2+HudRoster.RosterInset;
        var contents=overlay.Roster.statusRows.GetCombinedMinimumSize();
        float bodyHeight=group.Height is {} height
            ?Math.Max(24,HudDimension(height,height,chrome+24,(viewport.Y-8)/zoom)-chrome)
            :Math.Min(contents.Y,Math.Max(48,viewport.Y*.64f/zoom));
        bool scroll=contents.Y>bodyHeight;
        float scrollbar=scroll?overlay.Roster.statusScroll.GetVScrollBar().GetCombinedMinimumSize().X:0;
        bool handHeader=overlay.Roster.HandsAttached && overlay.Roster.handChoicesFrame.Visible;
        float extension=attachedHands || handHeader?HudRoster.HandWidth+HudRoster.RosterInset+7+scrollbar:0;
        float panelWidth=HudDimension(group.Width,minimum,minimum,(viewport.X-8)/zoom-extension);
        float columnWidth=panelWidth-2*HudRoster.RosterInset;
        if(group.Width!=null && !attachedHands)columnWidth=Math.Max(natural,columnWidth-scrollbar);
        var headingSize=new Vector2(columnWidth,0);
        if(!overlay.Roster.statusHeading.CustomMinimumSize.IsEqualApprox(headingSize))overlay.Roster.statusHeading.CustomMinimumSize=headingSize;
        foreach(var row in overlay.Roster.statusPlayers)row.SetMemberWidth(columnWidth);
        contents=overlay.Roster.statusRows.GetCombinedMinimumSize();
        overlay.Roster.statusScroll.MouseFilter=scroll?Control.MouseFilterEnum.Pass:Control.MouseFilterEnum.Ignore;
        var bodySize=new Vector2(Math.Max(contents.X+scrollbar,handHeader?columnWidth+HudRoster.RosterInset+7+HudRoster.HandWidth:0),bodyHeight);
        if(!overlay.Roster.statusScroll.CustomMinimumSize.IsEqualApprox(bodySize))overlay.Roster.statusScroll.CustomMinimumSize=bodySize;
        var panelSize=new Vector2(columnWidth+2*HudRoster.RosterInset+(!attachedHands?scrollbar:0),0);
        if(!overlay.Roster.statusPanel.CustomMinimumSize.IsEqualApprox(panelSize))overlay.Roster.statusPanel.CustomMinimumSize=panelSize;
        if(!overlay.Roster.statusWindow.Size.IsEqualApprox(overlay.Roster.statusWindow.GetCombinedMinimumSize()))overlay.Roster.statusWindow.ResetSize();
    }
}
