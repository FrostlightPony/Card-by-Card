using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class ReportNavigation
{
    // Remember the rendered destination, not the fields already changed by the next button click.
    internal readonly record struct RoomView(string Range,Page Page,string Owner,string Section);
    internal readonly record struct ViewPosition(int Main,int Left,int Right,int Chart,int Deck);
    internal readonly Dictionary<RoomView,ViewPosition> roomPositions=new();
    // Opening a different run clears its room state, but the history list still
    // belongs to the same profile. Its pages share the usual scroll restoration.
    internal readonly Dictionary<RoomView,ViewPosition> historyPositions=new();
    private Dictionary<RoomView,ViewPosition> PositionsFor(RoomView view)=>
        view.Page==Page.History?historyPositions:roomPositions;
    private readonly Dictionary<string,bool> roomOverviews=new();
    private readonly Dictionary<(string Range,string Owner),Dictionary<string,bool>> roomFolds=new();


    private readonly Dictionary<(string Range,string Owner),(UtilitySource? Source,ContributionPage.DamageVariant? Variant,ContributionPage.FamilyChoice? Family,
        string? Card,string? Relic,UtilitySource? Potion)> roomSelections=new();
    internal RoomView? renderedView;
    private (Page Page,string Filter) lastContribution=(Page.Contributions,"");
    internal bool? lastCardActs;
    internal string? currentRange;
    internal bool openPlayerStatistics;
    internal (DeckCardRow Face,bool DeckOnly)? pendingActCard;
    private readonly Dictionary<(string Range,string Owner,bool Received),string> roomSupport=new();

    internal Dictionary<string,bool> RoomFolds()
    {
        var key=(currentRange??"",overlay.selectedPlayer??"");
        if(!roomFolds.TryGetValue(key,out var folds))roomFolds[key]=folds=new();
        return folds;
    }

    internal void SaveRoomPosition()
    {
        if(renderedView is not {} view)return;
        PositionsFor(view)[view]=new(overlay.scroll.ScrollVertical,overlay.leftScroll?.ScrollVertical??0,overlay.rightScroll?.ScrollVertical??0,
            overlay.chartScroll?.ScrollVertical??0,overlay.deck?.ScrollPosition??0);
        renderedView=null;
    }

    internal void ClearRoomMemory()
    {
        currentRange=null;
        lastContribution=(Page.Contributions,"");
        lastCardActs=null;
        reportTrail.Clear();
        expandedEncounter=null;
        overlay.DeckLinks.deckSource=null;
        roomPositions.Clear();
        roomOverviews.Clear();
        roomFolds.Clear();
        roomSelections.Clear();

        renderedView=null;
        restoreReportPosition=null;
        openPlayerStatistics=false;
        pendingActCard=null;
        roomSupport.Clear();
    }

    internal bool EnterReportRange(RouteNavigation.RouteStop? stop,List<BattleReport> range)
    {
        string key=overlay.scope switch
        {
            Scope.Run=>"run",
            Scope.Act=>"act/"+overlay.Route.shownFilterAct+"/"+string.Join(",",overlay.Route.selectedEncounterGroup?.Kinds??[]),
            Scope.Rooms=>"rooms/"+overlay.Route.scopedStops.FirstOrDefault()?.Id+"/"+overlay.Route.scopedStops.LastOrDefault()?.Id,
            _=>"floor/"+(stop?.Id??range.LastOrDefault()?.Id)+"/"+range.LastOrDefault()?.AttemptId
        };
        bool moved=key!=currentRange;
        if(!moved && !openPlayerStatistics)return false;
        bool returning=restoreReportPosition!=null;
        if(!returning)
        {
            overlay.Overview.showBattleRewards=!openPlayerStatistics && roomOverviews.GetValueOrDefault(key,!overlay.Route.AggregateRange);

            if(currentRange!=null && moved)
            {
                var choice=roomSelections.GetValueOrDefault((key,overlay.selectedPlayer??""));
                (overlay.Contribution.selectedUtilitySource,overlay.Contribution.selectedDamageVariant,overlay.Contribution.selectedFamily,
                    overlay.Contribution.selectedCard,overlay.Relic.selectedRelic,overlay.Potion.selectedPotion)=choice;
                overlay.Team.selectedSupportKind=roomSupport.GetValueOrDefault((key,overlay.selectedPlayer??"",overlay.Team.showReceivedSupport));
                overlay.Team.supportFocus=null;
                overlay.Overview.enemyLossFocus=null;
                expandedEncounter=null;
                overlay.Accolades.focusedSeries=null;
                overlay.Acts.comparisonCards=null;
                overlay.Contribution.hiddenDamageLegend=null;
                overlay.DeckLinks.deckSource=null;
                overlay.showUnplayedCard=false;
                overlay.Contribution.contributionTarget=null;

            }
        }
        overlay.Contribution.ResetDetails();
        currentRange=key;
        openPlayerStatistics=false;
        return true;
    }

    internal void RestoreStandalonePage(int version,string section)
    {
        var destination=new RoomView("",overlay.page,overlay.page==Page.Acts?overlay.selectedPlayer??"":"",section);
        renderedView=destination;
        var position=PositionsFor(destination).GetValueOrDefault(destination);
        overlay.RestoreScroll(position.Main,position.Left,position.Right,version,position.Chart);
    }

    internal RoomView CurrentRoomView()
    {
        string section=overlay.page switch
        {
            Page.Overview when overlay.viewingRoom=>"room",
            Page.Overview=>overlay.Overview.showBattleRewards?"rewards":"stats",
            Page.Utility=>overlay.Contribution.effectFilter,
            Page.Accolades=>overlay.Accolades.awardCategory,
            Page.TeamSupport=>(overlay.Team.showReceivedSupport?"received:":"given:")+overlay.Team.selectedSupportKind,
            _=>""
        };
        return new(currentRange!,overlay.page,overlay.selectedPlayer??"",section);
    }

    internal void RememberRenderedRoom()
    {
        var view=CurrentRoomView();
        renderedView=view;
        if(ContributionPage.IsContributionPage(overlay.page) && !overlay.viewingRoom)
            lastContribution=(overlay.page,overlay.Contribution.effectFilter);
        if(overlay.page==Page.Overview && !overlay.viewingRoom)
            roomOverviews[view.Range]=overlay.Overview.showBattleRewards;
        if(overlay.page==Page.TeamSupport && overlay.Team.selectedSupportKind!=null)
            roomSupport[(view.Range,view.Owner,overlay.Team.showReceivedSupport)]=overlay.Team.selectedSupportKind;
        roomSelections[(view.Range,view.Owner)]=(overlay.Contribution.selectedUtilitySource,overlay.Contribution.selectedDamageVariant,
            overlay.Contribution.selectedFamily,overlay.Contribution.selectedCard,overlay.Relic.selectedRelic,overlay.Potion.selectedPotion);
    }
}
