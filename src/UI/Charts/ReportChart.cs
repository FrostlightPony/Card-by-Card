using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Charts;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;

namespace CombatStatistics.UI;

// The report owns labels, icons, availability and data queries; the chart does not.
internal static class ReportChart
{
    internal sealed class State
    {
        public string Metric {get;set;}="";
        public string Axis {get;set;}="";
        public string BalanceAxis {get;set;}="";
        public int Kind {get;set;}=-1;
        public int BoxScale {get;set;}
        public Dictionary<string,bool> Cumulative {get;set;}=new();
        public Dictionary<string,ChartKind> KindsByAxis {get;set;}=new();
        internal string Dimension="",SelectedFight="",SelectedBalanceFight="";
        internal Action? Changed;
        internal int LiveDoom=1,CompletedDoom;
        internal bool SettledDoom;
    }
    internal sealed record MetricGroup(string Key,string Name,Texture2D? Icon);
    internal sealed record Choice(string Key,string Name,Texture2D? Icon=null,bool IsBalance=false,bool Categorical=false,
        ChartKind DefaultKind=ChartKind.Bars,MetricGroup? Group=null,string? MenuLabel=null,bool IsRoundAxis=false,
        string? Section=null,string Hint="",bool IsAverage=false);
    private static int DefaultMetricPriority(Choice metric)=>metric.Key switch
    {
        ContributionTrend.TotalDamage=>0,
        "damage"=>1,
        ContributionTrend.IndirectDamage=>2,
        _=>3
    };

