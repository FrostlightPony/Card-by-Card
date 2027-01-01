using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using Godot;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

internal sealed partial class HudWorkspace
{
    private readonly Dictionary<HudWindow,MenuButton> addViewButtons=[];
    internal static string CategoryName(HudCategory category)=>ModText.Get("hud.category."+category);
    internal static string MetricTitle(HudMetric metric)=>metric==HudMetric.Block?GameLabels.Block:ModText.Get("hud.metric."+metric);
    internal static Texture2D? RankingIcon(HudMetric metric)=>UtilityMetricIcon(metric switch
    {
        HudMetric.CardDamage=>"cardDamage",HudMetric.CardBlock=>"blockGained",
        HudMetric.Absorbed or HudMetric.CardAbsorbed or HudMetric.Block=>"blockAbsorbed",
        HudMetric.CardBonus=>"bonus",HudMetric.Assist=>"assist",HudMetric.Protection=>BlockContribution.Total,
        HudMetric.Contribution=>"personalContribution",HudMetric.Draw or HudMetric.CardDraw=>"draw",
        HudMetric.Energy=>"energy",HudMetric.Heal=>"heal",_=>"damage"
    },[],"");

    private static string RangeTitle(int round)=>round switch
    {
        HudRanking.RunScope=>ModText.Get("hud.run"),0=>ModText.Get("hud.battle"),<0=>ModText.Get("hud.current"),_=>GameLabels.Turn(round)
    };

    internal string TabTitle(HudWindow id,List<HudWindow>? tabs=null)
    {
        var options=overlay.preferences.Hud.Panes;
        var option=options[id];
        if(option.Metric==HudMetric.None)return ViewTitle(id);
        string title=ModText.Get("hud.scopeMetric",RangeTitle(option.Round),ViewTitle(id));
        if(tabs==null || tabs.Count<2)return title;
        var copies=tabs.FindAll(t=>options[t].Metric==option.Metric && options[t].Round==option.Round);
        return copies.Count>1?title+" "+(copies.IndexOf(id)+1):title;
    }

    private static readonly (string Section,HudMetric[] Items)[] PlayerChoices=
    [
        ("hud.output",[HudMetric.Contribution,HudMetric.Damage]),
        ("hud.defense",[HudMetric.Block]),
        ("hud.support",[HudMetric.Assist,HudMetric.Protection]),
        ("hud.resources",[HudMetric.Draw,HudMetric.Energy,HudMetric.Heal])
    ];
    private static readonly HudMetric[] CardChoices=Enum.GetValues<HudMetric>().Where(m=>m.IsCard()).ToArray();

    internal static IEnumerable<(string? Section,HudMetric Metric)> Choices(bool cards,bool multiplayer)
    {
        if(cards)
        {
            foreach(var item in CardChoices)yield return (null,item);
            yield break;
        }
        foreach(var (section,items) in PlayerChoices)
        {
            if(!multiplayer && items[0].TeamOnly())continue;
            for(int i=0;i<items.Length;i++)yield return (i==0?ModText.Get(section):null,items[i]);
        }
    }

    internal static string RankingHint(HudMetric metric)=>metric switch
    {
        HudMetric.Contribution=>ModText.Get("hud.assistFormula"),
        HudMetric.Damage=>ModText.Get("hud.damageHint"),
        HudMetric.Block=>ModText.Get("hud.blockHint"),
        HudMetric.Protection=>ModText.Get("hud.protectionHint"),
        _=>""
    };

