using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;
using Term=CombatStatistics.UI.ReportMetricFormula.Term;

namespace CombatStatistics.UI;

internal sealed partial class ContributionPage
{
    private static Texture2D? ModifierIcon(SourceResults.DamageHit point,string id)=>
        id.StartsWith("CARD.",StringComparison.Ordinal)?null:UtilityMetricIcon(id,[point.Battle],point.Hit.PlayerId);

    // A modifier belongs to the hit, including when only a fraction of the hit
    // was credited to the selected source. Never apply it to that fraction.
    private static void DrawHitSteps(VBoxContainer host,SourceResults.DamageHit point)
    {
        var hit=point.Hit;
        if(hit.Raw is not decimal raw || hit.Steps.Count==0)
        {
            if(HitCalculation(hit) is {Length:>0} formula)Text(host,formula);
            return;
        }
        var terms=new List<Term>{new(null,N(raw),ModText.Get("damage.base"))};
        bool sum=false;
        bool exact=decimal.Round(raw,2)==raw;
        foreach(var step in hit.Steps)
        {
            string sign=step.Operation,value=N(step.Value);
            exact&=decimal.Round(step.Value,2)==step.Value;
            if(sign=="min")
            {
                terms[0]=terms[0] with {Value="min("+terms[0].Value};
                sign=",";
                value+=")";
                sum=false;
            }
            else if(sign=="+")
            {
                sum=true;
                if(step.Value<0){sign="−";value=N(-step.Value);}
            }
            else if(sum)
            {
                terms[0]=terms[0] with {Value="("+terms[0].Value};
                terms[^1]=terms[^1] with {Value=terms[^1].Value+")"};
                sum=false;
            }
            terms.Add(new(ModifierIcon(point,step.Source),value,EffectName(step.Source),sign));
        }
        decimal settled=hit.HpLoss+hit.Blocked;
        string relation=exact && hit.Modified is decimal m && decimal.Round(m,2)==m?"=":"≈";
        if(hit.Modified is decimal modified && modified!=settled)
        {
            string caption=decimal.Truncate(modified)==settled?"damage.beforeRounding":"damage.modified";
            terms.Add(new(null,N(modified),ModText.Get(caption),relation));
        }
        terms.Add(new(ReportIcons.Metric("damage"),N(settled),ModText.Get("source.actualMetric",GameLabels.Damage),
            hit.Modified==settled?relation:"→"));
        CompositionFormula(host,"DamageHitSteps",terms);
    }

    private static Control? DrawHitModifiers(VBoxContainer host,SourceResults.DamageGroup group)
    {
        // Store which hits received each modifier. Two identical modifiers on
        // one hit must not be mistaken for one modifier on each of two hits.
        var effects=group.Hits.SelectMany((point,i)=>point.Hit.Steps
                .GroupBy(s=>(s.Source,s.Operation,s.Value))
                .Select(g=>(Index:i,Step:g.Key,Count:g.Count())))
            .GroupBy(x=>(x.Step,x.Count))
            .Select(g=>(g.Key.Step,g.Key.Count,Hits:g.Select(x=>x.Index).ToArray()))
            .OrderByDescending(x=>x.Hits.Length)
            .GroupBy(x=>string.Join(",",x.Hits)).ToList();
        if(effects.Count==0)return null;
        var list=new VBoxContainer {Name="DamageHitModifiers"};
        host.AddChild(list);
        ReportPages.Rows(list,effects,(page,items)=>
        {
            int[] hits=items.First().Hits;
            string label=hits.Length==group.Hits.Count?ModText.Get("damage.allHits"):
                hits.Length==1?ModText.Get("damage.hitNumber",hits[0]+1):ModText.Get("damage.hitCount",hits.Length);
            var row=new HFlowContainer();
            row.AddThemeConstantOverride("h_separation",14);
            page.AddChild(row);
            var caption=HudRankings.HudText(label,16);
            caption.AddThemeColorOverride("font_color",ReportPalette.Muted);
            row.AddChild(caption);
            foreach(var (step,count,_) in items)
            {
                var (id,op,value)=step;
                string change=op switch
                {
                    "min"=>ModText.Get("damage.cap")+N(value),
                    "+" when value<0=>"−"+N(-value),
                    _=>op+N(value)
                };
                string effect=EffectName(id)+" "+change+(count>1?" (×"+count+")":"");
                ReportMetricBadge.Add(row,"HitModifier",ModifierIcon(group.Hits[hits[0]],id),effect,17);
            }
        });
        return list;
    }
}