    private static bool DefaultCumulative(string metric)
    {
        string kind=GeneratedOutcomes.OriginalMetric(metric)??metric;
        return EffectMetrics.IsAppliedStacks(kind) || DeckContributions.IsDamage(kind) ||
            kind is ContributionTrend.TotalDamage or ContributionTrend.IndirectDamage or BlockContribution.Total or "blockGained" or "blockAbsorbed" or
                "blockBonus" or "blockBonusAbsorbed" or "retainedAbsorbed" or OrbProjection.Gained or OrbProjection.Absorbed or
                "draw" or "energy" or OrbProjection.Energy or "uses";
    }
    internal static ChartPanel Create(IReadOnlyList<Choice> metrics,IReadOnlyList<Choice> dimensions,
        Func<string,string,ChartData> query,Func<decimal,string> format,State? state=null,
        Func<Choice,IReadOnlyList<Choice>>? dimensionsFor=null,bool allowBoxplot=true,State? sharedKinds=null,bool turnRates=false,
        Func<string,Texture2D?>? categoryIcon=null,Func<string,Color>? categoryColor=null,bool inlineLegend=false,
        bool metricInSidebar=false,Action? axesChanged=null,bool tabs=false,Func<Action,Control>? partSelector=null,bool fitColumn=false,DoomChart? doom=null)
    {
        if(metrics.Count==0 || dimensions.Count==0)throw new ArgumentException("Chart axes require choices.");
        var choices=metrics.OrderBy(DefaultMetricPriority).ToList();
        var selected=choices.FirstOrDefault(m=>m.Key==state?.Metric)??choices[0];
        state??=new();
        var metric=choices.Count>1?Picker("ChartMetric",[]):null;
        var caption=metric==null?new Label {Name="ChartMetricCaption"}:null;
        caption?.AddThemeFontSizeOverride("font_size",18);
        var dimension=Picker("ChartDimension",[]);
        bool mixedAxes=dimensions.Any(d=>d.Categorical) && dimensions.Any(d=>!d.Categorical);
        dimension.FitToLongestItem=mixedAxes;
        IReadOnlyList<Choice>? activeDimensions=null;
        void SelectMetric(Choice choice)
        {
            selected=choice;
            var axes=dimensionsFor?.Invoke(choice)??dimensions;
            if(axes==activeDimensions)return;
            activeDimensions=axes;
            dimension.Visible=axes.Count>1;
            dimension.Clear();
            foreach(var axis in axes)ReportSortPicker.AddChoice(dimension,axis.Key,axis.Name,axis.Icon,22);
            bool balanceAxis=choice.IsBalance && axes!=dimensions;
            string preferred=balanceAxis?state.BalanceAxis:state.Axis;
            int indexOfAxis=preferred=="rounds"?axes.ToList().FindIndex(d=>d.IsRoundAxis &&
                d.Key==(balanceAxis?state.SelectedBalanceFight:state.SelectedFight)):axes.ToList().FindIndex(d=>d.Key==preferred);
            if(indexOfAxis<0 && preferred=="rounds")indexOfAxis=axes.ToList().FindIndex(d=>d.IsRoundAxis);
            dimension.Select(Math.Max(0,indexOfAxis));
        }
        var chartTypes=Enum.GetValues<ChartKind>().Select(kind=>
        {
            string key=kind.ToString().ToLowerInvariant();
            return new Choice(key,ModText.Get("chart."+key),ReportIcons.Line(key));
        }).ToArray();
        var type=Picker("ChartType",chartTypes);
        ReportIcons.Tint(type);
        type.SetItemDisabled((int)ChartKind.Boxplot,!allowBoxplot);
        type.AllowReselect=true;
        dimension.AllowReselect=true;
        var mode=Picker("ChartMode",new Choice[]{new("value",ModText.Get("chart.value")),new("cumulative",ModText.Get("chart.cumulative"))});
        SelectMetric(selected);
        var scale=Picker("BoxScale",[new("auto",ModText.Get("chart.scaleAuto")),new("linear",ModText.Get("chart.scaleLinear")),new("sqrt",ModText.Get("chart.scaleSqrt"))]);
        scale.Select(Math.Clamp(state.BoxScale,0,scale.ItemCount-1));
        var panel=new ChartPanel((Control?)metric??caption!,dimension,type,mode,scale,inlineLegend,mixedAxes,fitColumn);
        doom?.Attach(panel);
        var sync=tabs?AddTabs(panel,dimensions,dimension,mode,state.SelectedFight):null;
        panel.Canvas.BoxHint=b=>ModText.Get("chart.boxSummary",b.Count,format(b.Median),format(b.Q1),format(b.Q3),b.Outliers.Length);
        panel.Canvas.FormatValue=format;
        panel.Canvas.MissingText=ModText.Get("chart.missing");
        void Refresh()
        {
            var axisChoice=activeDimensions![dimension.Selected];
            string axis=axisChoice.Key;
            doom?.Reset();
            var raw=query(selected.Key,axis);
            string unit=raw.Weighted?" "+ModText.Get("rates.turn"):"";
            string title=axisChoice.IsAverage?ModText.Get("chart.mean",selected.Name):selected.Name+unit;
            if(metric!=null)
            {
                metric.Text=title;
                ReportHints.Set(metric,selected.Hint);
            }
            else if(caption!=null)
            {
                caption.Text=title;
                caption.Visible=!metricInSidebar || raw.Weighted;
                ReportHints.Set(caption,selected.Hint);
            }
            if(raw.ComparisonName!=null && raw.Weighted)raw=raw with {ComparisonName=raw.ComparisonName+unit};
            var data=raw.ForDisplay(cumulative:false);
            panel.Canvas.FormatValue=data.ValueSuffix.Length==0?format:value=>format(value)+data.ValueSuffix;
            type.Visible=!data.Grouped;
            dimension.Visible=!data.Grouped && activeDimensions.Count>1;
            bool balance=selected.IsBalance;
            bool canUsePie=!balance && !axisChoice.IsAverage && data.CanUsePie;
            type.SetItemDisabled((int)ChartKind.Pie,!canUsePie);
            bool cumulative=Cumulative(axisChoice);
            var initial=axisChoice.IsRoundAxis && !data.Points.Any(p=>p.Parts!=null) || cumulative || balance ||
                raw.ComparisonName!=null && selected.Key==ContributionTrend.TotalDamage?ChartKind.Line:axisChoice.DefaultKind;
            // Earlier versions stored one explicit type per chart. New time series
            // remember manual choices separately for each axis and display mode.
            if(sharedKinds==null && state.Kind>=0)initial=(ChartKind)state.Kind;
            int kind=(int)(sharedKinds??state).KindsByAxis.GetValueOrDefault(KindKey(axisChoice),initial);
            type.Select(data.Grouped?(int)ChartKind.Bars:Math.Clamp(kind,0,chartTypes.Length-1));
            if(type.Selected==(int)ChartKind.Pie && !canUsePie)type.Select((int)(sharedKinds==null?ChartKind.Line:ChartKind.Bars));
            if(!allowBoxplot && type.Selected==(int)ChartKind.Boxplot)type.Select((int)ChartKind.Bars);
            bool categorical=activeDimensions[dimension.Selected].Categorical;
            bool horizontal=categorical && data.ComparisonName==null && data.Points.All(p=>p.Value is null or >=0);
            type.SetItemDisabled((int)ChartKind.Horizontal,!horizontal);
            if(!horizontal && type.Selected==(int)ChartKind.Horizontal)type.Select((int)ChartKind.Bars);
            bool rangeChanged=state.Dimension!=axis;
            state.Dimension=axis;
            bool pie=type.Selected==(int)ChartKind.Pie;
            bool distribution=type.Selected==(int)ChartKind.Boxplot;
            mode.Disabled=pie || distribution || balance || categorical || axisChoice.IsAverage;
            mode.Select(!mode.Disabled && cumulative?1:0);
            if(!mode.Disabled && mode.Selected==1)data=raw.ForDisplay(cumulative:true);
            mode.Visible=!mode.Disabled;
            type.AccessibilityName=type.GetItemText(type.Selected);
            if(type.Icon!=null)type.Text="";
            ReportHints.Set(type,type.AccessibilityName);
            scale.Visible=distribution;
            panel.Canvas.PrimaryBox=distribution?data.Box(false):null;
            panel.Canvas.ComparisonBox=distribution && data.ComparisonName!=null?data.Box(true):null;
            panel.Canvas.SquareRootScale=false;
            if(distribution)
            {
                var boxes=new[]{panel.Canvas.PrimaryBox,panel.Canvas.ComparisonBox}.OfType<BoxSummary>().ToArray();
                decimal outer=boxes.SelectMany(b=>b.Outliers).Select(Math.Abs).DefaultIfEmpty().Max();
                decimal central=boxes.Select(b=>Math.Max(Math.Abs(b.Q1),Math.Abs(b.Q3))).DefaultIfEmpty().Max();
                panel.Canvas.SquareRootScale=scale.Selected==2 || scale.Selected==0 && outer>4*central;
            }
            panel.Canvas.Ink=ReportPalette.Ink;
            panel.Canvas.Accent=data.ComparisonName==null?ReportPalette.Accent:ReportPalette.Get("ChartDamage");
            panel.Canvas.CategoryIcon=categorical?categoryIcon:null;
            panel.Canvas.CategoryColor=categorical?categoryColor:null;
            panel.Canvas.PartColor=categoryColor;
            panel.Canvas.SeriesColor=pie?ReportPalette.Series:null;
            panel.Canvas.PrimaryName=title;
            panel.Canvas.ComparisonColor=ReportPalette.Get("ChartDoom");
            rangeChanged|=panel.Cumulative!=(mode.Selected==1);
            panel.Cumulative=mode.Selected==1;
            var selectedKind=(ChartKind)type.Selected;
            panel.SetData(doom?.Present(data,selectedKind,panel.Canvas)??data,selectedKind,categorical);
            sync?.Invoke();
            if(rangeChanged)panel.RangeChanged?.Invoke();
        }
        string ModeKey(Choice axis)=>$"{(turnRates?"rate":"value")}:{(axis.IsRoundAxis?"rounds":axis.Key)}:{selected.Key}";

        bool Cumulative(Choice axis)=>!axis.Categorical && !axis.IsAverage && !selected.IsBalance &&
            state.Cumulative.GetValueOrDefault(ModeKey(axis),axis.IsRoundAxis && !turnRates && DefaultCumulative(selected.Key));
        string KindKey(Choice axis)=>axis.Categorical?axis.Key:
            (axis.IsRoundAxis?"rounds":axis.Key)+(Cumulative(axis)?":cumulative":"");

        void PickMetric(Choice choice)
        {
            state.Metric=choice.Key;
            SelectMetric(choice);
            Refresh();
            state.Changed?.Invoke();
            axesChanged?.Invoke();
        }
        if(metric!=null)PopulateMetrics(metric,choices,selected.Key,PickMetric);
        dimension.ItemSelected+=index=>
        {
            var axis=activeDimensions![(int)index];
            string preferred=axis.IsRoundAxis?"rounds":axis.Key;
            if(selected.IsBalance && activeDimensions!=dimensions)
            {
                state.BalanceAxis=preferred;
                state.SelectedBalanceFight=axis.Key;
            }
            else
            {
                state.Axis=preferred;
                state.SelectedFight=axis.Key;
            }
            Refresh();
            state.Changed?.Invoke();
            axesChanged?.Invoke();
        };
        type.ItemSelected+=index=>
        {
            var axis=activeDimensions![dimension.Selected];
            (sharedKinds??state).KindsByAxis[KindKey(axis)]=(ChartKind)index;
            Refresh();
            (sharedKinds??state).Changed?.Invoke();
        };
        mode.ItemSelected+=index=>
        {
            var axis=activeDimensions![dimension.Selected];
            state.Cumulative[ModeKey(axis)]=index==1;
            Refresh();
            state.Changed?.Invoke();
        };
        scale.ItemSelected+=index=>
        {
            state.BoxScale=(int)index;
            Refresh();
            state.Changed?.Invoke();
        };
        if(partSelector!=null)panel.AddPartSelector(partSelector(Refresh));
        panel.ThemeChanged+=Refresh;
        Refresh();
        return panel;
    }

