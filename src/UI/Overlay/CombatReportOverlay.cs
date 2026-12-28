using CombatStatistics.Application.Contracts;
using CombatStatistics.Bootstrap;
using System;
using System.Text.Json.Serialization;
using System.Collections.Generic;
using System.IO;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Platform;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

public enum ReportButtonVisibility { MainMenuAndRun = 0, RunOnly = 1, Hidden = 2 }

public sealed class OverlayPreferences
{
    public HudLayout Hud { get; set; }=new();
    public Dictionary<string, bool> Sections { get; set; } = new();
    public bool DarkMode { get; set; }
    public ReportThemePreferences Theme { get; set; }=new();
    public Key ReportShortcut { get; set; } = CombatReportOverlay.DefaultShortcut;
    public Key HudShortcut { get; set; } = CombatReportOverlay.DefaultHudShortcut;
    public ReportButtonVisibility ReportButtonVisibility { get; set; } = ReportButtonVisibility.MainMenuAndRun;
    public float? LauncherLeft { get; set; }
    public float? LauncherTop { get; set; }
    public float? MenuLauncherLeft { get; set; }
    public float? MenuLauncherTop { get; set; }
    public bool ShowDamageWindow { get; set; }=true;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public float? DamageWindowZoom { get; set; }
    public float? DamageWindowLeft { get; set; }
    public float? DamageWindowTop { get; set; }
    public string DamageWindowPage { get; set; }="";
    public string PlayerSort { get; set; }="native";
    public bool ShowStatusWindow { get; set; }=true;
    public bool ShowAllyHands { get; set; }
    public bool ShowHandCardNames { get; set; }
    public int HandFontSize { get; set; }=10;
    public HashSet<string> HiddenAllyHands { get; set; }=[];
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public float? StatusWindowZoom { get; set; }
    public float? StatusWindowLeft { get; set; }
    public float? StatusWindowTop { get; set; }
    public bool ShowDeckWindow { get; set; }=true;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public float? DeckWindowZoom { get; set; }
    public string DeckWindowSort { get; set; }="";
    public float? DeckWindowLeft { get; set; }
    public float? DeckWindowTop { get; set; }
    public string ImageNameTemplate {get;set;}="";
    public string ArchiveNameTemplate {get;set;}="";
    public string BatchNameTemplate {get;set;}="";
    public int ReportScale {get;set;}=100;
    public bool RememberChartPreferences {get;set;}=true;
    public bool CompactDeck {get;set;}
    public bool CompactRestDeck {get;set;}=true;
    public bool MergeDeckCards {get;set;}=true;
    public bool CardAccolades {get;set;}=true;
    public bool PlayerAccolades {get;set;}=true;
    public bool PairAccolades {get;set;}=true;
    public bool RelicAccolades {get;set;}=true;
    public bool PlayfulAccolades {get;set;}=true;
    [JsonInclude]
    internal Dictionary<string,ReportChart.State> Charts {get;set;}=new();
    public bool ShowTurnRates { get; set; }
    public bool ShowSourceCredit { get; set; }=true;
}

/// <summary>One native HUD for the lifetime of the scene tree.</summary>
public sealed partial class CombatReportOverlay
{
    internal readonly AccoladesPage Accolades;
    internal readonly ActComparisonPage Acts;
    internal readonly CardDetails CardDetails;
    internal readonly ContributionPage Contribution;
    internal readonly DeckNavigation DeckLinks;
    internal readonly HistoryPage History;
    internal readonly HudDeck LiveCards;
    internal readonly HudRankings Rankings;
    internal readonly HudRoster Roster;
    internal readonly HudWorkspace Hud;
    internal readonly OverviewPage Overview;
    internal readonly PotionPage Potion;
    internal readonly RelicPage Relic;
    internal readonly ReportInspection Inspection;
    internal readonly ReportNavigation Navigation;
    internal readonly ReportSharing Sharing;
    internal readonly RoomPage Rooms;
    internal readonly RoundHistory RoundHistory;
    internal readonly RouteNavigation Route;
    internal readonly SettingsPage Settings;
    internal readonly TeamPage Team;

    public string ViewedSeed => History.ViewedSeed;

