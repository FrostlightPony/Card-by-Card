using CombatStatistics.Application.Reports;
using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class RoomPage
{
    internal IEnumerable<RouteNavigation.RouteStop> EffectRooms(List<BattleReport> range) => overlay.Route.scopedStops.Where(s=>
        overlay.scope is Scope.Run or Scope.Rooms || overlay.Route.ActSelected || range.Any(b=>b.Id==s.BattleId)).DistinctBy(s=>s.Room);

    internal void DrawRangeRoomCards(VBoxContainer host,List<BattleReport> range,string owner)
    {
        var visits=EffectRooms(range).Where(s=>s.Room.CardChanges.Any(e=>e.PlayerId==owner) || RoomContributions.CardEffects(s.Room,owner).Any()).ToList();
        if(visits.Count==0)return;
        overlay.Section(host,"roomCardEffects:"+owner,ModText.Get("room.cardEffects"),body=>
        {
            foreach(var visit in visits)
            {
                Text(body,RouteNavigation.RouteCaption(visit),true);
                DrawRoomCardEffects(body,visit,owner);
            }
        },defaultOpen:false);
    }

    internal void DrawRoomCardEffects(VBoxContainer host,RouteNavigation.RouteStop stop,string owner)
    {
        var changesByCommand=stop.Room.CardChanges.Where(c=>c.PlayerId==CommandSource.Account(owner)).ToList();
        if(changesByCommand.Count>0)
            overlay.Section(host,"commandDeck",ModText.Get("origin.console"),body=>
                overlay.CardDetails.DrawCardChangeRows(body,null,changesByCommand),headerIcon:ReportIcons.Metric("command"),local:true);
        var rewards=stop.Room.Rewards.Values.SelectMany(group=>group).Where(r=>r.SourcePlayer==owner && r.SourceCard!=null)
            .ToLookup(r=>UtilitySource.For(owner,r.SourceCard!.CardId,r.SourceCard));
        var faces=rewards.SelectMany(group=>group).Select(r=>r.SourceCard!).DistinctBy(c=>c.InstanceId).ToDictionary(c=>c.InstanceId);
        DeckCardSnapshot? Face(StatEntry entry)=>entry.SourceInstanceId is {} id?
            faces.GetValueOrDefault(id)??stop.Room.CardSources.GetValueOrDefault(id):null;
        var changes=stop.Room.CardChanges.Where(c=>c.PlayerId==owner).ToLookup(c=>UtilitySource.For(owner,c.Source,c.SourceCard));
        var effects=RoomContributions.CardEffects(stop.Room,owner).ToLookup(e=>UtilitySource.For(owner,e.Source,Face(e)));
        foreach(var source in changes.Select(g=>g.Key).Union(effects.Select(g=>g.Key)))
        {
            var records=changes[source].ToList();
            var face=records.FirstOrDefault()?.SourceCard??effects[source].Select(Face).FirstOrDefault(c=>c!=null);
            var metrics=effects[source].Select(e=>(e.Metric,e.Amount))
                .Concat(records.Select(c=>(c.Metric,(decimal)Math.Abs(c.After-c.Before))))
                .GroupBy(e=>e.Metric).Select(g=>(g.Key,MetricName(g.Key),MetricAmount(g.Key,g.Sum(e=>e.Item2)))).ToList();
            var button=overlay.Section(host,"roomCard:"+stop.Node.Id+":"+owner+":"+source.Id+source.Variant,face is {ExternalModel:true,Name.Length:>0}?
                face.Name:SourceIdentity.ModId(source.Id)??ModelLabel("CARD",source.Id,face?.Name??source.Id),body=>
            {
                var badges=new HFlowContainer();
                body.AddChild(badges);
                CardDetails.AddMetricBadges(badges,metrics,[],owner);
                foreach(var choice in stop.Room.CardChoices.Where(c=>c.PlayerId==owner && c.Source==source.Id &&
                    (source.Variant==null || c.SourceInstanceId==face?.InstanceId)))
                    CardDetails.DrawCardChoice(body,choice);
                overlay.CardDetails.DrawCardChangeRows(body,null,records);
                overlay.Contribution.DrawDeckUpgrades(body,stop.Node.Floor,stop.Room,records);
                if(rewards.Contains(source))
                    OverviewPage.DrawRouteRewards(body,rewards[source].ToList(),Math.Max(75,overlay.ReportWidth-136));
            },headerIcon:face==null?UtilityArt([],source):RecordedCardArt(face,source.Id),headerRight:overlay.CardDetails.CardDetailSummary(0,metrics.Take(2).ToList(),[],owner));
            button.Name="RoomCardSource";
        }
    }
}
