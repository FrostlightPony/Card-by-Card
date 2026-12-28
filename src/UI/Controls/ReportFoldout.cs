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
    private readonly Button? trailingArrow;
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
        Texture2D? headerIcon=null,bool keepContent=false,Button? headerAction=null,bool leadingToggle=false,Color? headerTint=null)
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
        bool summary=!arrowOnly && !leadingToggle && headerTint==null && headerRight is HBoxContainer or HFlowContainer;
        bool naturalWidth=arrowOnly || summary && headerRight is HFlowContainer;
        Toggle=new Button
        {
            Icon=headerIcon,
            ExpandIcon=headerIcon!=null,
            Alignment=HorizontalAlignment.Left,
            SizeFlagsHorizontal=arrowOnly?Control.SizeFlags.ShrinkBegin:Control.SizeFlags.ExpandFill,
            ClipText=!naturalWidth,TextOverrunBehavior=naturalWidth?TextServer.OverrunBehavior.NoTrimming:TextServer.OverrunBehavior.TrimEllipsis,
            ToggleMode=true
        };
        Toggle.SetPressedNoSignal(expanded);
        if(headerIcon!=null)Toggle.AddThemeConstantOverride("icon_max_width",40);
        Toggle.AddThemeFontSizeOverride("font_size",24);
        header.AddChild(Toggle);
        if(headerAction==null && headerRight!=null)header.AddChild(headerRight);
        if(headerTint is {} tint)
        {
            var background=CombatReportOverlay.Plate(tint,Colors.Transparent,7);
            header.Draw+=()=>header.DrawStyleBox(background,new(Vector2.Zero,header.Size));
            header.CustomMinimumSize=new(0,54);
            trailingArrow=CombatReportOverlay.ActionButton("",()=>Toggle.ButtonPressed=!Toggle.ButtonPressed);
            trailingArrow.Flat=true;
            trailingArrow.FocusMode=Control.FocusModeEnum.None;
            trailingArrow.CustomMinimumSize=new(34,0);
            header.AddChild(trailingArrow);
        }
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
            // A leading arrow leaves the ranking row free to select its own data.
            else headerAction.Pressed+=()=>Toggle.ButtonPressed=!Toggle.ButtonPressed;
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
        if(!arrowOnly)ReportHints.WhenClipped(Toggle,detailTitle);
        RefreshTheme();
        if(summary)
        {
            header.AddThemeConstantOverride("separation",8);
            header.AddChild(new Control {MouseFilter=Control.MouseFilterEnum.Ignore});
            header.Draw+=()=>header.DrawStyleBox(Toggle.GetThemeStylebox(Toggle.ButtonPressed?"pressed":"normal"),
                new Rect2(Vector2.Zero,header.Size));
            Toggle.Toggled+=_=>header.QueueRedraw();
            if(headerRight is HFlowContainer flow)FitSummary(header,flow);
        }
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

    private void FitSummary(HBoxContainer header,HFlowContainer summary)
    {
        // Measure the title with its arrow and icon, then let long titles shrink on narrow panels.
        float width=Toggle.GetMinimumSize().X;
        if(Toggle.ExpandIcon)width+=Toggle.GetThemeConstant("icon_max_width");
        Toggle.ClipText=true;
        Toggle.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
        Toggle.SizeFlagsStretchRatio=width;
        header.Resized+=()=>summary.SizeFlagsStretchRatio=Math.Max(width,
            header.Size.X-width-2*header.GetThemeConstant("separation"));
    }

    internal void SetTitle(string value)
    {
        title=value;
        string state=ModText.Get(Toggle.ButtonPressed?"common.collapse":"common.expand");
        if(detailTitle!=null)detailTitle.Text=title;
        if(trailingArrow!=null)
        {
            trailingArrow.Text=Toggle.ButtonPressed?"▴":"▾";
            trailingArrow.AccessibilityName=state;
            Toggle.Text=title;
        }
        else Toggle.Text=(Toggle.ButtonPressed?"▾":"▸")+(arrowOnly || detailTitle!=null?"":"  "+title);
        Toggle.AccessibilityName=title+"  "+state;
    }

    internal void RefreshTheme()
    {
        Toggle.AddThemeStyleboxOverride("normal",Background(trailingArrow!=null?Colors.Transparent:ReportPalette.ButtonFace));
        Toggle.AddThemeStyleboxOverride("pressed",Background(trailingArrow!=null?Colors.Transparent:ReportPalette.Selected));
        Toggle.AddThemeStyleboxOverride("hover_pressed",Background(ReportPalette.Hover));
        if(arrowOnly)
        {
            Toggle.AddThemeStyleboxOverride("hover",Background(ReportPalette.Hover));
            foreach(string state in new[]{"font_hover_color","font_pressed_color","font_hover_pressed_color","font_focus_color"})
                Toggle.AddThemeColorOverride(state,ReportPalette.Ink);
        }
        Toggle.AddThemeColorOverride("font_color",trailingArrow!=null?ReportPalette.Ink:ReportPalette.Accent);
        frame?.AddThemeStyleboxOverride("panel",new StyleBoxFlat
        {
            BgColor=Colors.Transparent,BorderColor=ReportPalette.Rule,BorderWidthLeft=2,
            ContentMarginLeft=detailTitle!=null?ArrowWidth:14,ContentMarginTop=4,ContentMarginBottom=8
        });

        StyleBoxFlat Background(Color color) => new()
        {
            BgColor=color,ContentMarginLeft=arrowOnly?0:8,ContentMarginRight=arrowOnly?0:8,ContentMarginTop=4,ContentMarginBottom=4,
            CornerRadiusTopLeft=5,CornerRadiusTopRight=5,CornerRadiusBottomLeft=5,CornerRadiusBottomRight=5
        };
    }
}
