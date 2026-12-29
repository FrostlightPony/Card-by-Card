using System.Linq;
using Godot;

namespace CombatStatistics.Charts;

// Hosts supplied controls without depending on the application's selector implementation.
internal sealed partial class ChartPanel : VBoxContainer
{
    internal ChartCanvas Canvas { get; } = new();
    internal bool Cumulative {get;set;}
    internal System.Action? RangeChanged;
    internal HBoxContainer Options {get;}=new();
    internal HBoxContainer AxisRow=>axisRow;
    internal Control? ComparisonSelector {get;set;}
    internal OptionButton? MetricPicker=>metric as OptionButton;

    private const int AxisPadding = 4;
    private readonly HBoxContainer plot = new();
    private bool axisAbovePlot;
    private readonly Control verticalAxis = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly HBoxContainer axisRow = new() { Alignment = BoxContainer.AlignmentMode.Center };
    private readonly HFlowContainer legend = new() { Name = "ChartLegend", Visible = false };
    private readonly Label note = new() { Visible = false, AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private readonly MarginContainer canvasHost = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
    private readonly Control metric;
    private readonly bool mixedAxes;
    private readonly bool fitColumn;
    private bool pie;
    private Control? partSelector;

    internal void AddPartSelector(Control selector)
    {
        partSelector=selector;
        if(legend.GetParent()==axisRow)
        {
            axisRow.AddChild(selector);
            selector.SizeFlagsHorizontal=SizeFlags.ExpandFill;
            selector.SizeFlagsVertical=SizeFlags.ShrinkCenter;
            return;
        }
        AddChild(selector);
        MoveChild(selector,1);
    }

    internal ChartPanel(Control metricSelector, Control dimensionSelector, Control typeSelector, Control modeSelector, Control boxScaleSelector,
        bool inlineLegend=false, bool mixedAxes=false, bool fitColumn=false)
    {
        metric = metricSelector;
        this.mixedAxes = mixedAxes;
        this.fitColumn = fitColumn;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 4);

        var options = Options;
        options.AddThemeConstantOverride("separation", 8);
        AddChild(options);
        options.AddChild(typeSelector);
        options.AddChild(modeSelector);
        options.AddChild(boxScaleSelector);
        if (mixedAxes)
        {
            // The text pickers are taller than the icon-only type picker.
            // Keep their height when switching to a categorical axis.
            void FitOptions() => options.CustomMinimumSize = new Vector2(0,
                Mathf.Max(modeSelector.GetCombinedMinimumSize().Y, boxScaleSelector.GetCombinedMinimumSize().Y));
            options.Ready += FitOptions;
            modeSelector.MinimumSizeChanged += FitOptions;
            boxScaleSelector.MinimumSizeChanged += FitOptions;
        }

        AddChild(plot);
        plot.AddChild(verticalAxis);
        if (fitColumn)
        {
            // Size to the viewport, even when hundreds of turns scroll horizontally.
            void FitPlot() => plot.CustomMinimumSize = new(0, Mathf.Clamp(Mathf.Round(Size.X * 2 / 3), 260, 460));
            Resized += FitPlot;
            FitPlot();
            axisRow.AddChild(metric);
            metric.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        }
        else verticalAxis.AddChild(metric);
        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        plot.AddChild(scroll);
        scroll.AddChild(canvasHost);
        canvasHost.AddChild(Canvas);
        AddChild(axisRow);
        axisRow.AddChild(dimensionSelector);
        if(inlineLegend)
        {
            axisRow.AddThemeConstantOverride("separation",16);
            metric.SizeFlagsVertical=SizeFlags.ShrinkCenter;
            axisRow.AddChild(legend);
            legend.SizeFlagsHorizontal=SizeFlags.ExpandFill;
            legend.SizeFlagsVertical=SizeFlags.ShrinkCenter;
            legend.Alignment=FlowContainer.AlignmentMode.End;
            legend.AddThemeConstantOverride("v_separation",6);
        }
        else AddChild(legend);
        AddChild(note);
        note.AddThemeFontSizeOverride("font_size", 14);
        legend.AddThemeConstantOverride("h_separation", 16);

        if (fitColumn)
        {
            // The first draw knows the selected point's actual position including axis gutters.
            void RevealPoint()
            {
                Canvas.Draw -= RevealPoint;
                if (Canvas.SelectedX is float x && x > scroll.Size.X)
                    scroll.SetDeferred(ScrollContainer.PropertyName.ScrollHorizontal, Mathf.RoundToInt(x - scroll.Size.X / 2));
            }
            Canvas.Draw += RevealPoint;
            return;
        }
        verticalAxis.Resized += LayoutVerticalAxis;
        metric.MinimumSizeChanged += LayoutVerticalAxis;
        if (metric is OptionButton picker)
        {
            var popup = picker.GetPopup();
            // Godot positions the menu below an unrotated button during opening.
            var placePopup = Callable.From(() => PositionVerticalMenu(popup));
            popup.AboutToPopup += () => { if (!pie) placePopup.CallDeferred(); };
        }
        LayoutVerticalAxis();
    }

