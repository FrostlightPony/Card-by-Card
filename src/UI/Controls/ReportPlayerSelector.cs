using System;
using System.Collections.Generic;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed class ReportPlayerSelector
{
    // Empty means the whole party, including players joining a live report.
    private readonly HashSet<string> plotPlayers=[];

    internal void Clear()=>plotPlayers.Clear();
    internal bool Includes(string id)=>plotPlayers.Count==0 || plotPlayers.Contains(id);

    internal Control Draw(CombatReportOverlay overlay,List<PlayerReport> players,Action refresh)
    {
        var legend=new HFlowContainer {Name="PartyLegend",Alignment=FlowContainer.AlignmentMode.Center};
        var options=new Dictionary<string,(ReportSelectionRow Row,StyleBoxFlat Marker,Label Name)>();
        Button all=null!;
        all=RoomPage.RoomMenuButton(legend,"PartyAll",ModText.Get("hud.all"),false,()=>Select(null));
        all.AddThemeFontSizeOverride("font_size",16);
        all.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        foreach(var player in players)
        {
            string id=player.Id,name=RoomPage.RoomPlayerName(players,id);
            var row=new ReportSelectionRow(name,false,false,()=>Select(id),horizontalPadding:8);
            row.Action.Name="PartyMember_"+id;
            row.Root.SizeFlagsHorizontal=Control.SizeFlags.ShrinkCenter;
            row.Content.AddThemeConstantOverride("separation",6);
            var color=overlay.ReportPlayerColor(id);
            var marker=Plate(color,color,2);
            marker.SetBorderWidthAll(2);
            var swatch=new Panel {CustomMinimumSize=new(13,13),SizeFlagsVertical=Control.SizeFlags.ShrinkCenter,
                MouseFilter=Control.MouseFilterEnum.Ignore};
            swatch.AddThemeStyleboxOverride("panel",marker);
            row.Content.AddChild(swatch);
            var label=row.AddTitle(name);
            label.AddThemeFontSizeOverride("font_size",16);
            label.AutowrapMode=TextServer.AutowrapMode.Off;
            label.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
            label.CustomMinimumSize=new(Math.Min(156,label.GetThemeFont("font").GetStringSize(name,fontSize:16).X+2),0);
            ReportHints.Set(row.Action,ModText.Get("chart.playerFilter",name));
            legend.AddChild(row.Root);
            options.Add(id,(row,marker,label));
        }
        void Update()
        {
            all.SetPressedNoSignal(plotPlayers.Count==0);
            foreach(var (id,(row,marker,label)) in options)
            {
                bool selected=Includes(id);
                row.SetSelected(selected);
                row.RefreshStyle(selected);
                marker.DrawCenter=selected;
                label.AddThemeColorOverride("font_color",selected?ReportPalette.Ink:ReportPalette.Muted);
            }
        }
        void Select(string? id)
        {
            if(id==null)plotPlayers.Clear();
            else if(!Godot.Input.IsKeyPressed(Key.Shift))
            {
                plotPlayers.Clear();
                plotPlayers.Add(id);
            }
            else
            {
                if(plotPlayers.Count==0)plotPlayers.UnionWith(options.Keys);
                if(!plotPlayers.Remove(id))plotPlayers.Add(id);
                if(plotPlayers.Count==options.Count)plotPlayers.Clear();
            }
            Update();
            refresh();
        }
        plotPlayers.IntersectWith(options.Keys);
        Update();
        return legend;
    }
}
