using System.Collections.Generic;
using System.IO;
using Godot;

namespace CombatStatistics.UI;

internal static class ReportIcons
{
    private static readonly Dictionary<string,Texture2D?> Cache=new();
    private static readonly Dictionary<ImageTexture,string> MetricIds=new();
    private static readonly Dictionary<(Texture2D Art,Texture2D Arrow),ImageTexture> ResourceIcons=new();
    private static ReportThemePreferences theme=new();
    private static readonly Dictionary<string,string> MetricColors=new();

    // Update existing textures as well as new rows. HUD buttons retain their
    // textures when a report changes theme, even if the report itself redraws.
    internal static void RefreshMetricTheme(ReportThemePreferences selection,MetricIconStyles.Group? changed=null)
    {
        theme=selection;
        if(changed==null)MetricColors.Clear();
        foreach(var (texture,id) in MetricIds)
        {
            if(changed!=null && System.Array.IndexOf(changed.Icons,id)<0)continue;
            using var image=LoadMetric(id,MetricIconStyles.StyleFor(theme,id));
            if(image!=null)texture.Update(image);
        }
        if(changed==null || changed.Key=="energy")
            foreach(var (layers,texture) in ResourceIcons)
            {
                using var image=ResourceImage(layers.Art,layers.Arrow);
                if(image!=null)texture.Update(image);
            }
    }

    // Keep the provider's own art. Only the action marker and the fallback token use our palette.
    internal static Texture2D? Resource(Texture2D? art,bool spent)
    {
        var arrow=Metric(spent?"resourceSpend":"resourceGain");
        art??=Metric("resourceUnit");
        if(arrow==null || art==null)return art;
        if(ResourceIcons.TryGetValue((art,arrow),out var cached))return cached;
        using var result=ResourceImage(art,arrow);
        if(result==null)return art;
        return ResourceIcons[(art,arrow)]=ImageTexture.CreateFromImage(result);
    }

    private static Image? ResourceImage(Texture2D art,Texture2D arrow)
    {
        // AtlasTexture.GetImage crops before decompressing, which fails on compressed atlases.
        var atlas=art as AtlasTexture;
        using var sheet=(atlas?.Atlas??art).GetImage();
        if(sheet==null || sheet.IsEmpty() || (sheet.IsCompressed() && sheet.Decompress()!=Error.Ok))return null;
        using var region=atlas!=null && atlas.Region.HasArea()?sheet.GetRegion((Rect2I)atlas.Region):null;
        var icon=region??sheet;
        if(icon.IsEmpty())return null;
        using var marker=arrow.GetImage();
        if(marker==null)return null;
        int size=marker.GetWidth();
        float scale=size*.68f/System.Math.Max(icon.GetWidth(),icon.GetHeight());
        icon.Resize(System.Math.Max(1,Mathf.RoundToInt(icon.GetWidth()*scale)),
            System.Math.Max(1,Mathf.RoundToInt(icon.GetHeight()*scale)),Image.Interpolation.Lanczos);
        icon.Convert(marker.GetFormat());
        var output=Image.CreateEmpty(size,size,false,marker.GetFormat());
        var position=new Vector2I(size*7/20,size*7/20)-icon.GetSize()/2;
        output.BlitRect(icon,new Rect2I(Vector2I.Zero,icon.GetSize()),position);
        output.BlendRect(marker,new Rect2I(Vector2I.Zero,marker.GetSize()),Vector2I.Zero);
        return output;
    }

    private static Image? LoadMetric(string id,string style)
    {
        using var data=typeof(ReportIcons).Assembly.GetManifestResourceStream($"CombatStatistics.Metrics.{style}.{id}.svg");
        if(data==null)return null;
        using var reader=new StreamReader(data);
        var image=new Image();
        string svg=reader.ReadToEnd();
        if(image.LoadSvgFromString(style=="color"?svg:ThemedSvg(svg),3)==Error.Ok)return image;
        image.Dispose();
        return null;
    }

    private static string ThemedSvg(string source)
    {
        return System.Text.RegularExpressions.Regex.Replace(source,"#[0-9a-fA-F]{6}",match=>
        {
            if(MetricColors.TryGetValue(match.Value,out var color))return color;
            return MetricColors[match.Value]="#"+ReportPalette.MetricInk(match.Value).ToHtml(false);
        });
    }

    // Dialog previews show all three styles at once and must never replace live textures.
    internal static ImageTexture? CreateMetricTexture(string id,string style)
    {
        using var image=LoadMetric(id,style);
        return image==null?null:ImageTexture.CreateFromImage(image);
    }

    // Each report metric owns its artwork. Only identical actions share an
    // asset. The surrounding row or player portrait identifies the source.
    internal static Texture2D? Metric(string metric)
    {
        string id=metric switch
        {
            "receivedGenerated" or "cardCreated"=>"generated",
            "receivedExhaust" or "selfExhaust" or "exhausted"=>"exhaust",
            "receivedTransform"=>"cardTransformed",
            "cardFetched"=>"retrieve",
            "cardDiscarded" or "cardRemoved"=>"deckRemoved",
            "cardAfflicted"=>"cardEnchanted",
            "drawReduced"=>"drawBlocked",
            "hpLossPreventedHits"=>"blockAbsorbed",
            "hpLossLimitTurn"=>"playLimitTurn",
            "petIntercepted"=>"damagePrevented",
            "petInterceptHits"=>"hitCount",
            "rewardReroll"=>"rewardOption",
            "rewardRerolled"=>"rewardOptionUsed",
            "resourceGained"=>"energy",
            "totalDamage"=>"damage",
            "block"=>"blockGained",
            "prevented" or "legacyPrevented"=>"blockAbsorbed",
            "equivalentBlock" or "weakPrevented"=>"damagePrevented",
            "bonusDamage"=>"assist",
            "buff"=>"powerStacksAdded",
            "debuff"=>"powerStacksReduced",
            _=>metric
        };
        string key="metric/"+id;
        if(Cache.TryGetValue(key,out var cached))return cached;
        var icon=CreateMetricTexture(id,MetricIconStyles.StyleFor(theme,id));
        if(icon==null)return Cache[key]=null;
        MetricIds.Add(icon,id);
        return Cache[key]=icon;
    }

