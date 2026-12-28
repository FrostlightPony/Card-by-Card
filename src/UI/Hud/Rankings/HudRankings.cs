using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using CombatStatistics.Application.Reports;
using Godot;

namespace CombatStatistics.UI;

internal sealed partial class HudRankings(CombatReportOverlay overlay)
{
    internal sealed class MetricPane(VBoxContainer list,ScrollContainer scroll,OptionButton picker,Button close)
    {
        internal VBoxContainer Body=list;
        internal ScrollContainer Scroll=scroll;
        internal long Revision=-1;
        internal BattleReport? Battle;
        internal bool LastFight;
        internal readonly OptionButton Picker=picker;
        internal readonly Button Close=close;
        internal OptionButton? CardOwner;
        internal string? Owner;
        internal readonly Dictionary<string,PlayerRankRow> Players=[];
        internal readonly Dictionary<CardIdentity.FaceKey,CardRankRow> Cards=[];
        internal Label? Empty;
    }
    internal readonly Dictionary<HudWindow,MetricPane> metrics=[];
    private readonly Dictionary<HudWindow,OptionButton> roundPickers=[];
    private readonly Dictionary<HudWindow,(int Count,string Language,bool Run)> roundMenus=[];
    private readonly HudRunRanking runRanking=new();
    private ulong nextExtraRefresh;
    internal void InvalidateRefresh()=>nextExtraRefresh=0;

    private OptionButton RoundPicker(HudWindow id)
    {
        var picker=ReportSortPicker.Create("RoundScope"+id,hud:true);
        picker.SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin;
        roundPickers.Add(id,picker);
        picker.ItemSelected+=index=>
        {
            overlay.preferences.Hud.Panes[id].Round=picker.GetItemMetadata((int)index).AsInt32();
            overlay.Hud.SaveLayout();
        };
        return picker;
    }

    private int RoundScope(HudWindow id,BattleReport battle)
    {
        var picker=roundPickers[id];
        int current=battle.Rounds?.LastOrDefault()?.Number??0;
        bool allowRun=overlay.Hud.Metric(id).SupportsRun();
        var key=(current,overlay.previousLanguage??"",allowRun);
        int scope=overlay.preferences.Hud.Panes[id].Round;
        if(scope==HudRanking.RunScope && !allowRun)scope=0;
        if(current==0 && scope!=HudRanking.RunScope)scope=0;
        else if(scope>current)scope=-1;
        if(roundMenus.GetValueOrDefault(id)!=key && !picker.GetPopup().Visible)
        {
            picker.Clear();
            void Add(int value,string title)
            {
                picker.AddItem(title);
                picker.SetItemMetadata(picker.ItemCount-1,value);
            }
            if(current>0)Add(-1,ModText.Get("hud.current"));
            Add(0,ModText.Get("hud.battle"));
            if(allowRun)Add(HudRanking.RunScope,ModText.Get("hud.run"));
            for(int n=1;n<=current;n++)Add(n,GameLabels.Turn(n));
            roundMenus[id]=key;
        }
        for(int index=0;index<picker.ItemCount;index++)
        {
            if(picker.GetItemMetadata(index).AsInt32()!=scope)continue;
            if(picker.Selected!=index)picker.Select(index);
            string range=scope==0 && ModRuntime.Current==null?ModText.Get("hud.last"):picker.GetItemText(index);
            if(ModRuntime.Current==null && scope is not (0 or HudRanking.RunScope))range=ModText.Get("hud.last")+" "+range;
            picker.Text=range;
            picker.AccessibilityName=picker.Text;
            break;
        }
        return scope==-1?current:scope;
    }

