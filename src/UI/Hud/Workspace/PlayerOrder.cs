using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Game;
using CombatStatistics.Application.Reports;
using Godot;
using MegaCrit.Sts2.Core.Runs;

namespace CombatStatistics.UI;

internal sealed partial class HudWorkspace
{
    private static readonly string[] PlayerSorts=["native","damage","assist","hp","hpPercent","block"];
    internal OptionButton statusPlayerOrder=null!;
    private readonly Dictionary<HudWindow,OptionButton> hudSorts=[];
    private string[] orderedPlayerIds=[];
    private ulong nextPlayerOrderRefresh;

    internal void InitializePlayerOrder()
    {
        statusPlayerOrder=AddHudSort(overlay.Roster.statusHeading,overlay.Roster.statusHide,HudWindow.Status,"StatusPlayerOrder");
        AddHudSort(overlay.Roster.handsHeading,overlay.Roster.handsHide,HudWindow.Hands,"HandsPlayerOrder");
        overlay.LiveCards.deckOrder=AddHudSort(overlay.LiveCards.deckHeading,overlay.LiveCards.deckHide,HudWindow.Deck,"LiveDeckSort");
    }

    private string[] SortKeys(HudWindow id)=>id switch
    {
        HudWindow.Deck=>HudDeck.DeckSorts,HudWindow.Status or HudWindow.Hands=>PlayerSorts,
        _ when Metric(id).IsCard()=>["","plays","average"],_=>["","low","native"]
    };

    private string SortLabel(HudWindow id,string key)=>id switch
    {
        HudWindow.Deck=>HudDeck.DeckSortLabel(key),
        HudWindow.Status or HudWindow.Hands=>ModText.Get("playerSort."+key),
        _ when key=="native"=>ModText.Get("playerSort.native"),
        _ when key==""=>ModText.Get("hud.high"),
        _ when key=="average"=>ModText.Get("hud.perPlay"),
        _=>ModText.Get("hud."+key)
    };

    internal OptionButton AddHudSort(HBoxContainer header,Button close,HudWindow id,string name)
    {
        var picker=ReportSortPicker.Create(name,"",SortKeys(id).Select(key=>(key,SortLabel(id,key))),key=>
        {
            if(id==HudWindow.Deck)overlay.preferences.DeckWindowSort=key;
            else if(id is HudWindow.Status or HudWindow.Hands)overlay.preferences.PlayerSort=key;
            else overlay.preferences.Hud.Panes[id].Sort=key;
            UpdatePlayerOrderLabels();
            InvalidateHud();
            ModRuntime.SavePreferences(overlay.preferences);
        },hud:true);
        picker.MouseDefaultCursorShape=Control.CursorShape.PointingHand;
        header.AddChild(picker);
        header.MoveChild(picker,close.GetIndex());
        hudSorts[id]=picker;
        return picker;
    }

    internal void UpdatePlayerOrderLabels()
    {
        foreach(var (id,picker) in hudSorts)
        {
            var keys=SortKeys(id);
            string key=id switch {HudWindow.Deck=>overlay.preferences.DeckWindowSort,
                HudWindow.Status or HudWindow.Hands=>overlay.preferences.PlayerSort,_=>overlay.preferences.Hud.Panes[id].Sort};
            int selected=Math.Max(0,Array.IndexOf(keys,key));
            for(int i=0;i<keys.Length;i++)picker.SetItemText(i,SortLabel(id,keys[i]));
            picker.Select(selected);
            picker.Text=ModText.Get("playerSort.label");
            picker.AccessibilityName=picker.Text+" · "+picker.GetItemText(selected);
        }
    }

    internal void RefreshPlayerOrder(ulong now)
    {
        if(now<nextPlayerOrderRefresh)return;
        nextPlayerOrderRefresh=now+200;
        var players=RunManager.Instance.DebugOnlyGetState()?.Players;
        if(players==null)return;
        // The native multiplayer panel puts this client first, then follows RunState.Players.
        var self=LiveDeck.LocalPlayer();
        var ordered=players.OrderByDescending(p=>p==self);
        if(overlay.preferences.PlayerSort=="hp")ordered=ordered.OrderBy(p=>p.Creature.CurrentHp);
        else if(overlay.preferences.PlayerSort=="hpPercent")ordered=ordered.OrderBy(p=>(decimal)p.Creature.CurrentHp/Math.Max(1,p.Creature.MaxHp));
        else if(overlay.preferences.PlayerSort=="block")ordered=ordered.OrderByDescending(p=>p.Creature.Block);
        else if(overlay.preferences.PlayerSort is "damage" or "assist" && HudRankings.CurrentOrLastBattle() is {} battle)
        {
            var scores=overlay.Overview.LivePlayerScores(battle);
            ordered=ordered.OrderByDescending(p=>
            {
                var score=scores.GetValueOrDefault(GameCapture.PlayerId(p));
                return overlay.preferences.PlayerSort=="assist"?score.Assist:score.Dealt;
            });
        }
        var ids=ordered.Select(GameCapture.PlayerId).ToArray();
        if(orderedPlayerIds.SequenceEqual(ids))return;
        orderedPlayerIds=ids;
        overlay.Roster.InvalidateRefresh();
    }

    internal void OrderPlayerRows(Container list,HudWindow pane,Dictionary<string,decimal?>? amounts=null,Func<Control,bool>? include=null,bool ascending=false,bool force=false)
    {
        var rows=list.GetChildren().OfType<Control>().Where(c=>c.HasMeta("player_id") && (include?.Invoke(c)??true)).ToArray();
        if(rows.Length==0 || !force && HoldHudOrder(panes[pane].Root))return;
        int slot=rows[0].GetIndex();
        var sorted=rows.OrderBy(c=>pane is HudWindow.Hands or HudWindow.Status?
            PlayerOrderIndex(c.GetMeta("player_id").AsString()):hudBattle?.Players.FindIndex(p=>p.Id==c.GetMeta("player_id").AsString())).ToArray();
        if(amounts!=null)sorted=sorted.OrderBy(c=>
        {
            decimal? amount=amounts.GetValueOrDefault(c.GetMeta("player_id").AsString());
            return (amount==null,ascending?amount:-amount);
        }).ToArray();
        var visible=overlay.preferences.Hud.Panes[pane].Slice(sorted).ToHashSet();
        foreach(var row in sorted)
        {
            row.Visible=visible.Contains(row);
            if(row.GetIndex()!=slot)list.MoveChild(row,slot);
            slot++;
        }
    }

    internal int PlayerOrderIndex(string id)
    {
        int index=Array.IndexOf(orderedPlayerIds,id);
        return index<0?int.MaxValue:index;
    }
}
