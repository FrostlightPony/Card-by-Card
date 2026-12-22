using System.Collections.Generic;
using Godot;

namespace CombatStatistics.UI;

internal static class ReportMetricFormula
{
    internal readonly record struct Term(Texture2D? Icon,string Value);

    internal static void Add(Container parent,string name,IReadOnlyList<Term> terms,Term result,string hint)
    {
        var line=new HFlowContainer {Name=name,MouseFilter=Control.MouseFilterEnum.Ignore};
        line.AddThemeConstantOverride("h_separation",6);
        parent.AddChild(line);
        for(int i=0;i<terms.Count;i++)
        {
            if(i>0)Operator("+");
            Badge(terms[i],"FormulaTerm");
        }
        if(terms.Count>0)Operator("=");
        Badge(result,"FormulaResult");

        void Operator(string value)=>line.AddChild(new Label
        {
            Text=value,MouseFilter=Control.MouseFilterEnum.Ignore,
            VerticalAlignment=VerticalAlignment.Center
        });

        void Badge(Term term,string badgeName)
        {
            var badge=ReportMetricBadge.Add(line,badgeName,term.Icon,term.Value,hint:hint);
            badge.AddThemeColorOverride("font_color",ReportPalette.Accent);
        }
    }
}
