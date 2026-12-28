using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using CombatStatistics.Application.Reports;

namespace CombatStatistics.UI;

// Values 0–7 are the stable keys in existing view.json files. Additional ranking
// tabs have their own persisted key, independent of the metric they display.
public enum HudWindow { Damage, Deck, Status, Assists, Cards, Block, Draw, Hands }
public enum HudCategory { Combat, Cards, Team }

public sealed class HudPaneOptions
{
    public HudMetric Metric { get; set; }
    public bool Enabled { get; set; }
    public float Background { get; set; }=1;
    public string Range { get; set; }="all";
    public int Count { get; set; }=3;
    public string Sort { get; set; }="";
    public int Round { get; set; }=-1;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public float? Zoom { get; set; }

    internal IEnumerable<T> Slice<T>(IEnumerable<T> sorted)=>Range switch
    {
        "first"=>sorted.Take(Math.Max(1,Count)),
        "last"=>sorted.TakeLast(Math.Max(1,Count)),
        _=>sorted
    };
}

public sealed class HudGroup
{
    public List<HudWindow> Tabs { get; set; }=[];
    public HudWindow Selected { get; set; }
    public float? X { get; set; }
    public float? Y { get; set; }
    public bool Pinned { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public HudWindow? DockParent { get; set; }
    public int DockSide { get; set; }
    public float DockOffset { get; set; }
    public int ScreenEdgeX { get; set; }
    public int ScreenEdgeY { get; set; }
    public bool Collapsed { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public bool? FollowCombat { get; set; }
    public float Zoom { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public float? Width { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public float? Height { get; set; }

    internal static float? Dimension(float? value)=>value is >0 && float.IsFinite(value.Value)?Math.Clamp(value.Value,1,4096):null;
}

public sealed class HudLayout
{
    public Dictionary<HudWindow,HudPaneOptions> Panes { get; set; }=[];
    // Groups are saved from back to front within each priority.
    public List<HudGroup> Groups { get; set; }=[];
    public List<HudWindow> RestorePanes { get; set; }=[];
    public List<HudWindow> HiddenTabs { get; set; }=[];
    public bool Snap { get; set; }=true;
    public int ScopeVersion { get; set; }

    internal void Initialize(OverlayPreferences old)
    {
        Panes??=[];
        Groups??=[];
        Groups.RemoveAll(g=>g?.Tabs==null);
        var referenced=Groups.SelectMany(g=>g.Tabs).ToHashSet();
        foreach(var (id,options) in Panes.ToArray())
        {
            if(!Enum.IsDefined(id) && ((int)id<8 || !referenced.Contains(id) || options==null ||
                !Enum.IsDefined(options.Metric) || options.Metric==HudMetric.None))Panes.Remove(id);
        }
        bool Valid(HudWindow id)=>Enum.IsDefined(id) || Panes.ContainsKey(id);
        RestorePanes=(RestorePanes??[]).Where(Valid).Distinct().ToList();
        HiddenTabs=(HiddenTabs??[]).Where(Valid).Distinct().ToList();
        bool fresh=Groups.Count==0 && old.DamageWindowPage=="";
        if(fresh)
        {
            Groups.Add(new HudGroup {Tabs=[HudWindow.Damage,HudWindow.Block,HudWindow.Assists,HudWindow.Draw],Selected=HudWindow.Damage});
            Groups.Add(new HudGroup {Tabs=[HudWindow.Deck,HudWindow.Cards],Selected=HudWindow.Deck});
            Groups.Add(new HudGroup {Tabs=[HudWindow.Status,HudWindow.Hands],Selected=HudWindow.Status});
        }
        else if(Groups.Count==0)
        {
            var initial=old.DamageWindowPage switch { "cards"=>HudWindow.Cards,"assists"=>HudWindow.Assists,_=>HudWindow.Damage };
            Groups.Add(new HudGroup {Tabs=[HudWindow.Damage,HudWindow.Assists,HudWindow.Cards],Selected=initial});
        }
        var seen=new HashSet<HudWindow>();
        foreach(var group in Groups)group.Tabs.RemoveAll(id=>!Valid(id) || !seen.Add(id));
        Groups.RemoveAll(g=>g.Tabs.Count==0);
        foreach(var id in Enum.GetValues<HudWindow>().Union(Panes.Keys).ToArray())
        {
            if(!seen.Contains(id))
            {
                if(id==HudWindow.Hands)Group(HudWindow.Status).Tabs.Add(id);
                else Groups.Add(new HudGroup {Tabs=[id],Selected=id});
                seen.Add(id);
            }
            if(!Panes.TryGetValue(id,out var opt) || opt==null)
                Panes[id]=opt=new HudPaneOptions {Round=!fresh && id is (HudWindow.Block or HudWindow.Draw)?-1:0,
                    Enabled=id switch {HudWindow.Deck=>old.ShowDeckWindow,HudWindow.Status=>old.ShowStatusWindow,HudWindow.Hands=>old.ShowAllyHands,
                        HudWindow.Cards when fresh=>old.ShowDeckWindow,HudWindow.Block when fresh=>old.ShowDamageWindow,
                        HudWindow.Damage or HudWindow.Cards or HudWindow.Assists=>old.ShowDamageWindow,_=>false}};
            var fallback=id switch
            {
                HudWindow.Damage=>HudMetric.Damage,HudWindow.Block=>HudMetric.Block,
                HudWindow.Cards=>HudMetric.CardDamage,HudWindow.Assists=>HudMetric.Assist,HudWindow.Draw=>HudMetric.Draw,
                _=>HudMetric.None
            };
            if(Enum.IsDefined(id) && (fallback==HudMetric.None || !Enum.IsDefined(opt.Metric) ||
                opt.Metric==HudMetric.None || opt.Metric.IsCard()!=fallback.IsCard()))
            {
                opt.Metric=fallback;
                if(!fresh && id is (HudWindow.Damage or HudWindow.Assists))
                    opt.Sort=old.PlayerSort=="native"?"native":"";
            }
            opt.Metric=opt.Metric.WindowMetric();
            opt.Background=float.IsFinite(opt.Background)?Math.Clamp(opt.Background,0,1):1;
            // Earlier damage pickers controlled only the personal summary. These rankings showed the whole battle.
            if(ScopeVersion==0 && id is (HudWindow.Damage or HudWindow.Cards or HudWindow.Assists))opt.Round=0;
            if(opt.Round==HudRanking.RunScope && !opt.Metric.SupportsRun())opt.Round=0;
            if(opt.Round<HudRanking.RunScope)opt.Round=-1;
            opt.Count=Math.Clamp(opt.Count,1,999);
        }
        foreach(var group in Groups)
        {
            // Initialize missing preferences once, including layouts saved before this option.
            group.FollowCombat??=group.Tabs.All(id=>id is HudWindow.Status or HudWindow.Hands);
            // Older layouts saved zoom separately for the currently displayed pane.
            if(group.Zoom==0)
            {
                var id=Active(group,_=>true)??(group.Tabs.Contains(group.Selected)?group.Selected:group.Tabs[0]);
                group.Zoom=(id switch
                {
                    HudWindow.Damage=>old.DamageWindowZoom,
                    HudWindow.Deck=>old.DeckWindowZoom,
                    HudWindow.Status=>old.StatusWindowZoom,
                    HudWindow.Cards or HudWindow.Assists=>Panes[id].Zoom??old.DamageWindowZoom,
                    _=>Panes[id].Zoom
                })??1;
            }
            if(!float.IsFinite(group.DockOffset))group.DockOffset=0;
            if(group.DockSide is not (-2 or -1 or 1 or 2) ||
                group.DockParent is {} parent && (group.Tabs.Contains(parent) || !seen.Contains(parent)))
                group.DockParent=null;
            group.ScreenEdgeX=Math.Clamp(group.ScreenEdgeX,-1,1);
            group.ScreenEdgeY=Math.Clamp(group.ScreenEdgeY,-1,1);
            group.Zoom=HudWindowPlacement.Zoom(group.Zoom);
            group.Width=HudGroup.Dimension(group.Width);
            group.Height=HudGroup.Dimension(group.Height);
        }
        old.DamageWindowZoom=old.DeckWindowZoom=old.StatusWindowZoom=null;
        foreach(var opt in Panes.Values)if(opt!=null)opt.Zoom=null;
        ScopeVersion=1;
        if(RestorePanes.Count==0)RestorePanes=Panes.Where(p=>p.Value.Enabled).Select(p=>p.Key).ToList();
    }

    internal HudCategory Category(HudWindow id)=>id switch
    {
        HudWindow.Status or HudWindow.Hands=>HudCategory.Team,
        HudWindow.Deck=>HudCategory.Cards,
        _=>Panes[id].Metric.IsCard()?HudCategory.Cards:HudCategory.Combat
    };

    internal static HudWindow Primary(HudCategory category)=>category switch
    {
        HudCategory.Team=>HudWindow.Status,HudCategory.Cards=>HudWindow.Deck,_=>HudWindow.Damage
    };

    internal bool IsEnabled(HudCategory category)=>Panes.Any(p=>p.Value.Enabled && Category(p.Key)==category);

    internal void SetCategory(HudCategory category,bool enabled)
    {
        var members=Panes.Keys.Where(id=>Category(id)==category).ToArray();
        if(IsEnabled(category)==enabled)return;
        if(!enabled)
        {
            HiddenTabs.RemoveAll(members.Contains);
            HiddenTabs.AddRange(members.Where(id=>Panes[id].Enabled));
        }
        else if(!members.Any(HiddenTabs.Contains))
        {
            var primary=Primary(category);
            HiddenTabs.Add(primary);
            Group(primary).Selected=primary;
        }
        foreach(var id in members)Panes[id].Enabled=enabled && HiddenTabs.Contains(id);
        if(enabled)HiddenTabs.RemoveAll(members.Contains);
    }

    internal void ToggleAll()
    {
        var enabled=Panes.Where(p=>p.Value.Enabled).Select(p=>p.Key).ToList();
        if(enabled.Count>0)RestorePanes=enabled;
        else if(RestorePanes.Count==0)RestorePanes=[HudWindow.Damage,HudWindow.Block,HudWindow.Assists,HudWindow.Deck,HudWindow.Cards,HudWindow.Status];
        foreach(var (id,opt) in Panes)opt.Enabled=enabled.Count==0 && RestorePanes.Contains(id);
        HiddenTabs.RemoveAll(id=>Panes[id].Enabled);
    }

    internal HudWindow AddRanking(HudGroup group,HudMetric metric)
    {
        // Reuse closed slots, never a temporarily hidden tab or a live copy.
        var slot=Panes.Where(p=>!p.Value.Enabled && !HiddenTabs.Contains(p.Key) && p.Value.Metric==metric)
            .Select(p=>(HudWindow?)p.Key).FirstOrDefault();
        HudWindow id;
        if(slot is {} closed)
        {
            id=closed;
            if(Group(id)!=group)MoveTab(id,group);
        }
        else
        {
            id=(HudWindow)8;
            while(Panes.ContainsKey(id))id++;
            Panes[id]=new HudPaneOptions {Metric=metric,Round=Panes.Any(p=>p.Value.Enabled &&
                p.Value.Metric==metric && p.Value.Round==0)?-1:0};
            group.Tabs.Add(id);
        }
        Panes[id].Enabled=true;
        group.Selected=id;
        return id;
    }

    internal HudGroup Group(HudWindow id)
    {
        foreach(var group in Groups)
            if(group.Tabs.Contains(id))return group;
        throw new InvalidOperationException($"No HUD group for {id}");
    }
    internal HudWindow? Active(HudGroup group,Func<HudWindow,bool> available)
    {
        bool Visible(HudWindow id)=>Panes[id].Enabled && available(id);
        // Hands share the status view while docked; selecting their tab keeps the roster visible.
        if(group.Selected==HudWindow.Hands && group.Tabs.Contains(HudWindow.Status) && Visible(HudWindow.Status))return HudWindow.Status;
        if(group.Tabs.Contains(group.Selected) && Visible(group.Selected))return group.Selected;
        foreach(var id in group.Tabs)if(Visible(id))return id;
        return null;
    }

    internal HudGroup MoveTab(HudWindow id,HudGroup? target,HudWindow? before=null)
    {
        var old=Group(id);
        if(before==id || target==null && old.Tabs.Count==1)return old;
        foreach(var child in Groups.Where(g=>g.DockParent==id))
            child.DockParent=old.Tabs.Where(tab=>tab!=id).Select(tab=>(HudWindow?)tab).FirstOrDefault();
        int oldIndex=Groups.IndexOf(old);
        old.Tabs.Remove(id);
        if(old!=target)
        {
            if(old.Tabs.Count==0)Groups.Remove(old);
            else if(old.Selected==id)old.Selected=old.Tabs[0];
        }
        if(target==null)
        {
            target=new HudGroup {Pinned=old.Pinned,Collapsed=old.Collapsed,FollowCombat=old.FollowCombat,Zoom=old.Zoom,Width=old.Width,Height=old.Height};
            Groups.Insert(Math.Min(oldIndex+(Groups.Contains(old)?1:0),Groups.Count),target);
        }
        target.Tabs.Insert(before is {} next?target.Tabs.IndexOf(next):target.Tabs.Count,id);
        if(target!=old)target.Selected=id;
        return target;
    }
}
