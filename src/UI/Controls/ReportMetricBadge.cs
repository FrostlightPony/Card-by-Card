using System;
using Godot;

namespace CombatStatistics.UI;

internal static class ReportMetricBadge
{
    internal const string PrimaryValue="ReportPrimaryValue";

    internal static StyleBoxFlat Frame(int verticalPadding,bool subtle=false)
    {
        var face=CombatReportOverlay.Plate(subtle?Colors.Transparent:ReportPalette.Avatar,
            subtle?ReportPalette.WithOpacity(ReportPalette.Rule,.25f):ReportPalette.Rule,6);
        face.ContentMarginTop=face.ContentMarginBottom=verticalPadding;
        return face;
    }

    internal static Label Add(Control parent,string name,Texture2D? icon,string value,int size=20,string? hint=null,Action? open=null,
        Control? iconControl=null,bool emphasized=false,Action<Control>? configureHint=null)
    {
        var pair=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        pair.AddThemeConstantOverride("separation",4);
        Button? action=null;
        if(open==null && !emphasized)parent.AddChild(pair);
        else
        {
            var root=new PanelContainer {Name=name+"Link",MouseFilter=Control.MouseFilterEnum.Ignore};
            root.AddThemeStyleboxOverride("panel",emphasized?Frame(0):new StyleBoxEmpty());
            parent.AddChild(root);
            if(open!=null)
            {
                action=CombatReportOverlay.ActionButton("",open);
                action.Flat=true;
                action.AccessibilityName=hint??value;
                action.MouseDefaultCursorShape=Control.CursorShape.PointingHand;
                var transparent=new StyleBoxEmpty();
                foreach(string state in new[]{"normal","hover","pressed"})action.AddThemeStyleboxOverride(state,transparent);
                root.AddChild(action);
            }
            root.AddChild(pair);
        }
        if(iconControl!=null)
        {
            iconControl.Name=name+"Icon";
            iconControl.CustomMinimumSize=new Vector2(size,size);
            iconControl.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            pair.AddChild(iconControl);
        }
        else pair.AddChild(new TextureRect
        {
            Name=name+"Icon",Texture=icon,Visible=icon!=null,CustomMinimumSize=new Vector2(size,size),
            ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter=Control.MouseFilterEnum.Ignore
        });
        var label=new Label {Name=name,Text=value,MouseFilter=Control.MouseFilterEnum.Ignore};
        if(emphasized)label.ThemeTypeVariation=PrimaryValue;
        label.AddThemeFontSizeOverride("font_size",size);
        pair.AddChild(label);
        if(hint!=null)
        {
            pair.AccessibilityName=hint;
            Control target=action is {} button?button:pair;
            if(configureHint!=null)configureHint(target);
            else if(hint!=value)ReportHints.Set(target,hint);
        }
        return label;
    }
    internal static Label AddUnit(Label value,string name)
    {
        var unit=new Label {Name=name,Visible=false,MouseFilter=Control.MouseFilterEnum.Ignore};
        value.GetParent().AddChild(unit);
        return unit;
    }

    internal static void SetValue(Label label,string value,string hint,string? hover=null)
    {
        label.Text=value;
        var pair=label.GetParent<Control>();
        pair.AccessibilityName=hint;
        Control target=pair.GetParent() is PanelContainer panel && panel.GetChild(0) is Button button?button:pair;
        target.AccessibilityName=hint;
        ReportHints.Set(target,(hover??hint)==value?"":hover??hint);
    }

    internal static void SetIcon(Label label,Texture2D? icon)
    {
        var image=label.GetParent().GetChild<TextureRect>(0);
        image.Texture=icon;
        image.Visible=icon!=null;
    }
}
