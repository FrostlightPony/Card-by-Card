using System;
using Godot;

namespace CombatStatistics.UI;

internal sealed class ReportDetailRow
{
    internal Control Target {get;}
    internal Label? Caption {get;}
    internal HBoxContainer Metrics { get; } = new() {SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};

    // Mixed detail lists reserve the same leading arrow and artwork slots for every row.
    internal static ReportDetailRow Aligned(Control parent,string title,Texture2D? portrait)=>
        new(parent,title,portrait,aligned:true);

    internal ReportDetailRow(Control parent,string title,Texture2D? portrait,Action? open=null,bool compact=false,int titleLimit=0,
        Control? afterTitle=null,string? hint=null,bool aligned=false)
    {
        var row=new HBoxContainer {Name="ReportDetailRow"};
        if(open!=null && parent is HBoxContainer)row.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        row.AddThemeConstantOverride("separation",10);
        Metrics.AddThemeConstantOverride("separation",10);
        if(aligned)
        {
            row.CustomMinimumSize=new(0,38);
            ReportFoldout.AddAfterArrow(parent,row);
        }
        else parent.AddChild(row);
        Target=row;
        if(open==null)
        {
            row.MouseFilter=Metrics.MouseFilter=Control.MouseFilterEnum.Ignore;
            if(portrait!=null || aligned)
                row.AddChild(new TextureRect {Texture=portrait,CustomMinimumSize=new Vector2(38,28),
                    ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered,
                    MouseFilter=Control.MouseFilterEnum.Ignore});
            if(title.Length>0)
            {
                var label=new Label {Text=title,AutowrapMode=compact?TextServer.AutowrapMode.Off:TextServer.AutowrapMode.WordSmart,
                    SizeFlagsHorizontal=compact?Control.SizeFlags.ShrinkBegin:Control.SizeFlags.ExpandFill,VerticalAlignment=VerticalAlignment.Center};
                Caption=label;
                if(aligned)
                {
                    label.MouseFilter=Control.MouseFilterEnum.Ignore;
                    label.AutowrapMode=TextServer.AutowrapMode.Off;
                    label.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
                }
                if(!string.IsNullOrEmpty(hint) && hint!=title)ReportHints.Set(label,hint);
                else if(aligned)ReportHints.WhenClipped(label);
                row.AddChild(label);
                if(titleLimit>0)
                {
                    label.CustomMinimumSize=new Vector2(Math.Min(titleLimit,label.GetCombinedMinimumSize().X),0);
                    label.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
                }
            }
        }
        else
        {
            var link=CombatReportOverlay.ActionButton(title+"   ›",open);
            Target=link;
            link.Icon=portrait;
            link.ExpandIcon=portrait!=null;
            link.Alignment=HorizontalAlignment.Left;
            link.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            link.AddThemeConstantOverride("icon_max_width",38);
            if(string.IsNullOrEmpty(hint) || hint==title)ReportHints.WhenClipped(link);
            else ReportHints.Set(link,hint);
            row.AddChild(link);
        }
        if(afterTitle!=null)
        {
            row.AddChild(afterTitle);
            row.AddChild(new Control {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,MouseFilter=Control.MouseFilterEnum.Ignore});
        }
        row.AddChild(Metrics);
    }
}
