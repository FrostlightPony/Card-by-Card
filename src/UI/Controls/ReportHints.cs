using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Godot;

namespace CombatStatistics.UI;

/// <summary>Hover notes for controls owned by this HUD, drawn without a separate game window.</summary>
internal sealed class ReportHints
{
    private const string Key="combat_statistics_hint";
    private const string Overflow="combat_statistics_overflow";
    private const string Beside="combat_statistics_hint_beside";
    private const string MetricValue="combat_statistics_hint_value";
    private const string MetricIcon="combat_statistics_hint_icon";
    private const string Accent="combat_statistics_hint_accent";
    private const string ResultKey="combat_statistics_result";
    private const string MetricColor="combat_statistics_hint_color";
    private readonly CanvasLayer owner;
    private readonly CanvasLayer layer;
    private readonly Control report;
    private readonly PanelContainer panel=new() {Name="ReportTooltip",Visible=false,MouseFilter=Control.MouseFilterEnum.Ignore};
    private readonly Label label=new() {Name="ReportTooltipText",MouseFilter=Control.MouseFilterEnum.Ignore};
    private readonly RichTextLabel rich=new() {Name="ReportTooltipStyledText",Visible=false,FitContent=true,ScrollActive=false,
        AutowrapMode=TextServer.AutowrapMode.WordSmart,MouseFilter=Control.MouseFilterEnum.Ignore};
    private readonly VBoxContainer resultBox=new() {Name="ReportTooltipResult",Visible=false,MouseFilter=Control.MouseFilterEnum.Ignore};
    private readonly Label[] resultLines;
    private readonly ColorRect divider=new() {CustomMinimumSize=new Vector2(0,1),MouseFilter=Control.MouseFilterEnum.Ignore};
    internal sealed record Share(string Name,Texture2D? Portrait,string Amount);
    internal sealed record Detail(string Name,Texture2D? Icon=null,string Value="",bool Harm=false)
    {
        public override string ToString()=>Value.Length==0?Name:Name+"  "+Value;
    }
    private sealed record Details(IReadOnlyList<Detail> Lines,string Action,Control? Anchor);
    private static readonly ConditionalWeakTable<Control,Details> details=new();
    private static readonly ConditionalWeakTable<Control,Control> detailAreas=new();
    private Details? shownDetails;
    private static readonly ConditionalWeakTable<Control,IReadOnlyList<Share>> shares=new();
    private readonly VBoxContainer shareRows=new() {Name="SupportShares",MouseFilter=Control.MouseFilterEnum.Ignore,Visible=false};
    private IReadOnlyList<Share>? shownShares;
    private readonly Label metric;
    private ulong targetId;
    private ulong hoverStarted;
    private ulong delay=400;
    private ulong closedAt;
    private (ulong Id,Vector2I Scroll) group,recent;
    private Rect2 targetBox,anchor;
    private string shown="",shownAccent="",clippedTitle="";
    private (Texture2D? Icon,string? Value,Color Color) shownMetric;
    private Vector2 previousBounds;

    public ReportHints(CanvasLayer hud,Theme theme)
    {
        owner=hud;
        report=hud.GetNode<Control>("CombatReport");
        layer=new CanvasLayer {Name="ReportHints",Layer=hud.Layer+1};
        hud.AddChild(layer);
        layer.AddChild(panel);
        panel.Theme=theme;
        label.AddThemeFontSizeOverride("font_size",18);
        var content=new VBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        panel.AddChild(content);
        metric=ReportMetricBadge.Add(content,"ReportTooltipMetric",null,"",20);
        metric.GetParent<Control>().Hide();
        content.AddChild(label);
        content.AddChild(shareRows);
        rich.AddThemeFontSizeOverride("normal_font_size",18);
        content.AddChild(rich);
        content.AddChild(resultBox);
        resultBox.AddThemeConstantOverride("separation",5);
        resultLines=[ReportMetricBadge.Add(resultBox,"ResultTitle",null,"",19),new(),new(),new(),new()];
        for(int i=1;i<resultLines.Length;i++)
        {
            if(i==4)resultBox.AddChild(divider);
            var line=resultLines[i];
            line.AddThemeFontSizeOverride("font_size",i==1?22:16);
            line.MouseFilter=Control.MouseFilterEnum.Ignore;
            line.AutowrapMode=TextServer.AutowrapMode.Off;
            resultBox.AddChild(line);
        }
    }

