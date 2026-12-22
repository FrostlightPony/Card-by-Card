using System.Collections.Generic;
using Godot;

namespace CombatStatistics.UI;

internal sealed partial class HudWorkspace
{
    private readonly Dictionary<HudWindow,Button> collapseButtons=[];
    private readonly Dictionary<HudWindow,bool> collapsedBodies=[];
    internal bool HudCollapsed(HudWindow id)=>Group(id).Collapsed;

    private void ToggleHudCollapse(HudWindow id)
    {
        Group(id).Collapsed=!Group(id).Collapsed;
        SaveLayout();
    }

    internal void ApplyHudCollapse()
    {
        foreach(var (id,pane) in panes)
        {
            bool collapsed=HudCollapsed(id);
            bool changed=!collapsedBodies.TryGetValue(id,out var old) || old!=collapsed;
            if(changed || collapsed)
                foreach(var body in pane.Body)body.Visible=!collapsed;
            collapsedBodies[id]=collapsed;
            var button=collapseButtons[id];
            button.Text=collapsed?"▸":"−";
            button.Disabled=false;
            string hint=ModText.Get(collapsed?"hud.expand":"hud.collapse");
            if(button.AccessibilityName!=hint){button.AccessibilityName=hint;ReportHints.Set(button,hint);}
            if(id==HudWindow.Status)
            {
                overlay.Roster.statusHeading.SizeFlagsHorizontal=collapsed?Control.SizeFlags.ExpandFill:Control.SizeFlags.ShrinkBegin;
                if(changed && collapsed){overlay.Roster.statusHeading.CustomMinimumSize=Vector2.Zero;overlay.Roster.statusPanel.CustomMinimumSize=Vector2.Zero;}
            }
            if(changed)InvalidateHud();
        }
        if(HudCollapsed(overlay.Roster.HandsAttached?HudWindow.Status:HudWindow.Hands))overlay.Roster.handChoicesFrame.Hide();
    }

    private void SizeCollapsedHud(HudWindow id,Vector2 viewport)
    {
        var pane=panes[id];
        foreach(var body in pane.Body)body.Hide();
        var group=Group(id);
        var minimum=id==HudWindow.Status?overlay.Roster.statusScroll.GetParent().GetParent<Control>().GetCombinedMinimumSize():
            pane.Root.GetCombinedMinimumSize();
        float width=HudDimension(group.Width,minimum.X,minimum.X,(viewport.X-8)/group.Zoom);
        if(id==HudWindow.Status)overlay.Roster.statusPanel.CustomMinimumSize=new Vector2(width,0);
        pane.Root.Size=new Vector2(width,minimum.Y);
    }
}
