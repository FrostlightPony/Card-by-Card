using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Charts;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

// The same controls drive a player's damage and a selected source's damage.
internal sealed class DoomChart
{
    private readonly ReportChart.State state;
    private readonly OptionButton effect,timing;
    private readonly HFlowContainer controls=new() {Name="DoomLegend",Alignment=FlowContainer.AlignmentMode.Center};
    private DoomTimeline? timeline;
    private bool live,unknown,canMove;

    internal DoomChart(ReportChart.State state,Action changed)
    {
        this.state=state;
        var icon=ReportIcons.Metric("effectiveDoom");
        effect=ReportChart.Picker("DoomMetric",[
            new("paid",ModText.Get("damage.shortDoom",GameLabels.Doom),icon),
            new("layers",ModText.Get("chart.doomApplied",GameLabels.Doom),icon),
            new("off",ModText.Get("chart.doomHidden",GameLabels.Doom))]);
        effect.ItemSelected+=index=>
        {
            if(live)state.LiveDoom=(int)index;
            else state.CompletedDoom=(int)index;
            changed();
        };
        timing=ReportChart.Picker("DoomTiming",[
            new("apply",ModText.Get("chart.byApplication")),new("settle",ModText.Get("chart.bySettlement"))]);
        timing.ItemSelected+=index=>{state.SettledDoom=index==1;changed();};
        ReportHints.Set(timing,ModText.Get("chart.doomTiming",GameLabels.Doom));
        controls.AddChild(effect);
        controls.AddChild(timing);
    }

    internal void Attach(ChartPanel panel)
    {
        panel.ComparisonSelector=controls;
        panel.AddChild(controls);
    }

    internal void Reset()=>timeline=null;
    internal void Select(DoomTimeline data,IEnumerable<BattleReport> battles,bool byTurn)
    {
        var range=battles.ToList();
        if(!range.Any(b=>data[b].HasData))return;
        timeline=data;
        live=range.Any(b=>!b.Completed);
        unknown=byTurn && range.Any(b=>data[b].Unknown);
        canMove=byTurn && range.Any(b=>data[b].Moved);
        bool layers=range.Any(b=>data[b].Layers.Count>0);
        effect.SetItemDisabled(1,!layers);
        int selected=live?state.LiveDoom:state.CompletedDoom;
        effect.Select(selected==1 && !layers?0:selected);
        timing.Select(state.SettledDoom?1:0);
        timing.Visible=canMove;
    }

    internal DoomTimeline? ByApplication=>timeline!=null && canMove && !state.SettledDoom?timeline:null;
    internal bool Stacks=>timeline!=null && effect.Selected==1;
    internal bool Active=>timeline!=null;
    internal string? Name=>timeline==null || effect.Selected==2?null:effect.GetItemText(effect.Selected);
    internal decimal? Value(BattleReport? fight,int? turn)=>timeline==null || fight==null || effect.Selected==2?
        null:timeline[fight].Value(turn,Stacks,state.SettledDoom);

    internal void ShowTrace(VBoxContainer host,BattleReport battle,int round,string owner)
    {
        if(!canMove || timeline==null || effect.Selected==2)return;
        var transfers=timeline[battle].Slices.Where(s=>s.Applied!=null && s.Applied!=s.Hit.Round &&
            (state.SettledDoom?s.Hit.Round:s.Applied)==round).GroupBy(s=>(s.Applied,s.Hit.Round)).ToList();
        if(transfers.Count==0)return;
        ReportPages.Rows(host,transfers,(body,group)=>
        {
            string title=ModText.Get("chart.doomTrace",group.Key.Applied!.Value,group.Key.Round!.Value);
            var row=new ReportDetailRow(body,title,null);
            var values=new List<(string,string,string)>();
            if(group.All(s=>s.Share?.StatusStacks!=null))
                values.Add((EffectMetrics.DoomStacks,ModText.Get("chart.doomRemaining"),
                    MetricPresentation.StackAmount(group.Sum(s=>s.Share!.StatusStacks!.Value))));
            values.Add(("effectiveDoom",GameLabels.DoomExecution,N(group.Sum(s=>s.Amount))));
            CardDetails.AddMetricBadges(row.Metrics,values,[battle],owner,nodeName:"DoomTurnShare");
        });
    }

    internal ChartData Present(ChartData data,ChartKind kind,ChartCanvas canvas)
    {
        controls.Visible=timeline!=null && kind is ChartKind.Line or ChartKind.Bars;
        if(!controls.Visible)return data;
        if(unknown && !state.SettledDoom)
        {
            string note=ModText.Get("chart.doomUnknown",GameLabels.Doom);
            data=data with {Note=data.Note.Length>0?data.Note+"\n"+note:note};
        }
        if(data.ComparisonName==null)return data;
        // Layers have no damage scale. Party bars already use their segments for players.
        if(Stacks || kind==ChartKind.Bars && data.Points.Any(p=>p.Parts!=null))
            return data with {ComparisonLabels=true};
        if(kind!=ChartKind.Bars)return data;
        string other=ModText.Get("chart.otherDamage");
        canvas.PartColor=key=>key=="effectiveDoom"?canvas.ComparisonColor:canvas.Accent;
        return data with {ComparisonName=null,FitLabels=true,Points=data.Points.Select(p=>
            p.Value is decimal total && p.Comparison is decimal paid && paid>=0 && paid<=total
                ?p with {Comparison=null,Parts=[new("other",other,total-paid),new("effectiveDoom",data.ComparisonName,paid)]}
                :p with {Comparison=null}).ToList()};
    }
}
