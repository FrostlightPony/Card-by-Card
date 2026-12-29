using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Globalization;
using Godot;

namespace CombatStatistics.UI;

internal static class SegmentedBar
{
    internal readonly record struct Segment(Color Color,decimal Value,string? Name=null,Texture2D? Icon=null,string? Hint=null,string? BadgeValue=null,
        IReadOnlyList<ReportHints.Share>? Shares=null);

    private sealed record Part(Control Target,ColorRect Fill,StyleBoxFlat? Outline);
    private sealed class State
    {
        internal readonly List<Part> Parts=[];
        internal readonly List<(int Index,Label Label)> Labels=[];
        internal bool[] Positive=[];
        internal bool[] Named=[];
        internal bool Remainder;
        internal bool HasLead;
    }
    private static readonly ConditionalWeakTable<VBoxContainer,State> states=new();

    // Return false only when the segment/legend structure needs to be rebuilt.
    internal static bool Update(VBoxContainer root,decimal maximum,IReadOnlyList<Segment> segments,decimal? legendTotal=null,string? remainingHint=null)
    {
        if(maximum<=0 || !states.TryGetValue(root,out var state) || state.Positive.Length!=segments.Count)return false;
        decimal used=0;
        int part=0;
        for(int i=0;i<segments.Count;i++)
        {
            var segment=segments[i];
            bool positive=segment.Value>0;
            bool named=(positive || state.HasLead) && !string.IsNullOrEmpty(segment.Name);
            if(state.Positive[i]!=positive || state.Named[i]!=named)return false;
            if(!positive)continue;
            // A single solid fill can become a teammate's share as the metric changes.
            if((state.Parts[part++].Outline!=null)!=(segment.Hint!=null || segment.Name!=null))return false;
            used+=segment.Value;
        }
        if(state.Remainder!=(maximum>used))return false;
        part=0;
        foreach(var segment in segments)
            if(segment.Value>0)SetPart(state.Parts[part++],maximum,segment);
        if(state.Remainder)SetPart(state.Parts[part],maximum,new(ReportPalette.Track,maximum-used,Hint:remainingHint));
        foreach(var (index,label) in state.Labels)
        {
            var segment=segments[index];
            string value=segment.Value.ToString("0.##",CultureInfo.InvariantCulture);
            decimal denominator=legendTotal??maximum;
            string share=(denominator>0?100*segment.Value/denominator:0).ToString("0.##",CultureInfo.InvariantCulture);
            ReportMetricBadge.SetIcon(label,segment.Icon);
            label.Text=segment.Icon==null?$"{segment.Name} ({value}) {share}%":$"{value} ({share}%)";
            label.AddThemeColorOverride("font_color",segment.Color);
            ReportHints.Set(label.GetParent<Control>(),segment.Name+" · "+value+" ("+share+"%)");
        }
        return true;
    }

    private static void SetPart(Part part,decimal maximum,Segment segment)
    {
        part.Fill.Color=segment.Color;
        part.Target.SizeFlagsStretchRatio=(float)(segment.Value/maximum);
        string? hint=segment.Hint??(segment.Name==null?null:segment.Name+" · "+segment.Value.ToString("0.##",CultureInfo.InvariantCulture));
        if(hint!=null && segment.Icon!=null)
            ReportHints.SetMetric(part.Target,hint,segment.Icon,segment.BadgeValue??segment.Value.ToString("0.##",CultureInfo.InvariantCulture),segment.Color,segment.Shares);
        else ReportHints.Set(part.Target,hint??"");
        if(part.Outline!=null)part.Outline.BorderColor=ReportPalette.Ink;
    }

