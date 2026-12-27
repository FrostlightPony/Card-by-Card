using System.Collections.Generic;
using Godot;

namespace CombatStatistics.UI;

internal sealed class ReportMetricFormula
{
    internal readonly record struct Term(Texture2D? Icon,string Value,string? Caption=null,string? Sign=null,string? Hint=null);
    private readonly HFlowContainer line;
    private readonly List<(Label Sign,Label Value,Label Caption)> cells=[];

    internal ReportMetricFormula(Container parent,string name)
    {
        line=new HFlowContainer {Name=name,MouseFilter=Control.MouseFilterEnum.Ignore};
        line.AddThemeConstantOverride("h_separation",6);
        parent.AddChild(line);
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
            size:labeled?22:20,emphasized:result && labeled);
        value.AddThemeColorOverride("font_color",ReportPalette.Accent);
        var caption=new Label {HorizontalAlignment=HorizontalAlignment.Center};
        column.AddChild(caption);
        if(labeled)
        {
            cell.SizeFlagsHorizontal=column.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            column.GetChild<Control>(0).SizeFlagsHorizontal=Control.SizeFlags.ShrinkCenter;
            sign.SizeFlagsVertical=Control.SizeFlags.ShrinkBegin;
            sign.CustomMinimumSize=new(24,32);
            sign.HorizontalAlignment=HorizontalAlignment.Center;
            caption.AddThemeFontSizeOverride("font_size",16);
            caption.AddThemeColorOverride("font_color",ReportPalette.Muted);
        }
        cells.Add((sign,value,caption));
    }
}
