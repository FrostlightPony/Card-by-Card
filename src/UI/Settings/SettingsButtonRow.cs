using Godot;

namespace CombatStatistics.UI;

internal static class SettingsButtonRow
{
    internal static void Add(Container parent,params Button[] buttons)
        =>Add(parent,new Vector2(150,44),buttons);

    internal static void Add(Container parent,Vector2 minimum,params Button[] buttons)
    {
        var row=new HBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin};
        row.AddThemeConstantOverride("separation",8);
        foreach(var button in buttons)
        {
            button.CustomMinimumSize=button.CustomMinimumSize.Max(minimum);
            row.AddChild(button);
        }
        parent.AddChild(row);
    }
}
