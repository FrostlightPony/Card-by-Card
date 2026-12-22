using Godot;

namespace CombatStatistics.UI;

internal sealed partial class HudWorkspace
{
    private Control? hoveredHud;

    internal bool HoldHudOrder(Control root)=>overlay.Rankings.miniPointerInWindow && root.IsVisibleInTree() &&
        root.GetGlobalRect().HasPoint(root.GetGlobalMousePosition());

    internal void RefreshHudHoverOrder()
    {
        Control? current=null;
        foreach(var pane in panes.Values)
            if(HoldHudOrder(pane.Root)){current=pane.Root;break;}
        if(current==hoveredHud)return;
        if(hoveredHud!=null)InvalidateHud();
        hoveredHud=current;
    }
}
