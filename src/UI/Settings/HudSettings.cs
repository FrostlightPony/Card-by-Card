using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Game;
using CombatStatistics.Application.Reports;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

internal sealed partial class SettingsPage
{
    private HudWindow? settingsPane;
    internal void InitializeWindowSwitches()
    {
        overlay.Hud.paneSwitches[HudWindow.Damage]=overlay.Rankings.miniToggle;
        overlay.Hud.paneSwitches[HudWindow.Deck]=overlay.LiveCards.deckWindowToggle;
        overlay.Hud.paneSwitches[HudWindow.Status]=overlay.Roster.statusToggle;
    }

    internal void OpenHudSettings(HudWindow? pane)
    {
        if(!overlay.opened)overlay.SetOpen(true);
        settingsCategory="Windows";
        settingsPane=pane;
        if(overlay.page!=Page.Settings)overlay.Navigation.SetPage(Page.Settings);
        overlay.resetScroll=overlay.refreshRequested=true;
    }

    private void DrawHudSettings(VBoxContainer parent)
    {
        var tabs=new HFlowContainer {Name="HudSettingsPanes"};
        parent.AddChild(tabs);
        var layout=overlay.preferences.Hud;
        var all=layout.Groups.SelectMany(g=>g.Tabs).Where(id=>Enum.IsDefined(id) ||
            layout.Panes[id].Enabled || layout.HiddenTabs.Contains(id)).ToArray();
        void Add(HFlowContainer row,string key,string text,Texture2D? icon,bool active,HudWindow? target)
        {
            var button=overlay.Navigation.ReportTab("Configure"+key,text,()=>{settingsPane=target;overlay.refreshRequested=true;},
                compact:true,persistent:false);
            button.Icon=icon;
            button.ExpandIcon=true;button.AddThemeConstantOverride("icon_max_width",20);
            float width=button.GetThemeFont("font").GetStringSize(button.Text,fontSize:button.GetThemeFontSize("font_size")).X;
            button.CustomMinimumSize=new Vector2(Mathf.Ceil(width)+(icon!=null?55:32),42);
            button.SetPressedNoSignal(active);
            row.AddChild(button);
        }
        Add(tabs,"All",ModText.Get("hud.allWindows"),null,settingsPane==null,null);
        foreach(var category in Enum.GetValues<HudCategory>())
        {
            var primary=HudLayout.Primary(category);
            Add(tabs,category+"Group",HudWorkspace.CategoryName(category),overlay.Hud.paneSwitches[primary].Icon,
                settingsPane is {} active && layout.Category(active)==category,primary);
        }
        if(settingsPane is {} current)
        {
            var views=new HFlowContainer {Name="HudSettingsViews"};
            parent.AddChild(views);
            foreach(var id in all.Where(id=>layout.Category(id)==layout.Category(current)))
                Add(views,id.ToString(),overlay.Hud.TabTitle(id),overlay.Hud.PaneIcon(id),id==current,id);
        }
        HudWindow[] targets=settingsPane is {} selected?[selected]:all;
        var options=targets.Select(id=>overlay.preferences.Hud.Panes[id]).ToArray();
        var groups=targets.Select(overlay.Hud.Group).Distinct().ToArray();
        var (body,help)=ReportColumns.AddForm(parent,"HudSettingsOverview","HudSettingsForm","HudHelpColumn");
        body.AddThemeConstantOverride("separation",12);
        HudWorkspace.DrawHudOperationHelp(help);
        var preview=DrawHudOpacity(body,targets,options,groups[0]);
        DrawHudRange(body,options);
        if(settingsPane==HudWindow.Hands)
        {
            AddSettingToggle(body,"ShowHandCardNames",ModText.Get("hud.handCardNames"),overlay.preferences.ShowHandCardNames,value=>
            {
                overlay.preferences.ShowHandCardNames=value;
                overlay.Roster.InvalidateRefresh();
                overlay.refreshRequested=true;
                ModRuntime.SavePreferences(overlay.preferences);
            });
            if(overlay.preferences.ShowHandCardNames)DrawHandFontSize(body);
        }
        bool? followCombat=groups.All(g=>g.FollowCombat==groups[0].FollowCombat)?groups[0].FollowCombat:null;
        AddSettingToggle(body,"HudFollowCombat",ModText.Get("hud.followCombat"),followCombat,value=>
        {
            foreach(var group in groups)
            {
                group.FollowCombat=value;
                if(value)group.Collapsed=overlay.Hud.hudHeadersOnly;
            }
            overlay.Hud.SaveLayout();
        });
        if(settingsPane==null)
            AddSettingToggle(body,"HudSnap",ModText.Get("hud.snap"),overlay.preferences.Hud.Snap,value=>{overlay.preferences.Hud.Snap=value;overlay.Hud.SaveLayout();});
        overlay.Section(body,"hudAdvanced",ModText.Get("hud.advanced"),advanced=>
        {
            DrawHudSize(advanced,groups,preview);
            if(settingsPane is not {} paneId)return;
            var group=overlay.Hud.Group(paneId);
            AddSettingToggle(advanced,"HudPin",ModText.Get("hud.pin"),group.Pinned,value=>
            {
                group.Pinned=value;
                overlay.Hud.SaveLayout();
            });
            DrawHudLayerSettings(advanced,group);
        },defaultOpen:false,viewState:hudSettingsFolds).Name="HudAdvanced";
        if(settingsPane!=null)return;
        var reset=ActionButton(ModText.Get("hud.resetLayout"),ResetHudLayout);
        reset.ClipText=false;
        reset.SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin;
        reset.Name="ResetHudLayout";
        body.AddChild(reset);
    }

