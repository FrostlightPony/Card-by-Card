using System;
using System.Collections.Generic;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class ReportNavigation
{
    // Only links into details create a return path. Normal tab switches start a new path.
    internal readonly Stack<Action> reportTrail=new();
    internal Button reportBack=null!;
    internal Action? restoreReportPosition;

    internal void InitializeReportBack(Container host)
    {
        reportBack=ActionButton("",()=>
        {
            if(reportTrail.TryPop(out var restore))restore();
        });
        reportBack.Name="ReportBack";
        reportBack.Icon=ReportIcons.Line("back");
        HudWorkspace.StylePaneIcon(reportBack);
        reportBack.CustomMinimumSize=new(40,36);
        overlay.BindTheme(()=>ReportIcons.Tint(reportBack));
        host.AddChild(reportBack);
    }

    internal void RememberReport()
    {
        var origin=overlay.page;
        var awards=(overlay.Accolades.awardCategory,overlay.Accolades.focusedSeries);
        var (cards,cardActs)=(overlay.Acts.comparisonCards,overlay.Acts.compareCardActs);
        var (potion,expanded,rewards,enemyFocus)=(overlay.Potion.selectedPotion,expandedEncounter,overlay.Overview.showBattleRewards,overlay.Overview.enemyLossFocus);
        int routeX=overlay.Route.routeNavigation.Scroll.ScrollHorizontal;
        var owner=overlay.selectedPlayer;
        var relic=(overlay.Relic.selectedRelic,overlay.Relic.relicSort);
        var restoreContribution=overlay.Contribution.RememberSelection();
        var restoreTeam=overlay.Team.RememberSelection();
        var previousContribution=lastContribution;
        var (range,act,group,stop,anchor)=(overlay.scope,overlay.Route.browsedFilterAct,overlay.Route.selectedEncounterGroup,overlay.Route.pinnedStop,overlay.Route.rangeAnchor);
        var (entry,manual,visibleOnly)=(overlay.DeckLinks.deckSource,overlay.DeckLinks.deckSourceManualPick,overlay.DeckLinks.deckSourceVisibleOnly);
        var (fromDeck,show)=(overlay.DeckLinks.deckSourceRange,overlay.showUnplayedCard);
        int y=overlay.scroll.ScrollVertical,l=overlay.leftScroll?.ScrollVertical??0,r=overlay.rightScroll?.ScrollVertical??0,
            c=overlay.chartScroll?.ScrollVertical??0,d=overlay.deck?.ScrollPosition??0;
        reportTrail.Push(()=>
        {
            overlay.page=origin;
            (overlay.Accolades.awardCategory,overlay.Accolades.focusedSeries)=awards;
            (overlay.Acts.comparisonCards,overlay.Acts.compareCardActs)=(cards,cardActs);
            (overlay.Potion.selectedPotion,expandedEncounter,overlay.Overview.showBattleRewards,overlay.Overview.enemyLossFocus)=(potion,expanded,rewards,enemyFocus);
            (overlay.scope,overlay.Route.browsedFilterAct,overlay.Route.selectedEncounterGroup,overlay.Route.pinnedStop,overlay.Route.rangeAnchor)=(range,act,group,stop,anchor);
            overlay.selectedPlayer=owner;
            (overlay.Relic.selectedRelic,overlay.Relic.relicSort)=relic;
            restoreContribution();
            restoreTeam();
            lastContribution=previousContribution;
            (overlay.DeckLinks.deckSource,overlay.DeckLinks.deckSourceManualPick,overlay.DeckLinks.deckSourceVisibleOnly)=(entry,manual,visibleOnly);
            (overlay.DeckLinks.deckSourcePlayer,overlay.DeckLinks.deckSourceRange,overlay.showUnplayedCard)=(owner,fromDeck,show);
            overlay.resetScroll=overlay.refreshRequested=true;
            restoreReportPosition=()=>
            {
                overlay.Route.routeNavigation.Scroll.ScrollHorizontal=routeX;
                overlay.SetReportScroll(y,l,r,c);
                if(origin==Page.Deck && overlay.deck!=null)overlay.deck.ScrollPosition=d;
            };
        });
    }
}
