using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace CombatStatistics.UI;

internal sealed partial class HudWorkspace
{
    private readonly ColorRect snapGuideX=new() {Name="HudSnapVertical",Visible=false,ZIndex=19,
        MouseFilter=Control.MouseFilterEnum.Ignore};
    private readonly ColorRect snapGuideY=new() {Name="HudSnapHorizontal",Visible=false,ZIndex=19,
        MouseFilter=Control.MouseFilterEnum.Ignore};
    private readonly record struct SnapLine(float Position,float Line,float From,float To,HudWindow? Target=null,int Side=0);
    private SnapLine? heldSnapX,heldSnapY;
    private (HudWindow Source,HudWindow Target,HudWindow? Before)? pendingMerge;
    private ulong mergeSince;

    private static int ScreenEdge(float position,float available)=>
        Math.Abs(position)<1?-1:Math.Abs(position-available)<1?1:0;

    private void ClearSnapFeedback()
    {
        snapGuideX.Hide();snapGuideY.Hide();
        heldSnapX=heldSnapY=null;
    }

    private void ClearDragFeedback()
    {
        ClearSnapFeedback();
        pendingMerge=null;
    }

    private TabDrop? WholeWindowDrop(Vector2 pointer,HudWindow source)
    {
        var target=DropTarget(pointer,source,false);
        if(target is not {} drop){pendingMerge=null;return null;}
        var key=(source,drop.Pane,drop.Before);
        if(pendingMerge!=key)
        {
            pendingMerge=key;
            mergeSince=Time.GetTicksMsec();
        }
        return Time.GetTicksMsec()-mergeSince>=350?drop:null;
    }

    private static SnapLine? PickSnap(List<SnapLine> candidates,float position,SnapLine? held)
    {
        // Keep the same edge until the pointer moves beyond the release distance.
        if(held is {} previous)
            foreach(var candidate in candidates)
                if(candidate.Target==previous.Target && candidate.Side==previous.Side &&
                    candidate.Position==previous.Position && candidate.Line==previous.Line &&
                    Math.Abs(candidate.Position-position)<=16)return candidate;
        SnapLine? nearest=null;
        float distance=10;
        foreach(var candidate in candidates)
        {
            float delta=Math.Abs(candidate.Position-position);
            if(delta>distance)continue;
            distance=delta;
            nearest=candidate;
        }
        return nearest;
    }

    private static void ShowSnapGuide(ColorRect guide,SnapLine? line,bool vertical)
    {
        guide.Visible=line.HasValue;
        if(line is not {} value)return;
        guide.Position=vertical?new Vector2(value.Line,value.From):new Vector2(value.From,value.Line);
        guide.Size=vertical?new Vector2(1,Math.Max(1,value.To-value.From)):
            new Vector2(Math.Max(1,value.To-value.From),1);
    }

    private Vector2 SnapHud(HudWindow id,Vector2 proposed)
    {
        if(!overlay.preferences.Hud.Snap || Input.IsKeyPressed(Key.Alt))
        {
            ClearSnapFeedback();
            return proposed;
        }
        var pane=panes[id].Root;
        var box=new Rect2(proposed,pane.Size*pane.Scale);
        var viewport=overlay.tree.Root.GetVisibleRect().Size;
        var xs=new List<SnapLine>();
        var ys=new List<SnapLine>();
        void Near(Rect2 target,HudWindow? targetId=null)
        {
            const int gap=5;
            if(box.Position.Y<target.End.Y+16 && box.End.Y>target.Position.Y-16)
            {
                float from=Math.Min(box.Position.Y,target.Position.Y),to=Math.Max(box.End.Y,target.End.Y);
                xs.Add(new(target.End.X+gap,target.End.X,from,to,targetId,1));
                xs.Add(new(target.Position.X-box.Size.X-gap,target.Position.X,from,to,targetId,-1));
                xs.Add(new(target.Position.X,target.Position.X,from,to));
                xs.Add(new(target.End.X-box.Size.X,target.End.X,from,to));
            }
            if(box.Position.X<target.End.X+16 && box.End.X>target.Position.X-16)
            {
                float from=Math.Min(box.Position.X,target.Position.X),to=Math.Max(box.End.X,target.End.X);
                ys.Add(new(target.End.Y+gap,target.End.Y,from,to,targetId,2));
                ys.Add(new(target.Position.Y-box.Size.Y-gap,target.Position.Y,from,to,targetId,-2));
                ys.Add(new(target.Position.Y,target.Position.Y,from,to));
                ys.Add(new(target.End.Y-box.Size.Y,target.End.Y,from,to));
            }
        }
        xs.Add(new(0,0,box.Position.Y,box.End.Y));
        xs.Add(new(viewport.X-box.Size.X,viewport.X-1,box.Position.Y,box.End.Y));
        ys.Add(new(0,0,box.Position.X,box.End.X));
        ys.Add(new(viewport.Y-box.Size.Y,viewport.Y-1,box.Position.X,box.End.X));
        foreach(var (other,view) in panes)
            if(!ConnectedGroups(Group(id)).Contains(Group(other)) && view.Root.IsVisibleInTree())Near(view.Root.GetGlobalRect(),other);
        if(overlay.launcher.Visible)Near(overlay.launcher.GetGlobalRect());
        if(NRun.Instance?.GlobalUi?.TopBar is {} top && top.IsVisibleInTree())
            Near(top.GetGlobalTransformWithCanvas()*new Rect2(Vector2.Zero,top.Size));
        heldSnapX=PickSnap(xs,proposed.X,heldSnapX);
        heldSnapY=PickSnap(ys,proposed.Y,heldSnapY);
        ShowSnapGuide(snapGuideX,heldSnapX,true);
        ShowSnapGuide(snapGuideY,heldSnapY,false);
        return new Vector2(heldSnapX?.Position??proposed.X,heldSnapY?.Position??proposed.Y);
    }
}
