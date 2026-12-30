using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed class RouteNavigation(CombatReportOverlay overlay)
{
    internal void ResetReport()
    {
        pinnedStop=centeredStop=rangeAnchor=null;
        if(overlay.scope==Scope.Rooms)overlay.scope=Scope.Floor;
        selectedEncounterGroup=null;
        browsedFilterAct=null;
        routeStructure=null;
    }

    internal sealed record RouteStop(string Id, RouteNodeReport Node, RouteRoomReport Room, string BattleId);
    internal ReportNavigationStrip routeNavigation=null!;
    internal PanelContainer routeStrip=>routeNavigation.Root;
    private readonly VBoxContainer actSwitch=new() { Name="RouteActs",SizeFlagsVertical=Control.SizeFlags.ShrinkCenter };
    private readonly OptionButton encounterActPicker=ReportSortPicker.Create("ActFilterPicker");
    private readonly Label actLabel=new() {HorizontalAlignment=HorizontalAlignment.Center};
    private readonly HBoxContainer actTabs=new() {Alignment=BoxContainer.AlignmentMode.Center};
    private readonly List<int> routeActs=new();
    private int routeNodeWidth;
    private string? routeDetails;
    private int displayedRouteAct;
    private readonly Dictionary<string,Texture2D?> routeIcons = new();
    private readonly Dictionary<string,Button> routeButtons = new();
    internal sealed record EncounterSelection(int Act,string[] Kinds)
    {
        internal string Caption => string.Join(" + ",Kinds.Select(GameLabels.EncounterClass));
    }
    internal EncounterSelection? selectedEncounterGroup;
    internal EncounterRange? encounterRange;
    private readonly Dictionary<string,Button> encounterButtons=new(StringComparer.Ordinal);
    private Dictionary<EncounterGroup,EncounterRange> encounterBattles=new();
    private static readonly string[] EncounterKinds=["weak","strong","elite","boss"];
    internal readonly HBoxContainer encounterFilterRow=new() {Name="ActEncounterFilters",Alignment=BoxContainer.AlignmentMode.End};
    internal readonly HFlowContainer encounterFilters=new() {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
    internal int? browsedFilterAct;
    internal int shownFilterAct;
    internal bool GroupSelected => overlay.scope==Scope.Act && selectedEncounterGroup!=null;
    internal bool ActSelected => overlay.scope==Scope.Act && selectedEncounterGroup==null;
    internal bool AggregateRange => overlay.scope!=Scope.Floor;
    internal List<RouteStop> stops = new();
    internal List<RouteStop> scopedStops = new();
    internal string? rangeAnchor;
    internal string RangeCaption => scopedStops[0].Node.Floor==scopedStops[^1].Node.Floor
        ?FloorText(scopedStops[0].Node.Floor)
        :ModText.Get("route.roomRange",scopedStops[0].Node.Floor,scopedStops[^1].Node.Floor);
    internal string? pinnedStop;
    private string? centeredStop,routeStructure,routeLanguage;
    internal void InvalidateLayout()=>routeStructure=null;
    internal bool followRoomOnOpen;
    private (string Run,string Stop)? lastLiveOpening;

    internal static string ActText(int act)=>ModText.Get("route.actName",act);
    internal static string FloorText(int floor) => GameLabels.Floor(floor);
    internal static string RoomName(string kind) => kind switch
    {
        "Unknown" => GameLabels.NativeTerm("map", "LEGEND_UNKNOWN.title"),
        "Monster" => GameLabels.NativeTerm("map", "LEGEND_ENEMY.hoverTip.title"),
        "Elite" => GameLabels.NativeTerm("map", "LEGEND_ELITE.hoverTip.title"),
        "Boss" => GameLabels.NativeTerm("map", "LEGEND_BOSS.hoverTip.title"),
        "Ancient" => GameLabels.NativeTerm("map", "LEGEND_ANCIENT.hoverTip.title"),
        "Treasure" => GameLabels.NativeTerm("map", "LEGEND_TREASURE.hoverTip.title"),
        "Shop" => GameLabels.NativeTerm("map", "LEGEND_MERCHANT.hoverTip.title"),
        "Event" => GameLabels.NativeTerm("map", "EVENT.title"),
        "RestSite" => GameLabels.NativeTerm("map", "LEGEND_REST.hoverTip.title"),
        "Map" => GameLabels.NativeTerm("map", "LEGEND_MAP.hoverTip.title"), _ => ModText.Get("route.room")
    };

    internal static string RoomTitle(RouteStop stop)
    {
        string name=GameLabels.ArchivedRoomName(stop.Room);
        if(name.Length>0) return name;
        return RoomName(stop.Node.MapType=="Ancient" ? "Ancient" : stop.Room.RoomType);
    }

    internal static string RouteCaption(RouteStop stop) =>
        ActText(stop.Node.Act)+"    "+FloorText(stop.Node.Floor)+"    "+RoomTitle(stop);

    internal static string MapEnemies(RouteRoomReport room) => string.Join("    ",MapEnemyNames(room));

    internal static IEnumerable<string> MapEnemyNames(RouteRoomReport room)
    {
        var names=room.MonsterIds.Select(id=>ModelLabel("MONSTER",id,id)).ToList();
        var seen=new Dictionary<string,int>();
        return names.Select(name=>
        {
            seen[name]=seen.GetValueOrDefault(name)+1;
            string label=names.Count(n=>n==name)>1?name+" "+seen[name]:name;
            return EnemyVitalsText.Missing(label);
        });
    }

    internal void InitializeRouteStrip()
    {
        routeNavigation=new ReportNavigationStrip("RouteStrip",actSwitch);
        overlay.BindTheme(()=>routeNavigation.SetBackground(Plate(ReportPalette.Route,ReportPalette.Rule,5)));
        routeNavigation.Scroll.Resized+=()=>
        {
            if(!routeStrip.Visible)return;
            if(RouteWidth(routeButtons.Count)!=routeNodeWidth)overlay.refreshRequested=true;
            else if(centeredStop!=null)RevealRouteStop(centeredStop);
        };
        actSwitch.AddThemeConstantOverride("separation",0);
        actTabs.AddThemeConstantOverride("separation",1);
        actSwitch.AddChild(actLabel);
        actSwitch.AddChild(actTabs);
        actSwitch.AddChild(encounterActPicker);
        actLabel.AddThemeFontSizeOverride("font_size",17);
        encounterActPicker.AddThemeFontSizeOverride("font_size",18);
        encounterActPicker.FitToLongestItem=true;
        encounterActPicker.GetPopup().Theme=overlay.reportTheme;
        encounterActPicker.ItemSelected+=i=>BrowseAct(routeActs[(int)i]);
        overlay.body.AddChild(routeStrip);
    }

    private void BrowseAct(int act)
    {
        if(overlay.scope==Scope.Run)
        {
            browsedFilterAct=act;
            overlay.refreshRequested=true;
        }
        else SelectRouteAct(act);
    }

    private void BuildActSwitch(List<RouteStop> rooms)
    {
        routeActs.Clear();
        routeActs.AddRange(rooms.Select(s=>s.Node.Act).Where(a=>a>0).Distinct().Order());
        encounterActPicker.Clear();
        HudRankings.ClearHudRows(actTabs);
        foreach(int number in routeActs)
        {
            string caption=ActText(number);
            encounterActPicker.AddItem(caption,number);
            if(routeActs.Count is <2 or >4)continue;
            string numeral=number switch {1=>"I",2=>"II",3=>"III",4=>"IV",_=>N(number)};
            var tab=overlay.Navigation.ReportTab("RouteAct"+number,numeral,()=>BrowseAct(number),compact:true,filter:true,persistent:false,iconOnly:true);
            tab.CustomMinimumSize=new(28,30);
            tab.AccessibilityName=caption;
            ReportHints.Set(tab,caption);
            actTabs.AddChild(tab);
        }
    }

    private void ShowActSwitch(int act)
    {
        actSwitch.Visible=routeActs.Count>1;
        actLabel.Text=ActText(act);
        actLabel.Visible=actTabs.Visible=routeActs.Count<=4;
        encounterActPicker.Visible=routeActs.Count>4;
        for(int i=0;i<actTabs.GetChildCount();i++)actTabs.GetChild<Button>(i).SetPressedNoSignal(routeActs[i]==act);
    }

    private int RouteWidth(int count)=>
        Math.Clamp((int)((routeNavigation.Scroll.Size.X+12)/Math.Max(1,count))-12,78,136);

    internal void SelectRouteAct(int act)
    {
        browsedFilterAct=act;
        if(GroupSelected)selectedEncounterGroup=selectedEncounterGroup! with {Act=act};
        overlay.scope=Scope.Act;
        overlay.Contribution.selectedHit=0;
        overlay.showUnplayedCard=false;
        overlay.resetScroll=overlay.refreshRequested=true;
    }

    internal void SelectStop(string id,bool extend=false)
    {
        if(!extend && overlay.scope==Scope.Floor && id==(pinnedStop??stops.LastOrDefault()?.Id))
        {
            pinnedStop=id;
            return;
        }
        string? anchor=overlay.scope==Scope.Rooms?rangeAnchor:overlay.scope==Scope.Floor?pinnedStop??stops.LastOrDefault()?.Id:null;
        SetRoomRange(id,extend && anchor!=id && stops.Any(s=>s.Id==anchor && s.Node.Act==displayedRouteAct)?anchor:null);
        overlay.resetScroll=overlay.refreshRequested=true;
    }

    private void SetRoomRange(string id,string? anchor)
    {
        rangeAnchor=anchor;
        pinnedStop=id;
        selectedEncounterGroup=null;
        browsedFilterAct=null;
        overlay.scope=rangeAnchor==null?Scope.Floor:Scope.Rooms;
        overlay.Contribution.selectedHit=0;
        overlay.showUnplayedCard=false;
    }

    internal RouteStop? UpdateRouteStrip(IReadOnlyList<RouteNodeReport> route,List<BattleReport> battles)
    {
        var rooms = new List<RouteStop>();
        foreach(var node in route)
        {
            if(node.Rooms.Count==0)
                rooms.Add(new RouteStop(node.Id+"/pending",node,new RouteRoomReport {RoomType=node.MapType},""));
            for(int i=0;i<node.Rooms.Count;i++)
            {
                var room=node.Rooms[i];
                var key=node.Id+"/"+i;
                if(room.BattleIds.Count==0) rooms.Add(new RouteStop(key,node,room,""));
                else foreach(var battle in room.BattleIds) rooms.Add(new RouteStop(key+"/"+battle,node,room,battle));
            }
        }
        stops=rooms;
        encounterRange=null;
        // Compare the actual visit, not the room the player picked for review.
        // Only an ordinary reopen follows progress. Live refreshes and explicit
        // jumps from the HUD keep their own destination.
        if(followRoomOnOpen && rooms.Count>0)
        {
            followRoomOnOpen=false;
            if(!overlay.History.BrowsingHistory)
            {
                var visit=(ModRuntime.SelectedRunKey,rooms[^1].Id);
                if(lastLiveOpening!=visit)
                {
                    SetRoomRange(rooms[^1].Id,null);
                    centeredStop=null;
                    overlay.History.selectLatestFight=false;
                }
                lastLiveOpening=visit;
            }
        }
        if(overlay.History.selectLatestFight)
        {
            var fight=overlay.History.viewedArchive==null?HudRankings.CurrentOrLastBattle():null;
            pinnedStop=(fight==null?null:rooms.Find(s=>s.BattleId==fight.Id)?.Id)??rooms.LastOrDefault(s=>s.BattleId.Length>0)?.Id;
            if(pinnedStop==null && battles.Count==0)overlay.scope=Scope.Run;
            if(overlay.History.requestedFightPlayer is {} player)
            {
                if(overlay.scope==Scope.Run) overlay.selectedPlayer=player;
                else if(fight!=null && fight.Players.Any(p=>p.Id==player))
                {
                    overlay.Navigation.SelectPlayer(player);
                    foreach(var member in fight.Players)overlay.Overview.overviewFolds[member.Id]=member.Id==player;
                }
            }
            overlay.History.requestedFightPlayer=null;
            overlay.History.selectLatestFight=false;
        }
        routeStrip.Visible=rooms.Count>0;
        if(rooms.Count==0) {scopedStops=[];if(overlay.scope==Scope.Rooms)overlay.scope=Scope.Floor;selectedEncounterGroup=null;shownFilterAct=0;encounterFilters.Visible=false;return null;}
        if(selectedEncounterGroup!=null && !rooms.Any(s=>s.Node.Act==selectedEncounterGroup.Act))selectedEncounterGroup=null;
        var selection=rooms.Find(s=>s.Id==pinnedStop);
        if(selection==null) { pinnedStop=null; selection=rooms[^1]; }
        string structure=string.Join("\n",rooms.Select(s=>s.Id+"|"+s.Node.MapType+"|"+s.Room.RoomType+"|"+s.Room.ModelId+"|"+s.Room.BattleKind))+
            string.Join("\n",battles.Select(b=>b.Id+"|"+b.EncounterId+"|"+b.BattleKind));
        bool routeChanged=routeStructure!=structure || routeLanguage!=overlay.previousLanguage;
        if(routeChanged)
        {
            encounterBattles=RunRoute.GroupEncounters(route,battles,GameLabels.ClassifyEncounter);
            routeStructure=structure;
            routeLanguage=overlay.previousLanguage;
            BuildActSwitch(rooms);
            routeDetails=null;
        }
        UpdateEncounterFilters(selection.Node.Act);
        if(GroupSelected)
        {
            encounterRange=new();
            foreach(var kind in selectedEncounterGroup!.Kinds)
                if(encounterBattles.TryGetValue(new(shownFilterAct,kind),out var part))
                {
                    encounterRange.BattleIds.UnionWith(part.BattleIds);
                    encounterRange.RouteOnly+=part.RouteOnly;
                }
        }
        int act=shownFilterAct>0?shownFilterAct:selection.Node.Act;
        var actRooms=rooms.Where(s=>s.Node.Act==act).ToList();
        // Re-resolve the endpoint IDs against the current route after a live refresh or reload.
        if(overlay.scope==Scope.Rooms)
        {
            int from=actRooms.FindIndex(s=>s.Id==rangeAnchor),to=actRooms.FindIndex(s=>s.Id==pinnedStop);
            if(from>=0 && to>=0)scopedStops=actRooms.GetRange(Math.Min(from,to),Math.Abs(to-from)+1);
            else overlay.scope=Scope.Floor;
        }
        if(overlay.scope!=Scope.Rooms)
        {
            rangeAnchor=null;
            scopedStops=overlay.scope switch {
                Scope.Run=>rooms,
                Scope.Act when selectedEncounterGroup is {} group=>actRooms.Where(s=>s.BattleId.Length>0
                    ?encounterRange!.BattleIds.Contains(s.BattleId)
                    :CombatStop(s) && group.Kinds.Contains(s.Room.BattleKind.Length>0?s.Room.BattleKind:GameLabels.ClassifyEncounter(s.Room.RoomType,s.Room.ModelId))).ToList(),
                Scope.Act=>actRooms,
                _=>[selection]
            };
        }
        return selection;
    }

    internal void DrawRouteStops(RouteStop selection)
    {
        int act=shownFilterAct>0?shownFilterAct:selection.Node.Act;
        var actRooms=stops.Where(s=>s.Node.Act==act).ToList();
        if(actRooms.Count==0)return;
        ShowActSwitch(act);
        int width=RouteWidth(actRooms.Count);
        var labels=actRooms.ToDictionary(s=>s.Id,RouteLabel);
        string details=string.Join("\n",labels.Values);
        bool rebuild=displayedRouteAct!=act || width!=routeNodeWidth || routeDetails!=details;
        if(rebuild)
        {
            displayedRouteAct=act;
            routeNodeWidth=width;
            routeDetails=details;
            routeNavigation.ClearNodes();
            routeButtons.Clear();
            centeredStop=null;
            foreach(var stop in actRooms)
            {
                var b=MakeRouteButton(stop,width,labels[stop.Id]);
                routeNavigation.AddNode(b);
                routeButtons[stop.Id]=b;
            }
        }
        var highlighted=overlay.scope is Scope.Floor or Scope.Rooms || GroupSelected?scopedStops.Select(s=>s.Id).ToHashSet():null;
        foreach(var (id,button) in routeButtons)button.SetPressedNoSignal(highlighted?.Contains(id)==true);
        routeNavigation.UpdateConnections(overlay.scope==Scope.Rooms);
        var focusKey=GroupSelected && scopedStops.Count>0?scopedStops[0].Id:overlay.scope!=Scope.Act && selection.Node.Act==act?selection.Id:actRooms[0].Id;
        if(centeredStop!=focusKey)RevealRouteStop(focusKey);
    }

    private void RevealRouteStop(string key)
    {
        if(!routeButtons.TryGetValue(key,out var focused))return;
        centeredStop=key;
        Callable.From(()=>
        {
            if(centeredStop==key && GodotObject.IsInstanceValid(focused) && focused.IsInsideTree())
                routeNavigation.Scroll.EnsureControlVisible(focused);
        }).CallDeferred();
    }

    internal readonly VBoxContainer inlineMenu=new() {Name="InlineMenu",SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};

    internal VBoxContainer SubmenuHost(int minimumWidth)
    {
        if(overlay.ReportWidth<minimumWidth+(GameLabels.English?180:0))return overlay.content;
        inlineMenu.Visible=true;
        inlineMenu.CustomMinimumSize=new(minimumWidth-750,0);
        return inlineMenu;
    }

    internal void InitializeEncounterFilters()
    {
        overlay.body.AddChild(encounterFilterRow);
        encounterFilterRow.AddThemeConstantOverride("separation",12);
        encounterFilterRow.AddChild(inlineMenu);
        encounterFilterRow.AddChild(encounterFilters);
        encounterFilterRow.AddChild(overlay.scopeTabs);
        encounterFilters.AddThemeConstantOverride("h_separation",7);
        encounterFilters.AddThemeConstantOverride("v_separation",2);
        foreach(string kind in EncounterKinds)
        {
            var button=overlay.Navigation.ReportTab("","",()=>SelectEncounterGroup(shownFilterAct,kind,Godot.Input.IsKeyPressed(Key.Shift)),compact:true,filter:true);
            button.ExpandIcon=true;
            button.AddThemeConstantOverride("icon_max_width",24);
            button.CustomMinimumSize=new(66,36);
            button.Icon=ReportIcons.Metric(kind+"Monster");
            encounterFilters.AddChild(button);
            encounterButtons[kind]=button;
        }
    }

    private void SelectEncounterGroup(int act,string kind,bool extend)
    {
        var kinds=extend && GroupSelected && selectedEncounterGroup!.Act==act
            ?EncounterKinds.Where(k=>selectedEncounterGroup.Kinds.Contains(k) ^ (k==kind)).ToArray()
            :[kind];
        overlay.scope=Scope.Act;
        selectedEncounterGroup=kinds.Length>0?new(act,kinds):null;
        browsedFilterAct=act;
        overlay.showUnplayedCard=false;
        overlay.Contribution.selectedHit=0;
        overlay.resetScroll=overlay.refreshRequested=true;
    }

    private void UpdateEncounterFilters(int currentAct)
    {
        encounterFilters.Visible=encounterActPicker.ItemCount>0;
        if(!encounterFilters.Visible){shownFilterAct=0;return;}
        int act=selectedEncounterGroup?.Act??browsedFilterAct??currentAct;
        int index=encounterActPicker.GetItemIndex(act);
        if(index<0){index=0;act=encounterActPicker.GetItemId(0);}
        encounterActPicker.Select(index);
        shownFilterAct=act;
        foreach(var (kind,button) in encounterButtons)
        {
            var group=new EncounterGroup(act,kind);
            int count=encounterBattles.GetValueOrDefault(group)?.Count??0;
            string caption=GameLabels.EncounterClass(kind);
            button.Name="ActGroup_"+act+"_"+kind;
            string label=button.Icon==null?caption:"";
            button.Text=label.Length>0?label+" "+count:N(count);
            button.AccessibilityName=caption+" "+count;
            button.SetMeta("route_act",act);
            button.SetMeta("aggregate_kind",kind);
            button.SetMeta("battle_count",count);
            button.SetPressedNoSignal(GroupSelected && selectedEncounterGroup!.Kinds.Contains(kind));
            ReportHints.Set(button,ActText(act)+"  "+caption+"\n"+ModText.Get("route.multiHint"));
        }
    }

    private static bool IsBossStop(RouteStop stop) => stop.Room.RoomType=="Boss" || stop.Room.BattleKind=="boss" ||
        stop.Room.RoomType=="Unassigned" && stop.Node.MapType=="Boss";

    internal static bool CombatStop(RouteStop stop) => stop.BattleId.Length>0 || RunRoute.CombatRoom(stop.Room) ||
        stop.Room.ModelId.StartsWith("ENCOUNTER.",StringComparison.Ordinal);

    internal void DrawActActivities(VBoxContainer host,List<RouteStop> activities)
    {
        if(activities.Count==0)return;
        overlay.Section(host,"actActivities",ModText.Get("route.nonCombatRooms")+"  "+activities.Count,group=>
        {
            foreach(var stop in activities)
            {
                var row=ActionButton(FloorText(stop.Node.Floor)+"    "+RoomTitle(stop),()=>SelectStop(stop.Id));
                row.Alignment=HorizontalAlignment.Left;
                row.Icon=RouteIcon(stop);
                row.ExpandIcon=true;
                row.AddThemeConstantOverride("icon_max_width",26);
                row.SetMeta("act_room",stop.Id);
                group.AddChild(row);
            }
        },defaultOpen:false);
    }

    private Texture2D? RouteIcon(RouteStop stop)
    {
        bool ancient=stop.Node.MapType=="Ancient" && stop.Room.RoomType=="Event";
        if(IsBossStop(stop) || ancient)
        {
            string id=stop.Room.ModelId;
            if(string.IsNullOrWhiteSpace(id))return RouteRoomIcon(ancient?"Event":"Elite");
            var model=new ModelId(ancient?"EVENT":"ENCOUNTER",id[(id.LastIndexOf('.')+1)..]);
            string? path=ImageHelper.GetRoomIconPath(ancient?MapPointType.Ancient:MapPointType.Boss,
                ancient?RoomType.Event:RoomType.Boss,model);
            if(string.IsNullOrEmpty(path))return null;
            return RouteTexture(path)??(ancient?RouteRoomIcon("Event"):null);
        }
        string type=stop.Node.MapType=="Ancient" ? "Ancient" :
            stop.Room.RoomType=="Unassigned" && stop.BattleId.Length>0 ? "Monster" : stop.Room.RoomType;
        if(stop.Node.MapType=="Unknown" && Enum.TryParse<RoomType>(type,out var room) &&
            room is RoomType.Monster or RoomType.Elite or RoomType.Shop or RoomType.Treasure)
        {
            var path=ImageHelper.GetRoomIconPath(MapPointType.Unknown,room,null);
            if(!string.IsNullOrEmpty(path) && RouteTexture(path) is {} revealed)return revealed;
        }
        return RouteRoomIcon(type);
    }

    private Texture2D? RouteRoomIcon(string type)
    {
        string icon=type switch {"Treasure"=>"treasure","Shop"=>"shop","RestSite"=>"rest_site","Elite"=>"elite",
            "Monster"=>"monster",_=>"event"};
        return RouteTexture("res://images/ui/run_history/"+icon+".png");
    }

    private Texture2D? RouteTexture(string path)
    {
        if(!routeIcons.TryGetValue(path,out var image))
            routeIcons[path]=image=ResourceLoader.Exists(path)?GD.Load<Texture2D>(path):null;
        return image;
    }

    internal static void StyleRouteChoice(Button b)
    {
        b.AddThemeStyleboxOverride("normal",new StyleBoxEmpty());
        b.AddThemeStyleboxOverride("hover",Plate(ReportPalette.Paper,ReportPalette.Rule,6));
        var active=Plate(ReportPalette.Selected,ReportPalette.GoldLine,6);
        active.BorderWidthBottom=3;
        b.AddThemeStyleboxOverride("pressed",active);
        b.AddThemeStyleboxOverride("hover_pressed",active);
    }

    private string RouteLabel(RouteStop stop)
    {
        var room=stop.Room;
        if(overlay.selectedPlayer is {} player)
        {
            if(room.RoomType=="Treasure")
            {
                var reward=RouteRewards.ForTreasure(stop.Node,room).FirstOrDefault(r=>r.RecipientId==player &&
                    r.Status==RouteRewardStatus.Claimed && r.ModelId.StartsWith("RELIC.",StringComparison.Ordinal));
                if(reward!=null)return Name(reward.ModelId);
            }
            if(room.RoomType=="RestSite" && stop.Node.Players.Find(p=>p.PlayerId==player) is {} actor)
            {
                var option=RoomPage.RoomOptions(stop,actor).SelectMany(p=>p.Options).FirstOrDefault(o=>o.Selected);
                if(option!=null && GameLabels.Choice(option.Title) is {Length:>0} choice)return choice;
            }
            if(room.Shop?.Visitors.Find(v=>v.PlayerId==player)?.Purchases is {Count:>0} buys)
                return RoomName("Shop")+" ×"+buys.Count;
        }
        if(CombatStop(stop) && room.MonsterIds.Count>0 && room.MonsterIds.All(id=>id==room.MonsterIds[0]))
        {
            var enemy=ModelLabel("MONSTER",room.MonsterIds[0],"");
            if(enemy.Length>0)return enemy+(room.MonsterIds.Count>1?" ×"+room.MonsterIds.Count:"");
        }
        var label=RoomTitle(stop);
        if(CombatStop(stop) && label.StartsWith("一群",StringComparison.Ordinal) && label.Length>3)return label[2..];
        return label;
    }

    private Button MakeRouteButton(RouteStop stop,int width,string caption)
    {
        var b=ActionButton("",()=>SelectStop(stop.Id,Godot.Input.IsKeyPressed(Key.Shift)));
        b.ToggleMode=true;
        b.CustomMinimumSize=new Vector2(width,66);
        b.SetMeta("route_id",stop.Id); b.SetMeta("route_kind",stop.Room.RoomType);
        b.SetMeta("route_floor",stop.Node.Floor); b.SetMeta("route_battle",stop.BattleId);
        StyleRouteChoice(b);
        var group=new VBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore,Alignment=BoxContainer.AlignmentMode.Center};
        group.AddThemeConstantOverride("separation",0);
        b.AddChild(group);
        group.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var top=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore,Alignment=BoxContainer.AlignmentMode.Center};
        group.AddChild(top);
        top.AddChild(new TextureRect {Texture=RouteIcon(stop),CustomMinimumSize=new Vector2(33,33),
            MouseFilter=Control.MouseFilterEnum.Ignore,ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered});
        var floor=new Label {Text=N(stop.Node.Floor),MouseFilter=Control.MouseFilterEnum.Ignore};
        floor.AddThemeFontSizeOverride("font_size",18);
        top.AddChild(floor);
        var label=new Label {Text=caption,HorizontalAlignment=HorizontalAlignment.Center,ClipText=true,
            TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis,MouseFilter=Control.MouseFilterEnum.Ignore};
        label.AddThemeFontSizeOverride("font_size",caption.Length==5 && width<86?14:16);
        group.AddChild(label);
        b.AccessibilityName=RouteCaption(stop)+(RoomTitle(stop).Contains(caption,StringComparison.Ordinal)?"":"    "+caption);
        if(RoomTitle(stop)==caption)ReportHints.WhenClipped(b,label);
        else ReportHints.Set(b,b.AccessibilityName);
        return b;
    }
}
