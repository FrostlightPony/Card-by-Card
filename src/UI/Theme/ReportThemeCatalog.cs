using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace CombatStatistics.UI;

// Store five RGB seeds rather than engine resources or dozens of derived colors.
public sealed class ReportThemePreferences
{
    public string Preset { get; set; }="";
    public string CustomBase { get; set; }="parchment";
    public Dictionary<string,string> CustomSeeds { get; set; }=new();
    public bool? DarkMode { get; set; }
    public string IconStyle { get; set; }="line";
    public Dictionary<string,string> IconOverrides { get; set; }=new();
}

internal static class ReportThemeCatalog
{
    internal static readonly string[] Seeds=["Background","Text","Accent","Positive","Warning"];
    internal sealed record Preset(string Key,string Background,string Text,string Accent,string Positive,string Warning,bool Hidden=false);
    internal static readonly Preset[] Presets=[
        new("parchment","fbf5e6","2f2922","966920","375c35","a6342d"),
        new("charcoal","25282c","e9edf1","a8b4c0","80ad9b","ce8589"),
        new("forest","192f27","e7f2e8","63bd8b","9bc976","e39a77"),
        new("indigo","222842","edf0ff","8495f2","72c8bb","e594b2"),
        new("aurora","0c1d31","eff8ff","a895ff","58e4d7","ff9778"),
        // Loosely inspired: cyan focus, misty ice surfaces and softened blue/rose.
        new("frostlit","edf8fb","354965","4ee2dc","7b9ed9","b97491",Hidden:true)
    ];
    internal static IEnumerable<Preset> VisiblePresets=>Presets.Where(p=>!p.Hidden);

    internal static Preset Find(string? key)=>Presets.FirstOrDefault(p=>p.Key==key)??Presets[0];
    internal static bool IsDark(Color background)=>Luminance(background)<.35f;

    internal static Dictionary<string,Color> ResolveSeeds(string preset,IReadOnlyDictionary<string,string>? custom=null)
    {
        var p=Find(preset);
        string[] defaults=[p.Background,p.Text,p.Accent,p.Positive,p.Warning];
        var result=new Dictionary<string,Color>(StringComparer.Ordinal);
        for(int i=0;i<Seeds.Length;i++)
        {
            string value=custom!=null && custom.TryGetValue(Seeds[i],out var saved) && ValidHex(saved)?saved:defaults[i];
            result[Seeds[i]]=new Color(new Color(value),1);
        }
        return result;
    }

    // Appearance is independent from preset identity and saved seed values.
    // Apply from the original seeds each time, so repeated toggles never drift.
    internal static Dictionary<string,Color> Appearance(IReadOnlyDictionary<string,Color> seeds,bool? darkMode)
    {
        var result=seeds.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
        bool originalDark=IsDark(seeds["Background"]);
        if(darkMode==null || darkMode==originalDark)return result;
        bool dark=darkMode.Value;
        Color background=seeds["Background"],text=seeds["Text"];
        // Light surfaces carry only a tint of the original hue. Keeping a dark
        // surface's saturation at near-white value makes mint/lavender blocks.
        float saturation=dark?Math.Clamp(background.S,.04f,.26f):Math.Clamp(background.S*.18f,.025f,.08f);
        result["Background"]=Color.FromHsv(background.H,saturation,dark?.16f:.97f);
        result["Text"]=Color.FromHsv(text.H,Math.Clamp(text.S,.04f,.25f),dark?.92f:.18f);
        return result;
    }

    internal static Dictionary<string,Color> Generate(IReadOnlyDictionary<string,Color> seeds,bool? darkMode=null)
        =>GenerateDisplayed(Appearance(seeds,darkMode));

    // Theme-choice chips need only five colors, not the full semantic palette.
    internal static Color[] Swatches(IReadOnlyDictionary<string,Color> seeds,bool? darkMode)
    {
        var appearance=Appearance(seeds,darkMode);
        Color bg=appearance["Background"];
        return [bg,Readable(appearance["Text"],bg,4.5f),seeds["Accent"],seeds["Positive"],seeds["Warning"]];
    }

