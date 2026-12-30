using System.Collections.Generic;
using System;
using System.Linq;
using Godot;

namespace CombatStatistics.UI;

internal sealed class ReportMetricFormula
{
    internal readonly record struct Term(Texture2D? Icon,string Value,string? Caption=null,string? Sign=null,string? Hint=null);
    private readonly HFlowContainer line;
    private readonly bool compact;
    private readonly List<(Label Sign,Label Value,Label Caption)> cells=[];

    internal ReportMetricFormula(Container parent,string name,bool compact=false)
    {
        this.compact=compact;
        line=new HFlowContainer {Name=name,MouseFilter=Control.MouseFilterEnum.Ignore};
        line.AddThemeConstantOverride("h_separation",compact?4:6);
        parent.AddChild(line);
    }

    // Layout is based on the real operand controls, including signs and the
    // result badge. Keep measuring the available column when the line is hidden.
    internal void CollapseWhenWrapped(VBoxContainer host,Action<VBoxContainer> draw,Control? context=null)
    {
        VBoxContainer? summary=null;
        void Measure()
        {
            if(!GodotObject.IsInstanceValid(line) || !line.IsInsideTree() || host.Size.X<=0)return;
            float width=line.GetChildren().OfType<Control>().Sum(c=>c.GetCombinedMinimumSize().X)
                +(line.GetChildCount()-1)*line.GetThemeConstant("h_separation");
            bool fits=width<=host.Size.X;
            line.Visible=fits;
            if(context!=null)context.Visible=fits;
            if(!fits && summary==null)
            {
                summary=new VBoxContainer();
                host.AddChild(summary);
                draw(summary);
            }
            if(summary!=null)summary.Visible=!fits;
        }
        host.Resized+=Measure;
        line.MinimumSizeChanged+=Measure;
        // Hidden controls may stop propagating minimum-size changes. Observe
        // the labels themselves, then measure once after the theme has settled.
        bool queued=false;
        void Remeasure()
        {
            if(queued)return;
            queued=true;
            Callable.From(()=>
            {
                queued=false;
                if(!GodotObject.IsInstanceValid(line) || !line.IsInsideTree())return;
                // Godot only reshapes hidden text once it is visible again.
                line.Show();
                Measure();
            }).CallDeferred();
        }
        line.ThemeChanged+=Remeasure;
        foreach(var cell in cells)
        {
            cell.Sign.ThemeChanged+=Remeasure;
            cell.Value.ThemeChanged+=Remeasure;
            cell.Caption.ThemeChanged+=Remeasure;
        }
        Measure();
    }

    internal static void Add(Container parent,string name,IReadOnlyList<Term> terms,Term result,string? hint=null)
        =>new ReportMetricFormula(parent,name).Set([..terms,result],hint);

    // Keep each sign with the following operand when a formula wraps.
    internal void Set(Term[] terms,string? hint=null)
    {
        for(int i=0;i<terms.Length;i++)
        {
            var term=terms[i];
            bool result=i==terms.Length-1;
            if(i==cells.Count)AddCell(term.Caption!=null,result);
            var slot=cells[i];
            slot.Sign.Text=term.Sign??(i==0?"":result?"=":"+");
            slot.Sign.Visible=slot.Sign.Text.Length>0;
            slot.Caption.Visible=term.Caption!=null;
            slot.Caption.Text=term.Caption??"";
            ReportMetricBadge.SetIcon(slot.Value,term.Icon);
            string reading=(term.Caption??hint) is {} caption?caption+" "+term.Value:term.Value;
            ReportMetricBadge.SetValue(slot.Value,term.Value,reading,term.Hint??hint??"");
        }
    }

    private void AddCell(bool labeled,bool result)
    {
        var cell=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        line.AddChild(cell);
        var sign=new Label {VerticalAlignment=VerticalAlignment.Center};
        cell.AddChild(sign);
        var column=new VBoxContainer {SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
        cell.AddChild(column);
        var value=ReportMetricBadge.Add(column,result?"FormulaResult":"FormulaTerm",null,"",
            size:compact?18:labeled?22:20,emphasized:result && labeled);
        value.AddThemeColorOverride("font_color",ReportPalette.Accent);
        var caption=new Label {Name="OperandCaption",HorizontalAlignment=HorizontalAlignment.Center};
        column.AddChild(caption);
        if(labeled)
        {
            cell.SizeFlagsHorizontal=column.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            column.GetChild<Control>(0).SizeFlagsHorizontal=Control.SizeFlags.ShrinkCenter;
            sign.SizeFlagsVertical=Control.SizeFlags.ShrinkBegin;
            sign.CustomMinimumSize=compact?new(15,26):new(24,32);
            sign.HorizontalAlignment=HorizontalAlignment.Center;
            caption.AddThemeFontSizeOverride("font_size",compact?15:16);
            caption.AddThemeColorOverride("font_color",ReportPalette.Muted);
        }
        cells.Add((sign,value,caption));
    }
}
