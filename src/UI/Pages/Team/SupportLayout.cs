using CombatStatistics.Application.Reports;
using System;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class TeamPage
{

    private static void AddItemLink(Container host,bool relic,Action? open,Texture2D? art=null)
    {
        if(open==null)return;
        var link=ActionButton(art==null?"›":"",open,clipText:false);
        link.CustomMinimumSize=art==null?new(32,32):new(50,44);
        link.Icon=art;
        link.ExpandIcon=link.Flat=art!=null;
        link.IconAlignment=HorizontalAlignment.Center;
        link.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        link.AccessibilityName=ModText.Get(relic?"common.viewRelicDetails":"common.viewPotionDetails");
        ReportHints.Set(link,link.AccessibilityName);
        host.AddChild(link);
    }

    private static void SourceHeading(Container host)
    {
        var row=new HBoxContainer();
        host.AddChild(row);
        var title=HudRankings.HudText(ModText.Get("team.bonusSource"),17,true);
        title.AddThemeColorOverride("font_color",ReportPalette.Muted);
        row.AddChild(title);
        BonusColumns(row,ModText.Get("guide.hits"),ModText.Get("team.bonus"),header:true);
    }

    private static void BonusColumns(HBoxContainer row,string hits,string bonus,bool header=false,string nodeName="SupportAmount")
    {
        row.AddThemeConstantOverride("separation",8);
        void Cell(string name,string text,int width,bool primary=false)
        {
            var cell=ReportMetricBadge.Add(row,name,null,text,header?17:primary?21:18);
            cell.CustomMinimumSize=new(width,0);
            cell.HorizontalAlignment=HorizontalAlignment.Right;
            cell.AddThemeColorOverride("font_color",header?ReportPalette.Muted:primary?ReportPalette.Accent:ReportPalette.Ink);
            if(primary && !header)cell.ThemeTypeVariation=ReportMetricBadge.PrimaryValue;
        }
        Cell("SupportHitCount",hits,82);
        Cell(nodeName,bonus,102,true);
        var arrow=HudRankings.HudText(header?"":"›",22);
        arrow.CustomMinimumSize=new(16,0);
        row.AddChild(arrow);
    }

    private void BonusSource(Container page,SupportBreakdown.Group group,string name,Texture2D? art,string hint,Action show,Action? open)
    {
        var (battle,e)=group.Rows[0];
        var id=group.Key.Provider.Id;
        string hits=SupportBreakdown.HitCount(group.Rows) is {} count?SupportNumber(count):ModText.Get("follow.unknown");
        string bonus="+"+SupportNumber(group.Total);
        var entry=new ReportSelectionRow(name+"  "+ModText.Get("guide.hits")+" "+hits+"  "+bonus,false,false,show,horizontalPadding:0,flat:true);
        page.AddChild(entry.Root);
        AddItemLink(entry.Content,id.StartsWith("RELIC.",StringComparison.Ordinal),open,art);
        var title=entry.AddTitle(name,open==null?art:null,iconSize:new(50,44));
        title.VerticalAlignment=VerticalAlignment.Center;
        BonusColumns(entry.Content,hits,bonus,nodeName:showReceivedSupport?"ReceivedImpactMetric":"SupportAmount");
        var button=entry.Action;
        button.Name="SupportSource_"+MetricNodeKey(e.Source);
        button.SetMeta("source",e.Source);
        button.SetMeta("amount",(double)group.Total);
        ReportHints.SetDetails(button,[new(hint,art)]);
        ReportInspection.BindSourceInspection(button,id,TeamSupportHistory.SourceFace(battle,e),art:art);
    }
}