    internal static Texture2D? Health(string kind)=>Metric(kind);

    internal static Texture2D? Line(string name,Color? tint=null)
    {
        string stroke=tint?.ToHtml(false)??"ffffff";
        string key=tint==null?name:name+stroke;
        if(Cache.TryGetValue(key,out var icon))return icon;
        string path=name switch
        {
            "compact"=>"M3 3h7v7H3Z M14 3h7v7h-7Z M3 14h7v7H3Z M14 14h7v7h-7Z",
            "stack"=>"M3 7 12 2 21 7 12 12Z M3 12 12 17 21 12 M3 17 12 22 21 17",
            "compare"=>"M2 4h7v16H2Z M15 4h7v16h-7Z M6 9h12M6 15h12 M8 7 6 9 8 11 M16 13l2 2-2 2",
            "medal"=>"M7 3h10v6a5 5 0 0 1-10 0Z M7 5H3q0 6 5 6 M17 5h4q0 6-5 6 M12 14v6 M7 21h10",
            "crown"=>"M3 6l5 5 4-8 4 8 5-5-2 11H5Z M6 21h12",
            "shield"=>"M12 2 3 6v5q0 7 9 11 9-4 9-11V6Z M8 12l3 3 5-6",
            "bolt"=>"M14 2 4 14h7l-1 8 10-13h-7Z",
            "repeat"=>"M16 2l4 4-4 4 M20 6H8a5 5 0 0 0-5 5v2 M8 22l-4-4 4-4 M4 18h12a5 5 0 0 0 5-5v-2",
            "duo"=>"M9 14l6-5 M10 7a5 5 0 1 0 0 10l2-2 M14 17a5 5 0 1 0 0-10l-2 2",
            "donkey"=>"M8 9Q3 6 5 2q4 2 5 6h4q1-4 5-6 2 4-3 7l1 8q0 5-5 5t-5-5Z M10 12v.5 M14 12v.5 M8 17q4-2 8 0",
            "copy"=>"M15 8H5v13h10z M9 5V3h10v13h-1",
            "image"=>"M3 4h18v16H3z M3 17l6-6 5 5 3-3 4 4 M16 8a1.5 1.5 0 1 0 0 .1",
            "sun"=>"M17 12a5 5 0 1 1-10 0 5 5 0 0 1 10 0 M12 2v2 M12 20v2 M2 12h2 M20 12h2 M5 5l1.5 1.5 M17.5 17.5L19 19 M5 19l1.5-1.5 M17.5 6.5L19 5",
            "moon"=>"M20.8 14.1A9 9 0 0 1 9.9 3.2 9 9 0 1 0 20.8 14.1Z",
            "close"=>"M5 5l14 14 M5 19L19 5",
            "windows"=>"M3 4h14v12H3z M3 8h14 M7 20h14V8",
            "book"=>"M12 6Q8 3 2 5v14q6-2 10 1 4-3 10-1V5Q16 3 12 6v14",
            "emptyPotion"=>"M9 3h6 M10 3v6a6.5 6.5 0 1 0 4 0V3 M10 6h4",
            "keyboard"=>"M2 5h20v14H2z M5 9h1m3 0h1m3 0h1m3 0h1 M5 12h1m3 0h1m3 0h1m3 0h1 M7 15h10",
            "transfer"=>"M7 3v14m-4-4 4 4 4-4 M17 21V7m-4 4 4-4 4 4",
            "back"=>"M20 12H4 M11 5l-7 7 7 7",
            "horizontal"=>"M3 3v18 M6 5h14v2H6z M6 11h10v2H6z M6 17h5v2H6z",
            "bars"=>"M3 21h18 M5 17v-6h3v6z M11 17V4h3v13z M17 17V8h3v9z",
            "line"=>"M3 3v18h18 M6 15l5-6 4 3 6-8",
            "pie"=>"M12 3a9 9 0 1 0 .01 0 M12 8a4 4 0 1 0 .01 0 M12 3v5 M16 12h5",
            "boxplot"=>"M8 3h8 M12 3v4 M6 7h12v10H6z M6 12h12 M12 17v4 M8 21h8",
            _=>""
        };
        if(path.Length==0)return null;
        using var image=new Image();
        string svg=$"""<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="{path}" stroke="#{stroke}" fill="none" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"/></svg>""";
        return Cache[key]=image.LoadSvgFromString(svg,3)==Error.Ok?ImageTexture.CreateFromImage(image):null;
    }

    internal static void Tint(Button button)
    {
        foreach(string state in new[]{"icon_normal_color","icon_hover_color","icon_pressed_color","icon_hover_pressed_color","icon_focus_color"})
            button.AddThemeColorOverride(state,ReportPalette.Ink);
    }
}
