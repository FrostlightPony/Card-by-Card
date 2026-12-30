using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Godot;

namespace CombatStatistics.UI;

// Every visible color owned by the report resolves here. Transparent geometry and
// neutral texture/animation masks are deliberately not theme colors.
internal static class ReportPalette
{
    private static Dictionary<string,Color> seeds=ReportThemeCatalog.ResolveSeeds("parchment");
    private static Dictionary<string,Color> colors=ReportThemeCatalog.Generate(seeds);
    private static Dictionary<string,Color> displayedSeeds=seeds;
    internal static bool DarkMode { get; private set; }
    internal static string Preset { get; private set; }="parchment";

    internal static void Apply(ReportThemePreferences settings,bool legacyDark)
    {
        if(string.IsNullOrEmpty(settings.Preset))settings.Preset=legacyDark?"charcoal":"parchment";
        settings.CustomSeeds??=new();
        if(settings.Preset!="custom")settings.Preset=ReportThemeCatalog.Find(settings.Preset).Key;
        settings.CustomBase=ReportThemeCatalog.Find(settings.CustomBase).Key;
        Preset=settings.Preset;
        string basis=Preset=="custom"?settings.CustomBase:Preset;
        seeds=ReportThemeCatalog.ResolveSeeds(basis,Preset=="custom"?settings.CustomSeeds:null);
        displayedSeeds=ReportThemeCatalog.Appearance(seeds,settings.DarkMode);
        DarkMode=ReportThemeCatalog.IsDark(displayedSeeds["Background"]);
        colors=ReportThemeCatalog.GenerateDisplayed(displayedSeeds);
        sourceColors.Clear();
        MetricIconStyles.Normalize(settings);
        ReportIcons.RefreshMetricTheme(settings);
    }

    internal static Color MetricInk(string swatch)
    {
        if(swatch=="#ffffff")return Paper;
        Color tone=swatch switch
        {
            "#D95456"=>Harm,
            "#228D77"=>Sale,
            "#8865BD"=>Get("ChartDoom"),
            "#368EBD" or "#258E9A"=>BlockFill,
            "#617997"=>Ink,
            _=>Accent
        };
        return ReportThemeCatalog.MetricInk(new Color(swatch).Lerp(tone,.24f),colors);
    }

