using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;

namespace CombatStatistics.UI;

internal sealed partial class CardDetails
{
    internal List<List<ContributionPage.ContributionSource>> RankedFamilies(List<BattleReport> battles,
        List<ContributionPage.ContributionSource> all,IEnumerable<ContributionPage.ContributionSource> ranked,string order)
    {
        // Creation is a detail link. Only family variants share a ranking row.
        var ordered=ranked.Distinct().ToList();
        var visible=ordered.ToHashSet();
        // The final deck count includes copies that did not contribute to the selected metric.
        var rankedDeck=ordered.Where(r=>r.Card?.Row.Origin=="deck")
            .Select(r=>CardPerformance.Identity(r.Card!.Row)).ToHashSet();
        foreach(var row in all)
            if(row.Card?.Row is {Origin:"deck",Count:>0} copy &&
                rankedDeck.Contains(CardPerformance.Identity(copy)) && visible.Add(row))ordered.Add(row);
        var groups=ContributionPage.Families(ordered);
        return ContributionPage.SortReportRows(groups,order,
            g=>overlay.Contribution.ContributionName(battles,g[0]),
            g=>overlay.Contribution.RankAmount(battles,g,order)).ToList();
    }

    private static bool IsSelected(ContributionPage.ContributionSource row,ContributionPage.ContributionSource? selected)=>
        row==selected || selected?.Family?.Contains(row)==true;

    internal void DrawRankedFamilies(VBoxContainer host,List<List<ContributionPage.ContributionSource>> groups,List<BattleReport> battles,
        ContributionPage.ContributionSource? selected,Func<VBoxContainer,ContributionPage.ContributionSource,Button> draw,decimal peak=0)
    {
        overlay.Contribution.DrawContributionCardGroups(host,groups,g=>ContributionPage.SpecialContributionType(g[0].Source.Id,g[0].Card?.Row),
            g=>g.Any(row=>IsSelected(row,selected)),(list,g)=>overlay.Contribution.DrawFamily(list,g,battles,selected,
                (body,row)=>DrawSourceBranch(body,row,battles,selected,draw,peak),"root",peak));
    }

    private void DrawSourceBranch(VBoxContainer host,ContributionPage.ContributionSource row,
        List<BattleReport> battles,ContributionPage.ContributionSource? selected,Func<VBoxContainer,ContributionPage.ContributionSource,Button> draw,decimal peak)
    {
        var details=row.Card?.Row.Origin=="deck"?row.Card.PermanentDetails(row.Source.Owner):null;
        if(details is not {Parts.Count:>0})
        {
            // Align the artwork without adding a disabled or empty button.
            var list=new VBoxContainer();
            ReportFoldout.AddAfterArrow(host,list);
            draw(list,row);
            return;
        }
        var header=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        var sourceButton=draw(header,row);
        string key=$"source:{row.Source}:{ContributionPage.ContributionDefinition(row)}";
        if(overlay.DeckLinks.revealDeckSource && IsSelected(row,selected))overlay.Contribution.contributionTypeFolds[key]=true;
        overlay.Section(host,key,overlay.Contribution.ContributionName(battles,row),body=>
        {
            overlay.Contribution.DrawPermanentRows(body,battles,row,details,row==selected,peak);
        },defaultOpen:false,viewState:overlay.Contribution.contributionTypeFolds,headerRight:header,headerAction:sourceButton,leadingToggle:true);
    }
}
