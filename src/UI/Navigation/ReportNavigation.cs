using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class ReportNavigation(CombatReportOverlay overlay)
{
    private static readonly Page[] MainPages=
        [Page.Overview,Page.Contributions,Page.TeamSupport,Page.Relics,Page.Potions,Page.Deck,Page.Acts,Page.Accolades,Page.History,Page.Settings];

    internal string PageName(Page value) => value switch
    {
        Page.Overview => ModText.Get("navigation.overview"),
        Page.Acts => ModText.Get("compare.acts"),
        Page.Accolades => ModText.Get("accolade.tab"),
        Page.Contributions => ModText.Get("navigation.contributions"),
        Page.CardComparison => ModText.Get("navigation.cardComparison"),
        Page.Damage => GameLabels.Damage,
        Page.Block => GameLabels.Block,
        Page.Utility => ModText.Get("navigation.otherUtility"),
        Page.TeamSupport => ModText.Get("navigation.teamSupport"),
        Page.Relics => GameLabels.NativeTerm("gameplay_ui", "MULTIPLAYER_EXPANDED_STATE.relicHeader"),
        Page.Potions => ModText.Get("potions.title"),
        Page.History => GameLabels.NativeTerm("main_menu_ui", "RUN_HISTORY.title"),
        Page.Settings => ModText.Get("settings.title"),
        _ => GameLabels.Deck
    };

    internal void InitializePageNavigation()
    {
        var navigationLine = new HFlowContainer {Name="Navigation",Alignment=FlowContainer.AlignmentMode.End};
        navigationLine.AddThemeConstantOverride("h_separation",16);
        overlay.body.AddChild(navigationLine);
        var pages=new HFlowContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        pages.AddThemeConstantOverride("h_separation",6);
        pages.AddThemeConstantOverride("v_separation",3);
        navigationLine.AddChild(pages);
        navigationLine.AddChild(overlay.CreateRateSwitch());
        var tools=new HBoxContainer {Name="ReportTools",SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
        tools.AddThemeConstantOverride("separation",16);
        navigationLine.AddChild(tools);
        var windows=new HBoxContainer {Name="HudWindowControls",SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
        windows.AddThemeConstantOverride("separation",4);
        tools.AddChild(windows);
        overlay.Settings.InitializeWindowSwitches();
        foreach(var toggle in new[]{overlay.Rankings.miniToggle,overlay.LiveCards.deckWindowToggle,overlay.Roster.statusToggle})
        {
            HudWorkspace.StylePaneIcon(toggle);
            toggle.CustomMinimumSize=new(42,36);
            toggle.AddThemeFontSizeOverride("font_size",18);
            windows.AddChild(toggle);
        }
        foreach(Page value in MainPages)
        {
            var tab=ReportTab("Page"+value,"",()=>OpenMainPage(value),compact:false,framed:value==Page.Settings);
            if(value==Page.Settings)
            {
                tab.Icon=SettingsPage.SettingsIcon();
                tab.ExpandIcon=true;
                tab.IconAlignment=HorizontalAlignment.Center;
                tab.CustomMinimumSize=new Vector2(44,40);
                tab.AddThemeConstantOverride("icon_max_width",28);
                tools.AddChild(tab);
            }
            else pages.AddChild(tab);
            overlay.navigationTabs.Add(value,tab);
        }
    }

    internal Button ReportTab(string name,string text,Action open,bool compact,bool filter=false,bool persistent=true,bool iconOnly=false,bool framed=false)
    {
        var button=ActionButton(text,open);
        if(name.Length>0)button.Name=name;
        button.ToggleMode=true;
        if(framed)
        {
            button.ClipText=false;
            button.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            overlay.BindTheme(()=>
            {
                button.AddThemeStyleboxOverride("normal",Plate(ReportPalette.WithOpacity(ReportPalette.ButtonFace,.5f),ReportPalette.Rule,6));
                ReportIcons.Tint(button);
            });
        }
        else StyleTab(button,compact,persistent,iconOnly);
        if(filter)
        {
            button.CustomMinimumSize=new Vector2(0,32);
            button.AddThemeFontSizeOverride("font_size",18);
        }
        return button;
    }

    internal void StyleTab(Button button,bool compact,bool persistent,bool iconOnly=false)
    {
        button.ThemeTypeVariation="ReportTab";
        StyleBoxFlat Face(Color fill,Color line,int underline)
        {
            var style=new StyleBoxFlat {BgColor=fill,BorderColor=line,BorderWidthBottom=underline,
                ContentMarginLeft=iconOnly?3:compact?13:10,ContentMarginRight=iconOnly?3:compact?13:10,
                ContentMarginTop=iconOnly?2:4,ContentMarginBottom=iconOnly?3:5};
            style.SetCornerRadiusAll(compact?4:0);
            return style;
        }
        button.ClipText=false;
        button.CustomMinimumSize=iconOnly?new Vector2(31,30):new Vector2(compact?100:76,compact?38:44);
        button.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        button.AddThemeFontSizeOverride("font_size",compact?20:23);
        if(persistent)overlay.BindTheme(ApplyColors);
        else ApplyColors();

        void ApplyColors()
        {
            button.AddThemeStyleboxOverride("normal",Face(Colors.Transparent,Colors.Transparent,0));
            button.AddThemeStyleboxOverride("hover",Face(ReportPalette.Hover,ReportPalette.Rule,1));
            var active=Face(ReportPalette.Selected,ReportPalette.GoldLine,compact?1:3);
            button.AddThemeStyleboxOverride("pressed",active);
            button.AddThemeStyleboxOverride("hover_pressed",active);
            var focus=Face(Colors.Transparent,ReportPalette.GoldLine,1);
            button.AddThemeStyleboxOverride("focus",focus);
        }
    }

    internal void UpdatePageNavigation()
    {
        foreach(var (value,button) in overlay.navigationTabs)
        {
            string title=PageName(value);
            button.Text=value==Page.Settings && button.Icon!=null?"":title;
            if(value!=Page.Settings)
            {
                bool small=overlay.ReportWidth<(GameLabels.English?1810:1500);
                button.AddThemeFontSizeOverride("font_size",small?18:23);
                button.CustomMinimumSize=new(small?50:76,small?36:44);
            }
            if(value==Page.Settings)
            {
                string action=overlay.page==Page.Settings?ModText.Get("settings.back"):title;
                button.AccessibilityName=action;
                ReportHints.Set(button,action);
            }
            button.Disabled=overlay.page is Page.History or Page.Settings && overlay.History.viewedArchive==null && !HistoryPage.HasLiveReport && value is not (Page.History or Page.Settings);
            button.Visible=!button.Disabled && (value!=Page.Accolades || overlay.Accolades.AwardsEnabled);
            button.SetPressedNoSignal((!overlay.viewingRoom || HasRoomPage(overlay.page)) && (value==overlay.page || value==Page.Contributions && ContributionPage.IsContributionPage(overlay.page)));
        }
    }

    internal static void StyleRankingRow(Button row)
    {
        var normal=new StyleBoxFlat {BgColor=Colors.Transparent,
            ContentMarginLeft=12,ContentMarginRight=12,ContentMarginTop=6,ContentMarginBottom=6};
        var active=(StyleBoxFlat)normal.Duplicate();
        active.BgColor=ReportPalette.Hover;
        active.BorderWidthLeft=3;
        active.BorderColor=ReportPalette.GoldLine;
        var hover=(StyleBoxFlat)normal.Duplicate();
        hover.BgColor=ReportPalette.Hover;
        row.AddThemeStyleboxOverride("normal",normal);
        row.AddThemeStyleboxOverride("hover",hover);
        row.AddThemeStyleboxOverride("pressed",active);
        row.AddThemeStyleboxOverride("hover_pressed",active);
        foreach(string state in new[]{"font_color","font_hover_color","font_pressed_color","font_hover_pressed_color"})
            row.AddThemeColorOverride(state,ReportPalette.Ink);
        row.AddThemeFontSizeOverride("font_size",24);
        row.AddThemeConstantOverride("h_separation",16);
        row.CustomMinimumSize=new Vector2(0,58);
    }

    private void OpenMainPage(Page value)
    {
        // Only a click on the primary tab resumes a subpage. Links specify their
        // own destination and use RememberReport to restore their caller.
        if(value==Page.Acts)
        {
            overlay.Acts.OpenActs(lastCardActs??(overlay.page is Page.CardComparison or Page.Deck));
            return;
        }
        if(value!=Page.Settings)reportTrail.Clear();
        if(value==Page.Contributions)
        {
            value=lastContribution.Page;
            overlay.Contribution.effectFilter=lastContribution.Filter;
        }
        if(overlay.page==value && value is not (Page.Settings or Page.History) && !overlay.viewingRoom)
        {
            UpdatePageNavigation();
            return;
        }
        SetPage(value);
    }

    private static bool HasRoomPage(Page value)=>value is Page.Overview or Page.Relics or Page.Deck or Page.Potions or Page.Accolades;

    internal void SetPage(Page value)
    {
        if(ContributionPage.IsContributionPage(value))overlay.Contribution.OpenSourceList();
        if(value==Page.Settings)
        {
            if(overlay.page==Page.Settings)overlay.page=overlay.Settings.beforeSettings;
            else
            {
                overlay.Settings.beforeSettings=overlay.page;
                overlay.page=Page.Settings;
            }
            overlay.resetScroll=overlay.refreshRequested=true;
            return;
        }
        if(overlay.page==Page.Settings)overlay.page=overlay.Settings.beforeSettings;
        overlay.DeckLinks.deckSource=null;
        overlay.Contribution.contributionTarget=null;
        if(value==Page.History)
        {
            overlay.History.ShowArchiveList();
            return;
        }
        if(overlay.page==Page.History)
        {
            overlay.History.ReturnFromHistory(value);
            return;
        }
        if(overlay.viewingRoom && !HasRoomPage(value) && overlay.Route.stops.Count>0)
        {
            var index=overlay.Route.stops.FindIndex(s=>s.Id==(overlay.Route.pinnedStop??overlay.Route.stops[^1].Id));
            var nearest=overlay.Route.stops.Take(index+1).LastOrDefault(s=>s.BattleId.Length>0)??overlay.Route.stops.FirstOrDefault(s=>s.BattleId.Length>0);
            if(nearest!=null) overlay.Route.pinnedStop=nearest.Id;
            else overlay.scope=Scope.Run;
        }
        overlay.page=value;
        overlay.resetScroll=overlay.refreshRequested=true;
    }

    internal void SelectPlayer(string id)
    {
        if(overlay.selectedPlayer!=id)
        {
            overlay.Acts.comparisonCards=null;
            overlay.Accolades.focusedSeries=null;
        }
        overlay.Contribution.SelectPlayer(overlay.selectedPlayer!=id);
        overlay.selectedPlayer=id;
        overlay.Potion.selectedPotion=null;
        overlay.Team.supportFocus=null;
        overlay.Relic.selectedRelic=null;
        overlay.showUnplayedCard=false;
        overlay.resetScroll=overlay.refreshRequested=true;
    }

    internal void UpdateContext(List<BattleReport> range,List<PlayerReport> players)
    {
        var player=players.Find(p=>p.Id==overlay.selectedPlayer);
        overlay.playerHeading.Visible=player!=null && players.Count==1 && overlay.ReportWidth>=1100;
        if(player!=null)
        {
            overlay.playerHeading.Text=PlayerLabel(player);
            overlay.portrait.Texture=players.Count==1?overlay.CharacterPortrait(player.CharacterId):null;
        }
        overlay.portrait.Visible=player!=null && overlay.portrait.Texture!=null;
        var last=range.LastOrDefault();
        overlay.floorValue.Text=last==null?"—":RouteNavigation.FloorText(last.Floor);
        overlay.contextLabel.Text=overlay.scope==Scope.Run ? ModText.Get("navigation.run")+
            ModText.Get(range.Count == 1 ? "common.battleCount.one" : "common.battleCount.other", range.Count)
            : last!=null ? ModelLabel("ENCOUNTER",last.EncounterId,last.Name) : "";
    }

    private static string SnapshotMoment(BattleReport battle)
    {
        int round=battle.Rounds?.Select(r=>r.Number).DefaultIfEmpty(0).Max()??0;
        if(round<=0)return ModText.Get(battle.Completed?"navigation.endOfCombat":"navigation.latestRecorded");
        return ModText.Get(battle.Completed
            ?round==1?"navigation.totalTurns.one":"navigation.totalTurns.other"
            :"navigation.currentTurn",round);
    }

    internal string? expandedEncounter;
    private Button expandEnemies=null!;
    private Label enemyHealth=null!,encounterTurns=null!;

    internal void InitializeEncounterHeader(HBoxContainer row)
    {
        row.AddChild(overlay.contextLabel);
        ReportHints.WhenClipped(overlay.contextLabel);
        enemyHealth=ReportMetricBadge.Add(row,"EncounterHealth",UiTexture(OverviewPage.HeartIcon),"",18);
        encounterTurns=ReportMetricBadge.Add(row,"EncounterTurns",ReportIcons.Metric("rounds"),"",18);
        expandEnemies=ActionButton("",()=>
        {
            string id=expandEnemies.GetMeta("battle_id").AsString();
            expandedEncounter=expandedEncounter==id?null:id;
            overlay.refreshRequested=true;
        });
        expandEnemies.Name="ExpandEnemies";
        expandEnemies.Flat=true;
        expandEnemies.ClipText=false;
        row.AddChild(expandEnemies);
        row.AddChild(new Control {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill});
    }

    internal void UpdateEncounterHeader(BattleReport? battle)
    {
        bool single=battle?.Enemies.Count==1;
        bool multiple=battle?.Enemies.Count>1;
        bool show=multiple && overlay.Overview.SplitOverview && expandedEncounter==battle!.Id;
        overlay.enemyContext.Visible=show && !(overlay.page==Page.Overview && overlay.Overview.showBattleRewards);
        expandEnemies.Visible=multiple && overlay.Overview.SplitOverview && !(overlay.page==Page.Overview && overlay.Overview.showBattleRewards);
        enemyHealth.GetParent<Control>().Visible=single && overlay.Overview.SplitOverview && !(overlay.page==Page.Overview && overlay.Overview.showBattleRewards);
        encounterTurns.GetParent<Control>().Visible=battle!=null && overlay.ReportWidth>=930;
        if(battle==null){ReportHints.Set(overlay.contextLabel,"");return;}
        string names=EnemyVitalsText.ForBattle(battle);
        if(single)
        {
            var enemy=battle.Enemies[0];
            enemyHealth.Text=EnemyVitalsText.Health(battle,enemy);
        }
        if(multiple)
        {
            expandEnemies.SetMeta("battle_id",battle.Id);
            expandEnemies.Text=GameLabels.Enemies+" "+battle.Enemies.Count+(show?" ▴":" ▾");
            expandEnemies.AccessibilityName=GameLabels.Enemies;
            if(show)overlay.enemyContext.Text=names;
        }
        encounterTurns.Text=SnapshotMoment(battle);
        bool visible=overlay.enemyContext.Visible || single && enemyHealth.GetParent<Control>().Visible &&
            overlay.contextLabel.Text==EnemyVitalsText.Name(battle,battle.Enemies[0]);
        ReportHints.Set(overlay.contextLabel,visible?"":names);
    }
}
