using CombatStatistics.Application.Reports;
using System;
using System.Linq;
using CombatStatistics.Core;
using Godot;

namespace CombatStatistics.UI;

public sealed partial class DeckView
{
    private bool showRates;
    private static string Caption(string kind,decimal amount,bool compact=false,bool rate=false,int? turns=null)
    {
        string title=kind switch
        {
            "damage"=>GameLabels.Damage,
            OrbChannels.Kind=>GameLabels.OrbsChanneled,
            OrbProjection.Absorbed when compact=>GameLabels.BlockAbsorbed,
            "summon" when compact=>GameLabels.Summon,
            _=>ReportLabels.MetricName(kind)
        };
        return title+" "+(ContributionPage.FormatContributionAmount(kind,amount,rate,turns));
    }

    private string FullSummary(Cell cell)
    {
        var summary=string.Join("\n",cell.Summary.Metrics.Select(m=>Caption(m.Kind,m.Amount)));
        if(!showRates)return summary;
        string hint=CombatReportOverlay.RateHint(cell.Turns);
        return summary.Length==0?hint:hint+"\n"+summary;
    }

    private void AddMetricButtons(Cell cell)
    {
        for(int i=0;i<cell.Metrics.Length;i++)
        {
            var button=new Button {Visible=false,FocusMode=Control.FocusModeEnum.All,MouseDefaultCursorShape=Control.CursorShape.PointingHand};
            button.AddThemeStyleboxOverride("normal",plain);
            cell.Tile.AddChild(button);
            var label=ReportMetricBadge.Add(cell.Tile,"DeckValue",null,"",18);
            label.GetParent<Control>().Visible=false;
            cell.Metrics[i]=(button,label);
            button.Pressed+=()=>SelectCell(cell,button.GetMeta("metric").AsString());
        }
    }

    private void SetMetrics(Cell cell)
    {
        var visible=cell.Summary.Metrics.Take(2).ToArray();
        for(int i=0;i<cell.Metrics.Length;i++)
        {
            var (button,label)=cell.Metrics[i];
            button.Visible=label.GetParent<Control>().Visible=cell.Group==null && i<visible.Length;
            if(!button.Visible)continue;
            var (kind,amount)=visible[i];
            string key=new(kind.Select(c=>char.IsAsciiLetterOrDigit(c)?c:'_').ToArray());
            button.Name="DeckMetric_"+key;
            button.SetMeta("metric",kind);
            button.SetMeta("amount",(double)amount);
            button.SetMeta("destination",ContributionPage.ContributionDestination(kind));
            label.Name=kind=="damage"?"GoldDamage":"DeckValue_"+key;
            label.Text=ContributionPage.FormatContributionAmount(kind,amount,showRates,cell.Turns);
            ReportMetricBadge.SetIcon(label,MetricPresentation.UtilityMetricIcon(kind,metricBattles,metricPlayer,cell.Row.CardId));
            label.AddThemeStyleboxOverride("normal",plain);
            button.AccessibilityName=Caption(kind,amount,true,showRates,cell.Turns);
            string name=kind=="damage"?ModText.Get("chart.totalDamage"):ReportLabels.MetricName(kind);
            string hint=showRates?CombatReportOverlay.RateBasis(name,kind,amount,cell.Turns,
                generated:cell.Row.Origin=="generated"):name;
            if(cell.Generated!=null)hint+="\n"+ModText.Get("deck.shared",cell.Row.Count);
            ReportHints.Set(button,hint);
        }
        RefreshMetricColors(cell);

    }

    // A theme change only changes ink; it does not need to resolve metric icons,
    // format values, update metadata or rebuild hints for every cached card.
    private static void RefreshMetricColors(Cell cell)
    {
        for(int i=0;i<Math.Min(cell.Metrics.Length,cell.Summary.Metrics.Count);i++)
        {
            string kind=cell.Summary.Metrics[i].Kind;
            cell.Metrics[i].Label.AddThemeColorOverride("font_color",CardStatsVo.IsSelfDamage(kind)?ReportPalette.Harm:
                DeckContributions.IsDamage(kind)?ReportPalette.Ink:ReportPalette.Accent);
        }
    }
}
