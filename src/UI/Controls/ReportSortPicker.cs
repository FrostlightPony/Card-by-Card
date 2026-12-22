using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace CombatStatistics.UI;

internal static class ReportSortPicker
{
    // Only visible popups belong to the group. SceneTree removes detached nodes
    // automatically, including pickers created by charts and partial page redraws.
    private static readonly StringName OpenMenus=new("CombatStatisticsOpenMenus");
    internal static bool IsOpen(SceneTree tree)=>tree.GetFirstNodeInGroup(OpenMenus)!=null;

    private static void Track(PopupMenu popup)
    {
        popup.VisibilityChanged+=()=>
        {
            if(popup.Visible)popup.AddToGroup(OpenMenus);
            else if(popup.IsInGroup(OpenMenus))popup.RemoveFromGroup(OpenMenus);
        };
    }

    // Dynamic scope menus and static sort menus share the same HUD appearance and focus behavior.
    internal static OptionButton Create(string name,bool hud=false)
    {
        var picker=new OptionButton {Name=name,FitToLongestItem=false};
        Track(picker.GetPopup());
        if(hud)
        {
            picker.ThemeTypeVariation="HudPicker";
            picker.Flat=true;
            picker.FocusMode=Control.FocusModeEnum.All;
            picker.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            picker.AddThemeFontSizeOverride("font_size",17);
        }
        return picker;
    }

    internal static MenuButton CreateMenu(string name,string text="")
    {
        var button=new MenuButton {Name=name,Text=text,Flat=false,SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
        Track(button.GetPopup());
        button.AddThemeFontSizeOverride("font_size",18);
        return button;
    }

    // In an embedded Godot menu the old child receives the move onto the
    // next parent row. Once it closes, a stationary pointer sends no new event.
    internal static void TrackSiblingHover(OptionButton picker,PopupMenu child)
    {
        var parent=picker.GetPopup();
        InputEventMouseMotion? pending=null;
        // Godot 4.5 has a separate 300 ms submenu close timer. Only shorten
        // that timer when a leaf is already closing over its parent. If the
        // engine changes the timer layout, keep the native close interval.
        Timer[]? timers=null;
        child.WindowInput+=input=>
        {
            pending=null;
            if(input is not InputEventMouseMotion move || move.ButtonMask!=0 || move.Velocity.IsZeroApprox() ||
                !child.IsEmbedded() || !parent.IsEmbedded())return;
            Vector2 pos=move.Position+(Vector2)child.Position;
            if(!new Rect2(parent.Position,parent.Size).HasPoint(pos))return;
            pending=new InputEventMouseMotion {Position=pos,GlobalPosition=pos,Relative=move.Relative,Velocity=move.Velocity};
            Callable.From(()=>
            {
                if(pending==null || !GodotObject.IsInstanceValid(child) || !child.Visible)return;
                timers??=child.GetChildren(true).OfType<Timer>().Where(t=>t.OneShot).ToArray();
                if(timers.Length!=2)return;
                foreach(var timer in timers)
                    if(GodotObject.IsInstanceValid(timer) && timer.TimeLeft>.09 && Math.Abs(timer.WaitTime-.30)<.001)
                        timer.Start(.055);
            }).CallDeferred();
        };
        child.PopupHide+=()=>
        {
            var move=pending;
            pending=null;
            if(move==null)return;
            Callable.From(()=>
            {
                if(!GodotObject.IsInstanceValid(parent) || !parent.IsInsideTree() || !parent.Visible ||
                    parent.GetChildren().OfType<PopupMenu>().Any(m=>m.Visible) ||
                    !new Rect2(parent.Position,parent.Size).HasPoint(move.Position))return;
                picker.GetWindow().PushInput(move,true);
            }).CallDeferred();
        };
    }

    internal static void AddChoice(OptionButton picker,string key,string label,Texture2D? icon,int iconSize=32)
    {
        int index=picker.ItemCount;
        if(icon!=null)
        {
            picker.AddIconItem(icon,label);
            picker.GetPopup().SetItemIconMaxWidth(index,iconSize);
        }
        else picker.AddItem(label);
        picker.SetItemMetadata(index,key);
    }

    internal static OptionButton Create(string name,string selected,IEnumerable<(string Key,string Label)> choices,Action<string> select,bool hud=false)
    {
        var options=choices.DistinctBy(option=>option.Key).ToList();
        var picker=Create(name,hud);
        foreach(var option in options)AddChoice(picker,option.Key,option.Label,null);
        picker.Select(Math.Max(0,options.FindIndex(option=>option.Key==selected)));
        picker.ItemSelected+=i=>select(options[(int)i].Key);
        return picker;
    }
}