    public void RefreshTheme()
    {
        var paper=new StyleBoxFlat {BgColor=ReportPalette.Paper,BorderColor=ReportPalette.GoldLine,
            ContentMarginLeft=13,ContentMarginRight=13,ContentMarginTop=9,ContentMarginBottom=9,
            ShadowColor=ReportPalette.TooltipShadow,ShadowSize=3};
        paper.SetCornerRadiusAll(4);
        paper.SetBorderWidthAll(1);
        panel.AddThemeStyleboxOverride("panel",paper);
        label.AddThemeColorOverride("font_color",ReportPalette.Ink);
        rich.AddThemeColorOverride("default_color",ReportPalette.Ink);
        divider.Color=ReportPalette.Rule;
        for(int i=0;i<resultLines.Length;i++)
            resultLines[i].AddThemeColorOverride("font_color",i switch
            {
                1=>ReportPalette.Accent,
                2=>ReportPalette.Muted,
                4=>ReportPalette.Sale,
                _=>ReportPalette.Ink
            });
        Close();
    }

    internal void FollowOwnerLayer()=>layer.Layer=owner.Layer+1;

    internal static void WhenClipped(Control target,Label? caption=null)
    {
        target.SetMeta(Overflow,caption??target);
        if(target.MouseFilter==Control.MouseFilterEnum.Ignore)target.MouseFilter=Control.MouseFilterEnum.Pass;
    }

    internal static string ClippedTitle(Control caption)
    {
        string text;
        float width=caption.Size.X;
        if(caption is Label label)text=label.Text;
        else if(caption is Button b)
        {
            text=b.Text;
            width-=b.GetThemeStylebox("normal").GetMinimumSize().X;
            if(b.Icon!=null)width-=(b.ExpandIcon?b.GetThemeConstant("icon_max_width"):b.Icon.GetWidth())+b.GetThemeConstant("h_separation");
            if(b is OptionButton && b.HasThemeIcon("arrow"))width-=b.GetThemeIcon("arrow").GetWidth();
        }
        else return "";
        var font=caption.GetThemeFont("font");
        return font.GetStringSize(text,fontSize:caption.GetThemeFontSize("font_size")).X>width?text.TrimStart('▾','▸',' '):"";
    }

    internal static void SetMetric(Control target,string message,Texture2D icon,string value,Color color,IReadOnlyList<Share>? details=null)
    {
        Set(target,message);
        if(details is {Count:>0})shares.Add(target,details);
        target.SetMeta(MetricIcon,icon);
        target.SetMeta(MetricValue,value);
        target.SetMeta(MetricColor,color);
    }

    internal static void SetResult(Control target,string title,string value,string context,string flavor,string condition)
    {
        string[] parts=[title,value,context,flavor,condition];
        Set(target,string.Join("\n",parts));
        target.SetMeta(ResultKey,parts);
    }

    internal static void SetDetails(Control target,IReadOnlyList<Detail> lines,string action="",bool beside=false,Control? anchor=null)
    {
        Set(target,(string.Join("\n",lines)+"\n"+action).Trim(),beside:beside);
        if(lines.Count>0)details.Add(target,new(lines,action,anchor));
    }

