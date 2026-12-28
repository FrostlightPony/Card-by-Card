using System;
using System.Globalization;
using System.Linq;
using Godot;

namespace CombatStatistics.Charts;

internal sealed partial class ChartCanvas
{
    private void DrawRing()
    {
        if(!data.CanUsePie)return;
        center=Size/2;
        radius=Math.Max(1,Math.Min(Size.X,Size.Y)/2-9);
        decimal total=data.Points.Sum(p=>p.Value??0);
        float angle=-Mathf.Pi/2;
        int focus=-1;
        foreach(int i in Enumerable.Range(0,data.Points.Count).OrderByDescending(i=>data.Points[i].Value))
        {
            var point=data.Points[i];
            float sweep=(float)((point.Value??0)/total)*Mathf.Tau;
            if(sweep<=0)continue;
            float gap=point.Value==total?0:Math.Min(1.4f/radius,sweep*.1f);
            bool active=Active(i);
            float stroke=radius*.44f;
            if(active && (focus<0 || hovered==i || linkedKey==point.Key))focus=i;
            DrawArc(center,radius-stroke/2+(active?3:0),angle+gap,angle+sweep-gap,
                Math.Max(4,(int)Math.Ceiling(sweep*36)),ColorFor(i),stroke,true);
            slices.Add((angle,angle+sweep,i));
            angle+=sweep;
        }
        var font=GetThemeDefaultFont();
        string name=focus<0?PrimaryName:data.Points[focus].Label;
        string value=FormatValue(focus<0?total:data.Points[focus].Value??0);
        // Text sits inside the hole. Its usable chord narrows above and below the center.
        float inner=radius*.56f-3;
        float Chord(float offset)=>2*MathF.Sqrt(Math.Max(1,inner*inner-offset*offset));
        int Fit(string text,int size,float space)
        {
            while(size>12 && font.GetStringSize(text,fontSize:size).X>space)size--;
            return size;
        }
        float width=Chord(23);
        int caption=Fit(name,15,width);
        string[] lines=[name];
        if(font.GetStringSize(name,fontSize:caption).X>width && inner>=38)
        {
            var starts=StringInfo.ParseCombiningCharacters(name);
            var split=starts.Skip(1).OrderBy(i=>Math.Abs(i-name.Length/2)+(char.IsWhiteSpace(name[i])?0:2)).FirstOrDefault();
            if(split>0)lines=[name[..split].TrimEnd(),name[split..].TrimStart()];
        }
        float y=lines.Length==1?-5:-1;
        for(int i=lines.Length-1;i>=0;i--)
        {
            float room=Chord(font.GetAscent(caption)-y);
            string text=FitLabel(font,lines[i],room,caption);
            DrawString(font,center+new Vector2(-font.GetStringSize(text,fontSize:caption).X/2,y),text,
                fontSize:caption,modulate:new Color(Ink,.8f));
            y-=font.GetHeight(caption);
        }
        float available=Chord(27);
        int size=Fit(value,22,available);
        float measured=font.GetStringSize(value,fontSize:size).X;
        DrawSetTransform(center,0,new Vector2(Math.Min(1,available/Math.Max(1,measured)),1));
        DrawString(font,new Vector2(-measured/2,21),value,fontSize:size,modulate:Ink);
        DrawSetTransform(Vector2.Zero);
    }

    private static string FitLabel(Font font,string text,float width,int size)
    {
        if(font.GetStringSize(text,fontSize:size).X<=width)return text;
        var starts=StringInfo.ParseCombiningCharacters(text);
        int low=0,high=starts.Length;
        while(high-low>1)
        {
            int mid=(low+high)/2;
            if(font.GetStringSize(text[..starts[mid]]+"…",fontSize:size).X<=width)low=mid;
            else high=mid;
        }
        return low==0?"…":text[..starts[low]]+"…";
    }

    private void DrawHorizontal()
    {
        var font=GetThemeDefaultFont();
        bool share=data.CanUsePie;
        decimal total=data.Points.Sum(p=>p.Value??0);
        decimal max=Math.Max(.001m,data.Points.Max(p=>p.Value)??0);
        int line=0;
        float pitch=Mathf.Clamp(Size.Y/Math.Max(1,data.Points.Count),54,76);
        float start=Math.Max(0,(Size.Y-pitch*data.Points.Count)/2)+(pitch-54)/2;
        foreach(int i in Enumerable.Range(0,data.Points.Count).OrderByDescending(i=>data.Points[i].Value))
        {
            var point=data.Points[i];
            float y=start+pitch*(line++)+4;
            var area=new Rect2(0,y,Size.X,52);
            bars.Add((area,i));
            if(Active(i))DrawRect(area,new Color(Ink,.085f));
            var icon=CategoryIcon?.Invoke(point.Key);
            if(icon!=null)DrawTextureRect(icon,new Rect2(6,y+2,26,26),false);
            float x=icon==null?6:38;
            string value=point.Value is {} amount?FormatValue(amount)+(share?$"  ({amount/total:P1})":""):MissingText;
            float w=font.GetStringSize(value,fontSize:17).X;
            DrawString(font,new(x,y+22),FitLabel(font,point.Label,Math.Max(1,Size.X-w-x-16),17),fontSize:17,modulate:Ink);
            DrawString(font,new(0,y+22),value,HorizontalAlignment.Right,Size.X-6,17,Ink);
            var track=new Rect2(6,y+34,Size.X-12,7);
            DrawRect(track,new Color(Ink,.12f));
            if(point.Value is >0)DrawRect(new Rect2(track.Position,new Vector2(track.Size.X*(float)(point.Value.Value/max),7)),ColorFor(i));
        }
    }
}