    private static CombatReportOverlay? instance;
    internal static CombatReportOverlay? Current => instance;
    internal readonly SceneTree tree;
    // SpireAdvisor's HUD uses 90 and its settings use 95. Only the open report is modal.
    private const int HudLayer=91,OpenReportLayer=96;
    internal readonly CanvasLayer layer = new() { Name = "CombatStatisticsHUD", Layer = HudLayer };
    internal readonly ReportHints hints;
    private readonly HudCardPreview cardPreview;
    private readonly TextureRect shade = new() { Name = "Backdrop", Visible = false,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = Control.MouseFilterEnum.Ignore };
    internal readonly Theme reportTheme = new() { DefaultFontSize = 21 };
    private FontFile? sourceHanSansCN,sourceHanSansTW,kreonRegular,kreonBold;
    internal readonly Label floorValue = new();
    internal readonly HBoxContainer headerTotals=new() {Name="HeaderTotals"};
    internal readonly HBoxContainer soloBlock=new() {Name="OverviewRoster",Visible=false};
    internal readonly Label blockValue;
    private readonly Label damageValue;
    private readonly Label damageUnit;
    private readonly MarginContainer pageMargins = new();
    internal readonly Button launcher = new() { Name = "Launcher", Visible = false, FocusMode = Control.FocusModeEnum.None };
    private readonly HudWindowPlacement launcherPlacement;
    private ReportLocation launcherLocation;
    private bool launcherCanCopySeed;
    internal readonly PanelContainer panel = new() { Name = "CombatReport", Visible = false };
    internal readonly VBoxContainer body = new() { Name = "Body", SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly Button themeToggle=new() {Name="ToggleDarkMode",ToggleMode=true,SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
    internal event Action? ThemeChanged;
    internal void RefreshTheme() => ThemeChanged?.Invoke();
    private readonly Button close = new() { Name = "Close" };
    private readonly Label heading = new() { Name="ReportTitle" };
    internal readonly OverlayPreferences preferences;
    private Vector2 previousViewport;
    internal bool opened;
    private ulong nextDockCheck;
    internal string? previousLanguage;
    private long previousRevision = -1;

    internal readonly IReportQuery reports;

    public static void Attach(SceneTree tree) => Attach(tree, ModComposition.Reports);

    internal static void Attach(SceneTree tree, IReportQuery reports)
    {
        if (instance is not null && instance.tree == tree && GodotObject.IsInstanceValid(instance.layer))
            return;
        instance = new CombatReportOverlay(tree, reports);
    }

    private CombatReportOverlay(SceneTree tree, IReportQuery reports)
    {
        this.tree = tree;
        this.reports = reports;
        Accolades = new(this);
        Acts = new(this);
        CardDetails = new(this);
        Contribution = new(this);
        DeckLinks = new(this);
        History = new(this);
        LiveCards = new(this);
        Rankings = new(this);
        Roster = new(this);
        Hud = new(this);
        Overview = new(this);
        Potion = new(this);
        Relic = new(this);
        Inspection = new(this);
        Navigation = new(this);
        Sharing = new(this);
        Rooms = new(this);
        RoundHistory = new(this);
        Route = new(this);
        Settings = new(this);
        Team = new(this);
        preferences = ModRuntime.LoadPreferences<OverlayPreferences>();
        preferences.Sections ??= new();
        preferences.Charts??=new();
        preferences.Hud??=new HudLayout();
        preferences.Hud.Initialize(preferences);
        preferences.Theme??=new();
        ReportPalette.Apply(preferences.Theme,preferences.DarkMode);
        preferences.DarkMode=ReportPalette.DarkMode;
        if (!IsBindableShortcut(preferences.ReportShortcut)) preferences.ReportShortcut=DefaultShortcut;
        if (!IsBindableShortcut(preferences.HudShortcut,true) || preferences.HudShortcut==preferences.ReportShortcut)
            preferences.HudShortcut=DefaultHudShortcut;
        if (!Enum.IsDefined(preferences.ReportButtonVisibility)) preferences.ReportButtonVisibility=ReportButtonVisibility.MainMenuAndRun;
        panel.MouseFilter = Control.MouseFilterEnum.Stop;
        BindTheme(ConfigureReportTheme);
        panel.Theme = launcher.Theme = reportTheme;
        panel.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        layer.AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(panel);
        hints=new ReportHints(layer,reportTheme);
        BindTheme(hints.RefreshTheme);
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(launcher);
        launcher.CustomMinimumSize = new Vector2(78,66);
        launcher.MouseDefaultCursorShape=Control.CursorShape.PointingHand;
        launcher.Pressed += Toggle;
        launcherPlacement=new(launcher,launcher,(x,y)=>
        {
            if(launcherLocation==ReportLocation.MainMenu)
            {
                preferences.MenuLauncherLeft=x;
                preferences.MenuLauncherTop=y;
            }
            else
            {
                preferences.LauncherLeft=x;
                preferences.LauncherTop=y;
            }
            ModRuntime.SavePreferences(preferences);
            nextDockCheck=0;
        },MouseButton.Right);
        launcher.GuiInput+=input=>
        {
            if(input is InputEventMouseButton {ButtonIndex:MouseButton.Middle,Pressed:true} && Sharing.TryCopyNativeHistorySeed())
                launcher.AcceptEvent();
            else launcherPlacement.Input(input);
        };
        BuildLauncherFace();

        var stack = new VBoxContainer { Name="Layout" };
        stack.AddThemeConstantOverride("separation",0);
        panel.AddChild(stack);
        var band = new PanelContainer { Name="TopBar", CustomMinimumSize=new Vector2(0,64) };
        BindTheme(()=>band.AddThemeStyleboxOverride("panel",new StyleBoxFlat { BgColor=ReportPalette.Header,
            BorderColor=ReportPalette.GoldLine, BorderWidthBottom=2 }));
        stack.AddChild(band);
        var headerMargin=new MarginContainer();
        headerMargin.AddThemeConstantOverride("margin_left",36);
        headerMargin.AddThemeConstantOverride("margin_right",36);
        band.AddChild(headerMargin);
        var header = new HBoxContainer { Name="Header", Alignment=BoxContainer.AlignmentMode.Begin };
        header.AddThemeConstantOverride("separation",12);
        var headerRows=new VBoxContainer {Alignment=BoxContainer.AlignmentMode.Center};
        headerRows.AddThemeConstantOverride("separation",2);
        headerMargin.AddChild(headerRows);
        headerRows.AddChild(header);
        heading.AddThemeFontOverride("font",LoadEmbeddedFont("Courgette-Regular.ttf"));
        heading.AddThemeFontSizeOverride("font_size",36);

        header.AddChild(heading);
        HeaderStat(header,OverviewPage.FloorIcon,floorValue);
        header.AddChild(headerTotals);
        headerTotals.AddThemeConstantOverride("separation",12);
        damageValue=ReportMetricBadge.Add(headerTotals,"TeamDamageValue",UtilityMetricIcon("damage",[],""),"",30,open:()=>
        {
            if(Sharing.exportRoster.Count==1 && selectedPlayer is {} owner)Contribution.OpenContributionRanking(owner,Page.Damage);
            else {Overview.showBattleRewards=false;Navigation.SetPage(Page.Overview);}
        });
        headerTotals.AddChild(soloBlock);
        blockValue=ReportMetricBadge.Add(soloBlock,"OverviewBlockRanking",UtilityMetricIcon("blockAbsorbed",[],""),"",28,
            open:()=>{if(selectedPlayer is {} owner)Contribution.OpenContributionRanking(owner,Page.Block);});
        damageUnit=ReportMetricBadge.AddUnit(damageValue,"TeamDamageRateUnit");
        BindTheme(()=>
        {
            damageValue.AddThemeColorOverride("font_color",ReportPalette.Accent);
            damageValue.AddThemeColorOverride("font_outline_color",ReportPalette.DamageOutline);
        });
        damageValue.AddThemeConstantOverride("outline_size",5);
        InitializePlayerHeader(header,headerRows);
        History.InitializeArchiveBanner(header);
        Sharing.InitializeSharing(header);
        header.AddChild(themeToggle);
        themeToggle.Pressed+=ToggleTheme;
        close.FocusMode = Control.FocusModeEnum.None;
        close.Pressed += Toggle;
        close.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        header.AddChild(close);
        foreach(var action in new[]{Sharing.copySeed,Sharing.exportImage,themeToggle,close})
        {
            action.CustomMinimumSize=new(42,40);
            HudWorkspace.StylePaneIcon(action);
            BindTheme(()=>ReportIcons.Tint(action));
        }
        pageMargins.SizeFlagsVertical=Control.SizeFlags.ExpandFill;
        pageMargins.AddThemeConstantOverride("margin_top",5);
        pageMargins.AddThemeConstantOverride("margin_bottom",10);
        stack.AddChild(pageMargins);
        pageMargins.AddChild(body);
        body.AddThemeConstantOverride("separation",6);
        InitializeReport();
        Rankings.InitializeMiniWindow();
        LiveCards.InitializeDeckWindow();
        Roster.InitializeStatusWindow();
        Roster.InitializeHandsWindow();
        Hud.InitializePlayerOrder();
        Hud.InitializeHudWorkspace();
        cardPreview=new HudCardPreview(layer,reportTheme);
        tree.Root.CallDeferred(Node.MethodName.AddChild, layer);
        tree.ProcessFrame += Tick;
        layer.TreeExiting += () =>
        {
            History.ResetArchiveIndex();
            LiveCards.liveDeck.Watch(null);
            tree.ProcessFrame -= Tick;
            deck?.Dispose();
            if (instance == this) instance = null;
        };
    }

    // Register only controls that live for the lifetime of the HUD. Page contents
    // and their source rows are redrawn on the normal report refresh.
    internal void BindTheme(Action update)
    {
        update();
        ThemeChanged+=update;
    }

    internal void ToggleTheme()
    {
        preferences.Theme.DarkMode=!ReportPalette.DarkMode;
        Settings.ApplyTheme();
    }

    private void ConfigureReportTheme()
    {
        ReportPalette.ConfigureTextTheme(reportTheme);
        reportTheme.SetColor("default_color","RichTextLabel",ReportPalette.Ink);
        foreach (var state in new[] {"font_color","font_hover_color","font_pressed_color","font_hover_pressed_color","font_focus_color"})
            reportTheme.SetColor(state,"Button",ReportPalette.Ink);
        reportTheme.SetColor("font_disabled_color","Button",ReportPalette.Muted);
        // Header controls stay the same size when hovered, even on a transparent pane.
        reportTheme.SetTypeVariation("HudHeaderAction","Button");
        reportTheme.SetStylebox("normal","HudHeaderAction",new StyleBoxEmpty());
        foreach(string state in new[]{"hover","pressed","hover_pressed"})
        {
            var face=Plate(state=="hover"?ReportPalette.Hover:ReportPalette.Selected,ReportPalette.GoldLine,4);
            face.SetContentMarginAll(2);
            reportTheme.SetStylebox(state,"HudHeaderAction",face);
        }
        HudWorkspace.ConfigureHudHeaderIcons(reportTheme,ReportPalette.Ink);
        reportTheme.SetStylebox("normal","Button",Plate(ReportPalette.ButtonFace,ReportPalette.Rule,5));
        reportTheme.SetStylebox("hover","Button",Plate(ReportPalette.Hover,ReportPalette.GoldLine,5));
        var selected=Plate(ReportPalette.Selected,ReportPalette.GoldLine,5);
        reportTheme.SetStylebox("pressed","Button",selected);
        reportTheme.SetStylebox("hover_pressed","Button",selected);
        var focus=Plate(Colors.Transparent,ReportPalette.GoldLine,5);
        focus.SetBorderWidthAll(2);
        reportTheme.SetStylebox("focus","Button",focus);
        History.ConfigureArchiveDialogTheme();
        ReportSelectionRow.ConfigureTheme(reportTheme);
        shade.Texture = new GradientTexture2D
        {
            Width=256, Height=192, Fill=GradientTexture2D.FillEnum.Radial,
            FillFrom=new Vector2(.32f,.51f), FillTo=new Vector2(1.09f,.98f),
            Gradient=new Gradient {Colors=[ReportPalette.Paper,ReportPalette.MidBackground,ReportPalette.EdgeBackground],
                Offsets=[0f,.53f,1f]}
        };
        ConfigureControlTheme();
    }


    internal static StyleBoxFlat Plate(Color bg,Color border,int radius)
    {
        var box = new StyleBoxFlat { BgColor=bg,BorderColor=border,
            ContentMarginLeft=8, ContentMarginRight=8,ContentMarginTop=5,ContentMarginBottom=5 };
        box.SetBorderWidthAll(1);
        box.SetCornerRadiusAll(radius);
        return box;
    }

    private void BuildLauncherFace()
    {
        BindTheme(()=>
        {
            launcher.AddThemeStyleboxOverride("normal",new StyleBoxEmpty());
            var hover=Plate(ReportPalette.LauncherFace,ReportPalette.LauncherBorder,9);
            hover.ContentMarginLeft=hover.ContentMarginRight=hover.ContentMarginTop=hover.ContentMarginBottom=2;
            launcher.AddThemeStyleboxOverride("hover",hover);
            launcher.AddThemeStyleboxOverride("pressed",hover);
        });
        if(UiTexture("images/packed/main_menu/submenu_history_icon.png") is {} icon)
        {
            launcher.Icon=icon;
            launcher.ExpandIcon=true;
            launcher.IconAlignment=HorizontalAlignment.Center;
            launcher.AddThemeConstantOverride("icon_max_width",68);
            return;
        }
        var center=new CenterContainer { MouseFilter=Control.MouseFilterEnum.Ignore };
        launcher.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var bars=new HBoxContainer { MouseFilter=Control.MouseFilterEnum.Ignore };
        bars.AddThemeConstantOverride("separation",3);
        center.AddChild(bars);
        foreach(float height in new[]{9f,16f,23f})
        {
            var bar=new ColorRect {CustomMinimumSize=new Vector2(5,height),
                SizeFlagsVertical=Control.SizeFlags.ShrinkEnd,MouseFilter=Control.MouseFilterEnum.Ignore};
            bars.AddChild(bar);
            BindTheme(()=>bar.Color=ReportPalette.Accent);
        }
    }

    private void Toggle()
    {
        Route.followRoomOnOpen=!opened && HistoryPage.HasLiveReport && !History.BrowsingHistory;
        SetOpen(!opened);
    }

    internal void SetOpen(bool value)
    {
        opened=value;
        layer.Layer=value?OpenReportLayer:HudLayer;
        hints.FollowOwnerLayer();
        if(opened)foreach(var pane in Hud.panes.Values)pane.Root.Hide();
        panel.Visible=shade.Visible=opened;
        if(opened)
        {
            if(Game.NativeHistorySelection.CurrentScreen is {} history && history.IsVisibleInTree())
                History.OpenNativeHistory(history);
            else if(!HistoryPage.HasLiveReport) History.OpenHistoryAtMenu();
            if(page==Page.Overview)Overview.ExpandOverviewStatistics();
            if(ContributionPage.IsContributionPage(page))Contribution.OpenSourceList();
            refreshRequested=true;
            UpdateMargins(tree.Root.GetVisibleRect().Size);
        }
        else
        {
            Route.followRoomOnOpen=false;
            if(History.archiveLoad!=null)History.ResetArchiveIndex();
            if(GodotObject.IsInstanceValid(History.nativeHistoryFocus) && History.nativeHistoryFocus!.IsVisibleInTree())
                History.nativeHistoryFocus.GrabFocus();
            History.nativeHistoryFocus=null;
            if(!preferences.RememberChartPreferences)Contribution.ClearChartStates();
            pendingDetailRefresh=null;
            Settings.CloseIconStyles();
            Sharing.shareNotice.Hide();
            History.pendingArchiveDeletion=null;
            History.archiveDeleteDialog.Hide();
        }
        DockLauncher(tree.Root.GetVisibleRect().Size);
        UpdateHeader();
    }

    internal bool ReportDialogBlocksInput()=>Settings.iconStyleDialog!=null || PickerIsOpen() || RitsuReportSettings.MenuIsOpen() ||
        NModalContainer.Instance?.OpenModal!=null || NGame.Instance?.Transition?.InTransition==true;

    private bool HandleReportShortcut(InputEventKey key)
    {
        if(!key.Pressed && consumedShortcut!=Key.None && key.Keycode==consumedShortcut)
        {
            consumedShortcut=Key.None;
            return true;
        }
        if(!key.Pressed || key.Echo || ReportShortcutSettings.BlocksReportShortcut) return false;
        if(Inspection.inspecting!=null)
        {
            if(!Inspection.HandleInspectionKey(key.Keycode))return false;
            consumedShortcut=key.Keycode;
            return true;
        }
        var focus=tree.Root.GuiGetFocusOwner();
        if(focus is LineEdit or TextEdit || (focus?.GetParent() is NMegaTextEdit editor && editor.IsEditing()) ||
            NDevConsole.IsConsoleVisible || PlatformUtil.IsPlatformOverlayOpen()) return false;
        if(key.Keycode==Key.Escape && opened)
        {
            if(Settings.iconStyleDialog!=null)Settings.CloseIconStyles();
            else if(PickerIsOpen())return false;
            else SetOpen(false);
        }
        else if(key.IsActionPressed("ui_copy",exactMatch:true))
        {
            if(!Sharing.TryCopyNativeHistorySeed())return false;
        }
        else if(key.GetKeycodeWithModifiers()==HudShortcutKey &&
            HistoryPage.HasLiveReport && (opened || !hideSpectatorWindows) && !ReportDialogBlocksInput() && !IsGameShortcut(key.Keycode))
        {
            Hud.ToggleAllHudWindows();
        }
        else if(key.Keycode==ShortcutKey && !key.AltPressed && !key.MetaPressed && !key.CtrlPressed && !key.ShiftPressed &&
            (opened || CurrentReportLocation()!=ReportLocation.Unavailable) && !ReportDialogBlocksInput() && !IsGameShortcut(key.Keycode))
        {
            Toggle();
        }
        else return false;
        consumedShortcut=key.Keycode;
        return true;
    }

    internal void UpdateHeader()
    {
        SetActionIcon(themeToggle,preferences.DarkMode?"sun":"moon",ModText.Get("report.toggleThemeHint"));
        themeToggle.SetPressedNoSignal(preferences.DarkMode);
        heading.Text = "Card by Card";
        ReportHints.Set(heading,"Card by Card – Combat & Co-op Stats");
        SetActionIcon(close,"close",GameLabels.NativeTerm("timeline","EPOCH_INSPECT.closeButton")+" (Esc)");
        close.Text="Esc";
        close.IconAlignment=HorizontalAlignment.Right;
        close.CustomMinimumSize=new(82,40);
        launcher.AccessibilityName="Card by Card  ["+OS.GetKeycodeString(ShortcutKey)+"]";
        UpdateLauncherHint();
        Sharing.RefreshShareButtons();
        Rankings.UpdateMiniLabels();
        LiveCards.UpdateDeckWindowLabels();
        Roster.UpdateStatusLabels();
    }

    internal static void SetActionIcon(Button button,string icon,string caption)
    {
        button.Icon=ReportIcons.Line(icon);
        button.Text=button.Icon==null?caption:"";
        button.AccessibilityName=caption;
        ReportHints.Set(button,caption);
    }

    internal static Texture2D? UiTexture(string path) => ResourceLoader.Exists("res://"+path)
        ? GD.Load<Texture2D>("res://"+path) : null;

    private static void HeaderStat(HBoxContainer header, string image, Label label)
    {
        var group = new HBoxContainer();
        var icon = new TextureRect { Texture=UiTexture(image), CustomMinimumSize=new Vector2(34,34),
            ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize, StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered };
        group.AddChild(icon);
        label.AddThemeFontSizeOverride("font_size",25);
        group.AddChild(label);
        header.AddChild(group);
    }

    private static FontFile LoadEmbeddedFont(string filename,bool msdf=true)
    {
        using var stream=typeof(CombatReportOverlay).Assembly.GetManifestResourceStream("CombatStatistics.Fonts."+filename)
            ?? throw new InvalidDataException("Missing embedded font: "+filename);
        var bytes=new byte[stream.Length];
        stream.ReadExactly(bytes);
        // These CJK outlines produce stray MSDF corners even at higher atlas precision.
        // Fixed raster oversampling keeps HUD zoom clear without rebuilding on wheel input.
        return new FontFile { Data=bytes,MultichannelSignedDistanceField=msdf,Oversampling=msdf?0:3 };
    }

    private static FontFile CloneGameFont(string path)
    {
        var font=(FontFile)GD.Load<FontFile>(path).Duplicate();
        font.MultichannelSignedDistanceField=true;
        return font;
    }

    private void SetReportFont()
    {
        var language=LocManager.Instance?.Language;
        Font? regular;
        Font? title;
        if(language is "zhs" or "zht")
        {
            sourceHanSansCN??=LoadEmbeddedFont("SourceHanSansCN-Regular.otf",msdf:false);
            sourceHanSansTW??=LoadEmbeddedFont("SourceHanSansTW-Regular.otf",msdf:false);
            var (primary,fallback)=language=="zhs"?(sourceHanSansCN,sourceHanSansTW):(sourceHanSansTW,sourceHanSansCN);
            regular=new FontVariation {BaseFont=primary,Fallbacks=[fallback]};
            title=new FontVariation {BaseFont=primary,Fallbacks=[fallback],VariationEmbolden=.55f};
        }
        else
        {
            regular=kreonRegular??=CloneGameFont("res://fonts/kreon_regular.ttf");
            const string boldPath="res://fonts/kreon_bold.ttf";
            title=ResourceLoader.Exists(boldPath) ? (kreonBold??=CloneGameFont(boldPath)) :
                new FontVariation { BaseFont=regular, VariationEmbolden=.55f };
        }
        reportTheme.DefaultFont=regular;
        reportTheme.SetTypeVariation(ReportMetricBadge.PrimaryValue,"Label");
        reportTheme.SetFont("font",ReportMetricBadge.PrimaryValue,title);
        floorValue.ThemeTypeVariation=damageValue.ThemeTypeVariation=ReportMetricBadge.PrimaryValue;
    }

    internal static int MaxReportScale(Vector2 viewport)=>
        Math.Clamp((int)Math.Floor(Math.Min(viewport.X/830,viewport.Y/690)*20)*5,100,125);

    internal int ReportScale(Vector2 viewport)=>Math.Clamp(preferences.ReportScale/5*5,85,MaxReportScale(viewport));

    internal float ReportWidth=>tree.Root.GetVisibleRect().Size.X/panel.Scale.X;

    internal void UpdateMargins(Vector2 viewport)
    {
        float scale=ReportScale(viewport)/100f;
        panel.Scale=Vector2.One*scale;
        // Anchors let the report shrink again after a large page releases its minimum size.
        panel.SetAnchor(Side.Right,1/scale,true);
        panel.SetAnchor(Side.Bottom,1/scale,true);
        var inset=(int)Math.Clamp(ReportWidth*.027f,14,54);
        pageMargins.AddThemeConstantOverride("margin_left",inset);
        pageMargins.AddThemeConstantOverride("margin_right",inset);
    }

    internal static ReportButtonVisibility GetReportButtonVisibility() =>
        instance?.preferences.ReportButtonVisibility ?? ReportButtonVisibility.MainMenuAndRun;

    internal static bool GetWindowVisible(HudWindow window)=>instance?.preferences.Hud.Panes[window].Enabled??false;

    internal static void SetWindowVisible(HudWindow window,bool visible)
    {
        if(instance!=null && GetWindowVisible(window)!=visible)instance.Hud.ChangePaneVisibility(window,visible);
    }

    internal static void SetReportButtonVisibility(ReportButtonVisibility value)
    {
        if(instance==null || !Enum.IsDefined(value) || instance.preferences.ReportButtonVisibility==value)return;
        instance.preferences.ReportButtonVisibility=value;
        ModRuntime.SavePreferences(instance.preferences);
        instance.DockLauncher(instance.tree.Root.GetVisibleRect().Size);
    }

    private enum ReportLocation { Unavailable, MainMenu, Run }

    private static ReportLocation CurrentReportLocation()
    {
        if(HistoryPage.HasLiveReport)return ReportLocation.Run;
        if(ModRuntime.ProfileId<0 || NGame.Instance?.RootSceneContainer is not {} scenes ||
            !GodotObject.IsInstanceValid(scenes))return ReportLocation.Unavailable;
        var menu=NGame.Instance.MainMenu;
        return GodotObject.IsInstanceValid(menu) && menu!.IsVisibleInTree() ? ReportLocation.MainMenu : ReportLocation.Unavailable;
    }

    private static readonly System.Reflection.PropertyInfo? BlitzMap=typeof(NTopBar).GetProperty("BlitzMap");
    private void UpdateLauncherHint()
    {
        string hint=launcher.AccessibilityName+"\n"+ModText.Get("shortcut.positionReportButton")+"\n"+HudShortcutHint;
        if(launcherCanCopySeed)
            hint+="\n"+ModText.Get("shortcut.copyHistorySeed",OS.HasFeature("macos")?"⌘C":"Ctrl+C");
        ReportHints.Set(launcher,hint);
    }

    private void DockLauncher(Vector2 viewport)
    {
        var location=CurrentReportLocation();
        if(location!=launcherLocation)launcherPlacement.Cancel();
        launcherLocation=location;
        launcher.Visible=!opened && preferences.ReportButtonVisibility switch
        {
            ReportButtonVisibility.MainMenuAndRun => location!=ReportLocation.Unavailable,
            ReportButtonVisibility.RunOnly => location==ReportLocation.Run,
            _ => false
        };
        if(location==ReportLocation.Unavailable){ if(opened)SetOpen(false); return; }
        if(!launcher.Visible){launcherPlacement.Cancel();return;}
        bool canCopySeed=location==ReportLocation.MainMenu && Game.NativeHistorySelection.CurrentSeed is {Length:>0};
        if(launcherCanCopySeed!=canCopySeed)
        {
            launcherCanCopySeed=canCopySeed;
            UpdateLauncherHint();
        }
        var (left,topOffset)=location==ReportLocation.MainMenu
            ?(preferences.MenuLauncherLeft,preferences.MenuLauncherTop)
            :(preferences.LauncherLeft,preferences.LauncherTop);
        if(launcherPlacement.Dragging || left!=null)
        {
            launcherPlacement.Place(viewport,Vector2.Zero,left,topOffset);
            return;
        }
        var top=NRun.Instance?.GlobalUi?.TopBar;
        var position=new Vector2(viewport.X-launcher.Size.X-16,68);
        if(top?.Pause is { } pause && GodotObject.IsInstanceValid(pause) && pause.IsVisibleInTree())
        {
            var rect=pause.GetGlobalTransformWithCanvas()*new Rect2(Vector2.Zero,pause.Size);
            position=new Vector2(rect.GetCenter().X-launcher.Size.X/2,rect.End.Y+5);
            if(top.Map is { } map && map.IsVisibleInTree())
            {
                var mapRect=map.GetGlobalTransformWithCanvas()*new Rect2(Vector2.Zero,map.Size);
                var slot=new Rect2(new Vector2(mapRect.Position.X-launcher.Size.X-2,
                    Math.Max(2,mapRect.GetCenter().Y-launcher.Size.Y/2)),launcher.Size);
                position=new Vector2(slot.Position.X,rect.End.Y+6);
                var occupied=new List<Rect2>();
                void Reserve(Control? control)
                {
                    if(control==null || !control.IsVisibleInTree())return;
                    var area=control.GetGlobalTransformWithCanvas()*new Rect2(Vector2.Zero,control.Size);
                    // BlitzMap spans the whole bar even when its own buttons are hidden.
                    if(area.Size.X>=viewport.X*.5f)
                    {
                        foreach(var child in control.GetChildren())if(child is Control part)Reserve(part);
                    }
                    else if(area.HasArea())occupied.Add(area);
                }
                foreach(var other in new Control?[]{top.Deck,top.Pause,top.Hp,top.Gold,top.RoomIcon,
                    top.FloorIcon,top.BossIcon,top.Timer,BlitzMap?.GetValue(top) as Control})
                    Reserve(other);
                foreach(var node in top.FindChildren("*","BaseButton",true,false))Reserve(node as Control);
                while(slot.Position.X>viewport.X*.5f)
                {
                    int blocker=occupied.FindIndex(box=>slot.Intersects(box.Grow(4)));
                    if(blocker<0){position=slot.Position;break;}
                    slot.Position=new Vector2(occupied[blocker].Position.X-launcher.Size.X-8,slot.Position.Y);
                }
            }
        }
        launcher.Position=new Vector2(Math.Clamp(position.X,0,Math.Max(0,viewport.X-launcher.Size.X)),
            Math.Clamp(position.Y,0,Math.Max(0,viewport.Y-launcher.Size.Y)));
    }

    internal bool wasInRun,hideSpectatorWindows;
    private void Tick()
    {
        if (!layer.IsInsideTree() || Inspection.InspectionActive()) return;
        History.CheckHistoryProfile();
        bool inRun=HistoryPage.HasLiveReport;
        if(inRun && !wasInRun && History.BrowsingHistory)History.ReturnFromHistory(Page.Overview);
        if(inRun!=wasInRun)UpdateHeader();
        wasInRun=inRun;
        var viewport = tree.Root.GetVisibleRect().Size;
        if (viewport.X <= 0 || viewport.Y <= 0) return;
        ulong now=Time.GetTicksMsec();
        if(launcherPlacement.Dragging || now>=nextDockCheck || viewport!=previousViewport)
        {
            DockLauncher(viewport);
            nextDockCheck=now+200;
        }
        var language = LocManager.Instance?.Language ?? TranslationServer.GetLocale();
        var languageChanged = previousLanguage != language;
        if (languageChanged)
        {
            previousLanguage = language;
            SetReportFont();
            UpdateHeader();
            Hud.UpdatePlayerOrderLabels();
        }
        if(viewport!=previousViewport)UpdateMargins(viewport);
        if (viewport != previousViewport || languageChanged) refreshRequested = true;
        hideSpectatorWindows=opened || inRun &&
            (NCapstoneContainer.Instance?.CurrentCapstoneScreen is NCapstoneSubmenuStack {Type:CapstoneSubmenuType.PauseMenu} ||
                ReportShortcutSettings.BlocksReportShortcut || RitsuReportSettings.MenuIsOpen());
        if(inRun && !hideSpectatorWindows)Hud.RefreshPlayerOrder(now);
        Hud.UpdateHudAvailability(inRun);
        Hud.RefreshHudHoverOrder();
        bool bodyChanged=Hud.UpdateCombatCollapse();
        if(Hud.hudTabsDirty || bodyChanged || languageChanged)Hud.ApplyHudCollapse();
        Rankings.UpdateAdditionalPanes(viewport,now,bodyChanged || viewport != previousViewport || languageChanged);
        LiveCards.UpdateDeckWindow(viewport,now,bodyChanged || viewport!=previousViewport,languageChanged);
        Roster.UpdateStatusWindow(viewport,now,bodyChanged || viewport!=previousViewport || languageChanged);
        if(Hud.connectedDrag!=null || (!hideSpectatorWindows && Hud.hudConnections.Count>0))Hud.UpdateConnectedHud();
        bool draggingHud=Hud.UpdateHudGroups(languageChanged);
        var hovered=draggingHud || LiveCards.deckOrder?.GetPopup().Visible==true?null:tree.Root.GuiGetHoveredControl();
        if(hovered!=null && Rankings.rankedFaces.TryGetValue(hovered,out var ranked) && ranked.Row.Source is {} source)
            cardPreview.Update(hovered,Hud.panes[ranked.Pane].Root.GetGlobalRect(),viewport,now,source.Row);
        else
        {
            var card=hovered as HudCardRow;
            Control owner=card?.Pile==MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand
                ?(Roster.handsWindow.IsAncestorOf(card)?Roster.handsWindow:Roster.statusWindow):LiveCards.deckWindow;
            cardPreview.Update(card,owner.GetGlobalRect(),viewport,now);
        }
        bool pickerOpen=PickerIsOpen();
        hints.Tick(tree.Root,null,draggingHud || pickerOpen);
        if (opened && !pickerOpen)
        {
            if(page==Page.History && History.archiveLoad is {IsCompleted:true})refreshRequested=true;
            bool dataChanged=page!=Page.Settings && !History.BrowsingHistory && previousRevision!=ModRuntime.Revision;
            if(refreshRequested || dataChanged && (pendingDetailRefresh!=null || now>=nextRefresh))
            {
                previousRevision=ModRuntime.Revision;
                nextRefresh=now+160;
                bool rebuild=refreshRequested || pendingDetailRefresh!=null || refreshLiveOverview?.Invoke()!=true;
                refreshRequested=false;
                if(rebuild)RenderReport();
            }
            else if(pendingDetailRefresh is {} refreshDetails)
            {
                pendingDetailRefresh=null;
                refreshDetails();
            }
        }
        previousViewport=viewport;
    }
}