    // A selection row's button lies behind its text. Keep all clicks, including
    // right-click inspection, on that button while giving the subtitle its own hint.
    internal static void SetDetailArea(Control button,Control area,IReadOnlyList<Detail> lines)
    {
        if(lines.Count==0)WhenClipped(area);
        else SetDetails(area,lines,beside:true);
        area.MouseFilter=Control.MouseFilterEnum.Ignore;
        button.GuiInput+=input=>
        {
            if(input is not InputEventMouseMotion motion)return;
            if(area.IsVisibleInTree() && Box(area).HasPoint(button.GetGlobalTransformWithCanvas()*motion.Position))
                detailAreas.AddOrUpdate(button,area);
            else detailAreas.Remove(button);
        };
        button.MouseExited+=()=>detailAreas.Remove(button);
    }

    private void DrawDetails(Details data,float width,float height)
    {
        var font=label.GetThemeFont("font");
        float remaining=height-66;
        bool numbers=false;
        foreach(var item in data.Lines)
        {
            bool value=item.Value.Length>0;
            float available=width-(item.Icon!=null?24:0)-(value?font.GetStringSize(item.Value,fontSize:18).X+20:0);
            var lines=Wrap(item.Name,font,Math.Max(40,available),17);
            remaining-=Math.Max(24,lines.Count*font.GetHeight(17))+6;
            if(remaining<0){shareRows.AddChild(HudRankings.HudText("…",17));break;}
            if(value && !numbers)
            {
                if(shareRows.GetChildCount()>0)
                    shareRows.AddChild(new ColorRect {Color=ReportPalette.Rule,CustomMinimumSize=new(0,1),MouseFilter=Control.MouseFilterEnum.Ignore});
                numbers=true;
            }
            var row=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
            row.AddThemeConstantOverride("separation",16);
            shareRows.AddChild(row);
            var caption=ReportMetricBadge.Add(row,"DetailName",item.Icon,string.Join("\n",lines),17);
            caption.GetParent<Control>().SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            if(value)
            {
                var amount=ReportMetricBadge.Add(row,"DetailValue",null,item.Value,18);
                amount.AddThemeColorOverride("font_color",item.Harm?ReportPalette.Harm:ReportPalette.Accent);
            }
        }
        if(data.Action.Length>0)
        {
            var action=HudRankings.HudText(data.Action,15);
            action.Name="DetailAction";
            action.AddThemeColorOverride("font_color",ReportPalette.Muted);
            shareRows.AddChild(action);
        }
    }

    internal static void AppendAction(Control target,string action)
    {
        if(action.Length==0)return;
        string current=target.HasMeta(Key)?target.GetMeta(Key).AsString():"";
        if(!current.Contains(action,StringComparison.Ordinal))
        {
            target.SetMeta(Key,current.Length==0?action:current+"\n"+action);
            if(details.TryGetValue(target,out var data))
                details.AddOrUpdate(target,data with {Action=action});
        }
    }

    public static void Set(Control target,string message,bool passive=false,string? accent=null,bool beside=false)
    {
        details.Remove(target);
        if(beside)target.SetMeta(Beside,true);
        else if(target.HasMeta(Beside))target.RemoveMeta(Beside);
        if(target.HasMeta(ResultKey))target.RemoveMeta(ResultKey);
        if(target.HasMeta(MetricIcon))
        {
            shares.Remove(target);
            target.RemoveMeta(MetricIcon);
            target.RemoveMeta(MetricValue);
            target.RemoveMeta(MetricColor);
        }
        if(!string.IsNullOrEmpty(accent))target.SetMeta(Accent,accent);
        else if(target.HasMeta(Accent))target.RemoveMeta(Accent);
        if(message.Length==0)
        {
            if(target.HasMeta(Key))target.RemoveMeta(Key);
            return;
        }
        target.SetMeta(Key,message);
        if(!passive && target.MouseFilter==Control.MouseFilterEnum.Ignore)target.MouseFilter=Control.MouseFilterEnum.Pass;
    }

    private void Close(ulong now=0)
    {
        if(now!=0 && group.Id!=0 && panel.Visible && panel.Modulate.A>0)
        {
            recent=group;
            closedAt=now;
        }
        if(now==0)recent=default;
        group=default;
        targetId=0;
        shownMetric=default;
        panel.Hide();
    }