    internal static void AddSelection(Container parent,string name,string caption,Action clear)
    {
        var chip=CombatReportOverlay.ActionButton(caption+"  ×",clear);
        chip.Name=name;
        chip.AccessibilityName=ModText.Get("chart.clearSelection");
        ReportHints.Set(chip,chip.AccessibilityName);
        parent.AddChild(chip);
    }

    internal static void AddHeading(ChartPanel chart,string name,Choice metric)
    {
        chart.SizeFlagsVertical=Control.SizeFlags.ExpandFill;
        chart.Canvas.Name=name;
        var heading=new HBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        chart.Options.AddChild(heading);
        chart.Options.MoveChild(heading,0);
        var title=ReportSelectionRow.AddTitle(heading,metric.Name,metric.Icon,iconSize:new(27,27));
        title.VerticalAlignment=VerticalAlignment.Center;
        title.AddThemeFontSizeOverride("font_size",22);
    }

    private static Button Tab(HBoxContainer row,OptionButton picker,string name,string text,int index)
    {
        var button=RoomPage.RoomMenuButton(row,name,text,false,()=>
        {
            picker.Select(index);
            picker.EmitSignal(OptionButton.SignalName.ItemSelected,(long)index);
        });
        button.AddThemeFontSizeOverride("font_size",17);
        button.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        return button;
    }