    internal static Dictionary<string,Color> GenerateDisplayed(IReadOnlyDictionary<string,Color> seeds)
    {
        Color bg=seeds["Background"],accent=seeds["Accent"],positive=seeds["Positive"],warning=seeds["Warning"];
        Color ink=Readable(seeds["Text"],bg,4.5f);
        bool dark=IsDark(bg);
        Color emphasis=Readable(accent,bg,4.5f),good=Readable(positive,bg,4.5f),bad=Readable(warning,bg,4.5f);
        Color floatingInk=ink.Lightened(.85f),shadow=new(bg.Darkened(.85f),.85f);
        Color face=bg.Lerp(accent,dark?.10f:.06f),edge=bg.Lerp(accent,dark?.14f:.16f);
        Color rule=bg.Lerp(ink,dark?.30f:.26f),focus=Readable(accent,bg);
        // Keep Doom recognizably violet even when a custom palette changes its accent.
        float doomHue=.78f+.14f*Mathf.Wrap(accent.H-.78f,-.5f,.5f);
        Color doom=Color.FromHsv(doomHue,Math.Clamp(accent.S,.52f,.85f),dark?.94f:.68f);
        Color pairedDamage=Math.Abs(Mathf.Wrap(accent.H-doomHue,-.5f,.5f))<.18f && accent.S>.18f
            ?Rotate(accent,.42f):accent;
        var colors=new Dictionary<string,Color>(StringComparer.Ordinal)
        {
            ["Paper"]=bg,["MidBackground"]=bg.Lerp(accent,.04f),["EdgeBackground"]=edge,
            ["Header"]=bg.Lerp(accent,dark?.20f:.32f),["Route"]=bg.Lerp(accent,.10f),
            ["Ink"]=ink,["Muted"]=Readable(ink.Lerp(bg,.26f),bg,4.5f),["Accent"]=emphasis,
            ["Rule"]=rule,["GoldLine"]=focus,["Track"]=bg.Lerp(ink,.13f),
            ["ButtonFace"]=face,["Hover"]=bg.Lerp(accent,dark?.19f:.18f),
            ["Selected"]=bg.Lerp(accent,dark?.30f:.34f),
            ["Avatar"]=bg.Lerp(accent,.13f),["AvatarSelected"]=bg.Lerp(accent,.29f),
            ["AvatarTint"]=Colors.White, // neutral multiplier: original portrait pixels
            ["ScrollThumb"]=bg.Lerp(accent,.58f),["InputActive"]=emphasis,
            ["TooltipShadow"]=new Color(bg.Darkened(.80f),dark?.44f:.22f),
            ["DialogTitleFace"]=edge,["DialogTitleInk"]=ink,
            ["LauncherFace"]=new Color(bg,.94f),["LauncherBorder"]=focus,
            ["DamageOutline"]=bg,["FloatingInk"]=floatingInk,
            ["ChartDamage"]=Readable(pairedDamage,bg,4.5f),["ChartDoom"]=Readable(doom,bg,4.5f),
            ["FloatingMuted"]=floatingInk.Lerp(bg.Lightened(.6f),.25f),
            ["FloatingAccent"]=accent.Lightened(.65f),["FloatingPositive"]=positive.Lightened(.65f),
            ["FloatingWarning"]=warning.Lightened(.65f),["FloatingShadow"]=shadow,
            ["Harm"]=bad,["Sale"]=good,["Damage"]=accent,
            ["BaseDamage"]=ink.Lerp(bg,.30f),["DamageAssist"]=Readable(accent.Lerp(warning,.40f),bg),
            ["TeammateAssist"]=Readable(accent.Lerp(positive,.50f),bg),
            ["InProgress"]=Rotate(accent,.12f),["RouteHealth"]=bad,
            ["BlockFill"]=Readable(accent.Lerp(positive,.65f),bg),
            ["BlockOutline"]=positive.Lerp(accent,.35f),["BlockShadow"]=new Color(positive,.69f),
            ["BlockFlash"]=positive.Lightened(.85f),["EffectiveDoom"]=Rotate(accent,.20f),
            ["Unsplit"]=ink.Lerp(bg,.40f),["Unowned"]=Readable(accent.Lerp(ink,.35f),bg),
            ["SourceHaunt"]=Readable(positive.Lerp(accent,.18f),bg),["SourceSerpent"]=good,
            ["SourceSpeedster"]=Rotate(accent,.10f),["SourceFlesh"]=bad,
            ["SourcePoison"]=Rotate(positive,-.09f),["SourceUnderworld"]=Rotate(accent,.18f),
            ["SourceBlight"]=Readable(warning.Lerp(accent,.3f),bg),["SourceCountdown"]=Rotate(accent,-.12f),
            ["SourceOblivion"]=Rotate(accent,.25f),["SourceDeath"]=Readable(warning.Lerp(ink,.2f),bg),
            ["SourceDeathbringer"]=Rotate(warning,.07f),["SourceEnd"]=bad,
            ["SourcePulse"]=Rotate(accent,-.07f),["SourceEscape"]=Readable(positive.Lerp(ink,.20f),bg),
            ["SourceScourge"]=Readable(warning.Lerp(positive,.5f),bg),["SourceDoomPotion"]=Rotate(positive,-.18f),
            ["SourceUnknown"]=ink.Lerp(bg,.32f)
        };
        for(int seat=0;seat<4;seat++)colors["Player"+(seat+1)]=PlayerColor(accent,bg,seat);
        for(int i=3;i<=12;i++)colors["Series"+i]=Rotate(accent,(i-2)*.618034f);
        for(int i=1;i<=4;i++)
        {
            colors["OwnBonus"+i]=Rotate(accent,(i-1)*.045f);
            colors["AllyBonus"+i]=Rotate(positive,(i-1)*.045f);
        }
        return colors;

        Color Rotate(Color basis,float offset)=>Category(basis,bg,offset);
    }

