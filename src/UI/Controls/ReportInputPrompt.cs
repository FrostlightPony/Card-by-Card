using System.Collections.Generic;
using System.IO;
using Godot;

namespace CombatStatistics.UI;

// Small, cached key combinations. Explanations and localization belong to the caller.
internal static class ReportInputPrompt
{
    private static readonly Dictionary<(string,Color),Texture2D?> textures=[];

    internal static void ClearThemeCache()=>textures.Clear();

    internal static HBoxContainer Add(Container parent,string accessibleName,params string[] keys)=>
        Add(parent,accessibleName,ReportPalette.Ink,keys);

    internal static HBoxContainer Add(Container parent,string accessibleName,Color ink,params string[] keys)
    {
        var row=new HBoxContainer {Name="InputPrompt",AccessibilityName=accessibleName,
            MouseFilter=Control.MouseFilterEnum.Ignore};
        row.AddThemeConstantOverride("separation",2);
        parent.AddChild(row);
        for(int i=0;i<keys.Length;i++)
        {
            if(i>0)row.AddChild(Glyph("flair_plus",20,ink));
            var key=keys[i];
            if(key!="mouse_right_double")row.AddChild(Glyph(key,32,ink));
            else
            {
                var button=Glyph("mouse_right",32,ink);
                button.AddChild(Glyph("flair_number_2",32,ink));
                row.AddChild(button);
            }
        }
        return row;
    }

    private static TextureRect Glyph(string name,int size,Color ink)=>new()
    {
        Texture=Texture(name,ink),
        // Ignore the 3x texture's native minimum BEFORE assigning Size. The nested
        // double-click badge has no Container parent to shrink it afterwards.
        ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered,
        CustomMinimumSize=new Vector2(size,size),Size=new Vector2(size,size),
        SizeFlagsVertical=Control.SizeFlags.ShrinkCenter,
        MouseFilter=Control.MouseFilterEnum.Ignore
    };

    private static Texture2D? Texture(string name,Color ink)
    {
        var key=(name,ink);
        if(textures.TryGetValue(key,out var cached))return cached;
        using var stream=typeof(ReportInputPrompt).Assembly.GetManifestResourceStream("CombatStatistics.InputPrompts."+name+".svg");
        if(stream==null)return textures[key]=null;
        using var reader=new StreamReader(stream);
        string svg=reader.ReadToEnd().Replace("#FFFFFF","#"+ink.ToHtml(false))
            .Replace("#E73246","#"+ReportPalette.InputActive.ToHtml(false));
        using var pixels=new Image();
        // Render once with enough pixels for high-DPI settings pages, never on scroll/drag.
        return textures[key]=pixels.LoadSvgFromString(svg,3)==Error.Ok?ImageTexture.CreateFromImage(pixels):null;
    }
}