    internal static void AddMetricTabs(ChartPanel panel,params (string Key,string Label)[] metrics)
    {
        if(panel.MetricPicker is not {} picker)return;
        var row=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
        panel.AxisRow.AddChild(row);
        panel.AxisRow.MoveChild(row,picker.GetIndex()+1);
        var indices=Enumerable.Range(0,picker.ItemCount).Where(i=>!picker.GetPopup().IsItemSeparator(i))
            .ToDictionary(i=>picker.GetItemMetadata(i).AsString());
        var tabs=metrics.ToDictionary(m=>indices[m.Key],m=>Tab(row,picker,"MetricTab_"+m.Key,m.Label,indices[m.Key]));
        void Sync(long index)
        {
            row.Visible=tabs.ContainsKey((int)index);
            foreach(var (key,tab) in tabs)tab.SetPressedNoSignal(index==key);
        }
        picker.ItemSelected+=Sync;
        Sync(picker.Selected);
    }

    // The same selectors own state, keyboard choices and refresh for both presentations.
    private static Action AddTabs(ChartPanel panel,IReadOnlyList<Choice> axes,OptionButton dimension,OptionButton mode,string selectedFight)
    {
        var range=new HBoxContainer();
        panel.Options.AddChild(range);
        var interval=Tab(range,mode,"ChartInterval",ModText.Get("chart.interval"),0);
        var cumulative=Tab(range,mode,"ChartCumulative",ModText.Get("chart.cumulative"),1);
        string Group(Choice axis)=>axis.IsRoundAxis?"rounds":axis.Key;
        var groups=axes.Select((axis,index)=>(axis,index)).GroupBy(a=>Group(a.axis))
            .Select(g=>g.FirstOrDefault(a=>a.axis.Key==selectedFight,g.First()));
        var tabs=groups.ToDictionary(a=>Group(a.axis),a=>Tab(panel.AxisRow,dimension,"ChartAxis_"+Group(a.axis),
            a.axis.MenuLabel??a.axis.Name,a.index));
        bool many=axes.Count(a=>a.IsRoundAxis)>1;
        dimension.Reparent(panel.Options);
        return ()=>
        {
            mode.Hide();
            range.Visible=!mode.Disabled;
            interval.SetPressedNoSignal(mode.Selected==0);
            cumulative.SetPressedNoSignal(mode.Selected==1);
            var selected=axes[dimension.Selected];
            dimension.Visible=many && selected.IsRoundAxis;
            foreach(var (key,button) in tabs)button.SetPressedNoSignal(key==Group(selected));
        };
    }

