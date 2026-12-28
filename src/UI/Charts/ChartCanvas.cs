using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace CombatStatistics.Charts;

// No report models, localization, theme globals or game resources belong here.
internal sealed partial class ChartCanvas : Control
{
    private ChartData data=new(Array.Empty<ChartPoint>());
    private ChartKind kind;
    private const int ValueLabelSize=15;
    private const int BarIconSize=32;
    private const float GroupGap=.65f;
    private readonly List<float> groupedOffsets=[];
    private float SlotCount=>groupedOffsets.Count==0?data.Points.Count:groupedOffsets[^1]+1+GroupGap/2;
    private float SlotOffset(int index)=>groupedOffsets.Count==0?index:groupedOffsets[index];
    private readonly List<(Rect2 Area,int Index)> bars=[];
    private readonly List<(Vector2 Position,int Index)> points=[];
    private readonly List<(float Start,float End,int Index)> slices=[];
    private Vector2 center;
    private float radius;
    private int hovered=-1;
    internal string? SelectedKey {get;set;}
    internal float? SelectedX {get;private set;}
    internal Func<string,Color>? PartColor {get;set;}
    internal string MissingText {get;set;}="—";
    internal string PrimaryName {get;set;}="";
    internal Color ComparisonColor {get;set;}=Colors.Orange;
    internal BoxSummary? PrimaryBox {get;set;}
    internal BoxSummary? ComparisonBox {get;set;}
    internal bool SquareRootScale {get;set;}
    internal Func<BoxSummary,string>? BoxHint {get;set;}
    private readonly List<(Rect2 Area,string Text)> boxHints=[];
    internal Color Ink {get;set;}=Colors.White;
    internal Color Accent {get;set;}=Colors.CornflowerBlue;
    internal Func<decimal,string> FormatValue {get;set;}=v=>v.ToString("0.##");
    internal Func<int,Color>? SeriesColor {get;set;}
    internal Func<string,Texture2D?>? CategoryIcon {get;set;}
    internal Func<string,Color>? CategoryColor {get;set;}
    internal event Action<ChartPoint>? PointSelected;
    internal event Action<string?>? PointHovered;
    private string? linkedKey;

    internal void Highlight(string? key)
    {
        if(linkedKey==key)return;
        linkedKey=key;
        QueueRedraw();
    }

    internal void Pick(ChartPoint point)=>PointSelected?.Invoke(point);
    internal void PickLegend(ChartPoint point)
    {
        if(!data.Grouped){Pick(point);return;}
        SelectedKey=SelectedKey==point.Key?null:point.Key;
        QueueRedraw();
    }
    internal bool Interactive=>PointSelected!=null;

    private bool Active(int index)=>index==hovered || data.Points[index].Key==SelectedKey || data.Points[index].Key==linkedKey;