    private static Rect2 Box(Control control)=>control.GetGlobalTransformWithCanvas()*new Rect2(Vector2.Zero,control.Size);

    // Resolve the section once per hover. Keep IDs only, since a report refresh replaces its controls.
    private void Locate(Control target)
    {
        targetBox=Box(target);
        anchor=details.TryGetValue(target,out var info) && info.Anchor is {} area?Box(area):targetBox;
        Control? section=null;
        for(var parent=target.GetParentControl();parent!=null && parent!=report;parent=parent.GetParentControl())
        {
            if(parent is ScrollContainer scroll)
            {
                group.Scroll=new(scroll.ScrollHorizontal,scroll.ScrollVertical);
                section??=scroll;
                var viewport=Box(scroll);
                anchor=anchor.Intersection(viewport);
                if(target.HasMeta(Beside) && anchor.HasArea())
                    anchor=new Rect2(viewport.Position.X,anchor.Position.Y,viewport.Size.X,anchor.Size.Y);
                break;
            }
            if(section==null && (parent.Name=="FoldoutHeader" || parent.Name=="FoldoutBody"))
                section=parent.GetParentControl();
            // Keep the rest of a compact row (including right-aligned values) clear too.
            if(parent is HBoxContainer or HFlowContainer or PanelContainer)
            {
                var row=Box(parent);
                if(row.Size.Y<=targetBox.Size.Y+36 && row.Size.Y>anchor.Size.Y)
                    anchor=new Rect2(anchor.Position.X,row.Position.Y,anchor.Size.X,row.Size.Y);
            }
        }
        group.Id=(section??target.GetParentControl()??target).GetInstanceId();
    }

    private static Vector2 Place(Rect2 bounds,Rect2 item,Vector2 size,bool beside)
    {
        const float gap=8;
        var min=bounds.Position+new Vector2(6,6);
        var max=(bounds.End-new Vector2(6,6)-size).Max(min);
        var center=(item.GetCenter()-size/2).Clamp(min,max);
        if(beside && item.End.X+gap<=max.X)return new(item.End.X+gap,center.Y);
        if(beside && item.Position.X-gap-size.X>=min.X)return new(item.Position.X-gap-size.X,center.Y);
        if(item.End.Y+gap<=max.Y)return new(center.X,item.End.Y+gap);
        if(item.Position.Y-gap-size.Y>=min.Y)return new(center.X,item.Position.Y-gap-size.Y);
        if(item.End.X+gap<=max.X)return new(item.End.X+gap,center.Y);
        if(item.Position.X-gap-size.X>=min.X)return new(item.Position.X-gap-size.X,center.Y);
        return new(center.X,item.GetCenter().Y<bounds.GetCenter().Y?max.Y:min.Y);
    }

