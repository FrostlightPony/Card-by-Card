using System;
using System.Collections.Generic;
using Godot;

namespace CombatStatistics.UI;

// Keep the exact plain caption for accessibility and navigation. Record color
// spans as we compose it, so a card name never matches an origin by accident.
internal sealed class ReportTitle(string text)
{
    internal string Text {get;private set;}=text;
    private List<(int Start,int Length,Color Ink)>? spans;

    internal void Append(string value,Color? ink=null)
    {
        if(ink is {} color && value.Length>0)(spans??=[]).Add((Text.Length,value.Length,color));
        Text+=value;
    }

    internal Control Caption(bool wrap)
    {
        var mode=wrap?TextServer.AutowrapMode.WordSmart:TextServer.AutowrapMode.Off;
        if(spans==null)return new Label {Text=Text,AutowrapMode=mode,VerticalAlignment=VerticalAlignment.Center};
        var rich=new RichTextLabel {Name="SourceCaption",FitContent=true,ScrollActive=false,AutowrapMode=mode,
            AccessibilityName=Text,FocusMode=Control.FocusModeEnum.None};
        int offset=0;
        foreach(var (start,length,ink) in spans)
        {
            rich.AddText(Text[offset..start]);
            rich.PushColor(ink);
            rich.AddText(Text.Substring(start,length));
            rich.Pop();
            offset=start+length;
        }
        rich.AddText(Text[offset..]);
        return rich;
    }
}

internal sealed class ReportSelectionRow
{
    private const string MarkTheme = "ReportSelectionMark";
    internal PanelContainer Root { get; } = new() { SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
        MouseFilter=Control.MouseFilterEnum.Ignore };
    internal Button Action { get; }
    internal HBoxContainer Content { get; } = new() { MouseFilter=Control.MouseFilterEnum.Ignore };
    private StyleBoxFlat? face,hover;
    private readonly bool flat;

    internal ReportSelectionRow(string accessibleName,bool showMark,bool selected,System.Action? activate,
        string markName="ReportSelectionMark",Action<Button>? style=null,int? horizontalPadding=null,bool flat=false)
    {
        this.flat=flat;
        Root.AddThemeStyleboxOverride("panel",new StyleBoxEmpty());
        Action=CombatReportOverlay.ActionButton("",activate);
        Action.AccessibilityName=accessibleName;
        Action.MouseDefaultCursorShape=Control.CursorShape.PointingHand;
        if(style==null)
        {
            RefreshStyle(selected);
        }
        else style(Action);
        Root.AddChild(Action);

        var padding=new MarginContainer { MouseFilter=Control.MouseFilterEnum.Ignore };
        padding.AddThemeConstantOverride("margin_left",horizontalPadding??(style==null?16:12));
        padding.AddThemeConstantOverride("margin_right",horizontalPadding??(style==null?16:12));
        int inset=style!=null?0:flat?6:10;
        padding.AddThemeConstantOverride("margin_top",inset);
        padding.AddThemeConstantOverride("margin_bottom",inset);
        Root.AddChild(padding);
        Content.AddThemeConstantOverride("separation",12);
        padding.AddChild(Content);
        if(!showMark)return;
        // The row owns pointer and keyboard input; the mark follows the confirmed selection.
        var mark=new CheckBox { Name=markName,ThemeTypeVariation=MarkTheme,
            MouseFilter=Control.MouseFilterEnum.Ignore,FocusMode=Control.FocusModeEnum.None,
            SizeFlagsVertical=Control.SizeFlags.ShrinkCenter,CustomMinimumSize=new Vector2(30,24),
            AccessibilityName=accessibleName };
        mark.SetPressedNoSignal(selected);
        if(activate!=null)mark.Toggled+=_=>activate();
        Content.AddChild(mark);

        var square=new Panel { Visible=selected,MouseFilter=Control.MouseFilterEnum.Ignore };
        var fill=new StyleBoxFlat { BgColor=ReportPalette.Muted };
        fill.SetCornerRadiusAll(2);
        square.AddThemeStyleboxOverride("panel",fill);
        mark.AddChild(square);
        square.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
        square.OffsetLeft=square.OffsetTop=-6;
        square.OffsetRight=square.OffsetBottom=6;
    }

    internal void RefreshStyle(bool selected,Func<string,Color>? palette=null)
    {
        var color=palette??ReportPalette.Get;
        if(face==null)
        {
            face=CombatReportOverlay.Plate(color("Paper"),color("Rule"),6);
            hover=CombatReportOverlay.Plate(color("Hover"),color("GoldLine"),6);
            Action.AddThemeStyleboxOverride("normal",face);
            Action.AddThemeStyleboxOverride("hover",hover);
            Action.AddThemeStyleboxOverride("pressed",hover);
            Action.AddThemeStyleboxOverride("hover_pressed",hover);
        }
        face.BgColor=color(selected?"Selected":"Paper");
        face.BorderColor=color(selected?"GoldLine":"Rule");
        hover!.BgColor=color(selected?"Selected":"Hover");
        hover.BorderColor=color("GoldLine");
        if(flat)
        {
            if(!selected)face.BgColor=Colors.Transparent;
            face.SetBorderWidthAll(0);
            hover.SetBorderWidthAll(0);
            face.BorderWidthLeft=hover.BorderWidthLeft=selected?4:0;
            face.BorderColor=hover.BorderColor=color("Accent");
        }
    }