    internal static Color Get(string key)=>colors[key];
    internal static Dictionary<string,Color> SeedSnapshot()=>new(seeds,StringComparer.Ordinal);
    internal static Dictionary<string,Color> Snapshot()=>new(colors,StringComparer.Ordinal);
    public static Color Paper => Get("Paper");
    public static Color MidBackground => Get("MidBackground");
    public static Color EdgeBackground => Get("EdgeBackground");
    public static Color Header => Get("Header");
    public static Color Route => Get("Route");
    public static Color Rule => Get("Rule");
    public static Color GoldLine => Get("GoldLine");
    public static Color Track => Get("Track");
    public static Color TooltipShadow => Get("TooltipShadow");
    public static Color DialogTitleFace => Get("DialogTitleFace");
    public static Color LauncherFace => Get("LauncherFace");
    public static Color LauncherBorder => Get("LauncherBorder");
    public static Color Ink => Get("Ink");
    public static Color Muted => Get("Muted");
    internal static Color CardOrigin(bool special)=>ReportThemeCatalog.MetricInk(
        Muted.Lerp(special?new Color("#49824f"):new Color("#416f99"),.72f),colors);
    public static Color Accent => Get("Accent");
    public static Color DialogTitleInk => Get("DialogTitleInk");
    public static Color DamageOutline => Get("DamageOutline");
    public static Color FloatingInk => Get("FloatingInk");
    public static Color FloatingAccent => Get("FloatingAccent");
    public static Color FloatingMuted => Get("FloatingMuted");
    public static Color FloatingPositive => Get("FloatingPositive");
    public static Color FloatingWarning => Get("FloatingWarning");
    public static Color FloatingShadow => Get("FloatingShadow");
    public static Color ButtonFace => Get("ButtonFace");
    public static Color Hover => Get("Hover");
    public static Color Selected => Get("Selected");
    public static Color Avatar => Get("Avatar");
    public static Color AvatarSelected => Get("AvatarSelected");
    public static Color ScrollThumb => Get("ScrollThumb");
    public static Color InputActive => Get("InputActive");
    public static Color AvatarTint => Get("AvatarTint");
    public static Color Harm => Get("Harm");
    public static Color InProgress => Get("InProgress");
    public static Color BaseDamage => Get("BaseDamage");
    public static Color DamageAssist => Get("DamageAssist");
    public static Color TeammateAssist => Get("TeammateAssist");
    public static Color Damage => Get("Damage");
    public static Color Sale => Get("Sale");
    public static Color RouteHealth => Get("RouteHealth");
    public static Color BlockFill => Get("BlockFill");
    public static Color BlockOutline => Get("BlockOutline");
    public static Color BlockShadow => Get("BlockShadow");
    public static Color BlockFlash => Get("BlockFlash");
    public static Color EffectiveDoom => Get("EffectiveDoom");
    public static Color Unsplit => Get("Unsplit");
    public static Color Unowned => Get("Unowned");
    public static Color SourceHaunt => Get("SourceHaunt");
    public static Color SourceSerpent => Get("SourceSerpent");
    public static Color SourceSpeedster => Get("SourceSpeedster");
    public static Color SourceFlesh => Get("SourceFlesh");
    public static Color SourcePoison => Get("SourcePoison");
    public static Color SourceUnderworld => Get("SourceUnderworld");
    public static Color SourceBlight => Get("SourceBlight");
    public static Color SourceCountdown => Get("SourceCountdown");
    public static Color SourceOblivion => Get("SourceOblivion");
    public static Color SourceDeath => Get("SourceDeath");
    public static Color SourceDeathbringer => Get("SourceDeathbringer");
    public static Color SourceEnd => Get("SourceEnd");
    public static Color SourcePulse => Get("SourcePulse");
    public static Color SourceEscape => Get("SourceEscape");
    public static Color SourceScourge => Get("SourceScourge");
    public static Color SourceDoomPotion => Get("SourceDoomPotion");
    public static Color SourceUnknown => Get("SourceUnknown");
    public static Color Series3 => Get("Series3");
    public static Color Series4 => Get("Series4");
    public static Color Series5 => Get("Series5");
    public static Color Series6 => Get("Series6");
    public static Color Series7 => Get("Series7");
    public static Color Series8 => Get("Series8");
    public static Color Series9 => Get("Series9");
    public static Color Series10 => Get("Series10");
    public static Color Series11 => Get("Series11");
    public static Color Series12 => Get("Series12");
    public static Color OwnBonus1 => Get("OwnBonus1");
    public static Color OwnBonus2 => Get("OwnBonus2");
    public static Color OwnBonus3 => Get("OwnBonus3");
    public static Color OwnBonus4 => Get("OwnBonus4");
    public static Color AllyBonus1 => Get("AllyBonus1");
    public static Color AllyBonus2 => Get("AllyBonus2");
    public static Color AllyBonus3 => Get("AllyBonus3");
    public static Color AllyBonus4 => Get("AllyBonus4");

    internal static Color ControlFill(bool selected)=>selected?Accent:ButtonFace;
    internal static Color ControlBorder(bool selected)=>selected?Accent:GoldLine;
    internal static Color WithOpacity(Color color,float alpha)=>new(color,color.A*alpha);

    internal static void ConfigureTextTheme(Theme theme,bool floating=false,Func<string,Color>? palette=null)
    {
        var color=palette??Get;
        theme.SetColor("font_color","Label",color(floating?"FloatingInk":"Ink"));
        Tone("ReportAccent",color("Accent"),color("FloatingAccent"));
        Tone("ReportMuted",color("Muted"),color("FloatingMuted"));
        Tone("ReportPositive",color("Sale"),color("FloatingPositive"));
        Tone("ReportWarning",color("Harm"),color("FloatingWarning"));
        void Tone(string name,Color normal,Color bright)
        {
            theme.SetTypeVariation(name,"Label");
            theme.SetColor("font_color",name,floating?bright:normal);
        }
    }

