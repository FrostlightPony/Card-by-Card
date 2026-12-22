using System;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Models;

namespace CombatStatistics.UI;

// A single potion slot; callers own slot count, ordering and overflow layout.
internal sealed partial class ReportPotionSlot : PanelContainer
{
    private readonly TextureRect art=new() {Name="PotionIcon",CustomMinimumSize=new Vector2(16,16),
        ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered,
        MouseFilter=MouseFilterEnum.Ignore};
    private float opacity=1;
    private readonly Label countLabel=new() {MouseFilter=MouseFilterEnum.Ignore,
        HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom};
    private readonly Label acquiredLabel=new() {MouseFilter=MouseFilterEnum.Ignore,Text="+",
        HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Visible=false};

    internal ReportPotionSlot()
    {
        MouseFilter=MouseFilterEnum.Pass;
        SizeFlagsHorizontal=SizeFlagsVertical=SizeFlags.ShrinkBegin;
        SetSide(20);
        AddChild(art);
        var overlay=new Control {MouseFilter=MouseFilterEnum.Ignore};
        AddChild(overlay);
        foreach(var label in new[]{countLabel,acquiredLabel})
        {
            overlay.AddChild(label);
            label.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            label.AddThemeFontSizeOverride("font_size",12);
            label.AddThemeColorOverride("font_color",Colors.White);
            label.AddThemeColorOverride("font_outline_color",Colors.Black);
            label.AddThemeConstantOverride("outline_size",3);
        }
        RefreshStyle();
    }

    internal static float PixelSide(float side)=>Math.Max(20,MathF.Floor(side));

    internal void SetSide(float side)=>CustomMinimumSize=Vector2.One*PixelSide(side);

    internal void SetOpacity(float value)
    {
        opacity=Math.Clamp(value,0,1);
        HudOpacity.Apply(this,"panel",opacity);
    }

    internal void RefreshStyle()
    {
        if(art.Texture==ReportIcons.Line("emptyPotion"))art.Modulate=ReportPalette.WithOpacity(ReportPalette.Muted,.42f);
        var style=CombatReportOverlay.Plate(ReportPalette.MidBackground,ReportPalette.Rule,3);
        style.ContentMarginLeft=style.ContentMarginRight=style.ContentMarginTop=style.ContentMarginBottom=2;
        AddThemeStyleboxOverride("panel",style);
        HudOpacity.Apply(this,"panel",opacity);
    }

    internal void SetPotion(PotionModel? potion,int slotNumber)
    {
        if(potion==null) {SetRecordedPotion(null,slotNumber);return;}
        string description;
        try {description=RoomPage.DescriptionText(potion.DynamicDescription.GetFormattedText());}
        catch(Exception) {description=RoomPage.ItemDescription(potion.Id.ToString());}
        SetRecordedPotion(new(potion.Id.ToString(),GameLabels.Name(potion.Id.ToString()),description),slotNumber);
    }

    internal void SetRecordedPotion(PotionSnapshot? potion,int slotNumber,string? context=null,bool used=false,int count=0,bool acquired=false)
    {
        art.Texture=potion==null?ReportIcons.Line("emptyPotion"):RoomPage.ItemTexture("potion",potion.Id,compact:true);
        art.Modulate=potion==null?ReportPalette.WithOpacity(ReportPalette.Muted,.42f):new Color(1,1,1,used ? .5f : 1);
        countLabel.Text=count>1?"×"+count:"";
        countLabel.Visible=count>1;
        acquiredLabel.Visible=potion!=null && acquired;
        string hint=ModText.Get("hud.emptyPotionSlot",slotNumber);
        if(potion!=null)
        {
            hint=potion.Name.Length>0?potion.Name:GameLabels.Name(potion.Id);
            string description=RoomPage.DescriptionText(potion.Description);
            if(description.Length>0)hint+="\n"+description;
        }
        if(!string.IsNullOrEmpty(context))hint+="\n"+context;
        if(count>1)hint+=" ×"+count;
        AccessibilityName=hint;
        ReportHints.Set(this,hint);
    }
}