    internal const int BoxplotHeight=280;
    internal ChartCanvas()
    {
        CustomMinimumSize=new(240,210);
        SizeFlagsHorizontal=SizeFlags.ExpandFill;
        MouseFilter=MouseFilterEnum.Stop;
        Draw+=RenderChart;
        GuiInput+=HandleInput;
        Resized+=QueueRedraw;
        MouseExited+=()=>{hovered=-1;PointHovered?.Invoke(null);TooltipText="";QueueRedraw();};
    }
    internal void SetData(ChartData value,ChartKind type)
    {
        if(hovered>=0)PointHovered?.Invoke(null);
        data=value;
        // Express gutters in slots so labels, drawing and hit areas scale together on resize.
        groupedOffsets.Clear();
        if(value.Grouped)
        {
            float offset=GroupGap/2;
            for(int i=0;i<value.Points.Count;i++)
            {
                if(i>0 && value.Points[i].Group!=value.Points[i-1].Group)offset+=GroupGap;
                groupedOffsets.Add(i+offset);
            }
        }
        CustomMinimumSize=new(240,type==ChartKind.Boxplot?BoxplotHeight:type==ChartKind.Pie?226:type==ChartKind.Horizontal?Math.Max(62,54*value.Points.Count):210);
        bars.Clear();points.Clear();slices.Clear();linkedKey=null;
        kind=type; hovered=-1; TooltipText=""; QueueRedraw();
    }
    internal Color ColorFor(int i)=>CategoryColor?.Invoke(data.Points[i].Key)??SeriesColor?.Invoke(i)??Accent;
    internal float LabelMinimumWidth(bool categorical)
    {
        if(kind is ChartKind.Pie or ChartKind.Horizontal or ChartKind.Boxplot)return 0;
        if(Stacked || data.FitLabels)return 68+SlotCount*(data.ComparisonName==null?14:21);
        var font=GetThemeDefaultFont();
        float widest=Values()
            .Select(value=>font.GetStringSize(FormatValue(value),fontSize:ValueLabelSize).X)
            .DefaultIfEmpty(0f).Max();
        float slot=widest+8;
        if(data.Grouped)slot=Math.Max(48,slot);
        else if(categorical)
        {
            float longest=data.Points.Select(p=>font.GetStringSize(p.Label,fontSize:17).X+(CategoryIcon?.Invoke(p.Key)==null?0:30)).DefaultIfEmpty(0f).Max();
            slot=Math.Max(slot,Math.Max(66,longest+12));
        }
        return widest==0 && !categorical?0:Math.Max(48,widest*17/ValueLabelSize+12)+12+slot*SlotCount;
    }
    private bool Stacked=>kind==ChartKind.Bars && PartColor!=null && data.Points.Any(p=>p.Parts!=null);
    private IEnumerable<decimal> Values()=>data.Points.SelectMany(p=>new[]{p.Value,data.ComparisonLabels?null:p.Comparison}).OfType<decimal>();
    private void RenderChart()
    {
        SelectedX=null;
        bars.Clear();points.Clear();slices.Clear();boxHints.Clear();
        if(data.Points.Count==0){DrawString(GetThemeDefaultFont(),new(12,40),MissingText,fontSize:17,modulate:Ink);return;}
        var font=GetThemeDefaultFont();
        const int fontSize=17;
        if(kind==ChartKind.Pie){DrawRing();return;}
        if(kind==ChartKind.Horizontal){DrawHorizontal();return;}
        var values=Values().ToArray();
        if(values.Length==0 && data.Grouped)values=[0];
        if(values.Length==0){DrawString(font,new(12,40),MissingText,fontSize:fontSize,modulate:Ink);return;}
        decimal Scale(decimal v)=>SquareRootScale?Math.Sign(v)*(decimal)Math.Sqrt((double)Math.Abs(v)):v;
        decimal TickValue(decimal v)=>SquareRootScale?v*Math.Abs(v):v;
        decimal min=Scale(Math.Min(0,values.Min())),max=Scale(Math.Max(0,values.Max()));
        if(max==min)max=min+1;
        double rough=(double)(max-min)/4;
        double magnitude=Math.Pow(10,Math.Floor(Math.Log10(rough)));
        decimal step=(decimal)((rough/magnitude<=1?1:rough/magnitude<=2?2:rough/magnitude<=5?5:10)*magnitude);
        min=Math.Floor(min/step)*step;max=Math.Ceiling(max/step)*step;
        float left=Math.Max(48,Math.Max(font.GetStringSize(FormatValue(TickValue(min)),fontSize:fontSize).X,
            font.GetStringSize(FormatValue(TickValue(max)),fontSize:fontSize).X)+10);
        float labelHeight=font.GetHeight(ValueLabelSize);
        bool pairedValues=!data.ComparisonLabels && data.ComparisonName!=null && kind is ChartKind.Line or ChartKind.Bars;
        float top=labelHeight+8+(pairedValues?labelHeight+3:0)+(data.ShowBarIcons?BarIconSize+4:0);
        int bottom=data.Grouped?data.Points.Any(p=>p.Caption.Length>0)?64:38:CategoryIcon==null?32:38;
        if(data.ComparisonLabels)bottom+=23;
        var plot=new Rect2(left,top,Math.Max(1,Size.X-left-12),Math.Max(1,Size.Y-top-bottom));
        float AxisY(decimal v)=>plot.End.Y-(float)((v-min)/(max-min))*plot.Size.Y;
        float Y(decimal v)=>AxisY(Scale(v));
        for(int tick=0;tick<=(int)((max-min)/step);tick++)
        {
            decimal v=min+step*tick;
            float y=AxisY(v);
            DrawLine(new(plot.Position.X,y),new(plot.End.X,y),Ink with {A=.09f});
            DrawString(font,new(2,y+4),FormatValue(TickValue(v)),fontSize:fontSize,modulate:Ink);
        }
        DrawLine(new(plot.Position.X,Y(0)),new(plot.End.X,Y(0)),Ink with {A=.4f},1);
        float width=plot.Size.X/SlotCount;
        bool stacked=Stacked;
        bool dense=data.FitLabels && Values().Any(v=>font.GetStringSize(FormatValue(v),fontSize:ValueLabelSize).X+5>width);
        int stride=Math.Max(1,(int)Math.Ceiling((stacked || data.FitLabels?34:65)/width));
        if(kind==ChartKind.Boxplot)
        {
            bool paired=data.ComparisonName!=null;
            Box(PrimaryBox,paired?.30f:.5f,Accent,PrimaryName);
            if(paired)Box(ComparisonBox,.70f,ComparisonColor,data.ComparisonName!);
            void Box(BoxSummary? summary,float fraction,Color color,string name)
            {
                if(summary==null)return;
                var (_,lower,q1,median,q3,upper,outliers)=summary;
                float x=plot.Position.X+plot.Size.X*fraction,half=Math.Min(40,plot.Size.X*.12f);
                DrawLine(new(x-half*.4f,Y(lower)),new(x+half*.4f,Y(lower)),color,2);
                DrawLine(new(x-half*.4f,Y(upper)),new(x+half*.4f,Y(upper)),color,2);
                DrawLine(new(x,Y(lower)),new(x,Y(q1)),color,2);
                DrawLine(new(x,Y(q3)),new(x,Y(upper)),color,2);
                var box=new Rect2(x-half,Y(q3),2*half,Math.Max(1,Y(q1)-Y(q3)));
                DrawRect(box,color with {A=.34f});
                DrawRect(box,color,false,2);
                DrawLine(new(x-half,Y(median)),new(x+half,Y(median)),color,3);
                foreach(var v in outliers)DrawCircle(new(x,Y(v)),3,color);
                string label=FormatValue(median);
                float labelWidth=font.GetStringSize(label,fontSize:ValueLabelSize).X;
                DrawString(font,new(Math.Min(x+half+5,Size.X-labelWidth),Y(median)+4),label,fontSize:ValueLabelSize,modulate:color);
                if(BoxHint!=null)
                    boxHints.Add((new Rect2(x-half-6,plot.Position.Y,2*half+12,plot.Size.Y+12),name+"\n"+BoxHint(summary)));
                if(paired)
                {

                    float slot=plot.Size.X*.48f;
                    DrawString(font,new(x-slot/2,plot.End.Y+22),name,HorizontalAlignment.Center,slot,ValueLabelSize,color);
                }
            }
            return;
        }

        if(data.Grouped)DrawGroups(plot,width);
        else for(int i=0;i<data.Points.Count;i++)
        {
            var p=data.Points[i];float x=plot.Position.X+width*(i+.5f);
            if(data.ComparisonLabels && p.Comparison is decimal amount && amount>0)
            {
                string label=FormatValue(amount);
                float w=font.GetStringSize(label,fontSize:ValueLabelSize).X;
                if(w+3<=width || Active(i))
                    DrawString(font,new(Math.Clamp(x-w/2,0,Math.Max(0,Size.X-w)),plot.End.Y+43),label,
                        fontSize:ValueLabelSize,modulate:ComparisonColor);
                bars.Add((new Rect2(x-width/2,plot.End.Y+24,width,23),i));
            }
            if(i%stride!=0)continue;
            var icon=CategoryIcon?.Invoke(p.Key);
            float labelWidth=font.GetStringSize(p.Label,fontSize:fontSize).X;
            float span=labelWidth+(icon==null?0:30);
            float start=Math.Clamp(x-span/2,plot.Position.X,Math.Max(plot.Position.X,plot.End.X-span));
            if(icon!=null)
                DrawTextureRect(icon,new Rect2(start,plot.End.Y+5,24,24),false);
            DrawString(font,new(start+span-labelWidth,plot.End.Y+22),p.Label,fontSize:fontSize,modulate:Ink);
            if(CategoryColor!=null || CategoryIcon!=null)
            {
                bars.Add((new Rect2(start,plot.End.Y+2,span,27),i));
                if(Active(i))DrawLine(new(start,plot.End.Y+29),new(start+span,plot.End.Y+29),ColorFor(i),2);
            }
        }
        Series(false);
        if(pairedValues)Series(true);
        // Draw text after both series so the second series cannot paint over a label.
        for(int i=0;i<data.Points.Count;i++)
        {
            var p=data.Points[i];
            var main=LabelBounds(i,false,p.Value);
            var other=LabelBounds(i,true,p.Comparison);
            if(main is {} a && other is {} b && a.Grow(1.5f).Intersects(b.Grow(1.5f)))
            {
                if(a.Position.Y<=b.Position.Y)main=new Rect2(a.Position.X,b.Position.Y-labelHeight-3,a.Size.X,labelHeight);
                else other=new Rect2(b.Position.X,a.Position.Y-labelHeight-3,b.Size.X,labelHeight);
            }
            if(main is {} first)DrawValue(first,p.Value!.Value,pairedValues?Accent:Ink);
            if(data.ShowBarIcons && CategoryIcon?.Invoke(p.Key) is {} icon)
            {
                var size=icon.GetSize();
                float side=Math.Min(BarIconSize,width-4);
                if(side>0 && size.X>0 && size.Y>0)
                {
                    size*=side/Math.Max(size.X,size.Y);
                    float y=(main?.Position.Y??plot.End.Y-7-font.GetAscent(16))-4-size.Y;
                    DrawTextureRect(icon,new Rect2(new Vector2(SeriesX(i,false)-size.X/2,y),size),false);
                }
            }
            if(other is {} second)DrawValue(second,p.Comparison!.Value,ComparisonColor);
        }
        Rect2? LabelBounds(int index,bool comparison,decimal? value)
        {
            if(value==null || comparison && !pairedValues)return null;
            if((stacked && !data.FitLabels || dense) && !Active(index))return null;
            if(kind==ChartKind.Line && index%stride!=0 && index!=data.Points.Count-1 && !Active(index))return null;
            if(kind==ChartKind.Line && pairedValues && value==0 && index>0 && index!=hovered &&
                (comparison?data.Points[index-1].Comparison:data.Points[index-1].Value)==0)return null;
            float slotLeft=plot.Position.X+SlotOffset(index)*width;
            float centerX=SeriesX(index,comparison);
            float w=font.GetStringSize(FormatValue(value.Value),fontSize:ValueLabelSize).X;
            float x=dense || stacked?Math.Clamp(centerX-w/2,0,Math.Max(0,Size.X-w)):
                Math.Clamp(centerX-w/2,slotLeft,Math.Max(slotLeft,slotLeft+width-w));
            return new Rect2(x,Y(value.Value)-6-font.GetAscent(ValueLabelSize),w,labelHeight);
        }
        void DrawValue(Rect2 bounds,decimal value,Color color)=>
            DrawString(font,bounds.Position+new Vector2(0,font.GetAscent(ValueLabelSize)),FormatValue(value),fontSize:ValueLabelSize,modulate:color);
        float BarWidth()=>width*(data.Grouped?.80f:.64f)*(pairedValues?.5f:1);
        float SeriesX(int index,bool comparison)=>plot.Position.X+width*(SlotOffset(index)+.5f)+
            (pairedValues && kind==ChartKind.Bars?(comparison?1:-1)*BarWidth()/2:0);
        void Series(bool comparison)
        {
            Vector2? previous=null;
            for(int i=0;i<data.Points.Count;i++)
            {
                var p=data.Points[i];
                float x=SeriesX(i,comparison);
                if((comparison?p.Comparison:p.Value) is not {} value){previous=null;continue;}
                var pos=new Vector2(x,Y(value));
                points.Add((pos,i));
                if(p.Key==SelectedKey)SelectedX=x;
                var color=(comparison?ComparisonColor:ColorFor(i)).Lightened(Active(i)?.23f:0);
                if(data.Grouped && SelectedKey!=null && p.Key!=SelectedKey && !Active(i))color=new Color(color,.33f);
                if(kind==ChartKind.Bars)
                {
                    float barWidth=BarWidth();
                    var rect=new Rect2(x-barWidth/2,Math.Min(Y(0),pos.Y),barWidth,Math.Max(1,Math.Abs(Y(0)-pos.Y)));
                    if(p.Parts is {Count:>0} parts && value>0 && PartColor!=null)
                    {
                        decimal height=0;
                        foreach(var part in parts)
                        {
                            if(part.Amount<=0)continue;
                            float bottomY=Y(height);
                            height+=part.Amount;
                            float topY=Y(height);
                            var fill=PartColor(part.Key);
                            if(SelectedKey!=null && !Active(i))fill=new Color(fill,.38f);
                            DrawRect(new Rect2(rect.Position.X,topY,barWidth,bottomY-topY),fill);
                        }
                    }
                    else DrawRect(rect,color);
                    if(Active(i))DrawRect(rect,Ink,false,2);
                    bars.Add((rect.Grow(2),i));
                }
                else
                {
                    if(previous is {} from)
                    {
                        if(comparison)DrawDashedLine(from,pos,color,2,6,true,true);
                        else DrawLine(from,pos,Accent,2.5f,true);
                    }
                    float r=Active(i)?5:3;
                    if(comparison)DrawColoredPolygon([pos+new Vector2(0,-r-1),pos+new Vector2(r+1,0),pos+new Vector2(0,r+1),pos+new Vector2(-r-1,0)],color);
                    else DrawCircle(pos,r,color);
                    previous=pos;
                }
            }
        }
    }
    private void DrawGroups(Rect2 plot,float slot)
    {
        var font=GetThemeDefaultFont();
        int start=0;
        bool captions=data.Points.Any(p=>p.Caption.Length>0);
        for(int i=0;i<data.Points.Count;i++)
        {
            var p=data.Points[i];
            float x=plot.Position.X+SlotOffset(i)*slot;
            bars.Add((new Rect2(x,0,slot,plot.End.Y+(captions?26:0)),i));
            if(p.Value==null)DrawString(font,new(x,plot.End.Y-7),"—",HorizontalAlignment.Center,slot,16,Ink);
            if(captions)DrawString(font,new(x,plot.End.Y+21),p.Caption,HorizontalAlignment.Center,slot,15,new Color(Ink,.78f));
            if(i+1<data.Points.Count && p.Group==data.Points[i+1].Group)continue;
            float left=plot.Position.X+(SlotOffset(start)-GroupGap/2)*slot;
            if(start>0)DrawLine(new(left,plot.Position.Y),new(left,Size.Y-5),new Color(Ink,.25f));
            DrawString(font,new(left,plot.End.Y+(captions?49:24)),p.Group,HorizontalAlignment.Center,(i+1-start+GroupGap)*slot,18,Ink);
            start=i+1;
        }
    }

