using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class HudWorkspace
{
    internal static void DrawHudOperationHelp(VBoxContainer parent)
    {
        var help=OperationHelp(parent,"HudOperation",ModText.Get("hud.help.title"));
        AddOperation(help,"shortcut.toggleHud");
        Add("move","mouse_left","mouse_move");
        Add("freeMove","mouse_right","mouse_move");
        Add("freeTab","keyboard_alt","mouse_left","mouse_move");
        Add("layer","mouse_right","mouse_scroll_vertical");
        Add("zoom","mouse_scroll_vertical");
        Add("settings","mouse_scroll");
        Add("reset","mouse_right_double");

        void Add(string key,params string[] icons)=>AddOperation(help,"hud.help."+key,icons);
    }

    internal static VBoxContainer OperationHelp(VBoxContainer parent,string name,string heading)
    {
        parent.CustomMinimumSize=new Vector2(404,0);
        var panel=new PanelContainer {Name=name+"Panel",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
            SizeFlagsVertical=Control.SizeFlags.ShrinkBegin};
        var plate=Plate(ReportPalette.EdgeBackground,ReportPalette.Rule,6);
        plate.ContentMarginLeft=plate.ContentMarginRight=20;
        plate.ContentMarginTop=plate.ContentMarginBottom=16;
        panel.AddThemeStyleboxOverride("panel",plate);
        parent.AddChild(panel);
        var help=new VBoxContainer {Name=name+"Help",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        help.AddThemeConstantOverride("separation",7);
        panel.AddChild(help);
        var title=HudRankings.HudText(heading,22);
        title.AddThemeColorOverride("font_color",ReportPalette.Ink);
        help.AddChild(title);
        return help;
    }

    internal static void AddOperation(VBoxContainer help,string key,params string[] icons)
    {
        var entry=new HBoxContainer();
        entry.AddThemeConstantOverride("separation",12);
        help.AddChild(entry);
        Control prompt;
        if(icons.Length>0)prompt=ReportInputPrompt.Add(entry,ModText.Get(key+".keys"),icons);
        else
        {
            prompt=HudRankings.HudText(OS.GetKeycodeString(HudShortcutKey),17);
            entry.AddChild(prompt);
        }
        prompt.CustomMinimumSize=new Vector2(144,32);
        var text=HudRankings.HudText(ModText.Get(key),17);
        text.AddThemeColorOverride("font_color",ReportPalette.Ink);
        text.AutowrapMode=TextServer.AutowrapMode.WordSmart;
        text.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        text.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        entry.AddChild(text);
    }
}
