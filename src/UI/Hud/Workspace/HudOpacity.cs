using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;

namespace CombatStatistics.UI;

// Fade only decorations. Fonts, icons and child controls keep their own colors.
internal static class HudOpacity
{
    private sealed record Style(StyleBox Source,StyleBox Applied,bool WasOverride)
    {
        internal float Opacity=float.NaN;
    }
    private static readonly ConditionalWeakTable<Control,Dictionary<StringName,Style>> styles=new();
    private static readonly StringName[] ButtonStates=["normal","hover","pressed","hover_pressed","focus","disabled"];

    internal static void ApplyButton(BaseButton button,float opacity)
    {
        foreach(var state in ButtonStates)Apply(button,state,opacity);
    }

    internal static void Apply(Control control,StringName name,float opacity)
    {
        var current=control.GetThemeStylebox(name);
        if(current is not (StyleBoxFlat or StyleBoxLine or StyleBoxTexture))return;
        var entries=styles.GetOrCreateValue(control);
        if(!entries.TryGetValue(name,out var entry) || !ReferenceEquals(current,entry.Applied))
        {
            // Even a local override can share its resource with another state or control.
            entry=new(current,(StyleBox)current.Duplicate(),control.HasThemeStyleboxOverride(name));
            entries[name]=entry;
            control.AddThemeStyleboxOverride(name,entry.Applied);
        }
        float alpha=Math.Clamp(opacity,0,1);
        // A theme replacement creates a fresh entry above; RefreshTheme removes it.
        // Only an unchanged style and alpha can skip native color reads and writes.
        if(entry.Opacity==alpha)return;
        Color Fade(Color color)=>new(color,color.A*alpha);
        // Always read the untouched source, including when restoring opacity from zero.
        switch(entry.Source)
        {
            case StyleBoxFlat source when entry.Applied is StyleBoxFlat target:
                target.BgColor=Fade(source.BgColor);
                target.BorderColor=Fade(source.BorderColor);
                target.ShadowColor=Fade(source.ShadowColor);
                break;
            case StyleBoxLine source when entry.Applied is StyleBoxLine target:
                target.Color=Fade(source.Color);
                break;
            case StyleBoxTexture source when entry.Applied is StyleBoxTexture target:
                target.ModulateColor=Fade(source.ModulateColor);
                break;
        }
        entry.Opacity=alpha;
    }

    // Call when rebuilding a theme, before reapplying the pane's opacity. Inherited
    // styles must be looked up again rather than hidden behind our previous override.
    internal static void RefreshTheme(Control control)
    {
        if(!styles.TryGetValue(control,out var entries))return;
        foreach(var (name,entry) in entries)
        {
            // A caller may already have replaced the style with a fresh theme color.
            if(!ReferenceEquals(control.GetThemeStylebox(name),entry.Applied))continue;
            if(entry.WasOverride)control.AddThemeStyleboxOverride(name,entry.Source);
            else control.RemoveThemeStyleboxOverride(name);
        }
        styles.Remove(control);
    }
}