    internal void CreateMetricPane(HudWindow id)
    {
        var root=new HudFrame {Name=id==HudWindow.Damage?"CombatDamageWindow":"Live"+id+"Window",Theme=overlay.reportTheme,Visible=false,MouseFilter=Control.MouseFilterEnum.Pass};
        overlay.layer.AddChild(root);
        var column=new VBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        root.AddChild(column);
        var header=new HBoxContainer {Name=id==HudWindow.Damage?"DamageWindowHeader":id+"Header",MouseFilter=Control.MouseFilterEnum.Stop};
        header.AddThemeConstantOverride("separation",3);
        column.AddChild(header);
        var picker=ReportSortPicker.Create("HudMetric"+id,hud:true);
        picker.Text=HudWorkspace.MetricTitle(overlay.Hud.Metric(id));
        picker.ItemSelected+=index=>
        {
            if(picker.IsItemSeparator((int)index) || !Enum.TryParse<HudMetric>(picker.GetItemMetadata((int)index).AsString(),out var metric))return;
            if(overlay.Hud.Metric(id)==metric)return;
            var pane=overlay.preferences.Hud.Panes[id];
            pane.Metric=metric;
            if(!metric.SupportsRun() && pane.Round==HudRanking.RunScope)pane.Round=0;
            overlay.Hud.SaveLayout();
        };
        header.AddChild(picker);
        header.AddChild(RoundPicker(id));
        var close=HudWorkspace.HudClose("Hide"+id+"Window");
        close.Pressed+=()=>overlay.Hud.ChangePaneVisibility(id,false);
        header.AddChild(close);
        overlay.Hud.AddHudSort(header,close,id,id==HudWindow.Damage?"DamagePlayerOrder":id+"Sort");
        var list=new VBoxContainer {Name=id==HudWindow.Assists || id==HudWindow.Cards?"DamagePageDetails":"MetricRows",
            MouseFilter=Control.MouseFilterEnum.Ignore};
        var scroll=HudWorkspace.HudContentScroll(id+"WindowScroll");
        column.AddChild(scroll);
        scroll.AddChild(list);
        var pane=new MetricPane(list,scroll,picker,close);
        if(overlay.Hud.Metric(id).IsCard())
        {
            var owner=ReportSortPicker.Create("CardOwner"+id,hud:true);
            owner.ExpandIcon=true;
            owner.AddThemeConstantOverride("icon_max_width",23);
            owner.CustomMinimumSize=new(42,27);
            owner.ClipText=true;
            owner.Visible=false;
            owner.ItemSelected+=i=>
            {
                pane.Owner=owner.GetItemMetadata((int)i).AsString();
                owner.Text="";
                overlay.Hud.InvalidateHud();
            };
            pane.CardOwner=owner;
            header.AddChild(owner);
            header.MoveChild(owner,0);
        }
        metrics.Add(id,pane);
        var placement=overlay.Hud.BindHudWindow(id,root,header,(x,y)=>
        {
            if(id==HudWindow.Damage){overlay.preferences.DamageWindowLeft=x;overlay.preferences.DamageWindowTop=y;}
            ModRuntime.SavePreferences(overlay.preferences);
        });
        overlay.Hud.RegisterPane(id,root,header,placement,scroll);
        overlay.BindTheme(()=>{root.RefreshStyle();pane.Revision=-1;});
    }

    internal void UpdateAdditionalPanes(Vector2 viewport,ulong now,bool changed)
    {
        var battle=overlay.Hud.hudBattle;
        if(battle==null)runRanking.Clear();
        bool tick=now>=nextExtraRefresh;
        if(tick)nextExtraRefresh=now+200;
        foreach(var (id,pane) in metrics)
        {
            var view=overlay.Hud.panes[id];
            if(overlay.hideSpectatorWindows || !overlay.Hud.ShowsPane(id) || battle==null && !overlay.Hud.BetweenBattles)
            {
                if(view.Root.Visible){view.Root.Hide();view.Placement.Cancel();}
                continue;
            }
            bool last=ModRuntime.Current==null;
            bool force=!view.Root.Visible || battle!=pane.Battle || changed || pane.LastFight!=last || pane.Revision<0;
            if(!force && !tick && !view.Placement.Dragging)continue;
            view.Root.Show();
            if(force || tick && pane.Revision!=ModRuntime.Revision)
            {
                if(battle==null)roundPickers[id].Text=ModText.Get("hud.battle");
                else
                {
                    int scope=RoundScope(id,battle);
                    if(pane.CardOwner!=null)DrawCardRanks(id,pane,battle,force,scope);
                    else DrawPlayerRanks(id,pane,battle,force,scope);
                }
                pane.Battle=battle;pane.LastFight=last;pane.Revision=ModRuntime.Revision;
            }
            if(battle==null)overlay.Hud.SizeCollapsedHud(id,viewport);
            else overlay.Hud.SizeHudWindow(id,view.Root,pane.Scroll,pane.Body,viewport,pane.CardOwner!=null?260:235,
                autoBodyHeight:viewport.Y*.32f);
            HudWindowPlacement.ScaleToFit(view.Root,viewport,overlay.Hud.Group(id).Zoom);
            var size=view.Root.Size*view.Root.Scale;
            // Separate newly opened windows until the player arranges them.
            Vector2 start=id switch
            {
                HudWindow.Block=>new(viewport.X*.52f,viewport.Y*.22f),
                HudWindow.Draw=>new(viewport.X*.52f,viewport.Y*.43f),
                _=>new(viewport.X-size.X-12,Math.Max(80,overlay.launcher.Position.Y+overlay.launcher.Size.Y+8))
            };
            var group=overlay.Hud.Group(id);
            bool inherit=group.Tabs.Contains(HudWindow.Damage);
            bool withDeck=!inherit && group.Tabs.Contains(HudWindow.Deck);
            if(inherit)start=new(viewport.X-size.X-12,Math.Max(80,overlay.launcher.Position.Y+overlay.launcher.Size.Y+8));
            if(withDeck)start=overlay.LiveCards.DefaultDeckDock(viewport);
            view.Placement.Place(viewport,start,inherit?overlay.preferences.DamageWindowLeft:withDeck?overlay.preferences.DeckWindowLeft:null,
                inherit?overlay.preferences.DamageWindowTop:withDeck?overlay.preferences.DeckWindowTop:null);
        }
    }
}