    public void Tick(Viewport viewport,Control? passive=null,bool suppressed=false)
    {
        if(suppressed || viewport.GuiIsDragging()){Close();return;}
        Control? target=viewport.GuiGetHoveredControl();
        if(target!=null && owner.IsAncestorOf(target))
        {
            if(detailAreas.TryGetValue(target,out var area) && area.IsVisibleInTree())target=area;
            while(target!=null && !target.HasMeta(Key) && !target.HasMeta(Overflow))target=target.GetParentControl();
        }
        else target=null;
        target??=passive;
        if(target==null || !target.IsVisibleInTree() || target.IsQueuedForDeletion())
        {
            if(targetId!=0)Close(Time.GetTicksMsec());
            return;
        }
        ulong now=Time.GetTicksMsec();
        ulong id=target.GetInstanceId();
        bool moved=targetId==id && group.Id!=0 && Box(target)!=targetBox;
        if(targetId!=id || moved)
        {
            Close(moved?0:now);
            if(report.IsAncestorOf(target))Locate(target);
            else recent=default;
            clippedTitle=target.HasMeta(Overflow) && target.GetMeta(Overflow).AsGodotObject() is Control caption?ClippedTitle(caption):"";
            delay=group.Id!=0 && group==recent && now-closedAt<380?100UL:400UL;
            targetId=id;
            hoverStarted=now;
        }
        if(group.Id!=0 && !anchor.HasArea())return;
        // Let containers finish their first sort before drawing a new tooltip.
        if(now-hoverStarted<delay-50)return;
        bool result=target.HasMeta(ResultKey);
        string message=target.GetMeta(Key,clippedTitle).AsString();
        if(message.Length==0){panel.Hide();return;}
        if(!result && clippedTitle.Length>0 && !message.Contains(clippedTitle,StringComparison.Ordinal))
            message=clippedTitle+"\n"+message;
        string accent=target.HasMeta(Accent)?target.GetMeta(Accent).AsString():"";
        var detail=target.HasMeta(MetricIcon)?(Icon:target.GetMeta(MetricIcon).AsGodotObject() as Texture2D,
            Value:target.GetMeta(MetricValue).AsString(),Color:target.GetMeta(MetricColor).AsColor()):default;
        var bounds=viewport.GetVisibleRect();
        shares.TryGetValue(target,out var breakdown);
        details.TryGetValue(target,out var rows);
        if(!panel.Visible || shownShares!=breakdown || shownDetails!=rows || shown!=message || shownAccent!=accent || previousBounds!=bounds.Size ||
            resultBox.Visible!=result || shownMetric!=detail)
        {
            var font=label.GetThemeFont("font");
            float maxWidth=Math.Min(400,Math.Max(20,bounds.Size.X-44));
            int emphasis=accent.Length>0?message.IndexOf(accent,StringComparison.Ordinal):-1;
            resultBox.Visible=result;
            label.Visible=rows==null && !resultBox.Visible && emphasis<0;
            rich.Visible=rows==null && !resultBox.Visible && emphasis>=0;
            if(resultBox.Visible)
            {
                // Wrap at the final font size, independent of the previous tooltip's width.
                var parts=target.GetMeta(ResultKey).AsStringArray();
                ReportMetricBadge.SetIcon(resultLines[0],(target as Button)?.Icon??ReportIcons.Line("medal"));
                for(int i=0;i<resultLines.Length;i++)
                {
                    var line=resultLines[i];
                    line.Visible=parts[i].Length>0;
                    if(line.Visible)line.Text=string.Join("\n",Wrap(parts[i],line.GetThemeFont("font"),
                        i==0?maxWidth-28:maxWidth,line.GetThemeFontSize("font_size")));
                }
                divider.Visible=resultLines[4].Visible;
            }
            else if(label.Visible)
            {
                var lines=Wrap(message,font,maxWidth,18);
                float lineHeight=font.GetHeight(18)+label.GetThemeConstant("line_spacing");
                int maxLines=Math.Max(1,(int)((bounds.Size.Y-34)/Math.Max(1,lineHeight)));
                if(lines.Count>maxLines)
                {
                    lines.RemoveRange(maxLines-1,lines.Count-maxLines+1);
                    lines.Add("…");
                }
                label.Text=string.Join("\n",lines);
            }

            else if(rich.Visible)
            {
                rich.AddThemeFontOverride("normal_font",font);
                rich.Clear();
                float width=0;
                foreach(var line in message.Split('\n'))width=Math.Max(width,font.GetStringSize(line,fontSize:18).X);
                rich.CustomMinimumSize=new(Math.Min(maxWidth,Mathf.Ceil(width)+4),0);
                rich.ResetSize();
                rich.AddText(message[..emphasis]);
                rich.PushColor(ReportPalette.InProgress);
                rich.AddText(accent);
                rich.Pop();
                rich.AddText(message[(emphasis+accent.Length)..]);
            }
            if(shownShares!=breakdown || shownDetails!=rows || rows!=null && (!panel.Visible || previousBounds!=bounds.Size))
            {
                shownShares=breakdown;
                shownDetails=rows;
                foreach(var child in shareRows.GetChildren()){shareRows.RemoveChild(child);child.QueueFree();}
                shareRows.Visible=breakdown!=null || rows!=null;
                if(rows!=null)DrawDetails(rows,maxWidth,bounds.Size.Y);
                if(breakdown!=null)
                    foreach(var share in breakdown)
                    {
                        var row=new ReportDetailRow(shareRows,share.Name,share.Portrait,compact:true,titleLimit:220);
                        ReportMetricBadge.Add(row.Metrics,"AssistAmount",null,share.Amount,18);
                    }
            }
            var metricRow=metric.GetParent<Control>();
            shownMetric=detail;
            metricRow.Visible=detail.Value!=null;
            if(detail.Value!=null)
            {
                ReportMetricBadge.SetIcon(metric,detail.Icon);
                metric.Text=detail.Value;
                metric.AddThemeColorOverride("font_color",detail.Color);
            }
            bool firstLayout=group.Id!=0 || !panel.Visible || previousBounds!=bounds.Size;
            if(firstLayout)panel.Modulate=Colors.Transparent;
            panel.Visible=true;
            panel.ResetSize();
            shown=message;
            shownAccent=accent;
            previousBounds=bounds.Size;
            if(firstLayout)return;
        }
        if(now-hoverStarted<delay)return;
        if(panel.Modulate.A==0)
        {
            panel.ResetSize();
            panel.Modulate=Colors.White;
        }
        if(group.Id!=0)
        {
            var position=Place(bounds,anchor,panel.Size,target.HasMeta(Beside));
            if(panel.Position!=position)panel.Position=position;
            return;
        }
        var mouse=viewport.GetMousePosition();
        var targetBounds=Box(target);
        // A virtual cursor can hover a control while the OS pointer is elsewhere.
        if(!targetBounds.HasPoint(mouse))mouse=targetBounds.GetCenter();
        float x=mouse.X+16, y=mouse.Y+22;
        if(x+panel.Size.X>bounds.End.X-6)x=mouse.X-panel.Size.X-12;
        if(y+panel.Size.Y>bounds.End.Y-6)y=mouse.Y-panel.Size.Y-10;
        if(target==passive)
        {
            // Keep the four stats off the highlighted row when the HUD is docked at the right.
            float beside=targetBounds.Position.X-panel.Size.X-12;
            if(beside>=bounds.Position.X+6)x=beside;
            else if(targetBounds.End.X+12+panel.Size.X<=bounds.End.X-6)x=targetBounds.End.X+12;
            else if(targetBounds.End.Y+8+panel.Size.Y<=bounds.End.Y-6)y=targetBounds.End.Y+8;
            else if(targetBounds.Position.Y-panel.Size.Y-8>=bounds.Position.Y+6)y=targetBounds.Position.Y-panel.Size.Y-8;
        }
        panel.Position=new Vector2(Math.Max(bounds.Position.X+6,x),Math.Max(bounds.Position.Y+6,y));
    }

    private static List<string> Wrap(string text,Font font,float maxWidth,int size)
    {
        var result=new List<string>();
        foreach(string raw in text.Split('\n'))
        {
            string line=raw.TrimEnd('\r');
            while(line.Length>0 && font.GetStringSize(line,fontSize:size).X>maxWidth)
            {
                var indices=StringInfo.ParseCombiningCharacters(line);
                if(indices.Length<2)break;
                int lo=1,hi=indices.Length-1;
                while(lo<hi)
                {
                    int mid=(lo+hi+1)/2;
                    if(font.GetStringSize(line[..indices[mid]],fontSize:size).X<=maxWidth)lo=mid;
                    else hi=mid-1;
                }
                int cut=indices[lo];
                int space=line.LastIndexOf(' ',cut-1);
                if(space>cut/2)cut=space;
                result.Add(line[..cut].TrimEnd());
                line=line[cut..].TrimStart();
            }
            result.Add(line);
        }
        return result;
    }
}