    internal void SetSelected(bool selected)
    {
        Action.ToggleMode=true;
        Action.SetPressedNoSignal(selected);
    }

    internal Label? MetricValue {get;private set;}

    internal Label AddMetric(string title,Texture2D? icon,string amount,string nodeName,int size=21)
    {
        var value=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        var number=MetricValue=ReportMetricBadge.Add(value,nodeName,null,amount,size);
        number.AddThemeColorOverride("font_color",ReportPalette.Accent);
        number.ThemeTypeVariation=ReportMetricBadge.PrimaryValue;
        return AddTitle(title,icon,belowTitle:value);
    }

    internal Label AddTitle(string title,Texture2D? icon=null,string? subtitle=null,Vector2? iconSize=null,Control? badge=null,Control? belowTitle=null)
        =>AddTitle(Content,title,icon,subtitle,iconSize,badge,belowTitle);

    internal static Label Subtitle(string text,int size=17)
    {
        var caption=new Label {Text=text,MouseFilter=Control.MouseFilterEnum.Ignore};
        caption.AddThemeFontSizeOverride("font_size",size);
        caption.AddThemeColorOverride("font_color",ReportPalette.Muted);
        return caption;
    }

    internal static Label AddTitle(Container host,string title,Texture2D? icon=null,string? subtitle=null,Vector2? iconSize=null,Control? badge=null,Control? belowTitle=null)
        =>(Label)AddTitle(host,new ReportTitle(title),icon,subtitle,iconSize,badge,belowTitle);

    internal static Control AddTitle(Container host,ReportTitle title,Texture2D? icon=null,string? subtitle=null,Vector2? iconSize=null,Control? badge=null,Control? belowTitle=null)
    {
        var label=title.Caption(wrap:badge==null);
        label.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        label.MouseFilter=Control.MouseFilterEnum.Ignore;
        if(icon!=null)
        {
            var art=RoomPage.RoomImage("SourceIcon",icon,iconSize??new Vector2(32,32));
            art.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            host.AddChild(art);
        }
        Container titleHost=host;
        if(badge!=null)
        {
            var line=new HFlowContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
                SizeFlagsVertical=Control.SizeFlags.ShrinkCenter,MouseFilter=Control.MouseFilterEnum.Ignore};
            line.AddThemeConstantOverride("h_separation",8);
            host.AddChild(line);
            titleHost=line;
            label.SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin;
        }
        if(subtitle==null && belowTitle==null)titleHost.AddChild(label);
        else
        {
            var description=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
                MouseFilter=Control.MouseFilterEnum.Ignore};
            description.AddThemeConstantOverride("separation",0);
            titleHost.AddChild(description);
            description.AddChild(label);
            if(subtitle!=null)description.AddChild(Subtitle(subtitle));
            if(belowTitle!=null)description.AddChild(belowTitle);
        }
        if(badge!=null)titleHost.AddChild(badge);
        return label;
    }

    internal static void ConfigureTheme(Theme theme)
    {
        theme.SetTypeVariation(MarkTheme,"CheckBox");
        var outline=CombatReportOverlay.Plate(ReportPalette.ButtonFace,ReportPalette.Rule,6);
        foreach(var state in new[]{"normal","hover","pressed","hover_pressed"})
            theme.SetStylebox(state,MarkTheme,outline);
        using var image=Image.CreateEmpty(12,12,false,Image.Format.Rgba8);
        image.Fill(Colors.Transparent);
        var blank=ImageTexture.CreateFromImage(image);
        theme.SetIcon("unchecked",MarkTheme,blank);
        theme.SetIcon("checked",MarkTheme,blank);
        foreach(bool selected in new[]{false,true})
        {
            var fill=ReportPalette.ControlFill(selected);
            var border=ReportPalette.ControlBorder(selected);
            string mark=selected?$"""<path d="m4 8 3 3 5-6" fill="none" stroke="#{ReportPalette.Paper.ToHtml(false)}" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>""":"";
            using var icon=new Image();
            icon.LoadSvgFromString($"""<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" viewBox="0 0 16 16"><rect x="1" y="1" width="14" height="14" rx="3" fill="#{fill.ToHtml(false)}" stroke="#{border.ToHtml(false)}"/>{mark}</svg>""");
            theme.SetIcon(selected?"checked":"unchecked","PopupMenu",ImageTexture.CreateFromImage(icon));
        }
    }
}
