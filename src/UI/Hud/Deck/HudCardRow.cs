using System;
using CombatStatistics.Game;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;

namespace CombatStatistics.UI;

internal sealed partial class HudCardRow : HBoxContainer
{
    internal LiveDeck.Entry Entry { get; private set; }=null!;
    internal PileType Pile { get; private set; }

    private const int Gap=5;
    private static string Title(LiveDeck.Entry entry)=>entry.Name.Length>0?entry.Name:GameLabels.Name(entry.Card.Id.ToString());

    internal int ListWidth=>Mathf.CeilToInt(GetMinimumSize().X);

    internal void FitList(float width)
    {
        CustomMinimumSize=new(width,0);
        if(ListWidth<=width)return;

        var title=GetNode<Label>("CardName");
        string full=title.Text;
        title.AccessibilityName=full;
        int mark=full.LastIndexOf('+');
        if(mark>0 && (mark==full.Length-1 || int.TryParse(full.AsSpan(mark+1),out _)))
        {
            var upgrade=(Label)title.Duplicate();
            upgrade.Name="Upgrade";
            upgrade.Text=full[mark..];
            upgrade.AccessibilityName="";
            AddChild(upgrade);
            MoveChild(upgrade,title.GetIndex()+1);
            title.Text=full[..mark];
        }
        title.SizeFlagsHorizontal=SizeFlags.ExpandFill;
        title.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsisForce;
    }

    internal static float TileHeight(Control parent,int size)=>
        size+12+Mathf.Ceil(parent.GetThemeFont("font").GetHeight(size));

    internal static HudCardRow Add(Container parent,LiveDeck.Entry entry,float cellWidth,int size,PileType pile,bool tile=false,bool showTitle=true,float tileHeight=0,float tileArtHeight=0)
    {
        float height=tile?(tileHeight>0?tileHeight:TileHeight(parent,size)):0;
        var row=new HudCardRow {Name=pile==PileType.Hand?"HandCard":"LiveDeckCard",Entry=entry,Pile=pile,
            CustomMinimumSize=new Vector2(cellWidth,height),
            SizeFlagsHorizontal=tile?SizeFlags.ShrinkBegin:SizeFlags.ExpandFill,MouseFilter=MouseFilterEnum.Pass};
        parent.AddChild(row);
        row.AddThemeConstantOverride("separation",Gap);
        Container content=row;
        if(tile)
        {
            var stack=new VBoxContainer {SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ShrinkCenter,
                MouseFilter=MouseFilterEnum.Ignore};
            stack.AddThemeConstantOverride("separation",0);
            row.AddChild(stack);
            content=stack;
        }
        var font=row.GetThemeFont("font");
        float artHeight=tile?tileArtHeight>0?tileArtHeight:Math.Max(1,Math.Min(cellWidth/1.4f,height-(showTitle?Mathf.Ceil(font.GetHeight(size)):0))):size+3;
        var portrait=new TextureRect {Name="CardArt",Texture=LiveDeck.Portrait(entry.Card),CustomMinimumSize=new Vector2(artHeight*1.4f,artHeight),
            SizeFlagsHorizontal=tile?SizeFlags.ShrinkCenter:SizeFlags.Fill,
            ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,StretchMode=TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter=Control.MouseFilterEnum.Ignore};
        content.AddChild(portrait);
        if(entry.Card.Enchantment is {} enchantment)
        {
            var emblem=new TextureRect {Name="DeckEnchantment",Texture=enchantment.Icon,
                ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered,
                AccessibilityName=enchantment.Title.GetFormattedText(),MouseFilter=Control.MouseFilterEnum.Ignore};
            portrait.AddChild(emblem);
            emblem.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight);
            emblem.OffsetTop=emblem.OffsetLeft=-Math.Min(18,artHeight);
        }
        string countText=entry.Count>1?"×"+entry.Count:"";
        var title=new Label {Name="CardName",Visible=showTitle,Text=Title(entry),
            CustomMinimumSize=new Vector2(tile?cellWidth:0,0),
            HorizontalAlignment=tile?HorizontalAlignment.Center:HorizontalAlignment.Left,
            TextOverrunBehavior=tile?TextServer.OverrunBehavior.TrimEllipsis:TextServer.OverrunBehavior.NoTrimming,
            SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin,
            MouseFilter=Control.MouseFilterEnum.Ignore};
        title.AddThemeFontSizeOverride("font_size",size);
        content.AddChild(title);
        if(entry.Card.CurrentUpgradeLevel>0)title.ThemeTypeVariation="ReportPositive";
        var copies=new Label {Name="Copies",Text=countText,Visible=countText.Length>0,MouseFilter=Control.MouseFilterEnum.Ignore};
        copies.AddThemeFontSizeOverride("font_size",size-2);
        copies.ThemeTypeVariation="ReportMuted";
        content.AddChild(copies);
        if(!tile && cellWidth>0)row.FitList(cellWidth);
        return row;
    }
}
