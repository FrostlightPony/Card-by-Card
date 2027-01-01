using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

internal sealed partial class CardDetails
{
    internal void DrawCardHighlights(VBoxContainer host,BattleReport fight,string owner,List<(string Id,decimal Damage)> sources)
    {
        List<BattleReport> battles=[fight];
        var cards=overlay.reports.Contributions(battles,owner,splitGeneratedBySource:true);
        var candidates=CardHighlight.Candidates(fight,owner,cards,sources);
        var rows=CardHighlight.Select(candidates).GroupBy(result=>result.Card).ToList();
        if(rows.Count==0)return;
        overlay.Section(host,"cardHighlights",ModText.Get("overview.cardHighlights"),body=>
        {
            foreach(var highlights in rows)
            {
                var card=highlights.Key;
                var face=card.Row;
                void Open(CardHighlight item)
                {
                    if(item.Metric==CardHighlight.Protection)
                    {
                        overlay.Navigation.RememberReport();
                        overlay.Navigation.SetPage(Page.TeamSupport);
                        overlay.Team.showReceivedSupport=false;
                        overlay.Team.supportFocus=null;
                        overlay.Team.selectedSupportKind=item.Detail;
                        return;
                    }
                    var destination=item.Metric==CardHighlight.Linked?Page.Damage:ContributionPage.MetricPage(item.Metric);
                    overlay.DeckLinks.FocusContributionCard(card,destination,owner:owner);
                    if(destination==Page.Utility)overlay.Contribution.effectFilter=item.Metric;
                    if(item.Metric=="blockAbsorbed")overlay.Contribution.SortByAbsorbedBlock();
                }
                string caption=overlay.Contribution.SourceCaption(battles,ContributionPage.CardSource(owner,card));
                var art=RecordedCardArt(face,face.CardId);
                var first=highlights.First();
                var row=new ReportDetailRow(body,caption,art,()=>Open(first),
                    hint:ModText.Get(first.Metric==CardHighlight.Protection?"overview.openProtection":"overview.openHighlight"));
                row.Target.SetMeta("card_id",face.CardId);
                if(row.Target is Button link)
                {
                    ReportNavigation.StyleRankingRow(link);
                    link.ClipText=true;
                }
                ReportInspection.BindSourceInspection(row.Target,face.CardId,face,row.Target.GetParent<Control>(),art);
                var values=new VBoxContainer();
                row.Metrics.AddChild(values);
                foreach(var item in highlights)
                {
                    var (icon,label,basis)=item.Metric switch
                    {
                        CardHighlight.Linked when item.Detail=="charge"=>(OrbProjection.Damage,"overview.chargeDamage","damage"),
                        CardHighlight.Linked=>(ContributionTrend.IndirectDamage,"overview.highlight."+item.Detail,"damage"),
                        CardHighlight.Protection=>(BlockContribution.Total,"overview.highlight.protection","protection"),
                        "blockAbsorbed"=>(item.Metric,"overview.actualBlock","block"),
                        "bonus"=>(item.Metric,"overview.damageBoost","bonus"),
                        "damage"=>(item.Metric,"metric.damage","damage"),
                        "draw"=>(item.Metric,"contributions.draw","draw"),
                        _=>(item.Metric,"overview.highlight.energy","energy")
                    };
                    var line=new HBoxContainer {Alignment=BoxContainer.AlignmentMode.End};
                    values.AddChild(line);
                    string value=ModText.Get(label)+" "+N(item.Amount);
                    string hint=ModText.Get("overview.share."+basis,N(item.Total),N(decimal.Round(item.Percent,1)));
                    if(item.Detail=="charge")hint=ModText.Get("orbs.fromChargeHint")+"\n"+hint;
                    AddMetricBadges(line,[(icon,"",value)],battles,owner,open:()=>Open(item),
                        nodeName:"Highlight_"+icon,explanation:hint);
                }
            }
        },viewState:overlay.Navigation.RoomFolds(),local:true).Name="CardHighlights";
    }
}
