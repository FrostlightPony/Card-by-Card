using Godot;

namespace CombatStatistics.UI;

internal sealed partial class HudFrame : PanelContainer
{
    internal enum Shape { Window, Roster, Member, Hand }
    private static readonly StringName PanelStyle="panel";
    private Shape shape;
    private float opacity=1;
    internal void SetOpacity(float value)
    {
        opacity=value;
        HudOpacity.Apply(this,PanelStyle,opacity);
    }

    internal HudFrame()
    {
        MouseFilter=MouseFilterEnum.Ignore;
        RefreshStyle();
    }

    internal void SetShape(Shape value)
    {
        if(value==shape)return;
        shape=value;
        RefreshStyle();
    }

    internal void RefreshStyle()
    {
        bool window=shape==Shape.Window;
        bool roster=shape==Shape.Roster;
        var background=shape switch {
            Shape.Roster=>ReportPalette.MidBackground,
            Shape.Hand=>ReportPalette.Paper.Lerp(ReportPalette.MidBackground,.35f),
            Shape.Member=>ReportPalette.Paper,
            _=>ReportPalette.WithOpacity(ReportPalette.Paper,.95f)
        };
        var border=window || roster?ReportPalette.Rule:ReportPalette.Rule.Lerp(ReportPalette.Ink,.22f);
        var frame=CombatReportOverlay.Plate(background,border,window?6:8);
        frame.ContentMarginLeft=window?12:roster?5:8;
        frame.ContentMarginRight=window?10:roster?5:8;
        frame.ContentMarginTop=roster?2:window?5:4;
        frame.ContentMarginBottom=roster?5:window?9:4;
        AddThemeStyleboxOverride("panel",frame);
        HudOpacity.Apply(this,PanelStyle,opacity);
    }
}
