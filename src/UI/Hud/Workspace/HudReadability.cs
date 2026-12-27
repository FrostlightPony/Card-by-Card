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
    private Theme? reducedTheme;

    private void RefreshHudReadability()
    {
        hudTextThemeRevision++;
        reducedTheme=null;
    }

    private void UpdateHudTextScale(bool language)
    {
        if(language)RefreshHudReadability();
        float scale=overlay.tree.Root.GetFinalTransform().Scale.X;
        foreach(var (id,pane) in panes)
        {
            var root=id==HudWindow.Hands && overlay.Roster.HandsAttached?overlay.Roster.statusWindow:pane.Root;
            if(!language && !root.Visible)continue;
            bool reduced=scale*root.Scale.X<1;
            if(!language && pane.Reduced==reduced)continue;
            pane.Reduced=reduced;
            ApplyPaneOpacity(id);
            if(id==HudWindow.Deck)overlay.LiveCards.deckLayoutDirty=true;
        }
    }

    private Theme HudBaseTheme(HudWindow id)
    {
        var normal=overlay.reportTheme;
        if(!panes[id].Reduced)return normal;
        if(reducedTheme!=null)return reducedTheme;
        if(normal.DefaultFont is not FontVariation {BaseFont:FontFile primary,Fallbacks:[FontFile fallback]})return normal;

        // Large raster glyphs lose whole strokes when sampled into a few screen pixels.
        static FontFile Reduced(FontFile source)
        {
            var font=(FontFile)source.Duplicate();
            font.Oversampling=1.25f;
            return font;
        }
        reducedTheme=(Theme)normal.Duplicate();
        reducedTheme.DefaultFont=new FontVariation {BaseFont=Reduced(primary),Fallbacks=[Reduced(fallback)]};
        return reducedTheme;
    }

    internal static void ConfigureHudHeaderIcons(Theme theme,Color ink)
    {
        foreach(string state in new[]{"icon_normal_color","icon_hover_color","icon_pressed_color","icon_hover_pressed_color"})
            theme.SetColor(state,"HudHeaderAction",ink);
    }

    internal Theme HudPaneTheme(HudWindow id,float opacity)
    {
        float alpha=Math.Clamp(opacity,0,1);
        var basis=HudBaseTheme(id);
        if(alpha>.5f)return basis;
        if(!hudTextThemes.TryGetValue(id,out var entry))hudTextThemes.Add(id,entry=new());
        if(entry.Revision!=hudTextThemeRevision)
        {
            // Low-opacity panes use light ink and the native text shadow. No backing,
            // outline, duplicate text nodes or changes to fixed row/card geometry.
            entry.Theme.Clear();
            entry.Theme.MergeWith(overlay.reportTheme);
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
        if(entry.Theme.DefaultFont!=basis.DefaultFont)entry.Theme.DefaultFont=basis.DefaultFont;
        if(entry.Opacity!=alpha)
        {
            entry.Theme.SetColor("font_shadow_color","Label",ReportPalette.WithOpacity(ReportPalette.FloatingShadow,(.55f+.3f*(1-2*alpha))/.85f));
            entry.Opacity=alpha;
        }
        return entry.Theme;
    }
}
