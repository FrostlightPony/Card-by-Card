using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

internal sealed partial class SettingsPage(CombatReportOverlay overlay)
{
    internal Page beforeSettings=Page.Overview;
    internal string settingsCategory="General";

    internal static Texture2D? SettingsIcon()
    {
        // One eight-tooth outline, tinted by the button in either report theme.
        const string svg="""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" width="24" height="24">
              <g fill="none" stroke="white" stroke-width="1.65" stroke-linejoin="round">
                <polygon points="
                   19.76,8.79 20.15,9.97 22.86,10.28 22.86,13.72 20.15,14.03
                   19.76,15.21 19.20,16.33 20.90,18.47 18.47,20.90 16.33,19.20
                   15.21,19.76 14.03,20.15 13.72,22.86 10.28,22.86 9.97,20.15
                   8.79,19.76 7.67,19.20 5.53,20.90 3.10,18.47 4.80,16.33
                   4.24,15.21 3.85,14.03 1.14,13.72 1.14,10.28 3.85,9.97
                   4.24,8.79 4.80,7.67 3.10,5.53 5.53,3.10 7.67,4.80
                   8.79,4.24 9.97,3.85 10.28,1.14 13.72,1.14 14.03,3.85
                   15.21,4.24 16.33,4.80 18.47,3.10 20.90,5.53 19.20,7.67"/>
                <circle cx="12" cy="12" r="3.4"/>
              </g>
            </svg>
            """;
        using var pixels=new Image();
        return pixels.LoadSvgFromString(svg,3)==Error.Ok?ImageTexture.CreateFromImage(pixels):null;
    }

    internal void DrawSettings()
    {
        overlay.content.AddChild(HudRankings.HudText(ModText.Get("settings.title"),26));

        bool wide=overlay.ReportWidth>=1150;
        BoxContainer layout=wide?new HBoxContainer():new VBoxContainer();
        layout.AddThemeConstantOverride("separation",wide?28:8);
        overlay.content.AddChild(layout);
        Container categories=wide?new VBoxContainer():new HFlowContainer();
        layout.AddChild(categories);
        var pageBody=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        layout.AddChild(pageBody);
        AddCategory("General","bars",DrawGeneralSettings);
        AddCategory("Windows","windows",DrawHudSettings);
        AddCategory("Theme","sun",DrawThemeSettings);
        AddCategory("Bindings","keyboard",parent=>
        {
            var (form,sidebar)=ReportColumns.AddForm(parent,"BindingSettings","BindingForm","RouteHelpColumn");
            form.SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin;
            ReportShortcutSettings.AddBindings(form);
            var help=HudWorkspace.OperationHelp(sidebar,"RouteOperation",ModText.Get("route.help.title"));
            HudWorkspace.AddOperation(help,"route.help.selectRoom","mouse_left");
            HudWorkspace.AddOperation(help,"route.help.selectRange","keyboard_shift","mouse_left");
        });
        AddCategory("Transfer","transfer",overlay.Sharing.DrawTransferSettings);
        AddCategory("Guide","book",DrawGuide);

        void AddCategory(string key,string icon,Action<VBoxContainer> draw)
        {
            string label=ModText.Get("settings.tab"+key);
            bool selected=settingsCategory==key;
            var tab=overlay.Navigation.ReportTab("Settings"+key,label,()=>
            {settingsCategory=key;overlay.resetScroll=overlay.refreshRequested=true;},compact:true,persistent:false);
            tab.Icon=ReportIcons.Line(icon);
            tab.ExpandIcon=true;
            tab.AddThemeConstantOverride("icon_max_width",22);
            tab.CustomMinimumSize=new(Math.Max(wide?166:0,tab.GetThemeFont("font").GetStringSize(label,fontSize:20).X+60),42);
            tab.Alignment=HorizontalAlignment.Left;
            ReportIcons.Tint(tab);
            tab.SetPressedNoSignal(selected);
            categories.AddChild(tab);
            if(selected)draw(pageBody);
        }
    }

    private void AddSettingsTab(Container row,string key,string text,Texture2D? icon,bool active,Action select)
    {
        var button=overlay.Navigation.ReportTab(key,text,()=>{select();overlay.refreshRequested=true;},
            compact:true,persistent:false);
        button.Icon=icon;
        button.ExpandIcon=true;
        button.AddThemeConstantOverride("icon_max_width",20);
        float width=button.GetThemeFont("font").GetStringSize(text,fontSize:button.GetThemeFontSize("font_size")).X;
        button.CustomMinimumSize=new Vector2(Mathf.Ceil(width)+(icon!=null?55:32),42);
        button.SetPressedNoSignal(active);
        row.AddChild(button);
    }