    private void HandleInput(InputEvent input)
    {
        if(input is InputEventMouseMotion motion)
        {
            if(kind==ChartKind.Boxplot)
            {
                TooltipText=boxHints.FirstOrDefault(h=>h.Area.HasPoint(motion.Position)).Text??"";
                return;
            }
            int index=-1;
            if(kind==ChartKind.Pie && motion.Position.DistanceTo(center)<=radius && motion.Position.DistanceTo(center)>=radius*.56f)
            {
                float angle=(motion.Position-center).Angle();
                if(angle<-Mathf.Pi/2)angle+=Mathf.Tau;
                foreach(var slice in slices)if(angle>=slice.Start && angle<slice.End){index=slice.Index;break;}
            }
            else
            {
                foreach(var bar in bars)if(bar.Area.HasPoint(motion.Position)){index=bar.Index;break;}
                if(index<0 && kind==ChartKind.Line)
                    foreach(var point in points)if(point.Position.DistanceTo(motion.Position)<10){index=point.Index;break;}
            }
            if(index==hovered)return;
            hovered=index;
            PointHovered?.Invoke(index<0?null:data.Points[index].Key);
            TooltipText=index<0?"":(data.Grouped?data.Points[index].Group+"  ":"")+data.Points[index].Label+"  "+(data.ComparisonName==null?"":PrimaryName+" ")+(data.Points[index].Value is {} v?FormatValue(v):"—")+
                (data.ComparisonName==null?"":"\n"+data.ComparisonName+" "+(data.Points[index].Comparison is {} other?FormatValue(other):"—"))+
                (kind==ChartKind.Pie?"  "+((data.Points[index].Value??0)/data.Points.Sum(p=>p.Value??0)).ToString("P1"):"")+"\n"+data.Points[index].Detail;
            if(index>=0 && kind==ChartKind.Bars && data.Points[index] is {Value:not null,Parts:{} parts})
                foreach(var part in parts.Where(p=>p.Amount>0))TooltipText+="\n"+part.Label+"  "+FormatValue(part.Amount);
            QueueRedraw();
        }
        if(input is InputEventMouseButton {Pressed:true,ButtonIndex:MouseButton.Left} && hovered>=0)
            Pick(data.Points[hovered]);
    }
}
