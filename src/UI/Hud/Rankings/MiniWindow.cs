using System.Linq;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class HudRankings
{
    internal readonly Button miniToggle = new() { Name = "ToggleDamageWindow", ToggleMode = true };
    private const int PlayerBarHeight=6;
    internal bool miniPointerInWindow=true;
    private StyleBoxFlat miniTrack=new(),miniFill=new();

    internal void InitializeMiniWindow()
    {
        miniToggle.FocusMode = Control.FocusModeEnum.None;
        miniToggle.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        miniToggle.Toggled += on=>overlay.Hud.ToggleCategory(HudCategory.Combat,on);
        void EnterWindow() => miniPointerInWindow=true;
        void LeaveWindow() => miniPointerInWindow=false;
        overlay.tree.Root.MouseEntered+=EnterWindow;
        overlay.tree.Root.MouseExited+=LeaveWindow;
        overlay.layer.TreeExiting+=()=>
        {
            overlay.tree.Root.MouseEntered-=EnterWindow;
            overlay.tree.Root.MouseExited-=LeaveWindow;
        };
        UpdateMiniLabels();
        RefreshMiniTheme();
    }

    internal void UpdateMiniLabels()
    {
        overlay.Hud.UpdatePaneSwitch(HudWindow.Damage);
    }

    internal void RefreshMiniTheme()
    {
        overlay.Hud.InvalidateHud();
        StyleBoxFlat BarStyle(Color color)
        {
            var style=new StyleBoxFlat {BgColor=color};
            style.SetCornerRadiusAll(3);
            return style;
        }
        miniTrack=BarStyle(ReportPalette.Track);
        miniFill=BarStyle(ReportPalette.Damage);
    }

    private void StyleDamageMeter(ProgressBar meter)
    {
        meter.AddThemeStyleboxOverride("background",miniTrack);
        meter.AddThemeStyleboxOverride("fill",miniFill);
    }

    private static MarginContainer InsetPlayerRow(Control content,int verticalPadding=0)
    {
        var padding=new MarginContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        padding.AddThemeConstantOverride("margin_left",7);
        padding.AddThemeConstantOverride("margin_right",7);
        padding.AddThemeConstantOverride("margin_top",verticalPadding);
        padding.AddThemeConstantOverride("margin_bottom",verticalPadding);
        padding.AddChild(content);
        return padding;
    }

    private void OpenMiniPlayer(BattleReport? battle,string id,bool run)
    {
        if(battle==null || !ReferenceEquals(battle,CurrentOrLastBattle()))return;
        if(!battle.Players.Any(p=>p.Id==id) && !(run && ModRuntime.History.Any(b=>b.Completed && b.Players.Any(p=>p.Id==id))))return;
        overlay.History.ReturnFromHistory(Page.Overview,id,run);
        overlay.SetOpen(true);
    }

    internal static BattleReport? CurrentOrLastBattle()=>ModRuntime.Current ??
        (HistoryPage.HasLiveReport?ModRuntime.History.LastOrDefault(b=>b.Completed):null);
}