    private void DrawGeneralSettings(VBoxContainer parent)
    {
        var form=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin,CustomMinimumSize=new Vector2(400,0)};
        form.AddThemeConstantOverride("separation",10);
        parent.AddChild(form);
        var button=SettingField(form,ModText.Get("shortcut.reportButtonVisibility"));
        var modes=Enum.GetValues<ReportButtonVisibility>();
        AddPreferencePicker(button,"ReportButtonVisibility",overlay.preferences.ReportButtonVisibility.ToString(),modes.Select(m=>m.ToString()),
            key=>ReportShortcutSettings.VisibilityLabel(Enum.Parse<ReportButtonVisibility>(key)),
            key=>SetReportButtonVisibility(Enum.Parse<ReportButtonVisibility>(key)));
        DrawChartSettings(form);
        var scale=SettingField(form,ModText.Get("settings.scale"));
        var keys=new[]{85,90,95,100,105,110,115,120,125}
            .Where(n=>n<=MaxReportScale(overlay.tree.Root.GetVisibleRect().Size)).Select(n=>n.ToString());
        AddPreferencePicker(scale,"ReportScale",overlay.ReportScale(overlay.tree.Root.GetVisibleRect().Size).ToString(),keys,
            key=>key+"%",key=>
            {
                overlay.preferences.ReportScale=int.Parse(key);
                overlay.UpdateMargins(overlay.tree.Root.GetVisibleRect().Size);
                overlay.refreshRequested=true;
                ModRuntime.SavePreferences(overlay.preferences);
            });
        overlay.Section(form,"settingsAccolades",ModText.Get("accolade.heading"),group=>
        {
            void Option(string key,bool value,Action<bool> change)=>
                AddSettingToggle(group,"Accolades"+key,ModText.Get("accolade."+key),value,on=>
                {
                    change(on);
                    overlay.refreshRequested=true;
                    ModRuntime.SavePreferences(overlay.preferences);
                },ModText.Get("accolade."+key+"Hint"));
            Option("cards",overlay.preferences.CardAccolades,on=>overlay.preferences.CardAccolades=on);
            Option("players",overlay.preferences.PlayerAccolades,on=>overlay.preferences.PlayerAccolades=on);
            Option("pairs",overlay.preferences.PairAccolades,on=>overlay.preferences.PairAccolades=on);
            Option("relics",overlay.preferences.RelicAccolades,on=>overlay.preferences.RelicAccolades=on);
            Option("playful",overlay.preferences.PlayfulAccolades,on=>overlay.preferences.PlayfulAccolades=on);
        },headerIcon:UtilityMetricIcon("accolades",[],""));
        var restore=ActionButton(ModText.Get("settings.resetReport"),()=>
        {
            overlay.preferences.ReportScale=100;
            overlay.preferences.RememberChartPreferences=true;
            overlay.preferences.CompactDeck=false;
            overlay.preferences.CompactRestDeck=true;
            overlay.preferences.MergeDeckCards=true;
            overlay.preferences.CardAccolades=overlay.preferences.PlayerAccolades=overlay.preferences.PairAccolades=
                overlay.preferences.RelicAccolades=overlay.preferences.PlayfulAccolades=true;
            overlay.preferences.Charts.Clear();
            overlay.Contribution.ClearChartStates();
            SetReportButtonVisibility(ReportButtonVisibility.MainMenuAndRun);
            overlay.UpdateMargins(overlay.tree.Root.GetVisibleRect().Size);
            overlay.refreshRequested=true;
            ModRuntime.SavePreferences(overlay.preferences);
        });
        restore.ClipText=false;
        restore.Name="ResetReportSettings";
        form.AddChild(restore);
    }

    private void DrawChartSettings(VBoxContainer parent)
    {
        AddSettingToggle(parent,"RememberChartPreferences",ModText.Get("settings.rememberCharts"),
            overlay.preferences.RememberChartPreferences,on=>
            {
                overlay.preferences.RememberChartPreferences=on;
                overlay.Contribution.ClearChartStates();
                ModRuntime.SavePreferences(overlay.preferences);
            },ModText.Get("settings.rememberChartsHint"));
    }

    internal static HBoxContainer SettingField(Container parent,string title)
    {
        var row=new HBoxContainer();
        row.AddThemeConstantOverride("separation",12);
        parent.AddChild(row);
        var label=HudRankings.HudText(title,20);
        label.CustomMinimumSize=new Vector2(150,0);
        row.AddChild(label);
        return row;
    }

    private static void AddSettingToggle(Container parent,string name,string title,bool? value,Action<bool> change,string? hint=null)
    {
        var row=SettingField(parent,title);
        var mixed=value==null?HudRankings.HudText(ModText.Get("hud.mixed"),17):null;
        var toggle=new ReportSwitch(name,value,on=>{mixed?.Hide();change(on);});
        toggle.Button.AccessibilityName=title;
        row.AddChild(toggle.Button);
        if(hint!=null)ReportHints.Set(toggle.Button,hint);
        if(mixed!=null)row.AddChild(mixed);
    }

    private OptionButton AddPreferencePicker(Container row,string name,string current,IEnumerable<string> keys,
        Func<string,string> label,Action<string> change)
    {
        var picker=ReportSortPicker.Create(name,current,keys.Select(k=>(k,label(k))),change);
        row.AddChild(picker);
        return picker;
    }
}
