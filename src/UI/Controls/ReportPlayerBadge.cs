using System;
using Godot;

namespace CombatStatistics.UI;

internal static class ReportPlayerBadge
{
    internal static PanelContainer Caption(string name,Texture2D? portrait)
    {
        var badge=new PanelContainer {Name="PlayerBadge",AccessibilityName=name,
            MouseFilter=Control.MouseFilterEnum.Ignore,SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
        badge.AddThemeStyleboxOverride("panel",ReportMetricBadge.Frame(2));
        var label=ReportMetricBadge.Add(badge,"PlayerName",portrait,name,18);
        label.Ready+=()=>
        {
            var width=label.GetCombinedMinimumSize().X;
            if(width<=180)return;
            label.CustomMinimumSize=new Vector2(180,0);
            label.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
            ReportHints.WhenClipped(badge,label);
        };
        return badge;
    }

    internal static Button Selectable(string caption,Texture2D? icon,Action action,int fontSize=20,int iconSize=34,bool subtleInactive=false)
    {
        var pick=CombatReportOverlay.ActionButton(caption,action);
        pick.AccessibilityName=caption;
        pick.ToggleMode=true;
        pick.Icon=icon;
        pick.ExpandIcon=true;
        pick.AddThemeConstantOverride("icon_max_width",iconSize);
        pick.AddThemeConstantOverride("h_separation",6);
        pick.AddThemeFontSizeOverride("font_size",fontSize);
        pick.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
        pick.MouseDefaultCursorShape=Control.CursorShape.PointingHand;
        var active=CombatReportOverlay.Plate(ReportPalette.AvatarSelected,ReportPalette.GoldLine,6);
        active.BorderWidthBottom=3;
        pick.AddThemeStyleboxOverride("normal",ReportMetricBadge.Frame(5,subtleInactive));
        pick.AddThemeStyleboxOverride("pressed",active);
        pick.AddThemeStyleboxOverride("hover_pressed",active);
        if(subtleInactive)
        {
            pick.AddThemeStyleboxOverride("hover",CombatReportOverlay.Plate(ReportPalette.WithOpacity(ReportPalette.Hover,.35f),ReportPalette.WithOpacity(ReportPalette.Rule,.4f),6));
            foreach(string state in new[]{"normal","hover","pressed","hover_pressed"})
            {
                var face=(StyleBoxFlat)pick.GetThemeStylebox(state);
                face.ContentMarginLeft=face.ContentMarginRight=face.ContentMarginTop=face.ContentMarginBottom=1;
            }
            pick.AddThemeColorOverride("icon_normal_color",ReportPalette.WithOpacity(ReportPalette.AvatarTint,.35f));
            pick.AddThemeColorOverride("icon_hover_color",ReportPalette.WithOpacity(ReportPalette.AvatarTint,.7f));
            pick.AddThemeColorOverride("icon_pressed_color",ReportPalette.AvatarTint);
            pick.AddThemeColorOverride("icon_hover_pressed_color",ReportPalette.AvatarTint);
        }
        ReportHints.WhenClipped(pick);
        return pick;
    }
}
