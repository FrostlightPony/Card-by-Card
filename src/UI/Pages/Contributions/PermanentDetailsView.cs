using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using CombatStatistics.Application.Reports;
using Godot;

namespace CombatStatistics.UI;

internal sealed partial class ContributionPage
{
    internal readonly record struct PartKey(string Run,string Battle,CardIdentity.FaceKey Face,bool Unknown);
    private PartKey? selectedCopy,selectedStage;

    private static PartKey Key(DeckCardRow row)=>new(row.RunInstanceId,
        row.Visits.FirstOrDefault().Battle?.Id??"",CardIdentity.Definition(row),row.FamilyOnly);

    internal void SelectPermanentCopy(DeckCardRow row)=>selectedCopy=Key(row);

    internal void SelectActCopy(DeckContributions match,DeckCardRow original,string owner)
    {
        if(match.Row.Origin!="deck" || match.PermanentDetails(owner) is not {ByCopy:true} details)return;
        var candidates=details.Parts.Where(p=>!p.Row.FamilyOnly && ActComparison.Matches(original,p.Row,false)).Take(2).ToList();
        if(candidates.Count==1)SelectPermanentCopy(candidates[0].Row);
    }

    private DeckContributions SelectedPart(DeckContributions source,string owner)
    {
        if(selectedCopy==null && selectedStage==null)return source;
        var details=source.PermanentDetails(owner);
        if(details.ByCopy)
        {
            if(details.Parts.Find(p=>Key(p.Row)==selectedCopy) is not {} copy)return source;
            source=copy;
            details=copy.PermanentDetails(owner);
        }
        return details.Parts.Find(p=>Key(p.Row)==selectedStage)??source;
    }

    internal void DrawPermanentRows(VBoxContainer host,List<BattleReport> battles,ContributionSource root,
        DeckContributions.Details details,bool selected,decimal peak,PartKey? parentCopy=null)
    {
        var (copies,parts)=details;
        var owner=root.Source.Owner;
        foreach(var part in parts)
        {
            var face=part.Row;
            var key=Key(face);
            var copy=copies?key:parentCopy;
            PartKey? stage=copies?null:key;
            bool active=selected && selectedCopy==copy && selectedStage==stage;
            var branch=copies?part.PermanentDetails(owner):null;
            bool nested=branch is {Parts.Count:>0};
            string title;
            if(face.FamilyOnly)title=ModText.Get("origin.unassigned");
            else if(copies)title=ModText.Get("common.cardCopy",parts.IndexOf(part)+1)+(face.FloorAddedToDeck is >0 and var floor?
                "  "+ModText.Get("origin.acquired",floor):"");
            else
            {
                var first=face.Visits[0].Battle.Floor;
                var last=face.Visits[^1].Battle.Floor;
                title=GameLabels.Floor(first)+(last==first?"":" – "+GameLabels.Floor(last));
            }
            var list=new VBoxContainer();
            var row=PartSource(root,part);
            var (rate,turns)=ContributionRate(battles,row);
            var pick=RankingRow(list,battles,row,overlay.page,active,rate,turns,()=>
            {
                SelectContributionSource(root);
                selectedCopy=copy;
                selectedStage=stage;
            },partTitle:title,peak:peak).Action;
            pick.Name=copies?"CardCopy":"CardStage";
            if(active && overlay.DeckLinks.revealDeckSource)overlay.DeckLinks.deckSourceButton=pick;
            if(!nested){ReportFoldout.AddAfterArrow(host,list);continue;}
            overlay.Section(host,$"copy:{owner}:{key}",title,body=>
                DrawPermanentRows(body,battles,root,branch!,selected,peak,key),false,contributionTypeFolds,
                headerRight:list,headerAction:pick,leadingToggle:true);
        }
    }
}
