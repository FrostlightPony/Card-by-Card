using System;
using System.Collections.Generic;
using Godot;

namespace CombatStatistics.UI;

internal sealed partial class HudWorkspace
{
    private sealed class HudTextTheme
    {
        internal readonly Theme Theme=new();
        internal int Revision=-1;
        internal float Opacity=float.NaN;
    }
    private readonly Dictionary<HudWindow,HudTextTheme> hudTextThemes=[];
    private int hudTextThemeRevision;

    private void RefreshHudReadability()=>hudTextThemeRevision++;

    internal static void ConfigureHudHeaderIcons(Theme theme,Color ink)
    {
        foreach(string state in new[]{"icon_normal_color","icon_hover_color","icon_pressed_color","icon_hover_pressed_color"})
            theme.SetColor(state,"HudHeaderAction",ink);
    }

    internal Theme HudPaneTheme(HudWindow id,float opacity)
    {
        float alpha=Math.Clamp(opacity,0,1);
        if(alpha>.5f)return overlay.reportTheme;
        if(!hudTextThemes.TryGetValue(id,out var entry))hudTextThemes.Add(id,entry=new());
        if(entry.Revision!=hudTextThemeRevision)
        {
            // Low-opacity panes use light ink and the native text shadow. No backing,
            // outline, duplicate text nodes or changes to fixed row/card geometry.
            entry.Theme.Clear();
            entry.Theme.MergeWith(overlay.reportTheme);
            entry.Theme.DefaultFont=overlay.reportTheme.DefaultFont;
            entry.Theme.DefaultFontSize=overlay.reportTheme.DefaultFontSize;
            ReportPalette.ConfigureTextTheme(entry.Theme,floating:true);
            entry.Theme.SetConstant("outline_size","Label",0);
            entry.Theme.SetConstant("shadow_offset_x","Label",0);
            entry.Theme.SetConstant("shadow_offset_y","Label",1);
            entry.Theme.SetConstant("shadow_outline_size","Label",1);
            foreach(string state in new[]{"font_color","font_hover_color","font_pressed_color","font_hover_pressed_color","font_focus_color"})
                foreach(string type in new[]{"Button","OptionButton","HudPicker","ReportTab"})
                    entry.Theme.SetColor(state,type,ReportPalette.FloatingInk);
            ConfigureHudHeaderIcons(entry.Theme,ReportPalette.FloatingInk);
            entry.Revision=hudTextThemeRevision;
            entry.Opacity=float.NaN;
        }
        if(entry.Opacity!=alpha)
        {
            entry.Theme.SetColor("font_shadow_color","Label",ReportPalette.WithOpacity(ReportPalette.FloatingShadow,(.55f+.3f*(1-2*alpha))/.85f));
            entry.Opacity=alpha;
        }
        return entry.Theme;
    }
}
