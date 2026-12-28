using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace CombatStatistics.UI;

internal sealed partial class HudWorkspace
{
    internal HudWindow? connectedDrag;
    private readonly Dictionary<HudGroup,Vector2> connectedStarts=[];

    private HudGroup? DockParent(HudGroup group)=>group.DockParent is {} id
        ?overlay.preferences.Hud.Groups.FirstOrDefault(g=>g!=group && g.Tabs.Contains(id)):null;

    private HashSet<HudGroup> ConnectedGroups(HudGroup group)
    {
        var connected=new HashSet<HudGroup> {group};
        bool added;
        do
        {
            added=false;
            foreach(var candidate in overlay.preferences.Hud.Groups)
                if(DockParent(candidate) is {} parent && (connected.Contains(candidate) || connected.Contains(parent)))
                    added|=connected.Add(candidate)|connected.Add(parent);
        } while(added);
        return connected;
    }

    private Control? GroupRoot(HudGroup group)=>VisibleMember(group) is {} id?panes[id].Root:null;

    private void DetachGroup(HudGroup group)
    {
        group.DockParent=null;
        foreach(var child in overlay.preferences.Hud.Groups.Where(g=>DockParent(g)==group))
        {
            if(GroupRoot(child) is {} root)RememberPosition(child,root.Position);
            child.DockParent=null;
        }
    }

    private void ConnectGroup(HudGroup child,HudGroup parent,int side)
    {
        if(GroupRoot(child) is not {} childRoot || GroupRoot(parent) is not {} parentRoot)return;
        child.DockParent=parent.Tabs[0];
        child.DockSide=side;
        var delta=childRoot.Position-parentRoot.Position;
        child.DockOffset=(Math.Abs(side)==1?delta.Y:delta.X)/parent.Zoom;
        child.ScreenEdgeX=child.ScreenEdgeY=0;
    }

    private void BeginConnectedDrag(HudWindow id)
    {
        connectedDrag=id;
        connectedStarts.Clear();
        foreach(var group in ConnectedGroups(Group(id)))
            if(GroupRoot(group) is {} root)connectedStarts[group]=root.Position;
    }

    private void MoveConnectedDrag(Vector2 position)
    {
        if(connectedDrag is not {} id || !connectedStarts.TryGetValue(Group(id),out var start))return;
        bool together=panes[id].Placement.AllowsDocking;
        var moving=connectedStarts.Where(pair=>together || pair.Key==Group(id)).ToArray();
        var delta=position-start;
        var viewport=overlay.tree.Root.GetVisibleRect().Size;
        var minimum=new Vector2(float.PositiveInfinity,float.PositiveInfinity);
        var maximum=new Vector2(float.NegativeInfinity,float.NegativeInfinity);
        foreach(var (group,origin) in moving)
            if(GroupRoot(group) is {} root)
            {
                minimum=minimum.Min(origin);
                maximum=maximum.Max(origin+root.Size*root.Scale);
            }
        // Keep the connected arrangement intact at the viewport boundary.
        delta=delta.Clamp(-minimum,(viewport-maximum).Max(-minimum));
        foreach(var (group,origin) in connectedStarts)
            if(GroupRoot(group) is {} root)root.Position=origin+(together || group==Group(id)?delta:Vector2.Zero);
    }

    private void CommitConnectedDrag()
    {
        if(connectedDrag is not {} id)return;
        var source=Group(id);
        if(panes[id].Placement.AllowsDocking)
        {
            // Reverse only the path to the old root so the grabbed window becomes the root.
            var path=new List<(HudGroup Child,HudGroup Parent,int Side)>();
            var seen=new HashSet<HudGroup>();
            for(var child=source;seen.Add(child) && DockParent(child) is {} parent;child=parent)
                path.Add((child,parent,child.DockSide));
            source.DockParent=null;
            foreach(var (child,parent,side) in path)ConnectGroup(parent,child,-side);
        }
        else DetachGroup(source);
        foreach(var group in connectedStarts.Keys)
        {
            if(GroupRoot(group) is {} root)RememberPosition(group,root.Position);
            if(panes[id].Placement.AllowsDocking || group==source)group.ScreenEdgeX=group.ScreenEdgeY=0;
        }
    }