    private readonly Dictionary<string,bool> hudSettingsFolds=new();

    private void DrawHandFontSize(VBoxContainer body)
    {
        var field=SettingField(body,ModText.Get("hud.handFontSize"));
        var fontSize=new SpinBox {Name="HandFontSize",MinValue=HudRoster.HandFontMin,MaxValue=HudRoster.HandFontMax,Step=1,
            Value=Math.Clamp(overlay.preferences.HandFontSize,HudRoster.HandFontMin,HudRoster.HandFontMax)};
        field.AddChild(fontSize);
        fontSize.ValueChanged+=value=>
        {
            overlay.preferences.HandFontSize=(int)value;
            overlay.refreshRequested=true;
            overlay.Roster.InvalidateRefresh();
            ModRuntime.SavePreferences(overlay.preferences);
        };
    }

    private void DrawHudLayerSettings(Container parent,HudGroup group)
    {
        var row=SettingField(parent,ModText.Get("hud.layer"));
        var peers=overlay.preferences.Hud.Groups.Where(g=>g.Pinned==group.Pinned).ToArray();
        int index=Array.IndexOf(peers,group);
        Add(-1,"hud.layerBack");
        Add(1,"hud.layerForward");
        void Add(int step,string key)
        {
            int next=index+step;
            var button=ActionButton(ModText.Get(key),()=>
            {
                overlay.Hud.MoveHudLayer(group,peers[next],step>0);
                overlay.refreshRequested=true;
            });
            button.Disabled=next<0 || next>=peers.Length;
            button.ClipText=false;
            row.AddChild(button);
        }
    }

    private void DrawHudSize(Container parent,HudGroup[] groups,Action preview)
    {
        Field("HudWidth","hud.width",g=>g.Width,(g,value)=>g.Width=value);
        Field("HudHeight","hud.height",g=>g.Height,(g,value)=>g.Height=value);
        void Field(string name,string title,Func<HudGroup,float?> read,Action<HudGroup,float?> write)
        {
            var field=SettingField(parent,ModText.Get(title));
            float initial=read(groups[0])??0;
            bool mixed=groups.Any(g=>(read(g)??0)!=initial);
            var size=new SpinBox {Name=name,MinValue=0,MaxValue=4096,Step=1,AllowGreater=false,AllowLesser=false,Value=initial};
            field.AddChild(size);
            var line=size.GetLineEdit();
            size.CustomMinimumSize=new Vector2(122,0);
            var auto=ActionButton(ModText.Get("hud.auto"),clipText:false);
            auto.Pressed+=()=>
            {
                if(size.Value==0)Apply(0);
                else size.Value=0;
            };
            field.AddChild(auto);
            void DisplaySize()
            {
                if(!GodotObject.IsInstanceValid(line))return;
                line.PlaceholderText=ModText.Get(mixed?"hud.mixed":"hud.auto");
                if((mixed || size.Value==0) && !line.HasFocus())line.Text="";
                auto.Visible=mixed || size.Value>0;
            }
            DisplaySize();
            Callable.From(DisplaySize).CallDeferred();
            line.FocusExited+=()=>Callable.From(DisplaySize).CallDeferred();
            void Apply(double value)
            {
                mixed=false;
                foreach(var group in groups)write(group,HudGroup.Dimension((float)value));
                Callable.From(DisplaySize).CallDeferred();
                preview();
                overlay.Hud.SaveLayout();
            }
            size.ValueChanged+=Apply;
            line.TextSubmitted+=text=>{if(mixed && text.Length>0)Apply(size.Value);};
        }
    }

