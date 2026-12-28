using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class SettingsPage
{
    internal ColorRect? iconStyleDialog;
    private OptionButton? iconStylePicker;

    private static string IconSampleName(string id)=>id switch
    {
        "weakMonster" or "strongMonster" or "eliteMonster" or "bossMonster"=>GameLabels.EncounterClass(id[..^7]),
        "rooms"=>ModText.Get("chart.rooms"),
        "accolades"=>ModText.Get("accolade.heading"),
        "teammates" or "targets" or "growth"=>AccoladesPage.AwardMetricName(id),
        _=>MetricName(id)
    };

    private void DrawIconStyleSetting(VBoxContainer parent)
    {
        var theme=overlay.preferences.Theme;
        var row=SettingField(parent,ModText.Get("theme.icons"));
        var picker=iconStylePicker=AddPreferencePicker(row,"MetricIconStyle",theme.IconStyle,MetricIconStyles.Styles,
            k=>ModText.Get("theme.icons."+k),style=>SelectIconStyle(style));
        picker.FitToLongestItem=true;
        picker.CustomMinimumSize=new(124,0);
        picker.TreeExiting+=()=>{if(iconStylePicker==picker)iconStylePicker=null;};
        SyncIconStylePicker();
        foreach(string id in new[]{"damage","totalBlock","draw","energy","summon"})
        {
            if(ReportIcons.Metric(id) is not {} texture)continue;
            var sample=RoomPage.RoomImage("Sample_"+id,texture,new Vector2(20,20));
            ReportHints.Set(sample,IconSampleName(id));
            row.AddChild(sample);
        }
        var edit=ActionButton(ModText.Get("theme.icons.customize"),OpenIconStyles,clipText:false);
        edit.Name="CustomizeMetricIcons";
        row.AddChild(edit);
    }

    private void SyncIconStylePicker()
    {
        if(iconStylePicker==null)return;
        var theme=overlay.preferences.Theme;
        if(theme.IconOverrides.Count==0)
            iconStylePicker.Select(Array.IndexOf(MetricIconStyles.Styles,theme.IconStyle));
        else
        {
            iconStylePicker.Select(-1);
            iconStylePicker.Text=ModText.Get("theme.custom");
        }
    }

    private void SelectIconStyle(string style,MetricIconStyles.Group? group=null)
    {
        var theme=overlay.preferences.Theme;
        if(group==null ? theme.IconOverrides.Count==0 && theme.IconStyle==style
                       : theme.IconOverrides.GetValueOrDefault(group.Key,theme.IconStyle)==style)return;
        MetricIconStyles.Select(theme,style,group?.Key);
        ReportIcons.RefreshMetricTheme(theme,group);
        SyncIconStylePicker();
        ModRuntime.SavePreferences(overlay.preferences);
    }

    internal void CloseIconStyles()
    {
        if(iconStyleDialog==null)return;
        iconStyleDialog.Hide();
        iconStyleDialog.QueueFree();
        iconStyleDialog=null;
    }

    private void OpenIconStyles()
    {
        if(iconStyleDialog!=null)return;
        var theme=overlay.preferences.Theme;
        var backdrop=iconStyleDialog=new ColorRect {Name="IconStyleDialog",MouseFilter=Control.MouseFilterEnum.Stop};
        overlay.panel.AddChild(backdrop);
        backdrop.GuiInput+=ev=>
        {
            if(ev is InputEventMouseButton {ButtonIndex:MouseButton.Left,Pressed:true})CloseIconStyles();
        };
        var frame=new PanelContainer {Name="IconStylePanel",MouseFilter=Control.MouseFilterEnum.Stop};
        backdrop.AddChild(frame);
        var box=new VBoxContainer();
        box.AddThemeConstantOverride("separation",10);
        frame.AddChild(box);
        var tools=new HBoxContainer {Alignment=BoxContainer.AlignmentMode.End};
        tools.AddThemeConstantOverride("separation",10);
        tools.AddChild(HudRankings.HudText(ModText.Get("theme.icons"),24,true));
        box.AddChild(tools);

        var columns=new Dictionary<string,Button>();
        var cells=new List<(MetricIconStyles.Group Group,string Style,ReportSelectionRow Row)>();
        var previews=new List<(string Id,string Style,TextureRect Image)>();
        var tabOrder=new List<Button>();
        void RefreshSelection()
        {
            foreach(var (style,column) in columns)
                column.SetPressedNoSignal(theme.IconOverrides.Count==0 && style==theme.IconStyle);
            foreach(var (group,style,cell) in cells)
            {
                bool active=theme.IconOverrides.GetValueOrDefault(group.Key,theme.IconStyle)==style;
                cell.SetSelected(active);
                cell.RefreshStyle(active);
            }
        }
        void Choose(string style,MetricIconStyles.Group? group=null)
        {
            SelectIconStyle(style,group);
            RefreshSelection();
        }
        Button Tool(string name,string text,Action action)
        {
            var button=ActionButton(text,action,clipText:false);
            button.Name=name;
            button.CustomMinimumSize=new(40,38);
            button.AddThemeFontSizeOverride("font_size",18);
            button.MouseDefaultCursorShape=Control.CursorShape.PointingHand;
            tools.AddChild(button);
            tabOrder.Add(button);
            return button;
        }
        Tool("ResetMetricIcons",ModText.Get("transfer.reset"),()=>Choose("line"));
        var dark=Tool("IconStyleDark","",overlay.ToggleTheme);
        var dismiss=Tool("CloseIconStyles","",CloseIconStyles);
        HudWorkspace.StylePaneIcon(dark);
        HudWorkspace.StylePaneIcon(dismiss);
        SetActionIcon(dismiss,"close",GameLabels.NativeTerm("timeline","EPOCH_INSPECT.closeButton")+" (Esc)");

        var headerMargin=new MarginContainer();
        box.AddChild(headerMargin);
        var scroll=new ScrollContainer {Name="IconStyleScroll",SizeFlagsVertical=Control.SizeFlags.ExpandFill,
            HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled,FollowFocus=true};
        box.AddChild(scroll);
        var list=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        list.AddThemeConstantOverride("separation",6);
        var inset=new MarginContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        scroll.AddChild(inset);
        inset.AddChild(list);
        var bar=scroll.GetVScrollBar();
        void AlignHeader()
        {
            inset.AddThemeConstantOverride("margin_right",bar.Visible?8:0);
            headerMargin.AddThemeConstantOverride("margin_right",bar.Visible?(int)bar.Size.X+8:0);
        }
        bar.VisibilityChanged+=AlignHeader;
        bar.Resized+=AlignHeader;
        var titles=new List<Label>();
        HBoxContainer Line(Container parent,string text)
        {
            var row=new HBoxContainer();
            row.AddThemeConstantOverride("separation",8);
            var label=HudRankings.HudText(text,18);
            titles.Add(label);
            row.AddChild(label);
            parent.AddChild(row);
            return row;
        }
        var header=Line(headerMargin,ModText.Get("theme.icons.category"));
        foreach(string style in MetricIconStyles.Styles)
        {
            string caption=ModText.Get("theme.icons."+style);
            var column=ActionButton(caption,()=>Choose(style),clipText:false);
            column.Name="IconColumn_"+style;
            column.ToggleMode=true;
            column.AddThemeFontSizeOverride("font_size",18);
            column.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            column.MouseDefaultCursorShape=Control.CursorShape.PointingHand;
            ReportHints.Set(column,ModText.Get("theme.icons.applyAll",caption));
            header.AddChild(column);
            columns.Add(style,column);
            tabOrder.Add(column);
        }
        foreach(var group in MetricIconStyles.Groups)
        {
            string title=ModText.Get("theme.icons.group."+group.Key);
            var row=Line(list,title);
            foreach(string style in MetricIconStyles.Styles)
            {
                var cell=new ReportSelectionRow(title+"  "+ModText.Get("theme.icons."+style),false,false,
                    ()=>Choose(style,group),horizontalPadding:0);
                cell.Action.Name="IconChoice_"+group.Key+"_"+style;
                row.AddChild(cell.Root);
                tabOrder.Add(cell.Action);
                cells.Add((group,style,cell));
                // Keep the preview images inside the clickable button so hover and click share a target.
                var strip=new HBoxContainer {Alignment=BoxContainer.AlignmentMode.Center,MouseFilter=Control.MouseFilterEnum.Ignore};
                cell.Action.AddChild(strip);
                strip.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                strip.AddThemeConstantOverride("separation",10);
                foreach(string id in group.Icons.Take(4))
                {
                    if(ReportIcons.CreateMetricTexture(id,style) is not {} texture)continue;
                    var image=RoomPage.RoomImage("Preview_"+id,texture,new Vector2(23,23));
                    image.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
                    image.MouseDefaultCursorShape=Control.CursorShape.PointingHand;
                    ReportHints.Set(image,IconSampleName(id));
                    strip.AddChild(image);
                    previews.Add((id,style,image));
                }
            }
        }

        void Resize()
        {
            var available=backdrop.Size-Vector2.One*24;
            int count=MetricIconStyles.Groups.Length;
            float rowHeight=Math.Clamp(MathF.Floor((available.Y-128)/count)-6,36,44);
            foreach(var cell in cells)cell.Row.Root.CustomMinimumSize=new(0,rowHeight);
            frame.Size=new Vector2(Math.Min(812,available.X),Math.Min(128+(rowHeight+6)*count,available.Y));
            frame.Position=((backdrop.Size-frame.Size)/2).Floor();
            foreach(var title in titles)title.CustomMinimumSize=new(GameLabels.English?180:144,0);
            float size=Math.Clamp((frame.Size.X-(GameLabels.English?180:144)-100)/12-8,15,24);
            foreach(var entry in previews)entry.Image.CustomMinimumSize=new(size,size);
        }
        void RefreshColors()
        {
            backdrop.Color=ReportPalette.WithOpacity(ReportPalette.TooltipShadow,.48f);
            var face=Plate(ReportPalette.Paper,ReportPalette.GoldLine,9);
            face.SetContentMarginAll(16);
            frame.AddThemeStyleboxOverride("panel",face);
            SetActionIcon(dark,overlay.preferences.DarkMode?"sun":"moon",ModText.Get("report.toggleThemeHint"));
            ReportIcons.Tint(dark);
            ReportIcons.Tint(dismiss);
            RefreshSelection();
        }
        void RefreshPreviews()
        {
            foreach(var (id,style,image) in previews)
                if(style!="color")image.Texture=ReportIcons.CreateMetricTexture(id,style);
            RefreshColors();
        }
        RefreshColors();
        overlay.ThemeChanged+=RefreshPreviews;
        backdrop.TreeExiting+=()=>overlay.ThemeChanged-=RefreshPreviews;
        backdrop.Resized+=Resize;
        Resize();
        for(int i=0;i<tabOrder.Count;i++)
        {
            var item=tabOrder[i];
            var next=tabOrder[(i+1)%tabOrder.Count];
            var previous=tabOrder[(i+tabOrder.Count-1)%tabOrder.Count];
            item.FocusNext=item.GetPathTo(next);
            item.FocusPrevious=item.GetPathTo(previous);
            item.GuiInput+=ev=>
            {
                if(ev is not InputEventKey {Keycode:Key.Tab,Pressed:true,CtrlPressed:false,AltPressed:false,MetaPressed:false} key)return;
                item.AcceptEvent();
                (key.ShiftPressed?previous:next).GrabFocus();
            };
        }
        dismiss.GrabFocus();
    }
}
