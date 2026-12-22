using CombatStatistics.Application.Reports;
using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class DeckNavigation(CombatReportOverlay overlay)
{
    internal DeckContributions? deckSource;
    internal string? deckSourcePlayer;
    internal string[] deckSourceRange=[];
    internal bool revealDeckSource,deckSourceManualPick,deckSourceVisibleOnly;
    internal Control? deckSourceButton,deckSourceDetails;

    internal void OpenDeckSource(DeckContributions source,string? metric,DeckCardRow? copy)
    {
        FocusContributionCard(source,metric==null?Page.Contributions:ContributionPage.MetricPage(metric),visibleDeckOnly:true);
        if(copy!=null)overlay.Contribution.SelectPermanentCopy(copy);
        if(metric!=null && overlay.page==Page.Utility)overlay.Contribution.effectFilter=metric;
    }

    internal void FocusContributionCard(DeckContributions source,Page destination,bool visibleDeckOnly=false,string? owner=null)
    {
        if(overlay.selectedPlayer==null)return;
        if(overlay.page!=destination || owner!=null)overlay.Navigation.RememberReport();
        if(owner!=null && overlay.selectedPlayer!=owner)overlay.Navigation.SelectPlayer(owner);
        overlay.Navigation.SetPage(destination);
        deckSourceVisibleOnly=visibleDeckOnly;
        deckSource=source;
        deckSourcePlayer=overlay.selectedPlayer;
        deckSourceRange=source.Range;
        revealDeckSource=true;
        deckSourceManualPick=owner!=null;
        overlay.showUnplayedCard=true;
        SelectContributionIdentity(UtilitySource.For(overlay.selectedPlayer,source.Row.CardId,source.Row),source);
        foreach(string section in new[]{"cards","hit","utilitySources","combinedSources"})
            overlay.preferences.Sections[section]=true;
    }

    internal void SelectContributionIdentity(UtilitySource source,DeckContributions? card)
    {
        overlay.Contribution.hiddenDamageLegend=null;
        overlay.Contribution.ResetDetails();
        overlay.Contribution.selectedCard=source.Id;
        overlay.Contribution.selectedDamageVariant=card is {} exact?ContributionPage.DamageDefinition(exact.Row):null;
        overlay.Contribution.selectedUtilitySource=source;
    }

    internal void RefreshDeckSource(List<BattleReport> battles,List<DeckContributions> cards)
    {
        if(deckSource==null)return;
        if(!overlay.showUnplayedCard || overlay.selectedPlayer!=deckSourcePlayer || !ContributionPage.IsContributionPage(overlay.page) ||
            !deckSourceRange.SequenceEqual(battles.Select(b=>b.Id))) {deckSource=null;return;}
        var previous=deckSource.Row;
        var origin=cards.Where(c=>c.Row.Origin==previous.Origin && c.Row.BattleId==previous.BattleId && c.Row.SourceMod==previous.SourceMod &&
            c.Row.HistoricalOnly==previous.HistoricalOnly && c.Row.LeftDeck==previous.LeftDeck && c.Row.GeneratedCreator==previous.GeneratedCreator &&
            c.Row.GenerationSource==previous.GenerationSource && (!deckSourceVisibleOnly || c.Row.Count>0));
        deckSource=origin.FirstOrDefault(c=>CardIdentity.SameDefinition(previous,c.Row)) ??
            (previous.RunInstanceId.Length>0?origin.FirstOrDefault(c=>c.Row.RunInstanceId==previous.RunInstanceId):null);
        if(deckSource!=null)
        {
            overlay.Contribution.selectedCard=deckSource.Row.CardId;
            overlay.Contribution.selectedDamageVariant=ContributionPage.DamageDefinition(deckSource.Row);
            overlay.Contribution.selectedUtilitySource=UtilitySource.For(overlay.selectedPlayer!,overlay.Contribution.selectedCard,deckSource.Row);
        }
    }

    internal bool IsDeckUtility(UtilitySource source)=>deckSource!=null &&
        UtilitySource.For(deckSourcePlayer!,deckSource.Row.CardId,deckSource.Row)==source;
}
