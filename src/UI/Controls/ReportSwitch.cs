using System;
using Godot;

namespace CombatStatistics.UI;

internal sealed class ReportSwitch
{
    internal Button Button {get;}
    private readonly Panel thumb=new() {MouseFilter=Control.MouseFilterEnum.Ignore};
    private Tween? slide;
    private bool? value;

    internal ReportSwitch(string name,bool? initial,Action<bool> change)
    {
        Button=new Button {Name=name,ThemeTypeVariation="ReportSwitch",ToggleMode=true,
            CustomMinimumSize=new Vector2(40,22),SizeFlagsVertical=Control.SizeFlags.ShrinkCenter,
            MouseDefaultCursorShape=Control.CursorShape.PointingHand};
        Button.AddChild(thumb);
        Set(initial,false);
        float? start=null;
        void Commit(bool next){Set(next,true);change(next);}
        Button.GuiInput+=input=>
        {
            if(input is not InputEventMouseButton {ButtonIndex:MouseButton.Left} mouse)return;
            if(mouse.Pressed){start=mouse.Position.X;return;}
            if(start is {} x && new Rect2(Vector2.Zero,Button.Size).HasPoint(mouse.Position))
                Commit(Math.Abs(mouse.Position.X-x)>=6?mouse.Position.X>=Button.Size.X/2:value!=true);
            Callable.From(()=>{start=null;}).CallDeferred();
        };
        Button.Pressed+=()=>
        {
            if(start==null)Commit(value!=true);
            else Button.SetPressedNoSignal(value==true);
        };
    }

    internal void Set(bool? next,bool animate)
    {
        Button.SetPressedNoSignal(next==true);
        Button.AccessibilityDescription=next==null?ModText.Get("hud.mixed"):"";
        thumb.ThemeTypeVariation=next==true?"ReportThumbOn":"ReportThumbOff";
        float left=next switch {true=>.5f,false=>0,_=>.25f};
        if(animate && value!=next)
        {
            slide?.Kill();
            slide=Button.CreateTween();
            slide.TweenMethod(Callable.From<float>(Position),thumb.AnchorLeft,left,.15);
        }
        else if(!animate)Position(left);
        value=next;
    }

    private void Position(float left)
    {
        thumb.SetAnchorAndOffset(Side.Right,left+.5f,-3);
        thumb.SetAnchorAndOffset(Side.Left,left,3);
        thumb.SetAnchorAndOffset(Side.Top,0,4);
        thumb.SetAnchorAndOffset(Side.Bottom,1,-4);
    }

    internal static void ConfigureTheme(Theme theme)
    {
        theme.SetTypeVariation("ReportSwitch","Button");
        var off=CombatReportOverlay.Plate(ReportPalette.ControlFill(false),ReportPalette.ControlBorder(false),11);
        var on=CombatReportOverlay.Plate(ReportPalette.ControlFill(true),ReportPalette.ControlBorder(true),11);
        foreach(string state in new[]{"normal","hover"})theme.SetStylebox(state,"ReportSwitch",off);
        foreach(string state in new[]{"pressed","hover_pressed"})theme.SetStylebox(state,"ReportSwitch",on);
        theme.SetStylebox("focus","ReportSwitch",CombatReportOverlay.Plate(Colors.Transparent,ReportPalette.Accent,11));
        foreach(var (type,color) in new[]{("ReportThumbOn",ReportPalette.Paper),("ReportThumbOff",ReportPalette.Muted)})
        {
            theme.SetTypeVariation(type,"Panel");
            theme.SetStylebox("panel",type,CombatReportOverlay.Plate(color,color,7));
        }
    }
}