    private MenuButton AddViewButton(HudWindow id)
    {
        var button=ReportSortPicker.CreateMenu("AddHudView"+id,"+");
        button.Flat=true;
        button.MouseDefaultCursorShape=Control.CursorShape.PointingHand;
        button.CustomMinimumSize=new Vector2(26,24);
        addViewButtons.Add(id,button);
        var popup=button.GetPopup();
        const int deck=100,status=101,hands=102;
        button.AboutToPopup+=()=>
        {
            popup.Clear();
            void Item(int key,string name,Texture2D? icon)
            {
                if(icon!=null)popup.AddIconItem(icon,name,key);
                else popup.AddItem(name,key);
                popup.SetItemIconMaxWidth(popup.ItemCount-1,20);
            }
            foreach(var category in Enum.GetValues<HudCategory>())
            {
                if(category==HudCategory.Team && overlay.preferences.Hud.Panes[HudWindow.Status].Enabled &&
                    (!hudMultiplayer || overlay.preferences.Hud.Panes[HudWindow.Hands].Enabled))continue;
                if(category!=HudCategory.Combat)popup.AddSeparator(CategoryName(category));
                if(category==HudCategory.Team)
                {
                    if(!overlay.preferences.Hud.Panes[HudWindow.Status].Enabled)Item(status,ViewTitle(HudWindow.Status),PaneIcon(HudWindow.Status));
                    if(hudMultiplayer && !overlay.preferences.Hud.Panes[HudWindow.Hands].Enabled)Item(hands,ViewTitle(HudWindow.Hands),PaneIcon(HudWindow.Hands));
                    continue;
                }
                if(category==HudCategory.Cards && !overlay.preferences.Hud.Panes[HudWindow.Deck].Enabled)
                    Item(deck,ViewTitle(HudWindow.Deck),PaneIcon(HudWindow.Deck));
                foreach(var (section,metric) in Choices(category==HudCategory.Cards,hudMultiplayer))
                {
                    if(section!=null)popup.AddSeparator(section);
                    Item((int)metric,MetricTitle(metric),RankingIcon(metric));
                    popup.SetItemTooltip(popup.ItemCount-1,RankingHint(metric));
                }
            }
        };
        popup.IdPressed+=key=>
        {
            var group=Group(id);
            RememberPosition(group,panes[id].Root.Position);
            group.Collapsed=false;
            if(key is deck or status or hands)
            {
                var view=key==deck?HudWindow.Deck:key==status?HudWindow.Status:HudWindow.Hands;
                if(Group(view)!=group)overlay.preferences.Hud.MoveTab(view,group);
                ChangePaneVisibility(view,true);
                return;
            }
            if(!Enum.IsDefined((HudMetric)key) || key<=0)return;
            var added=overlay.preferences.Hud.AddRanking(group,(HudMetric)key);
            if(!panes.ContainsKey(added))overlay.Rankings.CreateMetricPane(added);
            ApplyPaneOpacity(added);
            UpdatePlayerOrderLabels();
            FinishSwitches();
        };
        return button;
    }

    private void RefreshViewChoices(HudWindow id)
    {
        var button=addViewButtons[id];
        button.AccessibilityName=ModText.Get("hud.addView");
        ReportHints.Set(button,button.AccessibilityName);
        if(!overlay.Rankings.metrics.TryGetValue(id,out var pane))return;
        var picker=pane.Picker;
        if(picker.GetPopup().Visible)return;
        picker.Clear();
        var current=Metric(id);
        foreach(var (section,metric) in Choices(current.IsCard(),hudMultiplayer))
        {
            if(section!=null)picker.AddSeparator(section);
            ReportSortPicker.AddChoice(picker,metric.ToString(),MetricTitle(metric),RankingIcon(metric),19);
            picker.SetItemTooltip(picker.ItemCount-1,RankingHint(metric));
            if(metric==current)picker.Select(picker.ItemCount-1);
        }
        picker.Text=MetricTitle(current);
        picker.Icon=null;
        picker.AccessibilityName=picker.Text;
        ReportHints.Set(picker,RankingHint(current));
        pane.Close.AccessibilityName=ModText.Get("hud.closeWindow",picker.Text);
        ReportHints.Set(pane.Close,pane.Close.AccessibilityName);
        hudSorts[id].Visible=current.IsCard() || hudMultiplayer;
    }
}
