using CombatStatistics.Core;
using Godot;

namespace CombatStatistics.UI;

internal static class ReportRunStatus
{
    internal static Label Create(RunOutcome outcome)
    {
        var label=new Label { Text=GameLabels.RunOutcomeText(outcome),
            HorizontalAlignment=HorizontalAlignment.Right,MouseFilter=Control.MouseFilterEnum.Ignore };
        label.AddThemeColorOverride("font_color",outcome switch
        {
            RunOutcome.Victory => ReportPalette.Sale,
            RunOutcome.Defeat => ReportPalette.Harm,
            _ => ReportPalette.InProgress
        });
        return label;
    }
}