    private Action DrawHudOpacity(Container body,HudWindow[] targets,HudPaneOptions[] options,HudGroup group)
    {
        var backdrop=new TextureRect {Name="HudPreviewBackdrop",CustomMinimumSize=new Vector2(0,174),
            Texture=UiTexture("images/rooms/overgrowth/overgrowth_00.png")??RoomPage.RestArt("ACT.OVERGROWTH"),StretchMode=TextureRect.StretchModeEnum.KeepAspectCovered,
            ClipContents=true,ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,MouseFilter=Control.MouseFilterEnum.Ignore};
        body.AddChild(backdrop);
        var alpha=SettingField(body,ModText.Get("hud.opacity"));
        float initial=options[0].Background;
        bool mixed=options.Any(o=>o.Background!=initial);
        var slider=new HSlider {Name="HudOpacity",MinValue=0,MaxValue=100,Step=1,Value=initial*100,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,CustomMinimumSize=new Vector2(190,28)};
        string mixedLabel=ModText.Get("hud.mixed");
        var percent=HudRankings.HudText(mixed?mixedLabel:N((decimal)slider.Value)+"%",19);
        percent.Name="HudOpacityValue";
        alpha.AddChild(slider);alpha.AddChild(percent);
        var font=percent.GetThemeFont("font");
        var captions=Enumerable.Range(0,101).Select(n=>n+"%");
        if(settingsPane==null)captions=captions.Append(mixedLabel);
        percent.CustomMinimumSize=new Vector2(Mathf.Ceil(captions.Max(label=>font.GetStringSize(label,fontSize:19).X)),0);
        percent.HorizontalAlignment=HorizontalAlignment.Right;
        var sample=new HudFrame {Name="HudOpacityPreview"};
        sample.Theme=overlay.Hud.HudPaneTheme(targets[0],initial);
        backdrop.AddChild(sample);
        var rows=new VBoxContainer();
        sample.AddChild(rows);
        DrawHudSample(rows,targets[0]);
        void Preview()
        {
            var min=sample.GetCombinedMinimumSize();
            var size=new Vector2(group.Width??275,group.Height??min.Y).Max(min);
            sample.Size=size;
            HudWindowPlacement.ScaleToFit(sample,backdrop.Size,group.Zoom);
            sample.Position=(backdrop.Size-sample.Size*sample.Scale)/2;
        }
        backdrop.Resized+=Preview;
        sample.SetOpacity(initial);
        void Apply(double v)
        {
            mixed=false;
            float opacity=(float)(v/100);
            foreach(var id in targets)
            {
                overlay.preferences.Hud.Panes[id].Background=opacity;
                overlay.Hud.ApplyPaneOpacity(id);
            }
            percent.Text=N((decimal)v)+"%";
            sample.SetOpacity(opacity);
            sample.Theme=overlay.Hud.HudPaneTheme(targets[0],opacity);
        }
        slider.ValueChanged+=Apply;
        slider.DragEnded+=_=>{if(mixed)Apply(slider.Value);ModRuntime.SavePreferences(overlay.preferences);};
        slider.FocusExited+=()=>ModRuntime.SavePreferences(overlay.preferences);
        return Preview;
    }