    // Keep opposing hues for adjacent seats. Large fills follow the user's saturation
    // without forcing a muted custom accent to become a vivid chart color.
    internal static Color PlayerColor(Color accent,Color background,int seat)
    {
        float offset=seat switch {0=>0,1=>.5f,2=>.25f,3=>.75f,_=>.125f+(seat-4)*.618034f};
        var fill=Color.FromHsv((accent.H+offset)%1,.28f+.24f*accent.S,IsDark(background)?.82f:.64f);
        return Readable(fill,background);
    }

    internal static Color Category(Color basis,Color background,float offset)
    {
        float hue=(basis.H+offset)%1;
        if(hue<0)hue+=1;
        return Readable(Color.FromHsv(hue,Math.Clamp(basis.S,.32f,.72f),Math.Clamp(basis.V,.40f,.90f)),background);
    }

    // Seeds express hue and intent. Generated text is corrected for contrast,
    // including when only the background seed changes between light and dark.
    private static Color Readable(Color color,Color background,float minimum=3f)
    {
        float bg=Luminance(background);
        bool lighten=bg<.179f;
        for(int i=0;i<24;i++)
        {
            float fg=Luminance(color);
            if((Math.Max(bg,fg)+.05f)/(Math.Min(bg,fg)+.05f)>=minimum)return color;
            color=lighten?color.Lightened(.12f):color.Darkened(.12f);
        }
        return lighten?color.Lightened(1):color.Darkened(1);
    }

    // A metric texture can appear on both an ordinary row and an active tab.
    // Choose one foreground that stays legible on both ends of that tint range.
    internal static Color MetricInk(Color source,IReadOnlyDictionary<string,Color> palette)
    {
        float paper=Luminance(palette["Paper"]);
        float selected=Luminance(palette["Selected"]);
        float low=Math.Min(paper,selected),high=Math.Max(paper,selected);
        bool lighten=1.05f/(high+.05f)>(low+.05f)/.05f;
        for(int i=0;i<24;i++)
        {
            float fg=Luminance(source);
            float contrast=lighten?(fg+.05f)/(high+.05f):(low+.05f)/(fg+.05f);
            float onPaper=lighten?(fg+.05f)/(paper+.05f):(paper+.05f)/(fg+.05f);
            if(contrast>=3.1f && onPaper>=4.5f)return source;
            source=lighten?source.Lightened(.10f):source.Darkened(.10f);
        }
        return lighten?Colors.White:Colors.Black;
    }

    private static float Luminance(Color color)
    {
        static float Linear(float c)=>c<=.04045f?c/12.92f:MathF.Pow((c+.055f)/1.055f,2.4f);
        return .2126f*Linear(color.R)+.7152f*Linear(color.G)+.0722f*Linear(color.B);
    }

    private static bool ValidHex(string? value)
    {
        if(string.IsNullOrWhiteSpace(value))return false;
        var span=value.AsSpan();
        if(span[0]=='#')span=span[1..];
        if(span.Length!=6 && span.Length!=8)return false;
        foreach(char c in span)if(!Uri.IsHexDigit(c))return false;
        return true;
    }
}
