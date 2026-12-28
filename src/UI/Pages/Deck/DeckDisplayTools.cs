using System;
using Godot;

namespace CombatStatistics.UI;

// Decks share the merge setting. Keep the switch names stable for
// screen readers and update only the action offered by the hover text.
internal sealed class DeckDisplayTools
{
    private readonly Button compact,merge;

    internal DeckDisplayTools(Container host,Action<bool,bool> changed)
    {
        var group=new HBoxContainer {Name="DeckDisplayTools",SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
        host.AddChild(group);
        compact=Tool(group,"CompactDeck");
        merge=Tool(group,"MergeDeckCards");
        compact.Pressed+=Toggle;
        merge.Pressed+=Toggle;
        void Toggle()=>changed(compact.ButtonPressed,merge.ButtonPressed);
    }

    internal void Update(bool small,bool grouped)
    {
        Configure(compact,"compact","deck.compact",small?"deck.compactOff":"deck.compactOn",small);
        Configure(merge,"stack","deck.merge",grouped?"deck.split":"deck.merge",grouped);
    }

    internal static Button Tool(Container host,string name,Action? pressed=null)
    {
        var button=CombatReportOverlay.ActionButton("",pressed,clipText:false);
        button.Name=name;
        button.ToggleMode=true;
        button.ExpandIcon=true;
        button.IconAlignment=HorizontalAlignment.Center;
        button.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        button.CustomMinimumSize=new(40,38);
        button.AddThemeConstantOverride("icon_max_width",22);
        host.AddChild(button);
        return button;
    }

    internal static void Configure(Button button,string icon,string title,string action,bool on)
    {
        button.Icon=ReportIcons.Line(icon);
        button.AccessibilityName=ModText.Get(title);
        button.Text=button.Icon==null?button.AccessibilityName:"";
        button.SetPressedNoSignal(on);
        ReportHints.Set(button,ModText.Get(action));
        ReportIcons.Tint(button);
    }
}

internal sealed partial class DeckNavigation
{
    internal void SetDeckDisplay(bool compact,bool merge)
    {
        overlay.preferences.CompactDeck=compact;
        SaveDeckDisplay(merge);
    }

    private void SaveDeckDisplay(bool merge)
    {
        overlay.preferences.MergeDeckCards=merge;
        overlay.LiveCards.deckLayoutDirty=true;
        ModRuntime.SavePreferences(overlay.preferences);
        overlay.refreshRequested=true;
    }

    private void AddRestDeckTools(Container host)
    {
        var tools=new DeckDisplayTools(host,(compact,merge)=>
        {
            overlay.preferences.CompactRestDeck=compact;
            SaveDeckDisplay(merge);
        });
        tools.Update(overlay.preferences.CompactRestDeck,overlay.preferences.MergeDeckCards);
    }
}
