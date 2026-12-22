using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using CombatStatistics.Charts;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class SettingsPage
{
    internal bool ColorPickerOpen=>themeColorPickers.Any(ReportColorPicker.IsOpen);
    internal void ClearColorPickers()=>themeColorPickers.Clear();

    private Dictionary<string,Color>? themeDraft;
    private bool themeCommitQueued;
    private readonly List<ColorPickerButton> themeColorPickers=[];
    private sealed record ThemeEdit(Dictionary<string,string> Seeds,string Basis);
    private readonly List<ThemeEdit> themeUndo=[];

    private void RememberCustomTheme()
    {
        themeUndo.Add(new(new(overlay.preferences.Theme.CustomSeeds,StringComparer.Ordinal),overlay.preferences.Theme.CustomBase));
        if(themeUndo.Count>20)themeUndo.RemoveAt(0);
    }

    private void CopyPresetToCustom(string key)
    {
        if(key.Length==0 || ReportThemeCatalog.Find(key).Hidden)return;
        RememberCustomTheme();
        overlay.preferences.Theme.CustomSeeds=ReportThemeCatalog.ResolveSeeds(key).ToDictionary(p=>p.Key,p=>p.Value.ToHtml(false));
        overlay.preferences.Theme.CustomBase=key;
        SelectTheme("custom");
    }

    private void UndoCustomTheme()
    {
        if(themeUndo.Count==0)return;
        var previous=themeUndo[^1];
        themeUndo.RemoveAt(themeUndo.Count-1);
        overlay.preferences.Theme.CustomSeeds=previous.Seeds;
        overlay.preferences.Theme.CustomBase=previous.Basis;
        SelectTheme("custom");
    }

    private void SelectTheme(string key)
    {
        if(key=="custom" && overlay.preferences.Theme.CustomSeeds.Count==0)
        {
            overlay.preferences.Theme.CustomBase="parchment";
            overlay.preferences.Theme.CustomSeeds=ReportThemeCatalog.ResolveSeeds("parchment").ToDictionary(p=>p.Key,p=>p.Value.ToHtml(false));
        }
        overlay.preferences.Theme.Preset=key;
        themeDraft=null;
        ApplyTheme();
    }

    private void SaveThemeDraft()
    {
        if(themeDraft==null)return;
        var saved=themeDraft.ToDictionary(p=>p.Key,p=>p.Value.ToHtml(false));
        if(saved.All(p=>overlay.preferences.Theme.CustomSeeds.GetValueOrDefault(p.Key)==p.Value))
        {themeDraft=null;return;}
        RememberCustomTheme();
        if(overlay.preferences.Theme.Preset!="custom")overlay.preferences.Theme.CustomBase=ReportPalette.Preset;
        overlay.preferences.Theme.CustomSeeds=saved;
        SelectTheme("custom");
    }

    private void QueueThemeCommit()
    {
        if(themeDraft==null || themeCommitQueued)return;
        themeCommitQueued=true;
        // PopupClosed is emitted inside Window.Hide(). Rebuilding here would
        // detach the window while native Hide still needs its scene tree.
        Callable.From(()=>
        {
            themeCommitQueued=false;
            SaveThemeDraft();
        }).CallDeferred();
    }

    internal void ApplyTheme()
    {
        ReportPalette.Apply(overlay.preferences.Theme,overlay.preferences.DarkMode);
        overlay.preferences.DarkMode=ReportPalette.DarkMode;
        ModRuntime.SavePreferences(overlay.preferences);
        ReportInputPrompt.ClearThemeCache();
        overlay.Contribution.ResetColors();
        overlay.RefreshTheme();
        overlay.Rankings.RefreshMiniTheme();
        overlay.Route.InvalidateLayout();
        overlay.headerMembers.Clear();
        overlay.UpdateHeader();
        // Use the existing once-per-frame refresh path. Never rebuild from an
        // input callback, and coalesce changes made before the next frame.
        overlay.refreshRequested=true;
    }

    private void DrawThemeSettings(VBoxContainer parent)
    {
        parent.AddChild(HudRankings.HudText(ModText.Get("theme.preset"),20));
        DrawThemeChoices(parent);
        DrawIconStyleSetting(parent);
        if(ReportPalette.Preset=="custom")
        {
            var actions=SettingField(parent,ModText.Get("theme.copyPreset"));
            AddPreferencePicker(actions,"CopyThemePreset","",new[]{""}.Concat(ReportThemeCatalog.VisiblePresets.Select(p=>p.Key)),
                key=>ModText.Get(key.Length==0?"theme.choosePreset":"theme."+key),CopyPresetToCustom);
            var undo=ActionButton(ModText.Get("theme.undo"),UndoCustomTheme);
            undo.Name="UndoThemeColor";
            undo.ClipText=false;
            undo.Disabled=themeUndo.Count==0;
            actions.AddChild(undo);
        }
        var previewColors=themeDraft==null?ReportPalette.Snapshot():ReportThemeCatalog.Generate(themeDraft,overlay.preferences.Theme.DarkMode);
        var refreshPreview=AddThemePreview(parent,key=>previewColors[key]);
        if(ReportPalette.Preset!="custom")return;
        var seeds=ReportThemeCatalog.Appearance(themeDraft??ReportPalette.SeedSnapshot(),overlay.preferences.Theme.DarkMode);
        foreach(string key in ReportThemeCatalog.Seeds)
        {
            var field=SettingField(parent,ModText.Get("theme.seed."+key));
            var value=seeds[key];
            var picker=ReportColorPicker.Create("ThemeColor"+key,ModText.Get("theme.seed."+key),value,overlay.reportTheme);
            var hex=HudRankings.HudText("#"+value.ToHtml(false),17);
            hex.ThemeTypeVariation="ReportMuted";
            field.AddChild(picker);
            field.AddChild(hex);
            var original=ReportThemeCatalog.ResolveSeeds(overlay.preferences.Theme.CustomBase)[key];
            var restore=ActionButton(ModText.Get("settings.restoreColor"),()=>
            {
                themeDraft??=ReportPalette.SeedSnapshot();
                themeDraft[key]=original;
                SaveThemeDraft();
            });
            restore.Name="RestoreColor"+key;
            restore.ClipText=false;
            field.AddChild(restore);
            themeColorPickers.Add(picker);
            picker.ColorChanged+=color=>
            {
                if((themeDraft??seeds)[key]==color)return;
                themeDraft??=ReportPalette.SeedSnapshot();
                themeDraft[key]=color;
                hex.Text="#"+color.ToHtml(false);
                previewColors=ReportThemeCatalog.Generate(themeDraft,overlay.preferences.Theme.DarkMode);
                refreshPreview();
            };
            // Keep native popup interaction stable while dragging. Save and refresh
            // once after it closes, including Escape/outside click.
            picker.PopupClosed+=QueueThemeCommit;
        }
    }

    private void DrawThemeChoices(VBoxContainer parent)
    {
        var strip=new ReportNavigationStrip("ThemeChoices",gap:8,showScrollbar:true);
        strip.Root.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        strip.Root.CustomMinimumSize=new Vector2(0,82);
        parent.AddChild(strip.Root);
        strip.SetScrollbarThickness();
        foreach(string key in ReportThemeCatalog.VisiblePresets.Select(p=>p.Key).Append("custom")
            .Concat(ReportThemeCatalog.Presets.Where(p=>p.Hidden).Select(p=>p.Key)))
        {
            bool secret=key!="custom" && ReportThemeCatalog.Find(key).Hidden;
            bool revealed=ReportPalette.Preset==key;
            if(secret && !revealed)
            {
                var entry=new ReportSelectionRow("",false,false,()=>SelectTheme(key),style:button=>
                {
                    foreach(string state in new[]{"normal","hover","pressed","hover_pressed","focus","disabled"})
                        button.AddThemeStyleboxOverride(state,new StyleBoxEmpty());
                },horizontalPadding:0);
                entry.Root.CustomMinimumSize=new Vector2(12,68);
                entry.Root.SizeFlagsHorizontal=Control.SizeFlags.ShrinkEnd;
                entry.Action.FocusMode=Control.FocusModeEnum.None;
                entry.Action.MouseDefaultCursorShape=Control.CursorShape.Arrow;
                strip.AddEndNode(entry.Root);
                continue;
            }
            var seeds=key=="custom" && overlay.preferences.Theme.CustomSeeds.Count==0?ReportThemeCatalog.ResolveSeeds("parchment"):
                ReportThemeCatalog.ResolveSeeds(key=="custom"?overlay.preferences.Theme.CustomBase:key,
                    key=="custom"?overlay.preferences.Theme.CustomSeeds:null);
            var choice=new ReportSelectionRow(ModText.Get("theme."+key),false,ReportPalette.Preset==key,()=>
            {
                if(ReportPalette.Preset!=key)SelectTheme(key);
            });
            choice.Root.Name="ThemeChoice_"+key;
            choice.Root.SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin;
            choice.Root.CustomMinimumSize=new Vector2(120,68);
            var stack=new VBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
            stack.AddThemeConstantOverride("separation",6);
            choice.Content.AddChild(stack);
            var title=HudRankings.HudText(ModText.Get("theme."+key),18);
            title.HorizontalAlignment=HorizontalAlignment.Center;
            stack.AddChild(title);
            var swatches=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
            swatches.AddThemeConstantOverride("separation",2);
            stack.AddChild(swatches);
            // The three chromatic chips show base/fill colors, not the darker
            // contrast-corrected text variants. Paper and ink reflect appearance.
            foreach(var color in ReportThemeCatalog.Swatches(seeds,overlay.preferences.Theme.DarkMode))
                swatches.AddChild(new ColorRect {Color=color,CustomMinimumSize=new Vector2(14,12),
                    SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,MouseFilter=Control.MouseFilterEnum.Ignore});
            if(secret)strip.AddEndNode(choice.Root);
            else strip.AddNode(choice.Root);
        }
    }

    // Real report components with sample values; draft colors are explicit inputs,
    // never a temporary mutation of the active global palette.
    private Action AddThemePreview(VBoxContainer parent,Func<string,Color> color)
    {
        var panel=new PanelContainer {Name="ThemePreview"};
        var face=Plate(color("Paper"),color("Rule"),6);
        panel.AddThemeStyleboxOverride("panel",face);
        parent.AddChild(panel);
        var previewTheme=new Theme {DefaultFont=overlay.reportTheme.DefaultFont,DefaultFontSize=overlay.reportTheme.DefaultFontSize};
        previewTheme.MergeWith(overlay.reportTheme);
        panel.Theme=previewTheme;
        var stack=new VBoxContainer();
        stack.AddThemeConstantOverride("separation",8);
        BoxContainer layout=overlay.ReportWidth>=1060?new HBoxContainer():new VBoxContainer();
        layout.AddThemeConstantOverride("separation",24);
        panel.AddChild(layout);
        stack.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        layout.AddChild(stack);
        var chart=new ChartCanvas {Name="ThemeChart",MouseFilter=Control.MouseFilterEnum.Ignore,
            SizeFlagsVertical=Control.SizeFlags.ExpandFill};
        chart.SetData(new ChartData([new("1","1",12),new("2","2",33),new("3","3",26),new("4","4",54)]),ChartKind.Bars);
        chart.CustomMinimumSize=new(250,155);
        layout.AddChild(chart);
        var title=HudRankings.HudText(ModText.Get("theme.preview"),20);
        title.ThemeTypeVariation="ReportAccent";
        var heading=new HBoxContainer();
        heading.AddThemeConstantOverride("separation",16);
        stack.AddChild(heading);
        title.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        heading.AddChild(title);
        if(ReportPalette.Preset=="frostlit")
        {
            var badge=new PanelContainer {SizeFlagsVertical=Control.SizeFlags.ShrinkCenter,
                SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
            badge.AddThemeStyleboxOverride("panel",Plate(color("Selected"),color("GoldLine"),5));
            var note=HudRankings.HudText(ModText.Get("theme.authorPalette"),17);
            note.ThemeTypeVariation="ReportAccent";
            note.AutowrapMode=TextServer.AutowrapMode.WordSmart;
            note.CustomMinimumSize=new Vector2(280,0);
            badge.AddChild(note);
            heading.AddChild(badge);
        }

        var rows=new List<(ReportSelectionRow Row,bool Selected)>();
        var health=new List<(ReportHealthBar Bar,int Current,int Maximum,int Block)>();
        AddStatus("NECROBINDER",52,66,5,true);
        AddStatus("IRONCLAD",14,80,0,false);
        var damageRow=new ReportSelectionRow(ModText.Get("miniWindow.battleDamage"),false,false,()=>{});
        stack.AddChild(damageRow.Root);
        rows.Add((damageRow,false));
        var damageBody=new VBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        damageRow.Content.AddChild(damageBody);
        var details=new ReportDetailRow(damageBody,GameLabels.Name("CHARACTER.DEFECT"),overlay.CharacterPortrait("DEFECT"));
        var value=HudRankings.HudText(ModText.Get("miniWindow.battleDamage")+"  54",18);
        value.ThemeTypeVariation="ReportAccent";
        details.Metrics.AddChild(value);
        var meter=ReportMeter.Create("ThemeDamageSample",6);
        var track=new StyleBoxFlat();
        var fill=new StyleBoxFlat();
        track.SetCornerRadiusAll(3);fill.SetCornerRadiusAll(3);
        meter.AddThemeStyleboxOverride("background",track);
        meter.AddThemeStyleboxOverride("fill",fill);
        damageBody.AddChild(meter);
        ReportMeter.SetAmount(meter,54,100);

        void AddStatus(string character,int current,int maximum,int block,bool selected)
        {
            string name=GameLabels.Name("CHARACTER."+character);
            var row=new ReportSelectionRow(name,false,selected,()=>{});
            stack.AddChild(row.Root);
            rows.Add((row,selected));
            var body=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,MouseFilter=Control.MouseFilterEnum.Ignore};
            row.Content.AddChild(body);
            var detail=new ReportDetailRow(body,name,overlay.CharacterPortrait(character));
            var bar=new ReportHealthBar(detail.Metrics,"Theme"+character,UiTexture(OverviewPage.HeartIcon),live:true,palette:color);
            health.Add((bar,current,maximum,block));
        }

        void Refresh()
        {
            face.BgColor=color("Paper");face.BorderColor=color("Rule");
            ReportPalette.ConfigureTextTheme(previewTheme,palette:color);
            foreach(var row in rows)row.Row.RefreshStyle(row.Selected,color);
            foreach(var item in health)item.Bar.Show(item.Current,item.Maximum,item.Block);
            track.BgColor=color("Track");fill.BgColor=color("Damage");
            chart.Ink=color("Ink");chart.Accent=color("ChartDamage");chart.QueueRedraw();
        }
        Refresh();
        return Refresh;
    }
}
