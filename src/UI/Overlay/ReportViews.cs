using CombatStatistics.Application.Reports;
using CombatStatistics.Game;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Platform;

namespace CombatStatistics.UI;

public sealed partial class CombatReportOverlay
{
    internal enum Scope { Floor, Act, Run, Rooms }
    internal Scope scope;
    internal enum Page { Overview, Contributions, Damage, Block, Utility, TeamSupport, Relics, Potions, Deck, History, Settings, CardComparison, Accolades, Acts }
    internal Page page;
    internal readonly Dictionary<Page,Button> navigationTabs = new();
    private readonly Dictionary<string,int> reportSeats=new();
    internal readonly TextureRect portrait = new() { CustomMinimumSize=new Vector2(46,46),
        ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize, StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered };
    internal readonly Label playerHeading = new();
    internal readonly Label contextLabel = new() { Name="RouteContext", SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin,
        TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis };
    internal readonly Label enemyContext = new() {Name="EncounterEnemies",Visible=false,
        AutowrapMode=TextServer.AutowrapMode.WordSmart,MouseFilter=Control.MouseFilterEnum.Ignore};
    internal DeckView? deck;
    internal bool showUnplayedCard;
    internal bool viewingRoom;

    internal readonly HBoxContainer scopeTabs = new() {Name="ScopeTabs",SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
    internal readonly ScrollContainer scroll = new();
    internal readonly VBoxContainer content = new() { Name="ReportContent", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        SizeFlagsVertical=Control.SizeFlags.ExpandFill };
    internal ScrollContainer? leftScroll,rightScroll,chartScroll;
    internal string? selectedPlayer;
    internal Action? pendingDetailRefresh;
    internal bool refreshRequested = true;
    private ulong nextRefresh;
    internal int renderId;
    internal bool resetScroll;
    private readonly Dictionary<string,Texture2D?> artwork = new();
    internal IReadOnlyList<BattleReport>? displayedHistory;
    private void InitializeReport()
    {
        playerPicker.GetPopup().Theme=reportTheme;
        Navigation.InitializePageNavigation();
        var scopeSelection=new ButtonGroup {AllowUnpress=false};
        foreach (Scope tab in new[]{Scope.Act,Scope.Run})
        {
            var button=Navigation.ReportTab("Scope"+tab,"",() =>
            {
                if(scope==tab && !Route.GroupSelected)return;
                scope = tab;
                Route.selectedEncounterGroup=null;
                Contribution.selectedHit=0;
                showUnplayedCard=false;
                resetScroll = true;
                refreshRequested = true;
            },compact:true,filter:true);
            button.ButtonGroup=scopeSelection;
            scopeTabs.AddChild(button);
        }
        var divider = new ColorRect { CustomMinimumSize=new Vector2(0,1),
            MouseFilter=Control.MouseFilterEnum.Ignore };
        BindTheme(()=>divider.Color=ReportPalette.Rule);
        body.AddChild(divider);
        var filters = new HBoxContainer {Name="Filters"};
        filters.AddThemeConstantOverride("separation",12);
        body.AddChild(filters);
        Navigation.InitializeReportBack(filters);
        filters.AddChild(portrait);
        filters.AddChild(playerHeading);
        filters.AddChild(Accolades.soloAwardHost);
        playerHeading.AddThemeFontSizeOverride("font_size",24);

        Navigation.InitializeEncounterHeader(filters);
        Overview.InitializeVitals(filters);
        BindTheme(()=>contextLabel.AddThemeColorOverride("font_color",ReportPalette.Muted));
        enemyContext.AddThemeFontSizeOverride("font_size",18);
        BindTheme(()=>enemyContext.AddThemeColorOverride("font_color",ReportPalette.Muted));
        body.AddChild(enemyContext);
        Route.InitializeEncounterFilters();
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.VerticalScrollMode = ScrollContainer.ScrollMode.Auto;
        scroll.Name="ReportScroll";
        scroll.SizeFlagsVertical=Control.SizeFlags.ExpandFill;
        History.archiveMenu.AddThemeConstantOverride("h_separation",8);
        body.AddChild(History.archiveMenu);
        body.AddChild(scroll);
        scroll.AddChild(content);
        History.InitializeArchiveManagement();
        deck = new DeckView(DeckLinks.OpenDeckSource, reports, () => refreshRequested=true,DeckLinks.SetDeckDisplay);
        deck.AwardBadge=(awards,open,width)=>Accolades.AwardBadge(awards,open,width);
        BindTheme(deck.RefreshTheme);
        body.AddChild(deck.Root);
        deck.Root.Visible=false;
        Route.InitializeRouteStrip();
    }

    internal bool PickerIsOpen() => ReportSortPicker.IsOpen(tree) || (deck?.SortOpen ?? false) || playerPicker.GetPopup().Visible ||
        Settings.ColorPickerOpen;

    private void ConfigureControlTheme()
    {
        ReportSwitch.ConfigureTheme(reportTheme);
        var field=Plate(ReportPalette.Paper,ReportPalette.Rule,5);
        var hover=Plate(ReportPalette.Hover,ReportPalette.GoldLine,5);
        var active=Plate(ReportPalette.Selected,ReportPalette.GoldLine,5);
        reportTheme.SetStylebox("normal","OptionButton",field);
        reportTheme.SetStylebox("hover","OptionButton",hover);
        reportTheme.SetStylebox("pressed","OptionButton",active);
        reportTheme.SetStylebox("hover_pressed","OptionButton",active);
        reportTheme.SetStylebox("normal","LineEdit",field);
        reportTheme.SetStylebox("read_only","LineEdit",Plate(ReportPalette.MidBackground,ReportPalette.Rule,5));
        var inputFocus=Plate(Colors.Transparent,ReportPalette.GoldLine,5);
        inputFocus.DrawCenter=false;
        inputFocus.SetBorderWidthAll(2);
        reportTheme.SetStylebox("focus","LineEdit",inputFocus);
        foreach(string color in new[]{"font_color","font_selected_color","caret_color"})
            reportTheme.SetColor(color,"LineEdit",ReportPalette.Ink);
        reportTheme.SetColor("font_uneditable_color","LineEdit",ReportPalette.Muted);
        reportTheme.SetColor("font_placeholder_color","LineEdit",ReportPalette.Muted);
        reportTheme.SetColor("selection_color","LineEdit",ReportPalette.Selected);
        reportTheme.SetTypeVariation("HudPicker","OptionButton");
        reportTheme.SetTypeVariation("ReportTab","Button");
        foreach(string state in new[]{"font_color","font_hover_color","font_pressed_color","font_hover_pressed_color","font_focus_color"})
        {
            reportTheme.SetColor(state,"OptionButton",ReportPalette.Ink);
            reportTheme.SetColor(state,"HudPicker",ReportPalette.Accent);
            reportTheme.SetColor(state,"ReportTab",state=="font_color"?ReportPalette.Muted:ReportPalette.Ink);
        }
        reportTheme.SetConstant("modulate_arrow","OptionButton",1);
        reportTheme.SetStylebox("panel","PopupMenu",field);
        reportTheme.SetStylebox("hover","PopupMenu",active);
        reportTheme.SetColor("font_color","PopupMenu",ReportPalette.Ink);
        reportTheme.SetColor("font_hover_color","PopupMenu",ReportPalette.Ink);
        reportTheme.SetColor("font_disabled_color","PopupMenu",ReportPalette.Muted);
        reportTheme.SetColor("font_separator_color","PopupMenu",ReportPalette.Muted);
        reportTheme.SetStylebox("panel","TooltipPanel",field);
        reportTheme.SetColor("font_color","TooltipLabel",ReportPalette.Ink);

        StyleBoxFlat ScrollStyle(Color color)
        {
            var style=new StyleBoxFlat {BgColor=color,ContentMarginLeft=5,ContentMarginRight=5,
                ContentMarginTop=5,ContentMarginBottom=5};
            style.SetCornerRadiusAll(5);
            return style;
        }
        var track=ScrollStyle(ReportPalette.Track);
        var thumb=ScrollStyle(ReportPalette.ScrollThumb);
        var highlighted=ScrollStyle(ReportPalette.GoldLine);
        var pressed=ScrollStyle(ReportPalette.Accent);
        var sliderTrack=ScrollStyle(ReportPalette.Track);
        var sliderFill=ScrollStyle(ReportPalette.Accent);
        foreach(var bar in new[]{sliderTrack,sliderFill})bar.ContentMarginTop=bar.ContentMarginBottom=2;
        reportTheme.SetStylebox("slider","HSlider",sliderTrack);
        reportTheme.SetStylebox("grabber_area","HSlider",sliderFill);
        reportTheme.SetStylebox("grabber_area_highlight","HSlider",sliderFill);
        using(var dot=new Image())
        {
            dot.LoadSvgFromString($"""<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16"><circle cx="8" cy="8" r="6.5" fill="#{ReportPalette.Paper.ToHtml(false)}" stroke="#{ReportPalette.Accent.ToHtml(false)}" stroke-width="2"/></svg>""");
            var marker=ImageTexture.CreateFromImage(dot);
            foreach(string key in new[]{"grabber","grabber_highlight"})reportTheme.SetIcon(key,"HSlider",marker);
        }
        foreach(string type in new[]{"HScrollBar","VScrollBar"})
        {
            reportTheme.SetStylebox("scroll",type,track);
            reportTheme.SetStylebox("scroll_focus",type,track);
            reportTheme.SetStylebox("grabber",type,thumb);
            reportTheme.SetStylebox("grabber_highlight",type,highlighted);
            reportTheme.SetStylebox("grabber_pressed",type,pressed);
        }
    }

    internal static Button ActionButton(string text, Action? action=null, bool clipText=true)
    {
        var b = new Button { Text = text, ClipText = clipText };
        if(action!=null)b.Pressed += action;
        return b;
    }

    internal static string N(decimal n) => n is >0 and <.005m?"<0.01":n.ToString("0.##",CultureInfo.InvariantCulture);

    internal static string ModelLabel(string category, string modelId, string fallback)
    {
        if (string.IsNullOrEmpty(modelId)) return fallback;
        string id = modelId.Contains('.') || modelId.Contains(':') ? modelId : category + "." + modelId;
        if(id==EnemyReport.TestSubject)
        {
            // The monster template needs this fight's number. Route-only records lack it.
            int marker=fallback.LastIndexOf("#C",StringComparison.Ordinal);
            if(marker>=0 && int.TryParse(fallback.AsSpan(marker+2),out int count))
                return GameLabels.TryNativeTerm("monsters","TEST_SUBJECT.name","Count",count)??fallback;
            return Name("ENCOUNTER.TEST_SUBJECT_BOSS");
        }
        string localized = Name(id);
        string entry = id[(id.IndexOfAny(['.', ':']) + 1)..];
        if (localized == entry || localized == id) return fallback.Length > 0 ? fallback : localized;
        return localized;
    }

    internal void AttachIcon(Button button, string source, bool isRelic,string character="")
    {
        if(SourceIcon(source,isRelic,character) is {} icon)SetRowIcon(button,icon);
    }

    internal Texture2D? SourceIcon(string source,bool isRelic,string character="")
    {
        if (!isRelic && !source.StartsWith("CARD.", StringComparison.OrdinalIgnoreCase)) return null;
        string key=(isRelic?"relic:":"card:")+source+(source=="RELIC.YUMMY_COOKIE"?":"+character:"");
        if (!artwork.TryGetValue(key,out var icon) || (icon!=null && !GodotObject.IsInstanceValid(icon)))
        {
            string entry = source[(source.IndexOfAny(['.', ':']) + 1)..];
            try
            {
                icon = isRelic ? RoomPage.ItemTexture("relic","RELIC."+entry,character) : MetricPresentation.RecordedCardArt(null,source);
            }
            catch (Exception ex) { GD.PushWarning("[CombatStatistics] Artwork "+source+": "+ex.Message); }
            if(!GodotObject.IsInstanceValid(icon))icon=null;
            artwork[key]=icon;
        }
        return icon;
    }

    internal static void SetRowIcon(Button button,Texture2D icon)
    {
        button.Icon = icon;
        button.ExpandIcon = true;
        button.CustomMinimumSize = new Vector2(button.CustomMinimumSize.X, 42);
        button.AddThemeConstantOverride("icon_max_width", 62);
    }

    internal static Label ReportNote(string text)
    {
        var label=HudRankings.HudText(text,16);
        label.AddThemeColorOverride("font_color",ReportPalette.Muted);
        label.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        return label;
    }

    internal static Label Text(Container parent, string value, bool subtle = false)
    {
        var line = new Label
        {
            Text = value, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        if (subtle) line.AddThemeColorOverride("font_color", ReportPalette.Muted);
        parent.AddChild(line);
        return line;
    }

    internal Button Section(Container parent, string key, string name, Action<VBoxContainer> draw, bool defaultOpen = true,
        Dictionary<string,bool>? viewState=null, Control? headerRight=null,Texture2D? headerIcon=null,Button? headerAction=null,bool leadingToggle=false,
        bool local=false,Color? headerTint=null)
    {
        var sections=viewState??preferences.Sections;
        var opened = sections.GetValueOrDefault(key,defaultOpen);
        VBoxContainer? body=null;
        var foldout=new ReportFoldout(parent,name,opened,expanded=>
        {
            sections[key]=expanded;
            if(viewState==null)ModRuntime.SavePreferences(preferences);
            if(!local || body==null){refreshRequested=true;return;}
            if(expanded)draw(body);
            else HudRankings.ClearHudRows(body);
        },headerRight,headerIcon,keepContent:local,headerAction:headerAction,leadingToggle:leadingToggle,headerTint:headerTint);
        body=foldout.Content;
        if(opened && body!=null)draw(body);
        return foldout.Toggle;
    }

    internal static string BattleLabel(BattleReport b) => GameLabels.Floor(b.Floor)+"    "+
        ModelLabel("ENCOUNTER", b.EncounterId, b.Name);

    internal static string PlayerLabel(PlayerReport player) => player.UsesCharacterName
        ? ModelLabel("CHARACTER", player.CharacterId, player.Name) : player.Name;

    private Func<bool>? refreshLiveOverview;
    internal Action<Dictionary<string,PlayerScore>,List<StatEntry>>? refreshPlayerStatistics;

    private void RenderReport()
    {
        var previousView=Navigation.renderedView;
        Navigation.SaveRoomPosition();
        refreshLiveOverview=null;
        refreshPlayerStatistics=null;
        pendingDetailRefresh=null;
        int oldScroll = resetScroll ? 0 : scroll.ScrollVertical;
        int oldLeft=resetScroll?0:leftScroll?.ScrollVertical??0;
        int oldRight=resetScroll?0:rightScroll?.ScrollVertical??0;
        int oldChart=resetScroll?0:chartScroll?.ScrollVertical??0;
        leftScroll=rightScroll=chartScroll=null;
        resetScroll = false;
        int version = ++renderId;
        HudRankings.ClearHudRows(Route.inlineMenu);
        Route.inlineMenu.Visible=false;
        soloBlock.Visible=false;
        HudRankings.ClearHudRows(Accolades.soloAwardHost);
        Accolades.soloAwardHost.Visible=false;
        Settings.ClearColorPickers();
        foreach (var old in content.GetChildren())
        {
            content.RemoveChild(old);
            old.QueueFree();
        }
        Sharing.RefreshShareButtons();
        bool list=page is Page.History or Page.Settings;
        History.archiveActions.Visible=false;
        HudRankings.ClearHudRows(History.archiveMenu);
        History.archiveMenu.Visible=false;
        History.UpdateArchiveBanner();
        Route.encounterFilterRow.Visible=!list;
        contextLabel.GetParent<Control>().Visible=!list;
        floorValue.GetParent<Control>().Visible=!list;
        if(list)
        {
            RefreshRateSwitch(false);
            enemyContext.Visible=false;
            viewingRoom=false;
            Route.routeStrip.Visible=false;
            Route.encounterFilters.Visible=false;
            headerTotals.Visible=false;
            UpdatePlayerHeader([]);
            scroll.VerticalScrollMode=ScrollContainer.ScrollMode.Auto;
            scroll.Visible=true;
            deck!.Root.Visible=false;
            Navigation.UpdatePageNavigation();
            if(page==Page.Settings)
            {
                History.archiveBanner.Hide();
                Settings.DrawSettings();
            }
            else History.DrawArchivedRuns();
            if(page==Page.Settings || History.archiveIndex!=null)
                Navigation.RestoreStandalonePage(version,page==Page.Settings?Settings.settingsCategory:History.archivePage.ToString());
            return;
        }
        IReadOnlyList<BattleReport> viewedBattles=History.viewedArchive?.Battles ?? ModRuntime.History;
        if(!ReferenceEquals(displayedHistory,viewedBattles))
        {
            displayedHistory=viewedBattles;
            Navigation.ClearRoomMemory();
            deck?.ResetReport();
            Acts.ResetReport();
            Route.ResetReport();
            selectedPlayer=null;
            Contribution.ResetReport();
            Relic.ResetReport();
            Team.ResetReport();
            Potion.selectedPotion=null;
            Rooms.ResetReport();
            Overview.ResetReport();
            Accolades.ResetReport();
            showUnplayedCard=false;
        }
        var current = History.viewedArchive==null?ModRuntime.Current:null;
        var battles = viewedBattles.ToList();
        if (current != null && !battles.Any(b => b.Id == current.Id)) battles.Add(current);
        var route=History.viewedRoute ?? CardCapture.LiveReportRoute();
        var stop=Route.UpdateRouteStrip(route,battles);
        if(scope==Scope.Act && Route.shownFilterAct<=0)scope=Scope.Floor;
        if(page==Page.Accolades && !Accolades.AwardsEnabled)page=Page.Overview;
        if(page is Page.Acts or Page.Overview or Page.TeamSupport)IndexPlayerSeats(reportSeats,battles);
        if(page==Page.Acts)
        {
            Acts.DrawActComparisonPage(battles);
            Navigation.lastCardActs=Acts.compareCardActs;
            Navigation.RestoreStandalonePage(version,Acts.compareCardActs?"cards":"players");
            return;
        }
        var actTab=scopeTabs.GetChild<Button>(0);
        var runTab=scopeTabs.GetChild<Button>(1);
        actTab.Text=Route.shownFilterAct>0?RouteNavigation.ActText(Route.shownFilterAct):ModText.Get("overview.actOverview");
        runTab.Text=ModText.Get("compare.whole");
        actTab.AccessibilityName=Route.shownFilterAct>0?ModText.Get("overview.numberedAct",Route.shownFilterAct):actTab.Text;
        runTab.AccessibilityName=ModText.Get("overview.runOverview");
        actTab.Disabled=Route.shownFilterAct<=0;
        actTab.SetPressedNoSignal(Route.ActSelected);
        runTab.SetPressedNoSignal(scope==Scope.Run);
        var singleRoom=!Route.AggregateRange && stop!=null && string.IsNullOrEmpty(stop.BattleId);
        RefreshRateSwitch(page!=Page.Accolades && !(singleRoom && page==Page.Deck));
        bool battleOverview=page==Page.Overview && (Route.AggregateRange || stop!=null && RouteNavigation.CombatStop(stop));
        viewingRoom=singleRoom && !battleOverview;
        Navigation.UpdatePageNavigation();
        bool roomSummary=Route.ActSelected || scope==Scope.Rooms;
        var battleIds=Route.scopedStops.Where(s=>s.BattleId.Length>0).Select(s=>s.BattleId).ToHashSet();
        var missingFights=Overview.MissingTrendRooms().ToList();
        var activities=roomSummary?Route.scopedStops.Where(s=>!RouteNavigation.CombatStop(s)).ToList():[];
        var range=scope==Scope.Run ? battles : Route.GroupSelected ?
            battles.Where(b=>Route.encounterRange?.BattleIds.Contains(b.Id)==true).ToList() :
            roomSummary ? battles.Where(b=>battleIds.Contains(b.Id)).ToList() :
            stop!=null ? battles.Where(b=>b.Id==stop.BattleId).ToList() : battles.TakeLast(1).ToList();
        var players = (singleRoom || Route.GroupSelected && range.Count==0 ? battles : range).SelectMany(b=>b.Players)
            .GroupBy(p=>p.Id).Select(g=>g.Last()).ToList();
        foreach(var visited in Route.scopedStops)
        {
            var visitorIds=visited.Node.Players.Select(p=>p.PlayerId).Concat(visited.Room.PlayerVitals.Keys)
                .Concat(visited.Room.PlayerPotions.Keys)
                .Concat(visited.Room.EntryDecks?.Keys.AsEnumerable()??[])
                .Concat(visited.Room.CardChanges.Select(c=>CommandSource.Issuer(c.PlayerId))).Concat(visited.Room.CardEffects.Select(e=>e.PlayerId))
                .Concat(visited.Room.RelicCardChanges.Select(c=>c.PlayerId)).Concat(visited.Room.RelicEffects.Select(e=>e.PlayerId))
                .Concat(visited.Room.PotionEffects.Select(e=>e.PlayerId))
                .Concat(visited.Room.PotionEffects.Select(e=>e.RecipientId).OfType<string>())
                .Concat(visited.Room.PotionUses.Select(u=>u.PlayerId))
                .Concat(visited.Room.PotionUses.Select(u=>u.TargetPlayerId).OfType<string>())
                .Concat(visited.Room.Shop?.Visitors.Select(v=>v.PlayerId)??Enumerable.Empty<string>()).Distinct();
            foreach(string id in visitorIds)
                if(id.Length>0 && players.All(p=>p.Id!=id))
                    players.Add(battles.SelectMany(b=>b.Players).LastOrDefault(p=>p.Id==id)??
                        visited.Room.EntryDecks?.GetValueOrDefault(id)?.ToPlayer(id)??
                        new PlayerReport {Id=id,Name=ModText.Get("overview.player")+id});
        }
        if(players.Count>0 && !players.Any(p=>p.Id==selectedPlayer))
        {
            selectedPlayer=DefaultReportPlayer(players);
        }
        // A non-combat room shows the deck on entry, before the room's changes.
        int through=singleRoom?stop!.Node.Floor-1:range.LastOrDefault()?.Floor??int.MaxValue;
        deck!.Origins=selectedPlayer!=null && (page==Page.Deck || ContributionPage.IsContributionPage(page))
            ?new DeckOrigins(route,battles,selectedPlayer,through):null;
        bool moved=Navigation.EnterReportRange(stop,range);
        var destination=Navigation.CurrentRoomView();
        if((moved || previousView!=destination) && Navigation.restoreReportPosition==null)
        {
            var position=Navigation.roomPositions.GetValueOrDefault(destination);
            (oldScroll,oldLeft,oldRight,oldChart)=(position.Main,position.Left,position.Right,position.Chart);
            if(page==Page.Deck)deck!.ScrollPosition=position.Deck;
        }
        if(Navigation.pendingActCard is {} selected && selectedPlayer is {} actOwner)
        {
            Navigation.pendingActCard=null;
            var match=reports.Contributions(range,actOwner,visibleDeckOnly:selected.DeckOnly,splitGeneratedBySource:!selected.DeckOnly)
                .Find(c=>ActComparison.Matches(selected.Face,c.Row,selected.DeckOnly));
            if(match!=null)
            {
                DeckLinks.FocusContributionCard(match,Page.Contributions,selected.DeckOnly);
                Contribution.SelectActCopy(match,selected.Face,actOwner);
            }
        }

        if(stop!=null)Route.DrawRouteStops(stop);
        var entries=range.SelectMany(b=>b.Entries).ToList();
        var myEntries=entries.Where(e=>e.PlayerId==selectedPlayer).ToList();
        var unknown=Sum(entries.Where(e=>!CommandSource.IsAccount(e.PlayerId) && !players.Any(p=>p.Id==e.PlayerId)),"damage");
        Navigation.UpdateContext(range,players);
        Navigation.reportBack.Visible=Navigation.reportTrail.Count>0;
        Navigation.reportBack.AccessibilityName=ModText.Get("navigation.previous");
        ReportHints.Set(Navigation.reportBack,Navigation.reportBack.AccessibilityName);
        if(singleRoom)
        {
            floorValue.Text=RouteNavigation.FloorText(stop!.Node.Floor);
            contextLabel.Text=RouteNavigation.RoomTitle(stop);
        }
        if(Route.GroupSelected)
        {
            var group=Route.selectedEncounterGroup!;
            floorValue.Text=RouteNavigation.ActText(group.Act);
            int count=Route.encounterRange?.Count??0;
            contextLabel.Text=RouteNavigation.ActText(group.Act)+"    "+group.Caption+"    "+ModText.Get(count == 1 ? "overview.encounterCount.one" : "overview.encounterCount.other", N(count));
            if(Route.encounterRange?.RouteOnly>0)
                contextLabel.Text+=ModText.Get("overview.detailsForFormat", range.Count, count);
        }
        if(roomSummary)
        {
            int count=range.Count+missingFights.Count;
            floorValue.Text=scope==Scope.Rooms?Route.RangeCaption:RouteNavigation.ActText(Route.shownFilterAct);
            contextLabel.Text=floorValue.Text+"    "+ModText.Get(count == 1 ? "common.battleCount.one" : "common.battleCount.other", count);
            if(activities.Count>0)contextLabel.Text+="    "+ModText.Get(activities.Count == 1 ? "overview.nonCombatRoomCount.one" : "overview.nonCombatRoomCount.other", activities.Count);
            if(missingFights.Count>0)contextLabel.Text+=ModText.Get("overview.detailsForFormat", range.Count, count);
        }
        Overview.UpdateVitalsLine(Route.GroupSelected?null:stop,range);
        bool missingBattles=Route.encounterRange?.RouteOnly>0 || missingFights.Count>0;
        bool showTeamDamage=!singleRoom && (range.Count>0 || !missingBattles);
        UpdateTeamDamage(range,Sum(entries,"damage")-unknown,showTeamDamage,missingBattles);
        floorValue.GetParent<Control>().Visible=!Route.AggregateRange || !showTeamDamage;
        rateRangeIncomplete=missingBattles;
        Accolades.PrepareAccolades(range,missingBattles);
        Sharing.exportRoster=players;
        UpdatePlayerHeader(players);
        var selectedBattle=!singleRoom && !Route.AggregateRange && range.Count==1?range[0]:null;
        Navigation.UpdateEncounterHeader(selectedBattle);
        contextLabel.CustomMinimumSize=new(Math.Min(Math.Max(80,ReportWidth*(Route.AggregateRange?.32f:.18f)),contextLabel.GetThemeFont("font").GetStringSize(contextLabel.Text,fontSize:contextLabel.GetThemeFontSize("font_size")).X+6),0);
        var roomDeck=singleRoom && selectedPlayer!=null?stop!.Room.EntryDecks?.GetValueOrDefault(selectedPlayer):null;
        var showDeck=page==Page.Deck && selectedPlayer!=null && (roomDeck!=null || !singleRoom && range.Count>0);
        scroll.Visible=!showDeck;
        deck!.Root.Visible=showDeck;
        if(battleOverview) Overview.DrawBattleOverviewMenu(Route.SubmenuHost(1110));
        List<ContributionPage.ContributionSource> sources=[];
        if(ContributionPage.IsContributionPage(page) && !singleRoom)
        {
            if(selectedPlayer!=null && (range.Count>0 || Route.scopedStops.Any(s=>s.Room.CommandEffects?.Count>0 ||
                s.Room.CardChanges.Any(c=>CommandSource.IsAccount(c.PlayerId)))))
                sources=Contribution.ContributionSources(range,selectedPlayer);
            sources=Contribution.DrawContributionTabs(range,myEntries,sources);
        }
        if(page==Page.Accolades)
        {
            scroll.VerticalScrollMode=ScrollContainer.ScrollMode.Auto;
            Accolades.DrawAccoladesPage(content,range,players);
        }

        else if(battleOverview && Overview.showBattleRewards)
        {
            scroll.VerticalScrollMode=ScrollContainer.ScrollMode.Auto;
            if(Route.AggregateRange)
            {
                var routeByBattle=Route.scopedStops.Where(room=>room.BattleId.Length>0).ToLookup(room=>room.BattleId);
                var battleRooms=range.Select(battle=>(Stop:routeByBattle[battle.Id].FirstOrDefault(),Battle:(BattleReport?)battle))
                    .Concat(missingFights.Select(room=>(Stop:(RouteNavigation.RouteStop?)room,Battle:(BattleReport?)null)))
                    .OrderBy(room=>room.Battle?.Floor??room.Stop!.Node.Floor).ToList();
                Overview.DrawBattleRoom(content,battleRooms,aggregate:true);
            }
            else Overview.DrawBattleRoom(content,stop,selectedBattle);
        }
        else if(page==Page.Potions)
        {
            scroll.VerticalScrollMode=ScrollContainer.ScrollMode.Auto;
            if(selectedPlayer is {} potionOwner)Potion.DrawPotions(content,range,players,potionOwner,dedicated:true);
        }
        else if(singleRoom && page==Page.Deck && roomDeck==null)
        {
            scroll.VerticalScrollMode=ScrollContainer.ScrollMode.Auto;
            Text(content,ModText.Get("deck.noRoomSnapshot"),true).Name="MissingRoomDeck";
        }
        else if(singleRoom && page==Page.Relics)
        {
            Relic.Relics(content,range,room:stop);
        }
        else if(singleRoom && page!=Page.Deck)
        {
            scroll.VerticalScrollMode=ScrollContainer.ScrollMode.Auto;
            Rooms.DrawRoom(content,stop!,players);

            if(selectedPlayer is {} cardOwner)Rooms.DrawRoomCardEffects(content,stop!,cardOwner);
            if(selectedPlayer is {} owner && RelicProjection.RoomEntries(stop!.Room,owner).Any())
                Relic.Relics(content,range,room:stop);
        }
        else if(page==Page.Relics && range.Count==0 && selectedPlayer is {} relicOwner &&
            Rooms.EffectRooms(range).Any(s=>RelicProjection.RoomEntries(s.Room,relicOwner).Any() ||
                s.Room.CardChoices.Any(c=>c.PlayerId==relicOwner && c.Source.StartsWith("RELIC.",StringComparison.Ordinal))))
        {
            scroll.VerticalScrollMode=ScrollContainer.ScrollMode.Auto;
            Relic.Relics(content,range);
        }
        else if (showDeck)
        {
            deck.Update(range,selectedPlayer!,roomDeck==null && preferences.ShowTurnRates,missingBattles,roomDeck,
                preferences.CompactDeck,preferences.MergeDeckCards);
            HudRankings.ClearHudRows(deck.ComparisonBody);
            if(deck.ViewingComparison && deck.SelectedComparison is {} picked)
                Contribution.DrawCardComparison(range,selectedPlayer!,[],deck.ComparisonBody,picked);
            foreach(var old in deck.RoomDetails.GetChildren()){deck.RoomDetails.RemoveChild(old);old.QueueFree();}
            if(roomDeck!=null)Rooms.DrawRoomCardEffects(deck.RoomDetails,stop!,selectedPlayer!);
            else Rooms.DrawRangeRoomCards(deck.RoomDetails,range,selectedPlayer!);
        }
        else if (range.Count==0 && !(page==Page.Contributions && sources.Any(r=>r.Commands!=null)))
        {
            scroll.VerticalScrollMode=ScrollContainer.ScrollMode.Auto;
            Text(content,Route.encounterRange?.RouteOnly>0 || missingFights.Count>0?ModText.Get("overview.battleDetailsUnavailable"):
                scope==Scope.Rooms?ModText.Get("overview.noBattlesRecorded"):
                Route.ActSelected?ModText.Get("overview.noBattlesRecordedInThisAct"):
                Route.GroupSelected?ModText.Get("overview.noEncountersOfThisTypeRecorded"):
                History.viewedArchive==null?ModText.Get("overview.waitingForCombat"):
                ModText.Get("overview.noBattlesRecorded"),true);
            if(selectedPlayer is {} owner && page is Page.Contributions or Page.Utility or Page.Deck)Rooms.DrawRangeRoomCards(content,range,owner);
            if(roomSummary && page==Page.Overview)
            {
                Route.DrawActActivities(content,activities);
            }
        }
        else
        {
            scroll.VerticalScrollMode=ScrollContainer.ScrollMode.Auto;
            switch(page)
            {
                case Page.Overview:
                    Overview.DrawStatistics(range,players,entries,activities,unknown);
                    break;
                case Page.Contributions:
                    Contribution.DrawCombinedContributions(range,myEntries,sources);
                    break;
                case Page.CardComparison:
                    if(selectedPlayer is {} comparisonOwner)Contribution.DrawCardComparison(range,comparisonOwner,sources);
                    break;
                case Page.Damage:
                    if(selectedPlayer!=null)Contribution.DrawDamage(range,myEntries,sources);
                    break;
                case Page.Block:
                case Page.Utility:
                    Contribution.DrawUtility(range,myEntries,page==Page.Block,sources);
                    break;
                case Page.TeamSupport:
                    Team.DrawTeamSupport(range,players);
                    break;
                case Page.Relics:
                    Relic.Relics(content,range);
                    break;
            }
        }
        if(page==Page.Overview && !Overview.showBattleRewards && !Route.AggregateRange && range.Count==1 &&
            ReferenceEquals(range[0],ModRuntime.Current) && activities.Count==0 && unknown==0 &&
            !preferences.Sections.GetValueOrDefault("potionUsage",false))
        {
            var battle=range[0];
            long routeRevision=ModRuntime.RouteRevision;
            var roster=players.ToArray();
            bool hasPotions=Potion.HasPotionUsage(range);
            var update=refreshPlayerStatistics;
            refreshLiveOverview=()=>
            {
                if(!ReferenceEquals(ModRuntime.Current,battle) || routeRevision!=ModRuntime.RouteRevision ||
                    hasPotions!=Potion.HasPotionUsage(range) ||
                    !roster.SequenceEqual(battle.Players) || battle.Entries.Any(e=>!roster.Any(p=>p.Id==e.PlayerId)))return false;
                var scores=Overview.LivePlayerScores(battle);
                update?.Invoke(scores,battle.Entries);
                Overview.UpdateVitalsLine(stop,range);
                UpdateTeamDamage(range,scores.Values.Sum(s=>s.Dealt),true,missingBattles);
                UpdatePlayerHeader(players);
                Navigation.UpdateEncounterHeader(battle);
                return true;
            };
        }
        // A missing metric or award category may have fallen back while drawing.
        if(destination!=Navigation.CurrentRoomView() && Navigation.restoreReportPosition==null && !DeckLinks.revealDeckSource && !Relic.revealRelic)
        {
            var actual=Navigation.roomPositions.GetValueOrDefault(Navigation.CurrentRoomView());
            (oldScroll,oldLeft,oldRight,oldChart)=(actual.Main,actual.Left,actual.Right,actual.Chart);
        }
        Navigation.RememberRenderedRoom();
        RestoreScroll(oldScroll,oldLeft,oldRight,version,oldChart);
    }

    internal static VBoxContainer DetailBody(Container host,string key,string name,Texture2D? icon,Control? badge=null,
        string? inspectId=null,DeckCardSnapshot? card=null,decimal? amount=null)
        =>DetailBody(host,key,new ReportTitle(name),icon,badge,inspectId,card,amount);

    internal static VBoxContainer DetailBody(Container host,string key,ReportTitle name,Texture2D? icon,Control? badge=null,
        string? inspectId=null,DeckCardSnapshot? card=null,decimal? amount=null)
    {
        var title=new HBoxContainer {Name=key+"Heading"};
        title.AddThemeConstantOverride("separation",10);
        host.AddChild(title);
        ReportSelectionRow.AddTitle(title,name,icon,badge:badge);
        if(inspectId!=null)ReportInspection.BindSourceInspection(title,inspectId,card,art:icon,amount:amount);
        var body=new VBoxContainer {Name=key};
        body.AddThemeConstantOverride("separation",8);
        host.AddChild(body);
        return body;
    }

    private static ReportSelectionRow ItemRow(string name,Texture2D? icon,Control? summary,
        bool selected,Action? select,Control? badge=null)
    {
        string caption=badge==null?name:name+" "+badge.AccessibilityName;
        var row=new ReportSelectionRow(caption,false,selected,select);
        if(select!=null)row.SetSelected(selected);
        row.AddTitle(name,icon,badge:badge);
        if(summary!=null)row.Content.AddChild(summary);
        return row;
    }

    internal static Button ItemChoice(VBoxContainer list,string name,Texture2D? icon,Control summary,bool selected,Action select,Control? badge=null)
    {
        var row=ItemRow(name,icon,summary,selected,select,badge);
        list.AddChild(row.Root);
        return row.Action;
    }

    internal (VBoxContainer left,VBoxContainer right) CreateColumns()
    {
        bool wide=ReportWidth>=765;
        scroll.VerticalScrollMode=wide?ScrollContainer.ScrollMode.Disabled:ScrollContainer.ScrollMode.Auto;
        var (left,right,rankingScroll,detailsScroll)=ReportColumns.Add(content,"Columns","Ranking","Details",
            wide,38,independentScroll:true);
        leftScroll=rankingScroll;
        rightScroll=detailsScroll;
        return(left,right);
    }

    internal void SetReportScroll(int main,int left,int right,int chart)
    {
        int version=renderId;
        void Apply()
        {
            if(renderId!=version || !GodotObject.IsInstanceValid(panel))return;
            scroll.ScrollVertical=main;
            if(leftScroll!=null)leftScroll.ScrollVertical=left;
            if(rightScroll!=null)rightScroll.ScrollVertical=right;
            if(chartScroll!=null)chartScroll.ScrollVertical=chart;
        }
        Apply();
        // A second layout pass can temporarily clamp the bottom of a restored list.
        if((main>0 || left>0 || right>0 || chart>0) && !DeckLinks.revealDeckSource && !Relic.revealRelic)
            tree.Connect(SceneTree.SignalName.ProcessFrame,Callable.From(Apply),(uint)GodotObject.ConnectFlags.OneShot);
    }

    internal void RestoreScroll(int oldScroll,int oldLeft,int oldRight,int version,int oldChart=0) => Callable.From(() =>
    {
        if(renderId!=version||!GodotObject.IsInstanceValid(panel))return;
        if(Navigation.restoreReportPosition==null)SetReportScroll(oldScroll,oldLeft,oldRight,oldChart);
        if(DeckLinks.revealDeckSource && GodotObject.IsInstanceValid(DeckLinks.deckSourceButton) && DeckLinks.deckSourceButton!.IsInsideTree())
        {
            if(leftScroll is {} ranking)
            {
                var button=DeckLinks.deckSourceButton;
                // Wrapped titles can shrink the list after the initial layout.
                tree.Connect(SceneTree.SignalName.ProcessFrame,Callable.From(()=>
                {
                    if(renderId==version && GodotObject.IsInstanceValid(button) && button.IsInsideTree() &&
                        GodotObject.IsInstanceValid(ranking) && ranking.IsAncestorOf(button))
                        ranking.EnsureControlVisible(button);
                }),(uint)GodotObject.ConnectFlags.OneShot);
            }
            else
            {
                var target=GodotObject.IsInstanceValid(DeckLinks.deckSourceDetails) && DeckLinks.deckSourceDetails!.IsInsideTree()
                    ?DeckLinks.deckSourceDetails:DeckLinks.deckSourceButton;
                scroll.ScrollVertical+=(int)Math.Floor((target!.GlobalPosition.Y-scroll.GlobalPosition.Y)/panel.Scale.Y);
            }
        }
        DeckLinks.revealDeckSource=false;
        DeckLinks.deckSourceButton=DeckLinks.deckSourceDetails=null;
        Contribution.contributionTarget=null;
        Relic.RevealSelection(leftScroll??scroll);
        Navigation.restoreReportPosition?.Invoke();
        Navigation.restoreReportPosition=null;
        Relic.FinishReveal();
    }).CallDeferred();

    internal static decimal Sum(IEnumerable<StatEntry> entries, string metric) =>
        entries.Where(e => e.Metric == metric).Sum(e => e.Amount);

    internal string? DefaultReportPlayer(List<PlayerReport> players)
    {
        if(players.Count<2)return players.FirstOrDefault()?.Id;
        string? liveId=LocalContext.NetId?.ToString(CultureInfo.InvariantCulture);
        if(History.viewedArchive!=null)
        {
            string account=PlatformUtil.GetLocalPlayerId(PlatformUtil.PrimaryPlatform).ToString(CultureInfo.InvariantCulture);
            if(players.Any(p=>p.Id==account))return account;
        }
        return players.FirstOrDefault(p=>p.Id==liveId)?.Id??players[0].Id;
    }

    internal Color ReportPlayerColor(string id)=>id==CommandSource.Id || CommandSource.IsAccount(id)?
        ReportPalette.TriggerSource(CommandSource.Id):ReportPalette.Player(reportSeats.GetValueOrDefault(id,-1));
    internal PlayerDamageBar PlayerBars(List<PlayerReport> players)=>new(this,players,reportSeats);

    // Use the run's original order, even if a later encounter omits or reorders teammates.
    internal static void IndexPlayerSeats(Dictionary<string,int> seats,IReadOnlyList<BattleReport> battles,BattleReport? current=null)
    {
        seats.Clear();
        foreach(var battle in battles)
            foreach(var player in battle.Players)seats.TryAdd(player.Id,seats.Count);
        if(current!=null)
            foreach(var player in current.Players)seats.TryAdd(player.Id,seats.Count);
    }

    internal static string SeatName(string name,int index)=>
        "P"+(index+1)+" "+(name.Length>0?name:ModText.Get("players.player"));

    internal static string MemberName(List<PlayerReport> players,PlayerReport p,int? seat=null)
    {
        string name=PlayerLabel(p);
        if(name.Length>0 && players.Count(q=>PlayerLabel(q)==name)==1)return name;
        return SeatName(name,seat??players.FindIndex(q=>q.Id==p.Id));
    }

    internal static string Name(string key) => key switch
    {
        "" or "UNKNOWN" => ModText.Get("common.unknownSource"), "PET" => ModText.Get("overview.summon"),
        "OTHER" => ModText.Get("overview.otherSource"), _ => GameLabels.Name(key)
    };
}
