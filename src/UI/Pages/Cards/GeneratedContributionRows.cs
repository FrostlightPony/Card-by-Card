using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;

namespace CombatStatistics.UI;

internal sealed partial class CardDetails
{
    internal sealed class GeneratedContributionRows
    {
        private readonly Dictionary<ContributionPage.ContributionSource,ContributionPage.ContributionSource> parents=new();
        internal readonly List<ContributionPage.ContributionSource> Roots;
        internal readonly ILookup<ContributionPage.ContributionSource,ContributionPage.ContributionSource> Children;

        internal GeneratedContributionRows(List<ContributionPage.ContributionSource> all,IEnumerable<ContributionPage.ContributionSource> ranked)
        {
            // Join the same recorded creation on both sides, including the exact source card variant.
            var providers=all.SelectMany(row=>row.Effects
                .Where(e=>e.Metric=="generated" && e.Generated!=null)
                .Select(e=>(Event:e.Generated!,Row:row))).Distinct().ToLookup(pair=>pair.Event,pair=>pair.Row);
            // All variants of a family must stay together, even when only its final face has a creation event.
            var split=ContributionPage.Families(all).Where(g=>g.Count>1)
                .SelectMany(g=>g).ToHashSet();
            foreach(var row in all)
            {
                if(split.Contains(row))continue;
                if(row.Card?.Row is not {Origin:"generated",CreationDetails.Count:>0} card)continue;
                ContributionPage.ContributionSource? parent=null;
                foreach(var creation in card.CreationDetails)
                {
                    var record=creation.Event;
                    var matches=providers[record];
                    if(record.PlayerId!=row.Source.Owner || !SourceIdentity.Known(record.Source) ||
                        GeneratedCardHistory.CreatorGroup(record)=="enemy" || matches.Count()!=1)
                    { parent=null; break; }
                    var match=matches.First();
                    if(parent!=null && parent!=match){parent=null;break;}
                    parent=match;
                }
                if(parent!=null && parent!=row)parents.Add(row,parent);
            }
            // Aggregate rows may generate one another across different plays.
            foreach(var child in parents.Keys.ToArray())
            {
                var seen=new HashSet<ContributionPage.ContributionSource>();
                var node=child;
                while(parents.TryGetValue(node,out var parent))
                {
                    if(!seen.Add(node))
                    {
                        var cycle=node;
                        do { var next=parents[cycle];parents.Remove(cycle);cycle=next; } while(cycle!=node);
                        break;
                    }
                    node=parent;
                }
            }
            var ordered=ranked.Distinct().ToList();
            var visible=ordered.ToHashSet();
            // The final deck count includes copies that did not contribute to the selected metric.
            var rankedDeck=ordered.Where(r=>r.Card?.Row.Origin=="deck")
                .Select(r=>CardPerformance.Identity(r.Card!.Row)).ToHashSet();
            foreach(var row in all)
                if(row.Card?.Row is {Origin:"deck",Count:>0} copy &&
                    rankedDeck.Contains(CardPerformance.Identity(copy)) && visible.Add(row))ordered.Add(row);
            for(int i=0;i<ordered.Count;i++)
                if(parents.TryGetValue(ordered[i],out var parent) && visible.Add(parent))ordered.Add(parent);
            Roots=ordered.Where(r=>!parents.ContainsKey(r)).ToList();
            Children=ordered.Where(parents.ContainsKey).ToLookup(r=>parents[r]);
        }

        internal bool Contains(ContributionPage.ContributionSource root,ContributionPage.ContributionSource? selected)
        {
            while(selected!=null)
            {
                if(selected==root)return true;
                selected=parents.GetValueOrDefault(selected);
            }
            return false;
        }
    }

    internal void DrawRankedFamilies(VBoxContainer host,GeneratedContributionRows tree,List<BattleReport> battles,
        ContributionPage.ContributionSource? selected,Func<VBoxContainer,ContributionPage.ContributionSource,Button> draw,string order)
    {
        var groups=ContributionPage.Families(tree.Roots).ToList();
        if(order is not ("" or "name") && groups.Any(g=>g.Count>1))
            groups=groups.OrderByDescending(group=>
            {
                var value=overlay.Contribution.RankedValue(group,order);
                if(value==null || ContributionPage.IsAverage(order) || !overlay.preferences.ShowTurnRates || order=="plays")return value;
                int? turns=group.Count==1?overlay.Contribution.ContributionRate(battles,group[0]).Turns:overlay.rateRangeIncomplete?null:
                    overlay.reports.CardTurns(battles,group[0].Source.Owner,group.Select(i=>i.Card!.Row));
                return CardPerformance.Rate(value.Value,turns);
            }).ToList();
        overlay.Contribution.DrawContributionCardGroups(host,groups,g=>ContributionPage.SpecialContributionType(g[0].Source.Id,g[0].Card?.Row),
            g=>g.Any(row=>tree.Contains(row,selected)),(list,g)=>overlay.Contribution.DrawFamily(list,g,battles,selected,
                (body,row)=>DrawSourceBranch(body,tree,row,battles,selected,draw),"root"));
    }

    private void DrawSourceBranch(VBoxContainer host,GeneratedContributionRows tree,ContributionPage.ContributionSource row,
        List<BattleReport> battles,ContributionPage.ContributionSource? selected,Func<VBoxContainer,ContributionPage.ContributionSource,Button> draw)
    {
        var details=row.Card?.Row.Origin=="deck"?row.Card.PermanentDetails(row.Source.Owner):null;
        if(!tree.Children.Contains(row) && details is not {Parts.Count:>0})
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
        if(overlay.DeckLinks.revealDeckSource && tree.Contains(row,selected))overlay.Contribution.contributionTypeFolds[key]=true;
        overlay.Section(host,key,overlay.Contribution.ContributionName(battles,row),body=>
        {
            if(details is {Parts.Count:>0})overlay.Contribution.DrawPermanentRows(body,battles,row,details,row==selected);
            foreach(var family in ContributionPage.Families(tree.Children[row]))overlay.Contribution.DrawFamily(body,family,battles,selected,
                (list,child)=>DrawSourceBranch(list,tree,child,battles,selected,draw),key);
        },defaultOpen:false,viewState:overlay.Contribution.contributionTypeFolds,headerRight:header,headerAction:sourceButton,leadingToggle:true);
    }
}