    // Both chart axes and contribution filters select a metric key, never the parent category.
    internal static void PopulateMetrics(OptionButton metric,IReadOnlyList<Choice> metrics,string? current,Action<Choice> select)
    {
        var stacks=metrics.Where(m=>m.Group==null && EffectMetrics.IsAppliedStacks(m.Key)).ToList();
        bool split=stacks.Count>12 && stacks.Any(m=>EffectMetrics.IsBuff(m.Key)) && stacks.Any(m=>EffectMetrics.IsDebuff(m.Key));
        var stackGroups=new Dictionary<string,MetricGroup>();
        Choice WithGroup(Choice item)
        {
            if(item.Group!=null || !EffectMetrics.IsAppliedStacks(item.Key))return item;
            bool debuff=EffectMetrics.IsDebuff(item.Key);
            string key=!split?"appliedStacks":debuff?"debuffStacks":"buffStacks";
            if(!stackGroups.TryGetValue(key,out var group))
            {
                string icon=!split?"appliedStacks":debuff?"debuff":"buff";
                stackGroups[key]=group=new(key,ModText.Get("chart."+key),MetricPresentation.UtilityMetricIcon(icon,[],""));
            }
            return item with {Group=group,MenuLabel=item.MenuLabel??MetricPresentation.EffectNameForChart(item.Key)};
        }
        var choices=metrics.Select(WithGroup).ToList();
        // OptionButton includes section headings in the item indices it reports.
        var ordinary=new List<Choice?>();
        string? section=null;
        foreach(var item in choices.Where(m=>m.Group==null))
        {
            if(item.Section!=null && item.Section!=section)
            {
                metric.AddSeparator(item.Section);
                ordinary.Add(null);
            }
            section=item.Section;
            ReportSortPicker.AddChoice(metric,item.Key,item.Name,item.Icon,22);
            if(item.Hint.Length>0)metric.SetItemTooltip(metric.ItemCount-1,item.Hint);
            ordinary.Add(item);
        }
        metric.AllowReselect=true;
        metric.GetPopup().AllowSearch=true;
        metric.GetPopup().SubmenuPopupDelay=.035f;
        var menus=new List<(PopupMenu Popup,List<Choice> Items,int Index)>();
        foreach(var group in choices.Where(m=>m.Group!=null).GroupBy(m=>m.Group!.Key))
        {
            var items=group.ToList();
            var info=items[0].Group!;
            var popup=new PopupMenu {AllowSearch=true,Name=char.ToUpperInvariant(group.Key[0])+group.Key[1..]};
            metric.GetPopup().AddChild(popup);
            int index=metric.ItemCount;
            ReportSortPicker.AddChoice(metric,info.Key,info.Name,info.Icon,22);
            metric.GetPopup().SetItemSubmenuNode(index,popup);
            ReportSortPicker.TrackSiblingHover(metric,popup);
            foreach(var item in items)
            {
                string label=item.MenuLabel??item.Name;
                if(item.Icon!=null)popup.AddIconRadioCheckItem(item.Icon,label);
                else popup.AddRadioCheckItem(label);
                popup.SetItemIconMaxWidth(popup.ItemCount-1,22);
                popup.SetItemMetadata(popup.ItemCount-1,item.Key);
            }
            popup.IndexPressed+=i=>{metric.GetPopup().Hide();Pick(items[(int)i]);};
            menus.Add((popup,items,index));
        }
        void Mark(Choice choice)
        {
            int index=ordinary.IndexOf(choice);
            foreach(var menu in menus)
                for(int i=0;i<menu.Items.Count;i++)
                {
                    bool active=menu.Items[i]==choice;
                    if(menu.Popup.IsItemChecked(i)!=active)menu.Popup.SetItemChecked(i,active);
                    if(active)index=menu.Index;
                }
            metric.Select(index);
            metric.Text=choice.Name;
            metric.Icon=choice.Icon;
        }
        void Pick(Choice choice)
        {
            Mark(choice);
            select(choice);
        }
        metric.ItemSelected+=index=>
        {
            if(index>=0 && index<ordinary.Count && ordinary[(int)index] is {} choice)Pick(choice);
        };
        if(choices.FirstOrDefault(c=>c.Key==current) is {} active)Mark(active);
        else metric.Select(-1);
    }

    internal static OptionButton Picker(string name,IReadOnlyList<Choice> options)
    {
        var picker=ReportSortPicker.Create(name);
        picker.AddThemeConstantOverride("icon_max_width",22);
        picker.AddThemeFontSizeOverride("font_size",18);
        foreach(var option in options)ReportSortPicker.AddChoice(picker,option.Key,option.Name,option.Icon,22);
        if(options.Count>0)picker.Select(0);picker.FocusMode=Control.FocusModeEnum.None;
        return picker;
    }
}