    private void EndConnectedDrag(bool committed)
    {
        if(!committed)
            foreach(var (group,position) in connectedStarts)
                if(GroupRoot(group) is {} root)root.Position=position;
        connectedStarts.Clear();
        connectedDrag=null;
    }

    private void AttachSnappedGroup(HudGroup source)
    {
        if(GroupRoot(source) is not {} root)return;
        foreach(var snap in new[]{heldSnapX,heldSnapY})
        {
            if(snap is not {Target:{} target,Side:not 0} line)continue;
            var parent=Group(target);
            if(ConnectedGroups(source).Contains(parent))continue;
            float coordinate=Math.Abs(line.Side)==1?root.Position.X:root.Position.Y;
            if(Math.Abs(coordinate-line.Position)>1)continue;
            ConnectGroup(source,parent,line.Side);
            return;
        }
    }

    // Cache only the docking relationships. A window's size, zoom and visible tab
    // can change independently between layout updates.
    internal readonly List<(HudGroup Child,HudGroup Parent)> hudConnections=[];
    private readonly List<HashSet<HudGroup>> dockedGroups=[];

    private void RebuildHudConnections(int activeGroups)
    {
        hudConnections.Clear();
        dockedGroups.Clear();
        if(activeGroups<2 || !overlay.preferences.Hud.Groups.Exists(g=>g.DockParent!=null))return;
        var visited=new HashSet<HudGroup>();
        var visiting=new HashSet<HudGroup>();
        void Visit(HudGroup group)
        {
            if(visited.Contains(group))return;
            visiting.Add(group);
            if(DockParent(group) is {} parent && Math.Abs(group.DockSide) is 1 or 2)
            {
                if(visiting.Contains(parent))group.DockParent=null;
                else
                {
                    Visit(parent);
                    hudConnections.Add((group,parent));
                }
            }
            visiting.Remove(group);
            visited.Add(group);
        }
        foreach(var group in overlay.preferences.Hud.Groups)Visit(group);
        var handled=new HashSet<HudGroup>();
        foreach(var (child,_) in hudConnections)
        {
            if(handled.Contains(child))continue;
            var connected=ConnectedGroups(child);
            handled.UnionWith(connected);
            dockedGroups.Add(connected);
        }
    }

    private void KeepConnectedHudOnScreen()
    {
        var viewport=overlay.tree.Root.GetVisibleRect().Size;
        foreach(var connected in dockedGroups)
        {
            int visible=0;
            var minimum=new Vector2(float.PositiveInfinity,float.PositiveInfinity);
            var maximum=new Vector2(float.NegativeInfinity,float.NegativeInfinity);
            foreach(var group in connected)
            {
                if(GroupRoot(group) is not {} root)continue;
                visible++;
                minimum=minimum.Min(root.Position);
                maximum=maximum.Max(root.Position+root.Size*root.Scale);
            }
            if(visible<2)continue;
            var shift=Vector2.Zero.Clamp(-minimum,(viewport-maximum).Max(-minimum));
            if(shift==Vector2.Zero)continue;
            foreach(var group in connected)
                if(GroupRoot(group) is {} root)root.Position+=shift;
        }
    }

    internal void UpdateConnectedHud()
    {
        Vector2? dragged=connectedDrag is {} id?panes[id].Root.Position:null;
        foreach(var (group,parent) in hudConnections)
        {
            if(GroupRoot(group) is not {} root || GroupRoot(parent) is not {} anchor)continue;
            var parentSize=anchor.Size*anchor.Scale;
            var childSize=root.Size*root.Scale;
            float offset=group.DockOffset*parent.Zoom;
            var shift=group.DockSide switch
            {
                1=>new Vector2(parentSize.X+5,offset),
                -1=>new Vector2(-childSize.X-5,offset),
                2=>new Vector2(offset,parentSize.Y+5),
                _=>new Vector2(offset,-childSize.Y-5)
            };
            root.Position=anchor.Position+shift;
        }
        if(dockedGroups.Count>0)KeepConnectedHudOnScreen();
        if(connectedDrag is {} active && panes[active].Placement.Dragging && dragged is {} point)
            MoveConnectedDrag(point);
        else if(connectedDrag!=null)EndConnectedDrag(false);
    }
}