    private void DrawHudSample(VBoxContainer rows,HudWindow pane)
    {
        var title=new HBoxContainer();
        rows.AddChild(title);
        ReportMetricBadge.Add(title,"PanePreview",overlay.Hud.PaneIcon(pane),overlay.Hud.ViewTitle(pane),18);
        if(pane is HudWindow.Deck or HudWindow.Hands)
        {
            bool hand=pane==HudWindow.Hands;
            Container cards=hand?new HBoxContainer():new VBoxContainer();
            rows.AddChild(cards);
            cards.AddThemeConstantOverride("separation",2);
            string[] ids=hand?["STRIKE_IRONCLAD","DEFEND_IRONCLAD","BASH","STRIKE_IRONCLAD","DEFEND_IRONCLAD"]:
                ["STRIKE_IRONCLAD","DEFEND_IRONCLAD","BASH"];
            foreach(string id in ids)
            {
                if(RoomPage.RoomModel("CARD."+id) is not CardModel model)continue;
                var entry=new LiveDeck.Entry(model,Name("CARD."+id),hand || id=="BASH"?1:id=="STRIKE_IRONCLAD"?5:4);
                if(hand)HudRoster.StatusPlayerRow.AddHandCard(cards,entry,overlay.preferences.ShowHandCardNames,
                    Math.Clamp(overlay.preferences.HandFontSize,HudRoster.HandFontMin,HudRoster.HandFontMax));
                else HudCardRow.Add(cards,entry,210,16,PileType.Deck);
            }
            return;
        }

        var line=new HBoxContainer();
        rows.AddChild(line);
        bool byCard=overlay.Hud.Metric(pane).IsCard();
        var art=byCard?RecordedCardArt(null,"CARD.BASH"):overlay.CharacterPortrait("IRONCLAD");
        var label=ReportMetricBadge.Add(line,"HudPlayerPreview",art,Name(byCard?"CARD.BASH":"CHARACTER.IRONCLAD"),18);
        label.GetParent<Control>().SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        if(pane==HudWindow.Status)
        {
            ReportMetricBadge.Add(line,"HudEnergyPreview",UtilityMetricIcon("energy",[],"",
                character:RoomPage.RoomModel("CHARACTER.IRONCLAD") as CharacterModel),"2/3",16);
            new ReportHealthBar(rows,"HudHealthPreview",UiTexture(OverviewPage.HeartIcon),live:true).Show(62,80,8);
            var potions=new ReportPotionBar("HudPotionPreview");
            rows.AddChild(potions.Root);
            potions.SetRecorded([new(new("POTION.FIRE_POTION","","")),new(new("POTION.BLOCK_POTION","","")),new(null)]);
            return;
        }
        int amount=pane switch { HudWindow.Block=>24,HudWindow.Draw=>5,HudWindow.Assists=>36,HudWindow.Cards=>42,_=>183 };
        ReportMetricBadge.Add(line,"HudValuePreview",overlay.Hud.PaneIcon(pane),N(amount),18);
        ReportMeter.Add(rows,"HudSampleMeter",amount,byCard?60:pane==HudWindow.Assists?50:250,ReportPalette.Damage);
    }

    private void DrawHudRange(Container body,HudPaneOptions[] options)
    {
        var range=SettingField(body,ModText.Get("hud.rows"));
        var first=options[0];
        bool mixedRange=options.Any(o=>o.Range!=first.Range);
        bool mixedCount=options.Any(o=>o.Count!=first.Count);
        var count=new SpinBox {Name="HudRowCount",MinValue=1,MaxValue=999,Step=1,Value=first.Count,Visible=options.Any(o=>o.Range!="all")};
        var number=count.GetLineEdit();
        var picker=AddPreferencePicker(range,"HudRange",mixedRange?"mixed":first.Range,mixedRange?["mixed","all","first","last"]:["all","first","last"],
            k=>ModText.Get(k=="last"?"hud.lastN":"hud."+k),key=>
            {
                foreach(var opt in options)opt.Range=key;
                count.Visible=key!="all";
                overlay.Hud.SaveLayout();
            });
        if(mixedRange)picker.SetItemDisabled(0,true);
        range.AddChild(count);
        if(mixedCount){number.PlaceholderText=ModText.Get("hud.mixed");number.Text="";}
        void ApplyCount(int value)
        {
            foreach(var opt in options)opt.Count=value;
            overlay.Hud.SaveLayout();
        }
        count.ValueChanged+=v=>ApplyCount((int)v);
        // Entering the already displayed reference count must also unify mixed values.
        number.TextSubmitted+=_=>{if(options.Any(o=>o.Count!=(int)count.Value))ApplyCount((int)count.Value);};
    }

    private void ResetHudLayout()
    {
        var layout=overlay.preferences.Hud;
        var extra=layout.Panes.Keys.Where(k=>!Enum.IsDefined(k)).ToList();
        layout.Groups.Clear();
        foreach(var key in extra)layout.Panes.Remove(key);
        overlay.preferences.DamageWindowPage="";
        layout.Initialize(overlay.preferences);
        foreach(var key in extra)
        {
            var metric=overlay.Rankings.metrics[key].CardOwner!=null?HudMetric.CardDamage:HudMetric.Damage;
            layout.Panes.Add(key,new HudPaneOptions {Metric=metric});
            layout.Group(metric.IsCard()?HudWindow.Deck:HudWindow.Damage).Tabs.Add(key);
        }
        overlay.Hud.UpdatePlayerOrderLabels();
        overlay.preferences.DamageWindowLeft=overlay.preferences.DeckWindowLeft=overlay.preferences.StatusWindowLeft=null;
        overlay.preferences.DamageWindowTop=overlay.preferences.DeckWindowTop=overlay.preferences.StatusWindowTop=null;
        overlay.Hud.SaveLayout();overlay.refreshRequested=true;
    }
}