    internal static Color Player(int seat)=>seat switch
    {
        0=>Get("Player1"),1=>Get("Player2"),2=>Get("Player3"),3=>Get("Player4"),
        <0=>Unowned,
        _=>ReportThemeCatalog.PlayerColor(displayedSeeds["Accent"],displayedSeeds["Background"],seat)
    };

    // Common categories are generated once. Additional seats and sources use the
    // same seed-based rule, without collapsing arbitrarily many sources to 12 hues.
    internal static Color Series(int index)=>index switch
    {
        0=>TeammateAssist,1=>DamageAssist,
        2=>Series3,
        3=>Series4,
        4=>Series5,
        5=>Series6,
        6=>Series7,
        7=>Series8,
        8=>Series9,
        9=>Series10,
        10=>Series11,
        11=>Series12,
        _=>ReportThemeCatalog.Category(displayedSeeds["Accent"],displayedSeeds["Background"],index*.618034f)
    };
    internal static Color Bonus(bool self,int index)=>index<4?Get((self?"OwnBonus":"AllyBonus")+(index+1)):
        ReportThemeCatalog.Category(displayedSeeds[self?"Accent":"Positive"],displayedSeeds["Background"],(index*.618034f)%1*.18f);
    private static readonly Dictionary<string,Color> sourceColors=new(StringComparer.Ordinal);
    public static Color TriggerSource(string source)=>source switch
    {
        Core.CommandSource.Id=>CardOrigin(true),
        "POWER.HAUNT_POWER" or "CARD.HAUNT" => SourceHaunt,
        "POWER.SERPENT_FORM_POWER" or "CARD.SERPENT_FORM" => SourceSerpent,
        "POWER.SPEEDSTER_POWER" or "CARD.SPEEDSTER" => SourceSpeedster,
        "POWER.SLEIGHT_OF_FLESH_POWER" or "CARD.SLEIGHT_OF_FLESH" => SourceFlesh,
        "POWER.POISON_POWER" => SourcePoison,
        "POWER.REAPER_FORM_POWER" or "CARD.REAPER_FORM" => EffectiveDoom,
        "POWER.UNDERWORLD_POWER" or "CARD.UNDERWORLD" => SourceUnderworld,
        "CARD.BLIGHT_STRIKE" => SourceBlight,
        "POWER.COUNTDOWN_POWER" or "CARD.COUNTDOWN" => SourceCountdown,
        "POWER.OBLIVION_POWER" or "CARD.OBLIVION" => SourceOblivion,
        "CARD.DEATH" => SourceDeath,
        "CARD.DEATHBRINGER" => SourceDeathbringer,
        "CARD.END_OF_DAYS" => SourceEnd,
        "CARD.NEGATIVE_PULSE" => SourcePulse,
        "CARD.NO_ESCAPE" => SourceEscape,
        "CARD.SCOURGE" => SourceScourge,
        "POTION.POTION_OF_DOOM" => SourceDoomPotion,
        "" or "UNKNOWN" => SourceUnknown,
        _=>ColorFromSourceId(source)
    };
    private static Color ColorFromSourceId(string source)
    {
        if(sourceColors.TryGetValue(source,out var color))return color;
        byte[] hash=SHA256.HashData(Encoding.UTF8.GetBytes(source));
        color=ReportThemeCatalog.Category(displayedSeeds["Accent"],displayedSeeds["Background"],(hash[0]*256+hash[1])/65536f);
        // Imported reports may introduce arbitrary IDs; bound the reusable cache.
        if(sourceColors.Count>=512)sourceColors.Clear();
        sourceColors[source]=color;
        return color;
    }
}