    private void LayoutVerticalAxis()
    {
        if (pie) return;
        var size = metric.GetCombinedMinimumSize();
        verticalAxis.CustomMinimumSize = new Vector2(size.Y, size.X) + Vector2.One * (2 * AxisPadding);
        metric.Size = size;
        metric.Rotation = -Mathf.Pi / 2;
        metric.Position = new Vector2(AxisPadding, (verticalAxis.Size.Y + size.X) / 2);
    }

    private void PositionVerticalMenu(PopupMenu popup)
    {
        if (pie || !IsInstanceValid(popup) || !popup.Visible || !metric.IsInsideTree()) return;
        var embedded = popup.IsEmbedded();
        var transform = embedded ? metric.GetGlobalTransformWithCanvas() : metric.GetScreenTransform();
        var button = transform * new Rect2(Vector2.Zero, metric.Size);
        var bounds = embedded
            ? (Rect2I)metric.GetViewportRect()
            : DisplayServer.ScreenGetUsableRect(metric.GetWindow().CurrentScreen);
        var anchor = new Vector2I(Mathf.CeilToInt(button.End.X), Mathf.RoundToInt(button.Position.Y));
        popup.Position = anchor.Clamp(bounds.Position, (bounds.End - popup.Size).Max(bounds.Position));
    }

    internal void AddPlotSummary(Control summary)
    {
        axisAbovePlot = true;
        MoveChild(axisRow, Options.GetIndex() + 1);
        AddChild(summary);
        MoveChild(summary, plot.GetIndex() + 1);
    }

    internal void SetData(ChartData data, ChartKind kind, bool categorical=false)
    {
        // A change of axis can also change the chart type. Keep the selector
        // below the plot when switching between categories and a time series.
        bool nextPie = !mixedAxes && (data.Grouped || kind is ChartKind.Pie or ChartKind.Horizontal);
        if (!fitColumn && pie != nextPie)
        {
            pie = nextPie;
            metric.Reparent(pie ? axisRow : verticalAxis, false);
            if (pie)
            {
                metric.Rotation = 0;
                axisRow.MoveChild(metric, 0);
            }
            else LayoutVerticalAxis();
            if (!axisAbovePlot) MoveChild(axisRow, pie ? (partSelector==null?1:2) : GetChildCount() - 1);
        }
        verticalAxis.Visible = !fitColumn && !pie && metric.Visible;
        if(verticalAxis.Visible)LayoutVerticalAxis();
        // Horizontal bars have a measured height per row. Time series fill the column.
        bool compact = kind == ChartKind.Horizontal;
        plot.SizeFlagsVertical = compact ? SizeFlags.ShrinkBegin : SizeFlags.ExpandFill;
        if (mixedAxes && !fitColumn)
            plot.CustomMinimumSize = new Vector2(0, compact ? 0 : ChartCanvas.BoxplotHeight);
        Canvas.SetData(data, kind);
        note.Text = data.Note;
        note.Visible = data.Note.Length > 0;
        note.AddThemeColorOverride("font_color", Canvas.Ink with { A = Canvas.Ink.A * .72f });
        MoveChild(note,GetChildCount()-1);
        canvasHost.CustomMinimumSize = new Vector2(Canvas.LabelMinimumWidth(categorical), 0);
        foreach (var entry in legend.GetChildren())
        {
            legend.RemoveChild(entry);
            entry.QueueFree();
        }
        if(ComparisonSelector?.Visible==true)
        {
            legend.Visible=false;
            return;
        }
        if(data.Grouped)
        {
            if(partSelector!=null)return;
            legend.Visible=true;
            if(legend.GetParent()==this)MoveChild(legend,2);
            foreach(var point in data.Points.DistinctBy(p=>p.Key))
                AddLegend(legend,Canvas,point.Label,Canvas.CategoryColor?.Invoke(point.Key)??Canvas.Accent,
                    Canvas.CategoryIcon?.Invoke(point.Key),point,limitName:legend.GetParent()==axisRow);
            return;
        }
        if(partSelector==null && kind==ChartKind.Bars && Canvas.PartColor!=null && data.Points.FirstOrDefault(p=>p.Parts!=null)?.Parts is {} parts)
        {
            legend.Visible=true;
            if(legend.GetParent()==this)MoveChild(legend,axisAbovePlot?2:1);
            legend.Alignment=FlowContainer.AlignmentMode.Center;
            foreach(var part in parts)AddLegend(legend,Canvas,part.Label,Canvas.PartColor(part.Key),limitName:true);
            return;
        }
        legend.Visible = kind==ChartKind.Pie && data.CanUsePie || data.ComparisonName!=null && kind!=ChartKind.Boxplot;
        if (!legend.Visible) return;
        if(data.ComparisonName is {} comparison)
        {
            if(legend.GetParent()==this)MoveChild(legend,axisAbovePlot?2:1);
            AddLegend(legend,Canvas,Canvas.PrimaryName,Canvas.Accent,line:kind==ChartKind.Line);
            AddLegend(legend,Canvas,comparison,Canvas.ComparisonColor,line:kind==ChartKind.Line,comparison:true);
            return;
        }
        if(legend.GetParent()==this)MoveChild(legend,GetChildCount()-2);
        AddPieLegend(legend,Canvas,data);
    }

