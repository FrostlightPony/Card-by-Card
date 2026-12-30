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

internal sealed partial class RelicPage(CombatReportOverlay overlay)
{
    internal void ResetReport()
    {
        selectedRelic=null;
        relicSort="";
        relicFolds.Clear();
        relicRoomSelections.Clear();
    }

    internal BattleReport? TrendBattle(string key,string axis,List<BattleReport> battles,
        IReadOnlyDictionary<string,(BattleReport Battle,int? Round)> targets)
    {
        if(axis!="rooms" || !relicRoomSelections.TryGetValue(key,out var room))
            return battles.Find(b=>b.Id==axis);
        if(targets.TryGetValue(room,out var target))return target.Battle;
        relicRoomSelections.Remove(key);
        return null;
    }

    internal void ToggleTrendBattle(string key,string room)
    {
        if(relicRoomSelections.GetValueOrDefault(key)==room)relicRoomSelections.Remove(key);
        else relicRoomSelections[key]=room;
    }

    internal void RevealSelection(ScrollContainer scroll)
    {
        if(revealRelic && overlay.page==Page.Relics && GodotObject.IsInstanceValid(relicToReveal) && relicToReveal!.IsInsideTree())
            scroll.EnsureControlVisible(relicToReveal);
    }

    internal void FinishReveal()
    {
        revealRelic=false;
        relicToReveal=null;
    }

    internal string? selectedRelic;
    internal bool revealRelic { get; private set; }
    private Button? relicToReveal;
    private readonly Dictionary<string,bool> relicFolds=new();
    private readonly Dictionary<string,string> relicRoomSelections=new();
    internal string relicSort="";

    private static string RelicFoldKey(string owner,string id)=>"relic:"+owner+":"+id;

    internal void OpenRelicDetails(string playerId,string relicId)
    {
        overlay.Navigation.RememberReport();
        if(overlay.selectedPlayer!=playerId)overlay.Navigation.SelectPlayer(playerId);
        selectedRelic=relicId;
        relicFolds[RelicFoldKey(playerId,relicId)]=true;
        overlay.preferences.Sections["relics"]=true;
        revealRelic=true;
        overlay.Navigation.SetPage(Page.Relics);
    }

