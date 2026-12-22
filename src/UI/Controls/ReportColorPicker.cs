using Godot;
using System.Runtime.CompilerServices;

namespace CombatStatistics.UI;

// Native color interaction, with the same paper/ink/field styles as the report.
// No traversal of private picker children or duplicate RGB/HEX parsing.
internal static class ReportColorPicker
{
    private sealed class PopupState
    {
        internal PopupPanel? Popup;
    }
    private static readonly ConditionalWeakTable<ColorPickerButton,PopupState> popups=new();

    // Querying GetPopup/GetPicker creates the native picker. Input guards must
    // observe an existing popup without eagerly creating five hidden windows.
    internal static bool IsOpen(ColorPickerButton button)=>GodotObject.IsInstanceValid(button) &&
        popups.TryGetValue(button,out var state) && GodotObject.IsInstanceValid(state.Popup) && state.Popup!.Visible;

    internal static ColorPickerButton Create(string name,string caption,Color color,Theme theme)
    {
        var button=new ColorPickerButton {Name=name,Color=color,EditAlpha=false,
            CustomMinimumSize=new Vector2(64,32),AccessibilityName=caption,Theme=theme};
        var state=new PopupState();
        popups.Add(button,state);
        button.PickerCreated+=()=>ConfigurePopup(button,state,theme);
        return button;
    }

    private static void ConfigurePopup(ColorPickerButton button,PopupState popupState,Theme theme)
    {
        var popupTheme=new Theme {DefaultFont=theme.DefaultFont,DefaultFontSize=18};
        popupTheme.MergeWith(theme);
        popupTheme.DefaultFontSize=18;
        foreach(string state in new[]{"normal","hover","pressed","hover_pressed","focus"})
            popupTheme.SetColor("icon_"+state+"_color","Button",ReportPalette.Ink);
        var picker=button.GetPicker();
        picker.Theme=popupTheme;
        picker.EditAlpha=false;
        picker.EditIntensity=false;
        picker.SamplerVisible=false;
        picker.ColorModesVisible=false;
        picker.SlidersVisible=false;
        picker.HexVisible=true;
        picker.PresetsVisible=false;
        picker.CanAddSwatches=false;
        picker.PickerShape=ColorPicker.PickerShapeType.HsvRectangle;
        picker.AddThemeConstantOverride("sv_width",240);
        picker.AddThemeConstantOverride("sv_height",180);
        picker.AddThemeConstantOverride("h_width",18);
        var popup=button.GetPopup();
        popupState.Popup=popup;
        popup.Theme=popupTheme;
        // The game's native PopupPanel style may be transparent. Override its
        // actual panel, not just the ColorPicker's descendants or font colors.
        var panel=CombatReportOverlay.Plate(ReportPalette.Paper,ReportPalette.Rule,6);
        panel.ContentMarginLeft=panel.ContentMarginRight=12;
        panel.ContentMarginTop=panel.ContentMarginBottom=12;
        popup.AddThemeStyleboxOverride("panel",panel);
    }
}
