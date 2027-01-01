using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Charts;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class ContributionPage(CombatReportOverlay overlay)
{
    internal void ResetReport()
    {
        ResetDetails();
        contributionOrigin="all";
        combinedSort="damage";
        blockSort="blockGained";
        damageSortMode=effectFilter="";
        contributionTypeFolds.Clear();
        sourceFolds.Clear();
        playDetailFolds.Clear();
        utilityActionFolds.Clear();
        followFocus=null;
        contributionTarget=null;
        hiddenDamageLegend=null;
        selectedCard=null;
        selectedUtilitySource=null;
        selectedDamageVariant=null;
        selectedFamily=null;
    }

    internal void ResetDetails()
    {
        commandFocus=null;
        familyDetailSelection.Reset();
        selectedCopy=selectedStage=null;
        selectedHit=selectedUtilityDetail=0;
        damageDetailSelection.Reset();
        blockDetailSelection.Reset();
        utilityDetailSelection.Reset();
    }

    internal void SelectPlayer(bool changed)
    {
        if(changed)
        {
            followFocus=null;
            ResetDetails();
        }
        contributionTarget=null;
        selectedUtilitySource=null;
        selectedUtilityDetail=0;
        selectedCard=null;
        selectedDamageVariant=null;
        selectedFamily=null;
        selectedHit=0;
    }

    internal Action RememberSelection()
    {
        var source=(selectedUtilitySource,selectedDamageVariant,selectedCard,effectFilter,contributionOrigin);
        var sorts=(combinedSort,damageSortMode,blockSort);
        var permanent=(selectedCopy,selectedStage,selectedFamily);
        var command=commandFocus;
        var detail=damageDetailSelection;
        Action Restore(SourceDetails.Selection s)
        {
            var state=(s.Battle,s.Round,s.AllRounds,s.Play);
            return ()=>(s.Battle,s.Round,s.AllRounds,s.Play)=state;
        }
        var block=Restore(blockDetailSelection);
        var utility=Restore(utilityDetailSelection);
        var damage=(detail.Battle,detail.Round,detail.AllRounds,detail.Play,selectedHit,hiddenDamageLegend);
        return ()=>
        {
            (selectedUtilitySource,selectedDamageVariant,selectedCard,effectFilter,contributionOrigin)=source;
            (combinedSort,damageSortMode,blockSort)=sorts;
            (selectedCopy,selectedStage,selectedFamily)=permanent;
            commandFocus=command;
            (detail.Battle,detail.Round,detail.AllRounds,detail.Play,selectedHit,hiddenDamageLegend)=damage;
            detail.Requested=false;
            block();
            utility();
            contributionTarget=null;
        };
    }

    private static readonly Page[] ContributionPages=[Page.Contributions,Page.CardComparison,Page.Damage,Page.Block,Page.Utility];
    internal UtilitySource? contributionTarget;
    private string combinedSort="damage";
    internal readonly Dictionary<string,bool> contributionTypeFolds=new();

    internal void SortByAbsorbedBlock()=>blockSort="blockAbsorbed";
    internal void OpenMetricRanking(string owner,string metric)
    {
        var page=MetricPage(metric);
        OpenContributionRanking(owner,page);
        if(page==Page.Block)blockSort=metric;
        else if(page==Page.Utility)effectFilter=metric;
    }
    internal void ResetDamageSort()=>damageSortMode="";

    internal static bool IsContributionPage(Page value)=>ContributionPages.Contains(value);

    internal static Page MetricPage(string metric)=>(GeneratedOutcomes.OriginalMetric(metric)??metric) switch
    {
        BlockContribution.Total or "summon" or "summonLost" or "weakPrevented" or "damagePrevented" or
        "blockGained" or "blockAbsorbed" or "blockBonus" or "blockBonusAbsorbed" or
        "blockRetained" or "retainedAbsorbed" or OrbProjection.Gained or OrbProjection.Absorbed => Page.Block,
        ContributionTrend.TotalDamage or ContributionTrend.IndirectDamage or "effectiveDoom" or "extraTriggers" or "allyTriggerDamage"=>Page.Damage,
        var original when DeckContributions.IsDamage(original)=>Page.Damage,
        _=>Page.Utility
    };

    internal static string ContributionDestination(string metric)=>MetricPage(metric).ToString();

    private bool SplitTrends=>overlay.ReportWidth>=(GameLabels.English?1500:1380);

    // A closed list belongs to this visit. Never carry it over in view.json.
    private const string RankingSection="sourceRanking";
    internal void OpenSourceList()=>sourceFolds.Remove(RankingSection);

    private VBoxContainer? SourceRanking(VBoxContainer parent,Func<string> metric,Control? sort)
    {
        VBoxContainer? ranking=null;
        overlay.Section(parent,RankingSection,ModText.Get("contributions.sources"),body=>ranking=body,
            viewState:sourceFolds,headerRight:overlay.Settings.GuideLink(metric,sort));
        return ranking;
    }

    private (VBoxContainer Ranking,VBoxContainer Details,VBoxContainer? Trends) SourceColumns()
    {
        if(!SplitTrends)
        {
            var (left,right)=overlay.CreateColumns();
            return(left,right,null);
        }
        // Leave the turn and play selectors enough room on smaller windows.
        int rankingShare=overlay.ReportWidth>=1860?40:34;
        var (ranking,plots,details)=ReportColumns.Statistics(overlay,"ContributionColumns","Ranking",
            "ContributionTrends","Details",rankingShare,32,hideEmptyChart:true);
        return(ranking,details,plots);
    }

    internal string effectFilter="";

    // A single-metric ranking can also open a component of the Block breakdown.
    private Page DetailCategory=>overlay.page==Page.Utility?MetricPage(effectFilter):overlay.page;
    private bool InRanking(Page mode,string metric)
    {
        if(mode==Page.Utility)return metric==effectFilter;
        // Generated, replayed and transformed results are detail links. The
        // settlement already belongs to the played card or its credited source.
        if(mode==Page.Block && GeneratedOutcomes.OriginalMetric(metric) is {} original && SourceResults.FollowsPlay(original))
            return false;
        return MetricPage(metric)==mode;
    }

    private static bool InMore(string metric)
    {
        if(metric=="summon")return true;
        if(metric is "draw" or "energy" || MetricPage(metric)!=Page.Utility)return false;
        var original=GeneratedOutcomes.OriginalMetric(metric);
        return (original??metric) is not ("petAdded" or "petHeal") && (original==null || !SourceResults.FollowsPlay(original));
    }

    internal List<ContributionSource> DrawContributionTabs(List<BattleReport> battles,List<StatEntry> entries,List<ContributionSource> rows)
    {
        var tabs=RoomPage.RoomMenu(overlay.Route.SubmenuHost(1800),"ContributionTabs");
        if(overlay.Acts.comparisonCards==null || overlay.page!=Page.CardComparison)rows=FilterSources(tabs,rows);
        var perspective=ViewSwitch();
        tabs.AddChild(perspective);
        if(overlay.page==Page.Utility && effectFilter=="petHeal")effectFilter="summon";
        // Keep the selected metric when switching perspectives, even when
        // every grant was made by a teammate and the credit list is empty.
        var other=rows.SelectMany(row=>row.Totals.Where(m=>m.Value!=0).Select(m=>m.Key)
            .Concat(row.Results?.Lines.Where(l=>l.Metric==effectFilter).Select(l=>l.Metric)??[])
            .Where(InMore).Select(key=>(Key:key,row.Source))).DistinctBy(m=>m.Key)
            .Select(m=>SourceMetricChoice(m.Key,battles,m.Source,null))
            .OrderBy(m=>m.MenuLabel??m.Name,StringComparer.CurrentCulture).ToList();
        if(overlay.preferences.ShowSourceCredit)rows=rows.Where(r=>r.ReceivedBy==null).ToList();
        if(overlay.page==Page.Utility && effectFilter is not ("draw" or "energy") && !other.Any(m=>m.Key==effectFilter))
            overlay.page=Page.Contributions;

        // A metric switch changes just this ranking and its details. Keep the
        // current range, source projection, player header and popup menus alive.
        string owner=overlay.selectedPlayer??"";
        bool totalsVisible=SplitTrends && battles.Count>0 && owner.Length>0;
        var totals=totalsVisible && !overlay.rateRangeIncomplete?ContributionTotals.Read(battles,owner):[];
        bool rate=overlay.preferences.ShowTurnRates;
        int? turns=rate && totalsVisible && !overlay.rateRangeIncomplete?overlay.reports.TeamTurns(battles):null;
        var buttons=new List<(Button Button,Page Mode,string Metric,ReportSelectionRow? Row)>();
        OptionButton? more=null;
        void MarkSelection()
        {
            perspective.Visible=overlay.page!=Page.Utility || SourceResults.Supports(effectFilter);
            foreach(var (button,mode,metric,row) in buttons)
            {
                bool selectedTab=overlay.page==mode && (mode!=Page.Utility || effectFilter==metric);
                button.SetPressedNoSignal(selectedTab);
                row?.RefreshStyle(selectedTab);
            }
            if(more==null)return;
            var active=overlay.page==Page.Utility?other.FirstOrDefault(m=>m.Key==effectFilter):null;
            if(active==null)
            {
                more.Select(-1);
                more.Icon=null;
                more.Text=ModText.Get("contributions.more");
                foreach(var group in more.GetPopup().GetChildren().OfType<PopupMenu>())
                    for(int i=0;i<group.ItemCount;i++)
                        if(group.IsItemChecked(i))group.SetItemChecked(i,false);
            }
            else more.Text=EffectMetrics.IsAppliedStacks(active.Key)?active.MenuLabel??active.Name:active.Name;
            ReportHints.Set(more,active!=null && more.Text!=active.Name?active.Name:"");
            more.CustomMinimumSize=new(active==null?92:175,36);
        }
        void Select(Page mode,string metric="")
        {
            if(overlay.page==mode && metric==effectFilter && overlay.DeckLinks.deckSource==null &&
                sourceFolds.GetValueOrDefault(RankingSection,true)){MarkSelection();return;}
            OpenSourceList();
            bool local=mode is Page.Utility or Page.Block && overlay.page!=Page.CardComparison && overlay.DeckLinks.deckSource==null &&
                !overlay.showUnplayedCard && battles.Count>0 && overlay.pendingDetailRefresh==null && !overlay.refreshRequested;
            overlay.page=mode;
            effectFilter=metric;
            overlay.showUnplayedCard=false;
            overlay.DeckLinks.deckSource=null;
            if(!local){overlay.resetScroll=overlay.refreshRequested=true;return;}
            overlay.pendingDetailRefresh=()=>
            {
                overlay.Navigation.SaveRoomPosition();
                var position=overlay.Navigation.roomPositions.GetValueOrDefault(overlay.Navigation.CurrentRoomView());
                int version=++overlay.renderId;
                foreach(var child in overlay.content.GetChildren())
                {
                    if(child==tabs)continue;
                    overlay.content.RemoveChild(child);
                    child.QueueFree();
                }
                overlay.leftScroll=overlay.rightScroll=overlay.chartScroll=null;
                MarkSelection();
                overlay.scroll.VerticalScrollMode=ScrollContainer.ScrollMode.Auto;
                DrawUtility(battles,entries,mode==Page.Block,rows);
                overlay.Navigation.RememberRenderedRoom();
                overlay.RestoreScroll(position.Main,position.Left,position.Right,version,position.Chart);
            };
        }
        void Tab(Page mode,string caption,string metric="",ReportChart.Choice? extra=null)
        {
            string name=extra!=null?"ContributionEffect":mode==Page.Contributions?"ContributionAll":
                metric=="energy"?"PageEnergy":"Page"+mode;
            if(totalsVisible && metric.Length>0 && extra==null)
            {
                string key=mode==Page.Block?"blockGained":metric;
                decimal? total=totals.GetValueOrDefault(key);
                string value=total is {} n?FormatContributionAmount(key,n,rate,turns):ModText.Get("follow.unknown");
                var row=new ReportSelectionRow(caption+" "+value,false,false,()=>Select(mode,metric),horizontalPadding:12,flat:true);
                row.Root.SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin;
                var label=row.AddMetric(caption,UtilityMetricIcon(key,battles,owner),value,"ContributionTotal_"+key,18);
                label.AutowrapMode=TextServer.AutowrapMode.Off;
                label.AddThemeFontSizeOverride("font_size",17);
                row.Action.Name=name;
                row.SetSelected(false);
                string hint=ModText.Get("contributions."+key+"Hint");
                if(rate && total is {} amount)
                    hint+="\n"+(turns is >0?AverageHint(ModText.Get("rates.perTurn"),amount,turns.Value):RateHint(turns));
                ReportHints.Set(row.Action,hint);
                buttons.Add((row.Action,mode,metric,row));
                tabs.AddChild(row.Root);
                return;
            }
            var button=overlay.Navigation.ReportTab(name,caption,()=>Select(mode,metric),compact:true,filter:true,persistent:false);
            if(metric.Length>0)
            {
                button.Icon=extra?.Icon??UtilityMetricIcon(metric,battles,overlay.selectedPlayer??"");
                button.ExpandIcon=true;
                button.AddThemeConstantOverride("icon_max_width",21);
                float width=button.GetThemeFont("font").GetStringSize(caption,fontSize:18).X+60;
                if(extra!=null)
                {
                    button.SetMeta("metric",metric);
                    button.ClipText=true;
                    button.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
                    ReportHints.WhenClipped(button);
                    width=Math.Min(210,width);
                }
                button.CustomMinimumSize=new(width,40);
            }
            buttons.Add((button,mode,metric,null));
            tabs.AddChild(button);
        }
        Tab(Page.Contributions,ModText.Get("navigation.allContributions"));
        Tab(Page.Damage,overlay.Navigation.PageName(Page.Damage),"damage");
        Tab(Page.Block,overlay.Navigation.PageName(Page.Block),BlockContribution.Total);
        Tab(Page.Utility,ModText.Get("contributions.draw"),"draw");
        Tab(Page.Utility,totalsVisible?GameLabels.Energy:MetricName("energy"),"energy");
        if(other.Count==1)
        {
            var only=other[0];
            Tab(Page.Utility,only.Name,only.Key,only);
        }
        else if(other.Count>1)
        {
            more=ReportSortPicker.Create("MoreContributionEffects");
            ReportHints.WhenClipped(more);
            more.AddThemeFontSizeOverride("font_size",18);
            more.AddThemeConstantOverride("icon_max_width",20);
            more.ExpandIcon=true;
            more.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            var active=overlay.page==Page.Utility?other.FirstOrDefault(m=>m.Key==effectFilter):null;
            ReportChart.PopulateMetrics(more,GroupContributionEffects(other),active?.Key,choice=>Select(Page.Utility,choice.Key));
            tabs.AddChild(more);
        }
        Tab(Page.CardComparison,overlay.Navigation.PageName(Page.CardComparison));
        MarkSelection();
        return rows;
    }

    private static List<ReportChart.Choice> GroupContributionEffects(List<ReportChart.Choice> choices)
    {
        // Keep small menus direct. Existing stack and follow-up groups belong to the shared picker.
        if(choices.Count<=7)return choices;
        var grouped=new List<ReportChart.Choice>();
        foreach(var group in choices.GroupBy(c=>c.Group!=null || EffectMetrics.IsAppliedStacks(c.Key)
            ?default:EffectCategory(c.Key)))
        {
            var (name,icon)=group.Key;
            if(name==null || group.Count()==1)
            {
                grouped.AddRange(group);
                continue;
            }
            string label=name=="orbs"?ModText.Get("contributions.group.orbs",GameLabels.OrbNoun):ModText.Get("contributions.group."+name);
            var category=new ReportChart.MetricGroup(name,label,UtilityMetricIcon(icon,[],""));
            grouped.AddRange(group.Select(c=>c with {Group=category}));
        }
        string[] order=["costs","piles","changes","health","orbs","combat","items","rooms",
            "generatedEffects","transformedEffects","replayEffects","autoPlayEffects","other"];
        return grouped.OrderBy(m=>Array.IndexOf(order,m.Group?.Key)).ToList();
    }

    private static (string Name,string Icon) EffectCategory(string key)=>key switch
    {
        _ when EffectMetrics.IsResource(key) || key=="starsSpent"=>("costs","energyUnit"),
        "stars" or "energyLost" or "energySaved" or "starsSaved" or "retainedEnergy" or "extraX" or
        "energySurcharge" or "starsSurcharge" or "substituteStars" or "substitutedEnergy" or "cardCostIncrease" or
        "cardCostDecrease" or "starCostIncrease" or "starCostDecrease"=>("costs","energyUnit"),
        "legacyPrevented" or "heal" or "summon" or "petHeal" or "petAdded" or "selfDamage" or "selfDamageUnblocked" or "selfHpLoss" or "maxHpGained" or
        "hpLossPreventedHits" or "hpLossLimitTurn" or "petIntercepted" or "petInterceptHits" or
        "maxHpLost" or "hpSetUp" or "hpSetDown" or "hpLossBonus" or "deathPrevented" or "restHealBonus"=>("health","heal"),
        "generated" or "receivedGenerated" or "exhaust" or "selfExhaust" or "receivedExhaust" or "retrieve" or "returnToDraw" or
        "cardRetained" or "receivedCard" or "cardGiven" or "shuffle" or "shuffleOrder" or "combatCardAdded" or
        "drawBlocked" or "drawReduced" or "cardFetched" or "cardDiscarded" or "deckAdded" or "deckRemoved"=>("piles","deck"),
        "receivedTransform" or "cardTransformed" or "cardUpgraded" or "cardEnchanted" or "cardDamageIncrease" or
        "cardDamageDecrease" or "cardBlockIncrease" or "cardBlockDecrease" or "cardAimIncrease" or "enchantmentBlockGrowth" or
        "cardReplay" or "cardReplayDecrease" or "cardReplayed" or "cardAutoPlayed"=>("changes","cardTransformed"),
        _ when EffectMetrics.IsKeyword(key)=>("changes","cardTransformed"),
        _ when OrbChannels.IsMetric(key) || OrbProjection.Metrics.Contains(key)=>("orbs",OrbProjection.Evoke),
        "goldGained" or "goldLost" or "goldBonus" or "goldDenied" or "shopSaved" or "shopSurcharge" or "restock" or
        "restockBought" or "relicGained" or "relicRemoved" or "relicMelted" or "relicFlashes" or "potionGained" or
        "potionRefused" or "potionGuaranteed" or "potionSlotsGained" or "potionSlotsLost"=>("items","goldGained"),
        "enemyBlock" or "enemyHeal" or "stun" or "extraTurn" or "extraHit" or "extraTargets" or "extraTargetDamage" or
        "playBlocked" or "playLimitTurn" or "blockRemoved" or "powerStacksAdded" or
        "powerStacksReduced" or "forge" or "arrowShot" or "arrowImpaled" or "arrowDislodged" or "melodyCho" or
        "melodyWah" or "melodyKi"=>("combat","plays"),
        "rewardReroll" or "rewardRerolled" or "rewardOffered" or "rewardClaimed" or "freeTravel" or "eventOption" or "eventOptionUsed" or "rewardPool" or
        "rewardOdds" or "questVisit" or "roomTypeAdded" or "roomTypeRemoved" or "extraRestUsed" or "eventReplaced" or
        "treasureBlocked" or "rewardOption" or "rewardOptionUsed" or "restOption" or "restUsed" or "rewardReplacement" or
        "rewardCardReplaced" or "rewardCardAdded" or "questComplete" or "mapRoomAdded" or "mapRoomChanged" or
        "mapRoomRemoved" or "mapLinkAdded" or "mapLinkRemoved"=>("rooms","questVisit"),
        _=>("other","typeOther")
    };

    internal void OpenContributionRanking(string owner,Page destination)
    {
        overlay.Navigation.RememberReport();
        contributionOrigin="all";
        overlay.Navigation.SelectPlayer(owner);
        overlay.Navigation.SetPage(destination);
    }

    internal void OpenContributionSource(UtilitySource source,Page destination,bool rememberSource=false)
    {
        if(overlay.page!=destination || rememberSource)overlay.Navigation.RememberReport();
        if(overlay.selectedPlayer!=source.Owner)overlay.Navigation.SelectPlayer(source.Owner);
        overlay.Navigation.SetPage(destination);
        contributionTarget=source;
        overlay.DeckLinks.SelectContributionIdentity(source,null);
        overlay.showUnplayedCard=true;
        overlay.DeckLinks.revealDeckSource=true;
    }

    internal OptionButton ContributionSortPicker(string name,string selected,IEnumerable<(string Key,string Label)> choices,
        Action<string> select)
    {
        var picker=ReportSortPicker.Create(name,selected,choices,key=>{select(key);overlay.refreshRequested=true;});
        return picker;
    }

    private static readonly (string Key,string Label)[] DefaultSortChoices=
        [("", "sort.default"),("name", "sort.name")];

    internal static IEnumerable<(string Key,string Label)> DefaultSortOptions() =>
        DefaultSortChoices.Select(choice=>(choice.Key,ModText.Get(choice.Label)));

    internal static IEnumerable<T> SortReportRows<T>(IEnumerable<T> rows,string key,Func<T,string> name,Func<T,decimal?> value)
        =>key switch
        {
            ""=>rows,
            "name"=>rows.OrderBy(name,StringComparer.CurrentCulture),
            _=>rows.OrderByDescending(value)
        };

    private static decimal? ContributionSortValue(decimal amount,bool rate,int? turns)
        =>rate?CardPerformance.Rate(amount,turns):amount;

    internal static string FormatContributionAmount(string metric,decimal amount,bool rate,int? turns)
        =>rate?RateText(metric,amount,turns):UtilityAmount(metric,amount);

    private static string BlockHint(IReadOnlyList<ContributionSource> rows,bool rate,int? turns)
    {
        if(rate && turns is not >0)return RateHint(turns);
        var lines=new List<string>();
        void Part(string label,decimal amount)
        {
            if(amount!=0)lines.Add(label+"  "+N(rate?amount/turns!.Value:amount));
        }
        Part(GameLabels.BlockGained,rows.Sum(r=>r.Block.Gained-r.Block.Bonus));
        Part(ModText.Get("block.part.bonus",GameLabels.Block),rows.Sum(r=>r.Block.Bonus));
        Part(GameLabels.SummonAmount,rows.Sum(r=>r.Block.Summoned));
        Part(ModText.Get("metric.damagePrevented"),rows.Sum(r=>r.Block.Prevented));
        Part(ModText.Get("block.part.sacrificed"),-rows.Sum(r=>r.Block.Sacrificed));
        return string.Join("\n",lines);
    }

    private static List<(string Kind,string Name,string Value)> BlockBadges(List<BattleReport> battles,ContributionSource row,
        bool rate=false,int? turns=null)
    {
        var block=row.Block;
        var values=new List<(string Kind,decimal Amount)>();
        if(block.HasTotal)values.Add((BlockContribution.Total,block.Equivalent));
        if(block.Gained>0)values.Add(("blockGained",block.Gained));
        if(block.Absorbed>0)values.Add(("blockAbsorbed",block.Absorbed));
        if(block.Summoned+row.ExtraHealing>0)values.Add(("summon",block.Summoned+row.ExtraHealing));
        if(block.Prevented>0)values.Add(("damagePrevented",block.Prevented));
        if(block.Sacrificed>0)values.Add(("summonLost",block.Sacrificed));
        if(values.Count==0)
            values.AddRange(UtilityProjection.Metrics(row.Totals.Keys).Distinct()
                .Where(kind=>MetricPage(kind)==Page.Block && row.Totals.GetValueOrDefault(kind)!=0)
                .Take(2).Select(kind=>(kind,row.Totals[kind])));
        return values.Select(metric=>(metric.Kind,UtilityMetricName(metric.Kind,battles,row.Source),
            FormatContributionAmount(metric.Kind,metric.Amount,rate,turns))).ToList();
    }

    internal sealed record ContributionSource(UtilitySource Source,DeckContributions? Card,List<UtilityEffect> Effects,
        Dictionary<string,decimal> Totals)
    {
        internal List<ContributionSource>? Family {get;init;}
        internal SourceResults? Results {get;init;}
        internal string? ReceivedBy {get;init;}
        internal CommandReport? Commands {get;init;}
        internal bool Credit {get;init;}
        internal decimal ExtraHealing {get;init;}
        internal BlockContribution Block {get;init;}=BlockContribution.For(Source,Effects,Totals);
        internal List<CardPerformance.PlayedSource>? SharedSources {get;init;}
        internal CardBreakdown? Damage {get; init;}
        internal (decimal Direct,decimal Bonus) RelicDamage {get; init;}
        internal decimal Dealt=>Results!=null?Totals.GetValueOrDefault("damage"):
            Card?.TotalDamage??Damage?.Total??RelicDamage.Direct;
        internal decimal DoomStacks=>Totals.GetValueOrDefault(EffectMetrics.DoomStacks);
        internal decimal Provided=>Damage?.Provided??RelicDamage.Bonus;
        internal IEnumerable<KeyValuePair<string,decimal>> OutcomeBonuses=>
            Totals.Where(pair=>pair.Value!=0 && GeneratedOutcomes.OriginalMetric(pair.Key)=="bonus");
    }

    internal static ContributionSource CardSource(string owner,DeckContributions card)=>
        new(UtilitySource.For(owner,card.Row.CardId,card.Row),card,card.Effects,card.Totals)
            {Damage=CardBreakdown.ForDeck(owner,card)};

    internal List<ContributionSource> ContributionSources(List<BattleReport> battles,string owner)
    {
        var cards=overlay.reports.Contributions(battles,owner,splitGeneratedBySource:true);
        if(overlay.showUnplayedCard && overlay.DeckLinks.deckSourceVisibleOnly && overlay.DeckLinks.deckSourcePlayer==owner &&
            overlay.DeckLinks.deckSource?.Row is {Origin:"generated",GenerationSource:""} tile && overlay.DeckLinks.deckSourceRange.SequenceEqual(battles.Select(b=>b.Id)))
        {
            // Keep a deck tile's aggregate when the link represents more than one source.
            var matches=cards.Where(c=>c.Row.Origin==tile.Origin && c.Row.GeneratedCreator==tile.GeneratedCreator &&
                CardIdentity.SameDefinition(tile,c.Row)).ToList();
            if(matches.Count==1)overlay.DeckLinks.deckSource=matches[0];
            else if(matches.Count>1)
            {
                var aggregate=overlay.reports.Contributions(battles,owner,visibleDeckOnly:true).Find(c=>
                    c.Row.Origin==tile.Origin && c.Row.GeneratedCreator==tile.GeneratedCreator && CardIdentity.SameDefinition(tile,c.Row));
                if(aggregate!=null)
                {
                    cards.RemoveAll(matches.Contains);
                    cards.Add(aggregate);
                }
            }
        }
        overlay.DeckLinks.RefreshDeckSource(battles,cards);
        if(overlay.DeckLinks.deckSource is {} focused)
        {
            int index=cards.FindIndex(c=>DamageDefinition(c.Row)==DamageDefinition(focused.Row));
            if(index>=0)cards[index]=focused;
            else cards.Add(focused);
        }
        var rows=cards.Select(card=>CardSource(owner,card)).ToList();
        var cardIds=rows.Select(row=>row.Source.Id).ToHashSet();
        var assigned=cards.SelectMany(card=>card.Effects).ToHashSet();
        var effects=(cards.FirstOrDefault()?.RangeEffects ?? overlay.reports.Effects(battles,owner))
            .Where(effect=>!assigned.Contains(effect)).ToLookup(effect=>effect.Source);
        var relicDamage=RelicPage.DamageRelicTotals(battles,owner);
        var damageSources=battles.SelectMany(battle=>battle.Entries.Where(e=>e.PlayerId==owner &&
            e.Metric is "damage" or "bonus" or "triggeredDamage").Select(e=>new UtilitySource(owner,
                RelicProjection.Id(battle,owner,e.Source)??CardBreakdown.CardSource(battle,owner,e.Source))));
        var sources=effects.Select(group=>group.Key)
            .Concat(damageSources.Where(source=>source.Id.Length>0 && !cardIds.Contains(source.Id)))
            .Concat(relicDamage.Keys.Select(id=>new UtilitySource(owner,id)));
        foreach(var source in sources.Distinct())
        {
            var recorded=effects[source].ToList();
            var relic=relicDamage.GetValueOrDefault(source.Id);
            var damage=relic==default && !cardIds.Contains(source.Id)
                ?CardBreakdown.ForBattles(owner,source.Id,battles):null;
            var extra=ContributionTrend.AdditionalDamage(source,null,recorded).ToList();
            if(damage!=null)damage.AddOutcomes(extra);
            else relic.Direct+=extra.Sum(e=>e.Amount);
            rows.Add(new(source,null,recorded,OrbProjection.Totals(recorded))
            {
                Damage=damage,RelicDamage=relic,
                SharedSources=CardPerformance.SharedBlockSources(source,recorded,cards)
            });
        }
        if(CommandReport.Read(battles,owner,cards,overlay.Rooms.EffectRooms(battles).Select(s=>(s.Node.Floor,s.Room)),
            overlay.scope==Scope.Run?RunEnd:null) is {} commands &&
            (commands.HasResults || contributionTarget?.Id==CommandSource.Id || selectedUtilitySource?.Id==CommandSource.Id))
        {
            var totals=OrbProjection.Totals(commands.Effects);
            rows.Add(new(new(owner,CommandSource.Id),null,commands.Effects,totals)
            {
                Commands=commands,RelicDamage=(commands.Hits.Sum(h=>h.Direct),commands.Hits.Sum(h=>h.Extra))
            });
        }
        return ProjectSources(battles,owner,cards,rows);
    }

    internal static DamageVariant? ContributionDefinition(ContributionSource? row)=>
        row?.Card is {} card?DamageDefinition(card.Row):null;

    private ContributionSource? SelectedContribution(List<List<ContributionSource>> groups,List<ContributionSource> all)
    {
        var rows=groups.SelectMany(group=>group);
        if(overlay.DeckLinks.deckSource!=null && all.Find(row=>ReferenceEquals(row.Card,overlay.DeckLinks.deckSource)) is {} deck)return deck;
        if(selectedFamily is {} family)
        {
            var members=rows.Where(family.Contains).ToList();
            if(members.Count>1)return CombinedSource(members);
            selectedFamily=null;
            if(members.Count==1)return members[0];
        }
        if(selectedDamageVariant!=null && all.Find(row=>ContributionDefinition(row)==selectedDamageVariant) is {} exact)
            return exact;
        if(selectedUtilitySource is {} source &&
            (rows.FirstOrDefault(row=>row.Source==source)??all.Find(row=>row.Source==source)) is {} selected)return selected;
        if(rows.FirstOrDefault(row=>row.Source.Id==selectedCard) is {} match)return match;
        var first=groups.FirstOrDefault();
        return first is {Count:>1}?CombinedSource(first):first?.FirstOrDefault();
    }

    private static (string Key,string Label)[] ContributionMetrics() =>
    [
        ("damage",GameLabels.Damage),("bonus",ModText.Get("sort.provided")),
        (BlockContribution.Total,MetricName(BlockContribution.Total)),
        ("blockGained",GameLabels.BlockGained),("blockAbsorbed",BlockMetricName("blockAbsorbed")),
        ("plays",ModText.Get("sort.plays"))
    ];

    private static decimal ContributionAmount(ContributionSource row,string metric)=>metric switch
    {
        "damage"=>row.Dealt,
        "bonus"=>row.Provided,
        "summon"=>row.Block.Summoned+row.ExtraHealing,
        "plays"=>row.Card?.Row.Plays??0,
        _=>row.Block.Amount(metric)??row.Totals.GetValueOrDefault(metric)
    };

    internal void DrawCardComparison(List<BattleReport> battles,string owner,List<ContributionSource> sources,
        VBoxContainer? deckHost=null,List<DeckCardRow>? picked=null)
    {
        var host=deckHost??overlay.content;
        var menu=RoomPage.RoomMenu(host,"CardCompareMode");
        RoomPage.RoomMenuButton(menu,"CompareCardActs",ModText.Get("compare.acts"),false,()=>overlay.Acts.OpenActs(cards:true));
        if(deckHost==null && overlay.Acts.comparisonCards!=null)
            RoomPage.RoomMenuButton(menu,"CompareAllCards",ModText.Get("compare.all"),false,()=>{overlay.Acts.comparisonCards=null;overlay.refreshRequested=true;});
        var eligible=overlay.Acts.ComparisonSources(battles,owner,sources,picked);
        if(eligible.Count>0 && eligible[0].Results==null)
            ProjectSources(battles,owner,eligible.Select(r=>r.Card!).ToList(),eligible,selectedOnly:true);

        var cards=eligible
            .Select((row,index)=>
            {
                var face=row.Card!.Row;
                string source=face.GenerationSource.Length>0?Display(battles,owner,face.GenerationSource):"";
                return (Key:index.ToString(),Row:row,Name:ContributionName(battles,row),
                    Detail:GeneratedContributionHint(source,face),Turns:ContributionRate(battles,row).Turns);
            })
            .ToDictionary(card=>card.Key);
        if(cards.Count==0){Text(host,ModText.Get("utility.noPlaysOrUtilityEffectsRecorded"),true);return;}

        ChartData Query(string metric,string axis)
        {
            bool rate=overlay.preferences.ShowTurnRates && metric!="plays";
            var points=cards.Values.Select(card=>new ChartPoint(card.Key,card.Name,RankedValue([card.Row],metric),
                card.Detail,Weight:card.Turns))
                .OrderByDescending(p=>p.Value is {} n?ContributionSortValue(n,rate,p.Weight):null)
                .ThenBy(p=>p.Label,StringComparer.CurrentCulture).ToList();
            return new(points,Weighted:rate);
        }
        var chart=ComparisonChart(battles,owner,"cardComparison","chart.cards",Query,
            key=>ReportPalette.TriggerSource(cards[key].Row.Source.Id));
        chart.Canvas.PointSelected+=p=>overlay.DeckLinks.FocusContributionCard(cards[p.Key].Row.Card!,Page.Contributions,
            visibleDeckOnly:picked!=null || overlay.Acts.comparisonCards!=null);
        chart.SizeFlagsVertical=Control.SizeFlags.ExpandFill;
        host.AddChild(chart);
    }

    internal ChartPanel ComparisonChart(List<BattleReport> battles,string owner,string key,string axis,Func<string,string,ChartData> query,
        Func<string,Color> color,bool fitColumn=false)
    {
        var metrics=ContributionMetrics().Select(m=>new ReportChart.Choice(m.Key,m.Label,UtilityMetricIcon(m.Key,battles,owner))).ToList();
        return ReportChart.Create(metrics,[new(axis=="chart.cards"?"cards":"sources",ModText.Get(axis),UtilityMetricIcon("cards",battles,owner),Categorical:true)],
            query,N,TrendState(key,ChartKind.Bars),allowBoxplot:false,categoryColor:color,fitColumn:fitColumn);
    }

    internal void DrawCombinedContributions(List<BattleReport> battles,List<StatEntry> entries,List<ContributionSource> all)
    {
        if(overlay.selectedPlayer is not {} owner)return;
        var rows=all.Where(row=>
            overlay.DeckLinks.deckSource!=null && ReferenceEquals(row.Card,overlay.DeckLinks.deckSource) || row.Totals.Any(metric=>metric.Value!=0) ||
            row.Card?.Row.Plays>0 || row.Card?.Row.TemporaryCopies?.Count>0 || contributionOrigin=="console" && row.Card?.Row.Count>0 ||
            row.Dealt>0 || row.Provided>0 || row.Commands!=null || row.Source==contributionTarget).ToList();
        bool canHold=all.Any(r=>r.Card?.Row.TracksTurns==true);
        bool canPlay=all.Any(r=>r.Card!=null);
        if(IsAverage(combinedSort) && (!canPlay || (!canHold && combinedSort.StartsWith("held",StringComparison.Ordinal))))
            combinedSort="damage";
        var sort=ContributionSortPicker("ContributionSort",combinedSort,DefaultSortOptions().Concat(ContributionMetrics())
            .Concat(AverageSorts.Where(k=>canPlay && (canHold || k.StartsWith("each",StringComparison.Ordinal)))
                .Select(key=>(key,ModText.Get("origin."+key)))),key=>combinedSort=key);
        if(IsAverage(combinedSort))
        {
            ReportHints.Set(sort,ModText.Get(combinedSort.StartsWith("each",StringComparison.Ordinal)?"origin.perPlayHint":"origin.turnHint"));
            rows.RemoveAll(r=>r.Card==null || (combinedSort.StartsWith("held",StringComparison.Ordinal) &&
                !r.Card.Row.TracksTurns));
        }

        var groups=overlay.CardDetails.RankedFamilies(battles,all,rows,combinedSort);
        var selected=SelectedContribution(groups,rows);
        decimal peak=RankedMetric(combinedSort)=="damage"
            ?groups.Max(group=>RankAmount(battles,group,combinedSort))??0:0;
        var (left,right,trends)=SourceColumns();
        if(SourceRanking(left,()=>combinedSort is "" or "name" or "damage"?"totalDamage":combinedSort,sort) is {} host)
        {
            host.Name="ContributionRanking";
            overlay.CardDetails.DrawRankedFamilies(host,groups,battles,selected,DrawRow,peak);
            if(rows.Count==0)Text(host,ModText.Get("utility.noPlaysOrUtilityEffectsRecorded"),true);
        }
        if(contributionOrigin=="all" && !IsAverage(combinedSort))overlay.Rooms.DrawRangeRoomCards(left,battles,owner);
        if(selected!=null)DrawContributionDetails(right,battles,entries,selected,trends);

        Button DrawRow(VBoxContainer list,ContributionSource row)
        {
            var (rate,turns)=ContributionRate(battles,row);
            return RankingRow(list,battles,row,Page.Contributions,row==selected,rate,turns,peak:peak).Action;
        }
    }

    internal string ContributionName(List<BattleReport> battles,ContributionSource row,bool withBadges=false) =>
        row.Family is {} family?FamilyTitle(battles,family).Text:
        row.Source.Id==SourceResults.NaturalDraw?ModText.Get("source.naturalDraw"):
        row.ReceivedBy!=null?Display(battles,row.Source.Owner,row.Source.Id):
        !SourceIdentity.Known(row.Source.Id)?ModText.Get(row.Effects.Count>0 && row.Dealt==0 &&
            row.Effects.All(e=>e.Generated!=null)?"cardEvents.generatorUnrecorded":"common.unknownSource"):
        row.Card is {} card?DamageName(battles,row.Source.Id,card.Row)+CardQualifier(card.Row,withBadges):UtilityName(battles,row.Source)+
            (row.SharedSources is {Count:>0}?"  "+ModText.Get("origin.combined"):"");

    internal static CardType? SpecialContributionType(string id,DeckCardSnapshot? face)
    {
        if(!id.StartsWith("CARD.",StringComparison.OrdinalIgnoreCase) && face==null)return null;
        if(!Enum.TryParse<CardType>(face?.Type,true,out var type) || type==CardType.None)
            type=face?.ExternalModel!=true && RoomPage.RoomModel(id) is CardModel model?model.Type:CardType.None;
        return type is CardType.Curse or CardType.Status?type:null;
    }

    internal void DrawContributionCardGroups<T>(VBoxContainer host,IEnumerable<T> rows,Func<T,CardType?> type,
        Func<T,bool> selected,Action<VBoxContainer,T> draw)
    {
        foreach(var group in rows.GroupBy(type).OrderBy(group=>group.Key==null?0:group.Key==CardType.Curse?1:2))
        {
            if(group.Key is not {} special)
            {
                foreach(var row in group)draw(host,row);
                continue;
            }
            string key="contributionType:"+overlay.page+":"+special;
            if(overlay.DeckLinks.revealDeckSource && group.Any(selected))contributionTypeFolds[key]=true;
            overlay.Section(host,key,DeckView.TypeLabel(special.ToString()),list=>
            {
                foreach(var row in group)draw(list,row);
            },viewState:contributionTypeFolds);
        }
    }

    private static string GeneratedContributionHint(string hint,DeckCardRow? row)=>
        row?.FromConsole==true?CardEventGroups.Join(hint,ModText.Get("origin.console")):
        row?.Origin is "combatAdded" or "combatTransform"?CardEventGroups.Join(hint,ModText.Get("origin."+row.Origin)):
        row?.Origin=="generated"?CardEventGroups.Join(hint,GameLabels.CardsGenerated):hint;

    internal (bool Rate,int? Turns) ContributionRate(List<BattleReport> battles,ContributionSource row)
    {
        if(!overlay.preferences.ShowTurnRates)return (false,null);
        if(row.Card is {} card)return (true,overlay.CardTurns(battles,card.Row));
        if(row.Family is {} group)return (true,FamilyTurns(battles,group));
        if(overlay.rateRangeIncomplete)return (true,null);
        return (true,RelicProjection.RangeId(battles,row.Source.Owner,row.Source.Id) is {} relic
            ?RelicProjection.HeldTurns(battles,row.Source.Owner,relic):overlay.reports.TeamTurns(battles));
    }

    private void SelectContributionSource(ContributionSource row,bool refresh=true,FamilyChoice? family=null)
    {
        if(family!=null || !ReferenceEquals(overlay.DeckLinks.deckSource,row.Card))overlay.DeckLinks.deckSource=null;
        overlay.DeckLinks.SelectContributionIdentity(row.Source,row.Card);
        selectedFamily=family;
        if(overlay.DeckLinks.deckSource!=null && ReferenceEquals(overlay.DeckLinks.deckSource,row.Card))overlay.DeckLinks.deckSourceManualPick=true;
        if(refresh)overlay.refreshRequested=true;
    }

    private static List<(string Kind,string Name,string Value)> ContributionBadges(List<BattleReport> battles,
        ContributionSource row,Page category,bool rate=false,int? turns=null)
    {
        if(category==Page.Block)return BlockBadges(battles,row,rate,turns);
        if(category==Page.Utility)return UtilityContributionBadges(battles,row,rate,turns).ToList();
        string Value(string kind,decimal amount)=>FormatContributionAmount(kind,amount,rate,turns);
        var damage=row.Damage is {} breakdown?DamageSummary(breakdown,amount=>Value("damage",amount)):[];
        if(row.Card is {ExtraTriggerCount:>0} extra)
        {
            damage.Add(("extraTriggers",ModText.Get("damage.extraTriggers"),Value("extraTriggers",extra.ExtraTriggerCount)));
            if(extra.AllyTriggerDamage!=0 && battles.Any(b=>b.Players.Count>1))
            {
                string effectName=extra.ExtraTriggerEffect is {Length:>0} effect
                    ?Display(battles,row.Source.Owner,effect):ModText.Get("terms.statusEffects");
                damage.Add(("allyTriggerDamage",ModText.Get("damage.allyTriggerDamage",effectName),extra.AllyTriggerDamage is {} ally
                    ?Value("allyTriggerDamage",ally):ModText.Get("follow.unknown")));
            }
        }
        if(row.RelicDamage.Direct>0)damage.Add(("damage",GameLabels.Damage,Value("damage",row.RelicDamage.Direct)));
        if(row.RelicDamage.Bonus>0)damage.Add(("bonus",ModText.Get("sort.provided"),Value("bonus",row.RelicDamage.Bonus)));
        if(row.Results!=null)
        {
            if(row.Credit && row.Dealt==row.Provided)damage.RemoveAll(b=>b.Kind=="bonus");
            if(row.Damage?.Total!=row.Dealt)
            {
                damage.RemoveAll(b=>b.Kind=="damage");
                if(row.Dealt>0)damage.Insert(0,("damage",ViewName(row.Credit),Value("damage",row.Dealt)));
            }
        }
        else foreach(var (key,amount) in row.OutcomeBonuses)damage.Add((key,MetricName(key),Value(key,amount)));
        for(int i=0;i<damage.Count;i++)
        {
            var (kind,name,value)=damage[i];
            damage[i]=(kind,name,SummaryValue(kind,value,rate));
        }
        return damage;
    }

}