    internal void Relics(VBoxContainer host,List<BattleReport> range,string? onlyId=null,RouteNavigation.RouteStop? room=null)
    {
        if(overlay.selectedPlayer==null)return;
        string owner=overlay.selectedPlayer;
        string activationHint=ModText.Get("overview.relicActivationHint");
        List<UtilityEffect>? rangeEffects=null;
        var rooms=(room==null?overlay.Rooms.EffectRooms(range):Enumerable.Repeat(room,1))
            .DistinctBy(s=>s.Room).ToList();
        var roomEntries=rooms.SelectMany(s=>RelicProjection.RoomEntries(s.Room,owner).Select(e=>(Stop:s,Entry:e))).ToLookup(e=>e.Entry.Source);
        var byFight=range.ToDictionary(b=>b,b=>RelicProjection.Entries(b,owner));
        var relics=byFight.Values.SelectMany(all=>all).ToLookup(kv=>kv.Key,kv=>kv.Value);
        var orbRecords=range.SelectMany(b=>OrbProjection.Read(b,owner)).Where(e=>e.Source.Id.StartsWith("RELIC.",StringComparison.Ordinal))
            .ToLookup(e=>e.Source.Id);
        var choiceSources=rooms.SelectMany(s=>s.Room.CardChoices).Where(c=>c.PlayerId==owner && c.Source.StartsWith("RELIC.",StringComparison.Ordinal));
        var commands=range.SelectMany(b=>b.Entries.Select(e=>(b.Floor,Entry:e)))
            .Concat(rooms.SelectMany(s=>(s.Room.CommandEffects??[]).Select(e=>(s.Node.Floor,Entry:e))))
            .Where(x=>CommandSource.IsAccount(x.Entry.PlayerId) && x.Entry.RecipientId==owner && x.Entry.RelicId!=null)
            .OrderBy(x=>x.Floor).ToLookup(x=>x.Entry.RelicId!);
        var ids=relics.Select(g=>g.Key).Concat(roomEntries.Select(g=>g.Key)).Concat(orbRecords.Select(g=>g.Key)).Concat(choiceSources.Select(c=>c.Source)).Concat(commands.Select(g=>g.Key)).Distinct()
            .Where(id=>onlyId==null || id==onlyId).ToList();
        var inventory=range.SelectMany(b=>b.Players.Where(p=>p.Id==owner).SelectMany(p=>p.Relics)
            .Select(r=>(Id:RelicProjection.Id(b,owner,r.ModelId),r.Name))).ToLookup(r=>r.Id,r=>r.Name);
        List<StatEntry> Related(string id,BattleReport? focus=null)
        {
            var combat=focus==null?relics[id].SelectMany(entries=>entries):byFight[focus].GetValueOrDefault(id)??[];
            var related=combat.Concat(roomEntries[id].Where(e=>focus==null || e.Stop.BattleId==focus.Id)
                .Select(e=>e.Entry)).ToList();
            // Channels and slot changes already have native resource entries. Only add an unrepresented amount.
            foreach(var (metric,value) in OrbProjection.Totals(orbRecords[id].Where(e=>focus==null || e.Battle==focus)))
            {
                decimal missing=value-Sum(related,metric);
                if(missing>0)related.Add(new() {Source=id,PlayerId=owner,Metric=metric,Amount=missing});
            }
            return related;
        }
        var rows=ids.Select(id=>
        {
            var related=Related(id);
            var totals=related.GroupBy(e=>e.Metric)
                .ToDictionary(group=>group.Key,group=>group.Sum(e=>e.Amount));
            string name=ModelLabel("RELIC",id,inventory[id].LastOrDefault(n=>n.Length>0)??Display(range,owner,id));
            return (Id:id,Name:name,Related:related,Totals:totals);
        }).ToList();
        VBoxContainer? detailColumn=null;
        if(overlay.page==Page.Relics && onlyId==null && rows.Count>0)(host,detailColumn)=overlay.CreateColumns();
        if(onlyId==null)
        {
            const string firstActivation="relicFlashes";
            var metrics=rows.SelectMany(row=>row.Totals.Where(metric=>metric.Value!=0 && metric.Key!="petAdded").Select(metric=>(metric.Key,row.Id)))
                .DistinctBy(metric=>metric.Key).OrderBy(metric=>metric.Key==firstActivation?0:1)
                .ThenBy(metric=>UtilityMetricName(metric.Key,range,new(owner,metric.Id)),StringComparer.CurrentCulture).ToList();
            var choices=ContributionPage.DefaultSortOptions().Concat(metrics.Select(metric=>
                (metric.Key,UtilityMetricName(metric.Key,range,new(owner,metric.Id)))));
            var sort=overlay.Contribution.ContributionSortPicker("RelicSort",relicSort,choices,key=>relicSort=key);
            string order=relicSort=="name" || metrics.Any(metric=>metric.Key==relicSort)?relicSort:"";
            rows=ContributionPage.SortReportRows(rows,order,row=>row.Name,row=>row.Totals.GetValueOrDefault(order)).ToList();
            if(detailColumn!=null && !rows.Any(row=>row.Id==selectedRelic))selectedRelic=rows[0].Id;
            overlay.Section(host,"relics",ModText.Get("overview.allRelics"),DrawRows,headerRight:sort);
        }
        else DrawRows(host);
        if(detailColumn!=null)
        {
            var item=rows.First(row=>row.Id==selectedRelic);
            var source=new UtilitySource(owner,item.Id);
            var observed=overlay.reports.Effects(range,owner);
            if(room==null)rangeEffects=observed;
            var effects=observed.Where(e=>e.Source==source).ToList();
            var visits=roomEntries[item.Id].ToLookup(e=>e.Entry.Metric);
            var body=DetailBody(detailColumn,"relicSourceDetails",item.Name,RoomPage.ItemTexture("relic",item.Id),overlay.Accolades.RelicBadge(item.Id),item.Id);
            foreach(var (floor,action) in commands[item.Id])
            {
                var round=action.AppliedByRound?.Keys.FirstOrDefault();
                var line=new ReportDetailRow(body,CardEventGroups.Join(RouteNavigation.FloorText(floor),
                    round is >0?GameLabels.Turn(round.Value):"",MetricName(action.Metric)),null);
                overlay.Contribution.CommandLink(line.Metrics,null,CommandSource.Issuer(action.PlayerId),action.CommandAction?.Command);
            }
            var row=new ContributionPage.ContributionSource(source,null,effects,item.Totals);
            string activeMetric="";
            BattleReport? focused=null;
            var details=new VBoxContainer {Name="RelicResults"};
            void DrawResults()
            {
                var entries=focused==null?item.Related:Related(item.Id,focused);
                var visible=focused==null?range:[focused];
                var events=focused==null?effects:effects.Where(e=>e.Battle==focused).ToList();
                overlay.Contribution.DrawFollowUp(details,visible,row,FollowUpReport.Read(visible,source,null,events,Sum(entries,"cardRetained"),ModRuntime.Current),false);
                DrawDetails(details,item.Id,entries,activeMetric,focused);
            }
            overlay.Contribution.DrawSourceTrend(body,range,row,roomEffects:visits,relicFocus:(metric,battle)=>
            {
                activeMetric=metric;
                focused=battle;
                if(details.IsInsideTree())overlay.Contribution.QueueDetailRefresh(details,DrawResults);
            });
            body.AddChild(details);
            DrawResults();
        }

        void DrawRows(VBoxContainer list)
        {
            if(rows.Count==0){Text(list,ModText.Get("overview.noRelics"),true);return;}
            foreach(var (id,name,related,totals) in rows)
            {
                if(onlyId!=null)
                {
                    DrawDetails(list,id,related);
                    continue;
                }
                var preview=totals.Where(metric=>metric.Value!=0 && CardStatsVo.IsPreviewMetric(metric.Key))
                    .OrderBy(metric=>CardStatsVo.RelicSummaryOrder(metric.Key)).Take(2)
                    .Select(metric=>(metric.Key,MetricName(metric.Key),ContributionPage.RelicSummaryValue(metric.Key,metric.Value,
                        totals.ContainsKey("maxHpGained") || totals.ContainsKey("maxHpLost"),false))).ToList();
                var icon=overlay.SourceIcon(id,true,range.SelectMany(b=>b.Players).FirstOrDefault(p=>p.Id==owner)?.CharacterId??"");
                var summary=overlay.CardDetails.CardDetailSummary(0,preview,range,owner);
                var pick=detailColumn!=null
                    ?ItemChoice(list,name,icon,summary,id==selectedRelic,()=>{selectedRelic=id;overlay.refreshRequested=true;},
                        overlay.Accolades.RelicBadge(id,()=>{selectedRelic=id;overlay.refreshRequested=true;}))
                    :overlay.Section(list,RelicFoldKey(owner,id),name,body=>DrawDetails(body,id,related),defaultOpen:false,
                        viewState:relicFolds,headerRight:summary,headerIcon:icon);
                pick.SetMeta("player_id",owner);
                pick.SetMeta("relic_id",id);
                var usage=ReportAccolades.RelicUsage(relics[id]);
                var description=RoomPage.ItemDescription(id);
                var hint=new List<string>();
                if(description.Length>0)hint.Add(description);
                if(usage.Active>0)hint.Add(ModText.Get("accolade.held",usage.Held,usage.Active));
                if(hint.Count>0)ReportHints.Set(pick,string.Join("\n",hint));
                ReportInspection.BindSourceInspection(pick,id,tile:detailColumn!=null?pick.GetParent<Control>():pick,art:icon,title:name);
                if(revealRelic && selectedRelic==id)relicToReveal=pick;

            }
        }

        void DrawDetails(VBoxContainer body,string id,List<StatEntry> related,string metric="",BattleReport? focus=null)
        {
            List<BattleReport> battles=focus==null?range:[focus];
            if(focus!=null && range.Count>1)Text(body,BattleLabel(focus));
            int start=body.GetChildCount();
            var changed=battles.SelectMany(b=>ExtraPlay.Changes(b).Where(c=>c.PlayerId==owner &&
                RelicProjection.Id(b,owner,c.Source)==id).Select(c=>(Battle:b,Change:c))).ToLookup(x=>x.Battle,x=>x.Change);
            if(battles.Count!=1 || !CardDetails.IsHandExchange(changed[battles[0]]) ||
                related.Any(e=>e.Metric is not ("cardDiscarded" or "draw")))
                DrawRelicResults(body,battles,id,owner,related,metric,activationHint);
            var balls=orbRecords[id].Where(e=>focus==null || e.Battle==focus).ToLookup(e=>e.Battle);
            var choicesByBattle=battles.SelectMany(b=>b.CardChoices.Where(c=>c.PlayerId==owner && c.Source==id)
                .Select(c=>(Battle:b,Choice:c))).ToLookup(x=>x.Battle,x=>x.Choice);
            var fights=battles.Where(b=>changed.Contains(b) || balls.Contains(b) || choicesByBattle.Contains(b)).ToList();
            void Evidence(VBoxContainer list)
            {
                foreach(var battle in fights)
                {
                    if(balls.Contains(battle))overlay.Contribution.DrawOrbRecords(list,battle,balls[battle].ToList(),battles.Count>1);
                    foreach(var choice in choicesByBattle[battle])
                    {
                        Text(list,CardEventGroups.Join(battles.Count>1?BattleLabel(battle):"",GameLabels.Turn(choice.Round)),true);
                        CardDetails.DrawCardChoice(list,choice);
                    }
                    if(changed.Contains(battle))
                        overlay.CardDetails.DrawRelicChanges(list,battle,owner,id,changed[battle].ToList(),changed.Count>1,battles.Count>1);
                }
            }
            if(fights.Count>1)
                overlay.Section(body,$"relicFights:{owner}:{id}",ModText.Get("restDeck.byBattle",fights.Count),
                    Evidence,false,relicFolds,local:true).Name="RelicBattles";
            else Evidence(body);
            foreach(var visit in rooms.Where(r=>focus==null || r.BattleId==focus.Id))
            {
                var changes=visit.Room.RelicCardChanges.Where(c=>c.PlayerId==owner && c.Source==id).ToList();
                var choices=visit.Room.CardChoices.Where(c=>c.PlayerId==owner && c.Source==id).ToList();
                var gained=visit.Room.RelicEffects.Where(e=>e.PlayerId==owner && e.Source==id && e.RelicId!=null).ToList();
                var rewards=visit.Room.Rewards.Values.SelectMany(r=>r).Where(r=>r.SourcePlayer==owner && r.SourceRelic==id ||
                    r.RerollProvider is {} reroll && reroll.Player==owner && reroll.Source==id ||
                    r.Rounds.Any(round=>round.Actions.Any(a=>a.Selected && a.Provider is {} p && p.Player==owner && p.Source==id))).ToList();
                var purchases=visit.Room.Shop?.Visitors.SelectMany(b=>b.Purchases)
                    .Where(p=>(p.RestockPlayer==owner && p.RestockSource==id) || p.PriceChanges.Any(s=>s.PlayerId==owner && s.Source==id && s.Before!=s.After)).ToList();
                if(changes.Count==0 && rewards.Count==0 && choices.Count==0 && gained.Count==0 && !(purchases?.Count>0))continue;
                Text(body,RouteNavigation.RouteCaption(visit),true);
                foreach(var choice in choices)CardDetails.DrawCardChoice(body,choice);
                if(gained.Count>0)
                {
                    var shelf=OverviewPage.RewardShelf(body,"GainedRelics");
                    foreach(var entry in gained)
                        RoomPage.DrawOffer(shelf,new ShopOffer {Slot=shelf.GetChildCount().ToString(),Kind="relic",ModelId=entry.RelicId!,Name=Name(entry.RelicId!)},
                            132,true,showPrice:false);
                }
                if(changes.Count>0)overlay.CardDetails.DrawCardChangeRows(body,null,changes,(host,grant)=>
                {
                    if(grant.Metric!="cardEnchanted")return;
                    IReadOnlyList<BattleReport> history=overlay.History.viewedArchive?.Battles??ModRuntime.History;
                    var scopeBattles=room==null?range:history.Where(b=>b.Floor>visit.Node.Floor).ToList();
                    rangeEffects??=overlay.reports.Effects(scopeBattles,owner);
                    var linked=EnchantmentOutcomes.For(history,visit.Node.Floor,grant,rangeEffects,
                        visit.Room.EntryDecks?.GetValueOrDefault(owner));
                    if(linked.Count==0)return;
                    var source=new UtilitySource(owner,grant.Subject);
                    var row=new ContributionPage.ContributionSource(source,null,linked,OrbProjection.Totals(linked));
                    var follow=FollowUpReport.Read(scopeBattles,source,null,linked,0,ModRuntime.Current);
                    overlay.Contribution.DrawFollowUp(host,scopeBattles,row,follow,false,grantKey:grant.Card.RunInstanceId);
                });
                overlay.Contribution.DrawDeckUpgrades(body,visit.Node.Floor,visit.Room,changes);
                if(rewards.Count>0)OverviewPage.DrawRouteRewards(body,rewards,Math.Max(75,overlay.ReportWidth-136));
                if(purchases is {Count:>0})
                {
                    var shelf=OverviewPage.RewardShelf(body,"DiscountedPurchases");
                    foreach(var purchase in purchases)RoomPage.DrawOffer(shelf,purchase,155,true);
                }
            }
            var support=battles.SelectMany(b=>TeamSupportHistory.Read(b).Where(e=>e.GiverId==owner &&
                RelicProjection.Id(b,owner,e.Source)==id)).GroupBy(e=>(e.RecipientId,e.Kind,e.Subject,
                    Card:e.Card==null?null:(CardIdentity.FaceKey?)CardIdentity.Face(e.Card))).ToList();
            if(support.Count==0)
            {
                if(body.GetChildCount()==start)Text(body,ModText.Get("overview.ownedNoRecordedContributions"),true);
                return;
            }
            var members=battles.SelectMany(b=>b.Players).GroupBy(p=>p.Id).Select(g=>g.Last()).ToList();
            overlay.Section(body,"relicSupport:"+owner+":"+id,overlay.Navigation.PageName(Page.TeamSupport),rows=>
            {
                foreach(var g in support)
                    overlay.Team.DrawSupportMember(rows,members,battles,g.Key.RecipientId,owner,g.Key.Kind,g.Sum(e=>e.Amount),
                        detail:g.Key.Subject==id?null:g.First());
            });
        }
    }
}
