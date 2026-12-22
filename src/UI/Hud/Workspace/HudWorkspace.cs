using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using CombatStatistics.Application.Reports;
using Godot;
using MegaCrit.Sts2.Core.Runs;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class HudWorkspace(CombatReportOverlay overlay)
{
    internal sealed record PaneView(Control Root,HBoxContainer Header,HudWindowPlacement Placement,HBoxContainer Tabs,
        HBoxContainer Toolbar,ScrollContainer TabScroll,Control Grip,Control[] Body);
    internal readonly Dictionary<HudWindow,PaneView> panes=[];
    private readonly Dictionary<HudWindow,bool> activePanes=[];
    internal readonly Dictionary<HudWindow,Button> paneSwitches=[];
    internal bool hudTabsDirty=true,hudOrderDirty=true;
    private HudWindow? draggingTab;
    private bool layerDragChanged;
    private readonly Label layerOrderHint=new() {Name="HudLayerOrder",Visible=false,ZIndex=21,
        MouseFilter=Control.MouseFilterEnum.Ignore};
    private Vector2 tabStart;
    private readonly Button dropPreview=new() {Name="HudDropPreview",Visible=false,MouseFilter=Control.MouseFilterEnum.Ignore,
        ToggleMode=true,ButtonPressed=true,ZIndex=20};
    private readonly Panel dropOutline=new() {Name="HudDropTarget",Visible=false,MouseFilter=Control.MouseFilterEnum.Ignore,ZIndex=19};
    private readonly record struct TabDrop(HudWindow Pane,HudWindow? Before,Rect2 Marker);
    internal BattleReport? hudBattle;
    internal bool hudInRun,hudMultiplayer,hudCombat;
    internal HudGroup Group(HudWindow id)=>overlay.preferences.Hud.Group(id);

    internal HudWindowPlacement BindHudWindow(HudWindow id,Control window,Control header,Action<float?,float?> savePosition)=>
        HudWindowPlacement.BindWindow(window,header,savePosition,()=>Group(id).Zoom,zoom=>
        {
            Group(id).Zoom=zoom;
            overlay.LiveCards.InvalidatePosition();
            overlay.Rankings.InvalidateRefresh();
            overlay.Roster.InvalidateRefresh();
            ModRuntime.SavePreferences(overlay.preferences);
        });

    internal HudMetric Metric(HudWindow id)=>overlay.preferences.Hud.Panes[id].Metric;

    internal static string PaneName(HudWindow id)=>CombatReportOverlay.Current?.Hud.ViewTitle(id)??id.ToString();

    internal string ViewTitle(HudWindow id)=>id switch
    {
        HudWindow.Deck=>GameLabels.Deck,HudWindow.Status=>ModText.Get("miniWindow.teamStatus"),
        HudWindow.Hands=>ModText.Get("miniWindow.handsShort"),_=>MetricTitle(Metric(id))
    };

    internal Texture2D? PaneIcon(HudWindow id)=>id switch
    {
        HudWindow.Deck=>ReportIcons.Metric("deck"),HudWindow.Status=>ReportIcons.Metric("hudStatus"),
        HudWindow.Hands=>ReportIcons.Metric("hand"),_=>RankingIcon(Metric(id))
    };

    internal void InitializeHudWorkspace()
    {
        RegisterPane(HudWindow.Deck,overlay.LiveCards.deckWindow,overlay.LiveCards.deckHeading,overlay.LiveCards.deckPlacement,overlay.LiveCards.deckScroll);
        RegisterPane(HudWindow.Status,overlay.Roster.statusWindow,overlay.Roster.statusHeading,overlay.Roster.statusPlacement,overlay.Roster.statusScroll);
        RegisterPane(HudWindow.Hands,overlay.Roster.handsWindow,overlay.Roster.handsHeading,overlay.Roster.handsPlacement,overlay.Roster.handsScroll,overlay.Roster.handsEmpty);
        foreach(var (id,opt) in overlay.preferences.Hud.Panes)
            if(opt.Metric!=HudMetric.None)overlay.Rankings.CreateMetricPane(id);
        UpdatePlayerOrderLabels();
        overlay.layer.AddChild(snapGuideX);
        overlay.layer.AddChild(snapGuideY);
        overlay.layer.AddChild(dropOutline);
        dropPreview.Theme=overlay.reportTheme;
        overlay.layer.AddChild(dropPreview);
        overlay.layer.AddChild(layerOrderHint);
        void CancelDrag(){draggingTab=null;FinishLayerDrag();ClearDropPreview();}
        overlay.tree.Root.FocusExited+=CancelDrag;
        overlay.layer.TreeExiting+=()=>overlay.tree.Root.FocusExited-=CancelDrag;
        // Inherited report styles are available only after the HUD enters the tree.
        overlay.layer.Ready+=()=>{foreach(var id in panes.Keys)ApplyPaneOpacity(id);};
        overlay.BindTheme(()=>
        {
            RefreshHudReadability();
            snapGuideX.Color=snapGuideY.Color=ReportPalette.Accent;
            overlay.Navigation.StyleTab(dropPreview,true,false,true);
            StylePaneIcon(dropPreview);
            var outline=Plate(ReportPalette.WithOpacity(ReportPalette.Selected,.2f),ReportPalette.Accent,4);
            outline.SetBorderWidthAll(3);
            dropOutline.AddThemeStyleboxOverride("panel",outline);
            layerOrderHint.AddThemeStyleboxOverride("normal",Plate(ReportPalette.Paper,ReportPalette.Rule,4));
            layerOrderHint.AddThemeColorOverride("font_color",ReportPalette.Ink);
            layerOrderHint.AddThemeFontSizeOverride("font_size",16);
            hudTabsDirty=true;
            foreach(var (id,pane) in panes)
            {
                foreach(var button in pane.Root.FindChildren("*","BaseButton",true,false).OfType<BaseButton>())
                    HudOpacity.RefreshTheme(button);
                ApplyPaneOpacity(id);
            }
            InvalidateHud();
        });
    }

    internal static Button HudClose(string name)
    {
        var button=new Button {Name=name,Flat=true,FocusMode=Control.FocusModeEnum.None,
            Icon=ReportIcons.Line("close"),ExpandIcon=true,IconAlignment=HorizontalAlignment.Center,
            CustomMinimumSize=new(26,24),ThemeTypeVariation="HudHeaderAction",
            MouseDefaultCursorShape=Control.CursorShape.PointingHand};
        button.AddThemeConstantOverride("icon_max_width",18);
        return button;
    }

    internal void RegisterPane(HudWindow id,Control root,HBoxContainer header,HudWindowPlacement placement,params Control[] body)
    {
        var tabs=new HBoxContainer {Name="HudTabs",MouseFilter=Control.MouseFilterEnum.Pass};
        tabs.AddThemeConstantOverride("separation",1);
        var toolbar=new HBoxContainer {Name="HudViewBar",MouseFilter=Control.MouseFilterEnum.Pass};
        var scroll=new ScrollContainer {Name="HudTabScroll",VerticalScrollMode=ScrollContainer.ScrollMode.Disabled,
            HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled,MouseFilter=Control.MouseFilterEnum.Pass};
        toolbar.AddThemeConstantOverride("separation",1);
        scroll.AddChild(tabs);
        toolbar.AddChild(scroll);
        toolbar.AddChild(AddViewButton(id));
        header.AddChild(toolbar);
        header.MoveChild(toolbar,0);
        var grip=new Control {Name="HudHeaderGrip",CustomMinimumSize=new Vector2(20,0),SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
            MouseFilter=Control.MouseFilterEnum.Pass,MouseDefaultCursorShape=Control.CursorShape.Move};
        header.AddChild(grip);
        header.MoveChild(grip,hudSorts[id].GetIndex());
        panes.Add(id,new(root,header,placement,tabs,toolbar,scroll,grip,body));
        var collapse=new Button {Name="CollapseHud",Text="−",Flat=true,FocusMode=Control.FocusModeEnum.None,
            CustomMinimumSize=new Vector2(24,24),ThemeTypeVariation="HudHeaderAction",
            MouseDefaultCursorShape=Control.CursorShape.PointingHand};
        header.AddChild(collapse);
        header.MoveChild(collapse,header.GetChildCount()-2);
        collapse.Pressed+=()=>ToggleHudCollapse(id);
        collapseButtons.Add(id,collapse);
        placement.CanZoom=()=>draggingTab==null;
        placement.OpenSettings=hovered=>OpenPaneSettingsAt(id,hovered);
        placement.LayerStep=step=>StepHudLayer(Group(id),step);
        placement.DragStarted=()=>{ClearDragFeedback();BeginConnectedDrag(id);};
        placement.DragFinished=FinishLayerDrag;
        placement.DragCanceled=()=>{FinishLayerDrag();EndConnectedDrag(false);ClearDropPreview();};
        placement.Snap=pos=>SnapHud(id,pos);
        placement.GroupPosition=size=>
        {
            var group=Group(id);
            if(group.X is not {} x || group.Y is not {} y)return null;
            var room=(size-root.Size*root.Scale).Max(Vector2.Zero);
            return new Vector2(group.ScreenEdgeX<0?0:group.ScreenEdgeX>0?room.X:x*size.X,
                group.ScreenEdgeY<0?0:group.ScreenEdgeY>0?room.Y:y*size.Y);
        };
        placement.Dropped=(pointer,pos)=>
        {
            MoveConnectedDrag(pos);
            CommitConnectedDrag();
            var source=Group(id);
            if(placement.AllowsDocking && WholeWindowDrop(pointer,id) is {} drop)
            {
                var target=Group(drop.Pane);
                RememberPosition(target,panes[drop.Pane].Root.Position);
                foreach(var child in overlay.preferences.Hud.Groups.Where(g=>DockParent(g)==source).ToArray())
                    ConnectGroup(child,target,child.DockSide);
                foreach(var tab in source.Tabs.ToArray())overlay.preferences.Hud.MoveTab(tab,target,drop.Before);
                target.Selected=id;
            }
            else
            {
                RememberPosition(source,root.Position);
                var room=(overlay.tree.Root.GetVisibleRect().Size-root.Size*root.Scale).Max(Vector2.Zero);
                source.ScreenEdgeX=placement.AllowsDocking && overlay.preferences.Hud.Snap?ScreenEdge(root.Position.X,room.X):0;
                source.ScreenEdgeY=placement.AllowsDocking && overlay.preferences.Hud.Snap?ScreenEdge(root.Position.Y,room.Y):0;
                if(placement.AllowsDocking)AttachSnappedGroup(source);

            }
            EndConnectedDrag(true);
            ClearDropPreview();
            SaveLayout();
        };
        placement.Reset=()=>
        {
            if(id==HudWindow.Hands){overlay.Roster.DockHands();return;}
            var group=Group(id);DetachGroup(group);group.X=group.Y=null;group.ScreenEdgeX=group.ScreenEdgeY=0;SaveLayout();
        };
    }

    private bool Available(HudWindow id)=>hudInRun && (hudMultiplayer || id!=HudWindow.Hands && !Metric(id).TeamOnly());
    internal bool ShowsPane(HudWindow id)=>activePanes.GetValueOrDefault(id);

    internal void UpdateHudAvailability(bool inRun)
    {
        var battle=HudRankings.CurrentOrLastBattle();
        bool team=(RunManager.Instance.DebugOnlyGetState()?.Players.Count??battle?.Players.Count??0)>1;
        bool combat=Game.GameCapture.InCombat;
        if(!hudTabsDirty && hudInRun==inRun && hudBattle==battle && hudMultiplayer==team && hudCombat==combat)return;
        hudBattle=battle;hudInRun=inRun;hudMultiplayer=team;hudCombat=combat;
        hudTabsDirty=true;
        int activeGroups=0;
        foreach(var group in overlay.preferences.Hud.Groups)
        {
            var active=overlay.preferences.Hud.Active(group,Available);
            if(active!=null)activeGroups++;
            foreach(var id in group.Tabs)
            {
                bool show=active==id;
                activePanes[id]=show;
            }
        }
        RebuildHudConnections(activeGroups);
    }

    internal void InvalidateHud()
    {
        overlay.LiveCards.deckLayoutDirty=true;
        overlay.Rankings.InvalidateRefresh();
        nextPlayerOrderRefresh=0;
        overlay.Roster.InvalidateRefresh();
        foreach(var pane in overlay.Rankings.metrics.Values)pane.Revision=-1;
    }

    internal void SaveLayout()
    {
        hudTabsDirty=hudOrderDirty=true;
        InvalidateHud();
        ModRuntime.SavePreferences(overlay.preferences);
    }

    internal void ToggleAllHudWindows()
    {
        overlay.preferences.Hud.ToggleAll();
        FinishSwitches();
    }

    internal void ToggleCategory(HudCategory category,bool enabled)
    {
        foreach(var group in overlay.preferences.Hud.Groups)
            if(group.X==null && group.Tabs.Any(id=>overlay.preferences.Hud.Category(id)==category) &&
                VisibleMember(group) is {} old)RememberPosition(group,panes[old].Root.Position);
        overlay.preferences.Hud.SetCategory(category,enabled);
        FinishSwitches();
    }

    private void FinishSwitches()
    {
        overlay.preferences.ShowDamageWindow=overlay.preferences.Hud.IsEnabled(HudCategory.Combat);
        overlay.preferences.ShowDeckWindow=overlay.preferences.Hud.IsEnabled(HudCategory.Cards);
        overlay.preferences.ShowStatusWindow=overlay.preferences.Hud.IsEnabled(HudCategory.Team);
        overlay.preferences.ShowAllyHands=overlay.preferences.Hud.Panes[HudWindow.Hands].Enabled;
        foreach(var key in paneSwitches.Keys)UpdatePaneSwitch(key);
        if(overlay.page==Page.Settings)overlay.refreshRequested=true;
        SaveLayout();
    }

    internal void UpdatePaneSwitch(HudWindow id)
    {
        if(!paneSwitches.TryGetValue(id,out var button))return;
        var category=overlay.preferences.Hud.Category(id);
        bool enabled=overlay.preferences.Hud.IsEnabled(category);
        string name=CategoryName(category);
        button.Icon=id==HudWindow.Damage?RankingIcon(HudMetric.Damage):PaneIcon(id);
        button.Text=button.Icon==null?name:"";
        button.SetPressedNoSignal(enabled);
        button.AccessibilityName=ModText.Get(enabled?"hud.closeWindow":"hud.openWindow",name);
        ReportHints.Set(button,button.AccessibilityName);
    }

    internal void ChangePaneVisibility(HudWindow id,bool enabled)
    {
        var group=Group(id);
        if(group.Tabs.Count>1 && group.X==null && VisibleMember(group) is {} old)
            RememberPosition(group,panes[old].Root.Position);
        overlay.preferences.Hud.Panes[id].Enabled=enabled;
        overlay.preferences.Hud.HiddenTabs.Remove(id);
        if(enabled)group.Selected=id;
        FinishSwitches();
    }

    internal HudWindow? VisibleMember(HudGroup group)
    {
        foreach(var id in group.Tabs)
            if(panes.TryGetValue(id,out var pane) && pane.Root.IsVisibleInTree())return id;
        return null;
    }

    private void RememberPosition(HudGroup group,Vector2 point)
    {
        var size=overlay.tree.Root.GetVisibleRect().Size;
        if(size.X<=0 || size.Y<=0)return;
        group.X=point.X/size.X;
        group.Y=point.Y/size.Y;
    }

    private void SelectPane(HudWindow id)
    {
        var group=Group(id);
        if(group.Selected==id)return;
        if(VisibleMember(group) is {} current)RememberPosition(group,panes[current].Root.Position);
        group.Selected=id;
        SaveLayout();
    }

    private bool OpenPaneSettingsAt(HudWindow id,Control hovered)
    {
        if(draggingTab!=null || panes.Values.Any(p=>p.Placement.Dragging))return false;
        for(Node? node=hovered;node!=null && node!=panes[id].Root;node=node.GetParent())
        {
            if(node==overlay.Roster.allyHandToggle){overlay.Settings.OpenHudSettings(HudWindow.Hands);return true;}
            if(node.HasMeta("pane_id")){overlay.Settings.OpenHudSettings((HudWindow)node.GetMeta("pane_id").AsInt32());return true;}
            // Sort, close and avatar buttons retain their own input behavior.
            if(node is BaseButton)return false;
            if(node==panes[id].Header){overlay.Settings.OpenHudSettings(id);return true;}
        }
        return false;
    }

    private HudGroup[] LayerPeers(HudGroup group)=>overlay.preferences.Hud.Groups
        .Where(g=>g.Pinned==group.Pinned && (g==group || VisibleMember(g)!=null)).ToArray();

    private void StepHudLayer(HudGroup group,int step)
    {
        var peers=LayerPeers(group);
        int current=Array.IndexOf(peers,group);
        int next=Math.Clamp(current+step,0,peers.Length-1);
        if(next!=current)
        {
            MoveHudLayer(group,peers[next],step>0,save:false);
            layerDragChanged=true;
        }
        layerOrderHint.Text=ModText.Get("hud.layerPreview",next+1,peers.Length);
        layerOrderHint.ResetSize();
        layerOrderHint.Show();
    }

    internal void MoveHudLayer(HudGroup group,HudGroup neighbor,bool forward,bool save=true)
    {
        if(group==neighbor || group.Pinned!=neighbor.Pinned)return;
        var groups=overlay.preferences.Hud.Groups;
        if(!groups.Contains(group) || !groups.Contains(neighbor))return;
        groups.Remove(group);
        groups.Insert(groups.IndexOf(neighbor)+(forward?1:0),group);
        hudOrderDirty=true;
        if(save)ModRuntime.SavePreferences(overlay.preferences);
    }

    private void FinishLayerDrag()
    {
        if(layerDragChanged)ModRuntime.SavePreferences(overlay.preferences);
        layerDragChanged=false;
        layerOrderHint.Hide();
    }

    private TabDrop? DropTarget(Vector2 pos,HudWindow source,bool tabDrag)
    {
        if(source==HudWindow.Hands && overlay.Roster.statusWindow.IsVisibleInTree() && overlay.Roster.statusWindow.GetGlobalRect().HasPoint(pos))
        {
            var bounds=overlay.Roster.statusPanel.GetGlobalRect();
            return new(HudWindow.Status,null,new Rect2(bounds.End.X-3,bounds.Position.Y,3,bounds.Size.Y));
        }
        foreach(var (id,pane) in panes.OrderByDescending(kv=>kv.Value.Root.GetIndex()))
        {
            if(!pane.Root.IsVisibleInTree() || !tabDrag && ConnectedGroups(Group(source)).Contains(Group(id)))continue;
            var strip=pane.TabScroll.GetGlobalRect();
            if(strip.HasPoint(pos) || pane.Header.GetGlobalRect().HasPoint(pos))
            {
                var buttons=pane.Tabs.GetChildren().OfType<Button>().ToArray();
                if(buttons.Length==0)return null;
                var next=strip.HasPoint(pos)?buttons.FirstOrDefault(b=>ReportTabReorder.BeforeCenter(pos.X,b.GetGlobalRect())):null;
                float x=next?.GetGlobalRect().Position.X??buttons.Last().GetGlobalRect().End.X;
                HudWindow? before=next==null?null:(HudWindow)next.GetMeta("pane_id").AsInt32();
                return new(id,before,ReportTabReorder.Marker(x,strip));
            }
            if(pane.Root.GetGlobalRect().HasPoint(pos))return null;
        }
        return null;
    }

    internal static void StylePaneIcon(Button button)
    {
        button.ExpandIcon=true;
        button.IconAlignment=HorizontalAlignment.Center;
        button.AddThemeConstantOverride("icon_max_width",22);
    }

    internal bool UpdateHudGroups(bool language)
    {
        if(language)
        {
            RefreshHudReadability();
            foreach(var id in panes.Keys)ApplyPaneOpacity(id);
        }
        if(hudTabsDirty || language)
        {
            foreach(var (id,pane) in panes)
            {
                ReportHints.Set(pane.Grip,ModText.Get("miniWindow.moveWindow"));
                HudRankings.ClearHudRows(pane.Tabs);
                var group=Group(id);
                foreach(var tab in group.Tabs.Where(t=>overlay.preferences.Hud.Panes[t].Enabled && Available(t) &&
                    !(t==HudWindow.Hands && id==HudWindow.Status)))
                {
                    var button=overlay.Navigation.ReportTab("HudTab"+tab,"",()=>SelectPane(tab),compact:true,iconOnly:true,persistent:false);
                    button.MouseDefaultCursorShape=Control.CursorShape.PointingHand;
                    button.Icon=PaneIcon(tab);
                    button.AccessibilityName=TabTitle(tab);
                    var repeats=group.Tabs.Where(t=>Metric(t)==Metric(tab) && overlay.preferences.Hud.Panes[t].Enabled && Available(t)).ToList();
                    if(button.Icon==null)button.Text=ViewTitle(tab);
                    else if(Metric(tab)!=HudMetric.None && repeats.Count>1)
                    {
                        var round=overlay.preferences.Hud.Panes[tab].Round;
                        button.Text=repeats.Count(t=>overlay.preferences.Hud.Panes[t].Round==round)>1?
                            "#"+(repeats.IndexOf(tab)+1):RangeTitle(round);
                        button.AddThemeFontSizeOverride("font_size",14);
                    }
                    StylePaneIcon(button);
                    button.SetMeta("pane_id",(int)tab);
                    button.SetPressedNoSignal(tab==id);
                    ReportHints.Set(button,button.AccessibilityName);
                    pane.Tabs.AddChild(button);
                    HudOpacity.ApplyButton(button,overlay.preferences.Hud.Panes[id].Background);
                    button.GuiInput+=input=>TabInput(tab,button,input);
                }
                RefreshViewChoices(id);
                pane.Tabs.Visible=pane.Tabs.GetChildCount()>0;
                bool wrap=pane.Tabs.GetChildCount()>1;
                var tabHost=wrap?(id==HudWindow.Status?overlay.Roster.statusScroll.GetParent<Control>():pane.Header.GetParent<Control>()):pane.Header;
                if(pane.Toolbar.GetParent()!=tabHost)
                {
                    pane.Toolbar.Reparent(tabHost,false);
                    tabHost.MoveChild(pane.Toolbar,wrap?(id==HudWindow.Status?overlay.Roster.statusTopRow.GetIndex():pane.Header.GetIndex())+1:0);
                }
                var width=pane.Tabs.GetCombinedMinimumSize().X;
                pane.TabScroll.HorizontalScrollMode=width>192?ScrollContainer.ScrollMode.Auto:ScrollContainer.ScrollMode.Disabled;
                pane.TabScroll.CustomMinimumSize=new(Math.Min(width,192),0);
                pane.TabScroll.SizeFlagsHorizontal=width>192?Control.SizeFlags.ExpandFill:Control.SizeFlags.ShrinkBegin;
            }
            hudTabsDirty=false;
        }
        if(hudOrderDirty)
        {
            var windows=overlay.preferences.Hud.Groups.OrderBy(g=>g.Pinned).SelectMany(g=>g.Tabs).Select(id=>panes[id].Root).ToArray();
            int slot=windows.Min(w=>w.GetIndex());
            foreach(var root in windows)overlay.layer.MoveChild(root,slot++);
            hudOrderDirty=false;
        }
        foreach(var (id,pane) in panes)
        {
            if(!pane.Root.Visible || !pane.Placement.Dragging)continue;
            if(pane.Placement.AllowsDocking)PreviewTarget(pane.Placement.Pointer,id,null);
            else ClearDropPreview();
            if(layerOrderHint.Visible)
                layerOrderHint.Position=(pane.Placement.Pointer+new Vector2(16,20)).Clamp(Vector2.Zero,
                    (overlay.tree.Root.GetVisibleRect().Size-layerOrderHint.Size).Max(Vector2.Zero));
            return true;
        }
        if(draggingTab==null)ClearDropPreview();
        return draggingTab!=null;
    }

    private void ClearDropPreview()
    {
        dropPreview.Hide();dropOutline.Hide();
        ClearDragFeedback();
    }

    private void PreviewTarget(Vector2 pos,HudWindow id,Button? tab)
    {
        bool floating=tab!=null;
        var target=Input.IsKeyPressed(Key.Alt)?null:floating?DropTarget(pos,id,true):WholeWindowDrop(pos,id);
        dropOutline.Visible=target.HasValue;
        if(target is {} drop)
        {
            var rect=drop.Marker;
            dropOutline.Position=rect.Position;
            dropOutline.Size=rect.Size;
        }
        dropPreview.Visible=target!=null || floating;
        if(!dropPreview.Visible)return;
        var source=tab??panes[id].Tabs.GetNodeOrNull<Button>("HudTab"+id);
        dropPreview.Icon=source?.Icon;
        dropPreview.Scale=source?.GetGlobalTransform().Scale??Vector2.One;
        dropPreview.ResetSize();
        var bounds=overlay.tree.Root.GetVisibleRect();
        var size=dropPreview.Size*dropPreview.Scale;
        // The arrow points toward its upper-left corner. Keep the icon beyond its tip.
        var point=pos-size-new Vector2(8,8);
        if(point.X<bounds.Position.X)point.X=pos.X+8;
        if(point.Y<bounds.Position.Y)point.Y=pos.Y+8;
        if(point.X>pos.X && point.Y>pos.Y)point.X=pos.X+40;
        dropPreview.Position=point.Clamp(bounds.Position,(bounds.End-size).Max(bounds.Position));
    }

    internal void TabInput(HudWindow id,Button button,InputEvent input)
    {
        if(input is not InputEventMouse mouse)return;
        var point=mouse.GlobalPosition;
        if(input is InputEventMouseButton {ButtonIndex:MouseButton.Left,Pressed:true})
        {tabStart=point;draggingTab=id;return;}
        if(draggingTab!=id)return;
        bool moved=point.DistanceTo(tabStart)>7;
        if(input is InputEventMouseMotion && moved)PreviewTarget(point,id,button);
        if(input is not InputEventMouseButton {ButtonIndex:MouseButton.Left,Pressed:false})return;
        draggingTab=null;
        ClearDropPreview();
        if(!moved)return;
        if(id==HudWindow.Hands)
        {
            overlay.preferences.Hud.Panes[id].Enabled=true;
            overlay.preferences.ShowAllyHands=true;
        }
        HudGroup? target=null;
        var drop=Input.IsKeyPressed(Key.Alt)?null:DropTarget(point,id,true);
        if(drop is {} slot)
        {
            target=Group(slot.Pane);
            RememberPosition(target,panes[slot.Pane].Root.Position);
        }
        var group=overlay.preferences.Hud.MoveTab(id,target,drop?.Before);
        if(target==null)
        {
            DetachGroup(group);
            group.ScreenEdgeX=group.ScreenEdgeY=0;
            RememberPosition(group,point-new Vector2(18,12));
        }
        SaveLayout();
        button.AcceptEvent();
    }

    internal void ApplyPaneOpacity(HudWindow id)
    {
        if(!panes.TryGetValue(id,out var pane) || !pane.Root.IsInsideTree())return;
        float value=overlay.preferences.Hud.Panes[id].Background;
        var theme=HudPaneTheme(id,value);
        if(pane.Root.Theme!=theme)pane.Root.Theme=theme;
        if(pane.Root is HudFrame root)root.SetOpacity(value);
        foreach(var button in pane.Root.FindChildren("*","BaseButton",true,false).OfType<BaseButton>())
            HudOpacity.ApplyButton(button,value);
        if(id==HudWindow.Status)overlay.Roster.statusPanel.SetOpacity(value);
        if(id is HudWindow.Status or HudWindow.Hands)
            foreach(var row in overlay.Roster.statusPlayers)row.SetOpacity(id,value,theme);
    }
}
