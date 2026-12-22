using System;
using Godot;

namespace CombatStatistics.UI;

internal sealed class ReportFoldout
{
    private const int ArrowWidth=32;
    internal VBoxContainer Root { get; } = new() {Name="ReportFoldout"};
    internal Button Toggle { get; }
    internal VBoxContainer? Content { get; }
    private readonly PanelContainer? frame;
    private readonly bool keepContent;
    private readonly bool arrowOnly;
    private readonly Label? detailTitle;
    private string title;

    internal static void AddAfterArrow(Control host,Control content)
    {
        var inset=new MarginContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        inset.AddThemeConstantOverride("margin_left",ArrowWidth);
        host.AddChild(inset);
        inset.AddChild(content);
        if(host is Button)inset.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
    }

    internal ReportFoldout(Container parent,string title,bool expanded,Action<bool> setExpanded,Control? headerRight,
        Texture2D? headerIcon=null,bool keepContent=false,Button? headerAction=null,bool leadingToggle=false)
    {
        this.title=title;
        this.keepContent=keepContent;
        arrowOnly=headerAction!=null;
        Root.AddThemeConstantOverride("separation",5);
        parent.AddChild(Root);

        var header=new HBoxContainer {Name="FoldoutHeader"};
        if(headerAction!=null && headerRight is VBoxContainer rows && rows.IsAncestorOf(headerAction))
        {
            // Keep the toggle centered on the title, independently of bars and legends.
            Control actionRow=headerAction;
            while(actionRow.GetParent()!=rows)actionRow=actionRow.GetParent<Control>();
            int index=actionRow.GetIndex();
            rows.RemoveChild(actionRow);
            actionRow.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            header.AddChild(actionRow);
            if(leadingToggle && rows.GetChildCount()>0)
            {
                Root.AddChild(header);
                AddAfterArrow(Root,rows);
            }
            else
            {
                rows.AddChild(header);
                rows.MoveChild(header,index);
                Root.AddChild(rows);
            }
        }
        else
        {
            Root.AddChild(header);
            if(headerAction!=null && headerRight!=null)header.AddChild(headerRight);
        }
        Toggle=new Button
        {
            Icon=headerIcon,
            ExpandIcon=headerIcon!=null,
            Alignment=HorizontalAlignment.Left,
            SizeFlagsHorizontal=arrowOnly?Control.SizeFlags.ShrinkBegin:Control.SizeFlags.ExpandFill,
            ClipText=!arrowOnly,TextOverrunBehavior=arrowOnly?TextServer.OverrunBehavior.NoTrimming:TextServer.OverrunBehavior.TrimEllipsis,
            ToggleMode=true
        };
        Toggle.SetPressedNoSignal(expanded);
        if(headerIcon!=null)Toggle.AddThemeConstantOverride("icon_max_width",40);
        Toggle.AddThemeFontSizeOverride("font_size",24);
        header.AddChild(Toggle);
        if(headerAction==null && headerRight!=null)header.AddChild(headerRight);
        if(headerAction!=null)
        {
            Toggle.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            Toggle.Alignment=HorizontalAlignment.Center;
            Toggle.CustomMinimumSize=new Vector2(ArrowWidth,ArrowWidth);
            if(leadingToggle)
            {
                header.AddThemeConstantOverride("separation",0);
                header.MoveChild(Toggle,0);
            }
            headerAction.Pressed+=()=>Toggle.ButtonPressed=!Toggle.ButtonPressed;
        }

        if(leadingToggle && !arrowOnly)
        {
            Toggle.Icon=null;
            Toggle.ExpandIcon=false;
            var row=ReportDetailRow.Aligned(Toggle,title,headerIcon);
            detailTitle=row.Caption;
            Toggle.CustomMinimumSize=new(0,row.Target.CustomMinimumSize.Y);
        }

        if(expanded || keepContent)
        {
            frame=new PanelContainer {Name="FoldoutBody",MouseFilter=Control.MouseFilterEnum.Ignore,Visible=expanded};
            Root.AddChild(frame);
            Content=new VBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
            Content.AddThemeConstantOverride("separation",9);
            frame.AddChild(Content);
        }
        SetTitle(title);
        RefreshTheme();
        Toggle.Toggled+=value=>
        {
            if(keepContent)
            {
                frame!.Visible=value;
                SetTitle(this.title);
            }
            setExpanded(value);
        };
    }

    internal void SetTitle(string value)
    {
        title=value;
        string state=ModText.Get(Toggle.ButtonPressed?"common.collapse":"common.expand");
        if(detailTitle!=null)detailTitle.Text=title;
        Toggle.Text=(Toggle.ButtonPressed?"▾":"▸")+(arrowOnly || detailTitle!=null?"":"  "+title);
        Toggle.AccessibilityName=title+"  "+state;
        ReportHints.Set(Toggle,Toggle.AccessibilityName);
    }

    internal void RefreshTheme()
    {
        Toggle.AddThemeStyleboxOverride("normal",Background(ReportPalette.ButtonFace));
        Toggle.AddThemeStyleboxOverride("pressed",Background(ReportPalette.Selected));
        Toggle.AddThemeStyleboxOverride("hover_pressed",Background(ReportPalette.Hover));
        if(arrowOnly)
        {
            Toggle.AddThemeStyleboxOverride("hover",Background(ReportPalette.Hover));
            foreach(string state in new[]{"font_hover_color","font_pressed_color","font_hover_pressed_color","font_focus_color"})
                Toggle.AddThemeColorOverride(state,ReportPalette.Ink);
        }
        Toggle.AddThemeColorOverride("font_color",ReportPalette.Accent);
        frame?.AddThemeStyleboxOverride("panel",new StyleBoxFlat
        {
            BgColor=Colors.Transparent,BorderColor=ReportPalette.Rule,BorderWidthLeft=2,
            ContentMarginLeft=detailTitle!=null?ArrowWidth:keepContent?0:14,ContentMarginTop=4,ContentMarginBottom=8
        });

        StyleBoxFlat Background(Color color) => new()
        {
            BgColor=color,ContentMarginLeft=arrowOnly?0:8,ContentMarginRight=arrowOnly?0:8,ContentMarginTop=4,ContentMarginBottom=4,
            CornerRadiusTopLeft=5,CornerRadiusTopRight=5,CornerRadiusBottomLeft=5,CornerRadiusBottomRight=5
        };
    }
}