    internal static VBoxContainer Create(decimal maximum,IEnumerable<Segment> segments,Control? legendLead=null,decimal? legendTotal=null,string? remainingHint=null,int? barHeight=null)
    {
        var root=new VBoxContainer {Name="SegmentedBar"};
        root.AddThemeConstantOverride("separation",6);
        if(maximum<=0)return root;
        var items=segments.ToList();
        var state=new State {HasLead=legendLead!=null,Positive=items.Select(s=>s.Value>0).ToArray(),
            Named=items.Select(s=>(s.Value>0 || legendLead!=null) && !string.IsNullOrEmpty(s.Name)).ToArray()};
        states.Add(root,state);
        var strip=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        strip.AddThemeConstantOverride("separation",0);
        root.AddChild(strip);

        var legend=new HFlowContainer {Name="SegmentLegend"};
        legend.AddThemeConstantOverride("h_separation",16);
        legend.AddThemeConstantOverride("v_separation",4);
        decimal used=0;
        for(int segmentIndex=0;segmentIndex<items.Count;segmentIndex++)
        {
            var segment=items[segmentIndex];
            if(segment.Value>0)
            {
                string? hint=segment.Hint??(segment.Name==null?null:
                    segment.Name+" · "+segment.Value.ToString("0.##",CultureInfo.InvariantCulture));
                AddPart(segment.Color,segment.Value,hint,segment.Icon,segment.BadgeValue,segment.Shares);
                used+=segment.Value;
            }
            else if(legendLead==null)continue;
            if(string.IsNullOrEmpty(segment.Name))continue;
            string value=segment.Value.ToString("0.##",CultureInfo.InvariantCulture);
            decimal denominator=legendTotal??maximum;
            decimal percentage=denominator>0?100*segment.Value/denominator:0;
            string share=percentage.ToString("0.##",CultureInfo.InvariantCulture);
            var item=ReportMetricBadge.Add(legend,"SegmentMetric",segment.Icon,
                segment.Icon==null?$"{segment.Name} ({value}) {share}%":$"{value} ({share}%)",
                20,segment.Name+" · "+value+" ("+share+"%)");
            state.Labels.Add((segmentIndex,item));
            if(legendLead==null)
            {
                item.GetParent<HBoxContainer>().SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
                item.GetParent<HBoxContainer>().Alignment=BoxContainer.AlignmentMode.Center;
            }
            item.AddThemeColorOverride("font_color",segment.Color);
        }
        state.Remainder=maximum>used;
        if(state.Remainder)AddPart(ReportPalette.Track,maximum-used,remainingHint);
        if(legendLead!=null)
        {
            var legendRow=new HBoxContainer();
            legendRow.AddThemeConstantOverride("separation",12);
            root.AddChild(legendRow);
            legendLead.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            legendRow.AddChild(legendLead);
            legendRow.AddChild(new ColorRect {Color=ReportPalette.GoldLine,CustomMinimumSize=new Vector2(3,18),
                SizeFlagsVertical=Control.SizeFlags.ShrinkCenter,MouseFilter=Control.MouseFilterEnum.Ignore});
            legend.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            legendRow.AddChild(legend);
        }
        else if(legend.GetChildCount()>0)root.AddChild(legend);
        else legend.Free();
        return root;

        void AddPart(Color color,decimal value,string? hint,Texture2D? icon=null,string? badgeValue=null,IReadOnlyList<ReportHints.Share>? shares=null)
        {
            var fill=new ColorRect {Color=color,MouseFilter=Control.MouseFilterEnum.Ignore};
            Control target=fill;
            if(barHeight.HasValue)
            {
                target=new Control {MouseFilter=Control.MouseFilterEnum.Ignore};
                target.AddChild(fill);
                fill.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                fill.OffsetTop=1;
                fill.OffsetBottom=-1;
            }
            target.CustomMinimumSize=new Vector2(0,barHeight.HasValue?barHeight.Value+2:7);
            target.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            target.SizeFlagsStretchRatio=(float)(value/maximum);
            strip.AddChild(target);
            if(hint==null){state.Parts.Add(new(target,fill,null));return;}
            if(icon!=null)
                ReportHints.SetMetric(target,hint,icon,badgeValue??value.ToString("0.##",CultureInfo.InvariantCulture),color,shares);
            else ReportHints.Set(target,hint);
            var outline=new Panel {Visible=false,MouseFilter=Control.MouseFilterEnum.Ignore};
            var style=new StyleBoxFlat {BgColor=Colors.Transparent,BorderColor=ReportPalette.Ink};
            style.SetBorderWidthAll(1);
            outline.AddThemeStyleboxOverride("panel",style);
            fill.AddChild(outline);
            outline.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            state.Parts.Add(new(target,fill,style));
            target.MouseEntered+=outline.Show;
            target.MouseExited+=outline.Hide;
        }
    }
}