    internal static void AddPie(VBoxContainer host,ChartData data,ChartCanvas canvas)
    {
        host.AddChild(canvas);
        canvas.SetData(data,ChartKind.Pie);
        var legend=new HFlowContainer {Name="ChartLegend"};
        legend.AddThemeConstantOverride("h_separation",16);
        host.AddChild(legend);
        AddPieLegend(legend,canvas,data);
    }

    private static void AddPieLegend(HFlowContainer legend,ChartCanvas canvas,ChartData data)
    {
        if(!data.CanUsePie)return;
        decimal total = data.Points.Sum(point => point.Value ?? 0);
        foreach(int i in Enumerable.Range(0,data.Points.Count).OrderByDescending(i=>data.Points[i].Value))
        {
            var point = data.Points[i];
            decimal value = point.Value!.Value;
            AddLegend(legend,canvas,$"{point.Label}  {canvas.FormatValue(value)} ({value/total:P1})",canvas.ColorFor(i),canvas.CategoryIcon?.Invoke(point.Key),point);
        }
    }

    private static void AddLegend(HFlowContainer legend,ChartCanvas canvas,string text,Color color,Texture2D? icon=null,
        ChartPoint? point=null,bool limitName=false,bool line=false,bool comparison=false)
    {
        var entry = new HBoxContainer();
        legend.AddChild(entry);
        if(line)
        {
            var sample=new Control {CustomMinimumSize=new(36,16),SizeFlagsVertical=SizeFlags.ShrinkCenter,
                MouseFilter=MouseFilterEnum.Ignore};
            entry.AddChild(sample);
            sample.Draw+=()=>
            {
                if(comparison)
                {
                    sample.DrawDashedLine(new(0,8),new(36,8),color,2,5,true,true);
                    sample.DrawColoredPolygon([new(18,3),new(23,8),new(18,13),new(13,8)],color);
                }
                else
                {
                    sample.DrawLine(new(0,8),new(36,8),color,2.5f,true);
                    sample.DrawCircle(new(18,8),4,color);
                }
            };
        }
        else entry.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(12, 12),
            SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore });
        if(icon!=null)entry.AddChild(new TextureRect {Texture=icon,CustomMinimumSize=new(28,25),
            ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered});
        var label = new Label { Text = text };
        label.AddThemeColorOverride("font_color", canvas.Ink);
        label.AddThemeFontSizeOverride("font_size", 16);
        entry.AddChild(label);
        if(limitName && label.GetCombinedMinimumSize().X>180)
        {
            label.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
            label.CustomMinimumSize=new(180,0);
            entry.TooltipText=text;
        }
        if(point==null)return;
        foreach(Control child in entry.GetChildren())child.MouseFilter=MouseFilterEnum.Ignore;
        entry.MouseFilter=MouseFilterEnum.Stop;
        entry.MouseEntered+=()=>canvas.Highlight(point.Key);
        entry.MouseExited+=()=>canvas.Highlight(null);
        entry.GuiInput+=input=>
        {
            if(input is InputEventMouseButton {Pressed:true,ButtonIndex:MouseButton.Left})canvas.PickLegend(point);
        };
        entry.Ready+=()=>entry.MouseDefaultCursorShape=canvas.Interactive?CursorShape.PointingHand:CursorShape.Arrow;
    }
}
