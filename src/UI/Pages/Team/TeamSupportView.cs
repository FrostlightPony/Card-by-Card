using CombatStatistics.Application.Reports;
using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using CombatStatistics.Charts;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed class TeamPage(CombatReportOverlay overlay)
{
    internal void ResetReport()
    {
        showReceivedSupport=false;
        selectedSupportKind=null;
        supportFocus=null;
        supportEffectSections.Clear();
    }

    internal Action RememberSelection()
    {
        var selection=(showReceivedSupport,selectedSupportKind,supportFocus);
        return ()=>(showReceivedSupport,selectedSupportKind,supportFocus)=selection;
    }

    internal string? selectedSupportKind;
    internal bool showReceivedSupport;
    internal (string Axis,string Key)? supportFocus;
    private readonly Dictionary<string,bool> supportEffectSections=new();
    internal static string SupportName(string kind,List<BattleReport>? battles=null) => kind switch
    {
        "equivalentBlock" => ModText.Get("metric.damagePrevented"),
        "bonusDamage" => ModText.Get("team.bonusDamage"),
        TeamSupportEvent.ExtraHpLoss => ModText.Get("team.extraHpLoss"),
        "prevented" => ModText.Get("compare.effective"),
        "legacyPrevented" => ModText.Get("team.legacyPrevented"),
        "heal" => ModText.Get("team.heal"),
        "block" => ModText.Get("team.block"),
        "buff" => ModText.Get("team.buff"),
        "energy" => GameLabels.Energy,
        "stars" => GameLabels.Stars,
        "summon" => GameLabels.Summon,
        OrbChannels.Kind => GameLabels.OrbsChanneled,
        "cardGiven" => ModText.Get("team.cardGiven"),
        "draw" => ModText.Get("team.draw"),
        "cardCreated" => ModText.Get("team.cardCreated"),
        "cardReplayed" or "cardAutoPlayed"=>MetricName(kind),
        _ when EffectMetrics.IsEnemyBenefit(kind) || EffectMetrics.RuleMetrics.Contains(kind)=>MetricName(kind),
        _ when EffectMetrics.IsGain(kind)=>ResourceMetricName(kind,battles??[]),
        _ => kind
    };

    private static string SupportAmount(string kind,decimal amount)
    {
        if(kind is "cardGiven" or "cardCreated" or "draw" && amount>=0 && amount<=int.MaxValue && amount==decimal.Truncate(amount))
            return GameLabels.CardCount((int)amount);
        if(EffectMetrics.IsGain(kind) || kind is "buff" or "cardReplayed" or "cardAutoPlayed" || EffectMetrics.RuleMetrics.Contains(kind))return UtilityAmount(kind,amount);
        string unit=kind switch
        {
            "cardGiven" or "cardCreated" or "draw" => ModText.Get("team.cards"),
            OrbChannels.Kind => ModText.Get(amount==1?"team.oneOrb":"team.manyOrbs",GameLabels.OrbNoun),
            "heal" => ModText.Get("team.hp"),
            _ => ""
        };
        return unit.Length>0?N(amount)+" "+unit:N(amount);
    }

    private string SupportExplanation(string kind,string member)
    {
        string key="team."+kind+(showReceivedSupport?"ReceivedHint":"Hint");
        if(kind=="equivalentBlock")return ModText.Get(key,member,GameLabels.Weak,GameLabels.Strength);
        if(kind=="bonusDamage")return ModText.Get(key,member,GameLabels.Strength,GameLabels.Vulnerable);
        if(EffectMetrics.IsEnemyBenefit(kind))return ModText.Get(key,member);
        if(kind is TeamSupportEvent.ExtraHpLoss or "prevented" or "block" or "legacyPrevented" or "cardGiven" or "cardCreated")
            return ModText.Get(key,member);
        string peers=ModText.Get("team.teammate");
        return showReceivedSupport?peers+" → "+member:member+" → "+peers;
    }

    private static string SupportMechanic(TeamSupportEvent effect)=>effect switch
    {
        {Kind:TeamSupportEvent.ExtraHpLoss,Subject:"POWER.ENRAGE_POWER"}=>ModText.Get("team.enrageHint",Name(effect.Subject),GameLabels.Strength),
        {Kind:TeamSupportEvent.ExtraHpLoss,Subject.Length:>0}=>ModText.Get("team.reactionHint",Name(effect.Subject)),
        {Kind:"equivalentBlock",Subject:"POWER.DEBILITATE_POWER"}=>ModText.Get("team.debilitateBlockHint",Name(effect.Subject),GameLabels.Weak),
        {Kind:"bonusDamage",Subject:"POWER.DEBILITATE_POWER"}=>ModText.Get("team.debilitateDamageHint",Name(effect.Subject),GameLabels.Vulnerable),
        _=>""
    };

    internal static string SupportIconKey(string kind,bool received)=>kind switch
    {
        "bonusDamage" or "assist" when received=>"receivedAssist",
        "cardGiven" when received=>"receivedCard",
        _=>kind
    };

    internal static void AddSupportAmount(Container host,List<BattleReport> battles,string owner,string kind,decimal amount,
        string hint="",string? provider=null,string nodeName="SupportAmount",Texture2D? subjectIcon=null,string subject="",bool received=false)
    {
        string icon=SupportIconKey(kind,received);
        if(subject.Length>0)
        {
            if(subjectIcon!=null && subjectIcon==UtilityMetricIcon(icon,battles,owner,provider))
                hint=CardEventGroups.Join(subject,hint);
            else ReportMetricBadge.Add(host,"SupportSubject",subjectIcon,subjectIcon==null?subject:"",24,subject);
        }
        string name=SupportName(kind,battles);
        CardDetails.AddMetricBadges(host,[(icon,name,MetricAmount(kind,amount))],battles,owner,provider,nodeName:nodeName,explanation:hint);
    }

    internal void DrawSupportMember(Container host,List<PlayerReport> players,List<BattleReport> battles,
        string member,string giver,string kind,decimal amount,string hint="",TeamSupportEvent? detail=null)
    {
        var player=players.Find(p=>p.Id==member);
        var row=new ReportDetailRow(host,RoomPage.RoomPlayerName(players,member),overlay.CharacterPortrait(player?.CharacterId??""),compact:true);
        Texture2D? art=null;
        string label="";
        if(detail is {Subject.Length:>0} && (detail.Subject!=detail.Source || detail.Card?.ExternalModel==true))
        {
            bool card=kind is "cardGiven" or "cardCreated";
            label=card?UtilityCardName(detail.Card,detail.Subject,detail.Card?.UpgradeLevel??0):Display(battles,member,detail.Subject);
            art=card?RecordedCardArt(detail.Card,detail.Subject):UtilityArt(battles,new UtilitySource(member,detail.Subject));
        }
        AddSupportAmount(row.Metrics,battles,giver,kind,amount,hint,subjectIcon:art,subject:label);
    }

    private void SupportRelicLink(Container host,string owner,string relic,string caption)
    {
        var link=ActionButton(caption+"   ›",()=>overlay.Relic.OpenRelicDetails(owner,relic));
        link.Name="SupportRelic_"+MetricNodeKey(relic);
        link.SetMeta("player_id",owner);
        link.SetMeta("relic_id",relic);
        link.Alignment=HorizontalAlignment.Left;
        link.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        ReportNavigation.StyleRankingRow(link);
        overlay.AttachIcon(link,relic,isRelic:true);
        ReportHints.Set(link,ModText.Get("common.viewRelicDetails"));
        host.AddChild(link);
    }

    internal void DrawTeamSupport(List<BattleReport> battles,List<PlayerReport> players,
        List<(BattleReport Battle,TeamSupportEvent Event)>? snapshot=null)
    {
        var records=snapshot??battles.SelectMany(b=>TeamSupportHistory.Read(b).Concat(TeamSupportHistory.EnemyBenefits(b)).Select(e=>(Battle:b,Event:e))).ToList();
        var menu=RoomPage.RoomMenu(overlay.Route.SubmenuHost(GameLabels.English?1130:1050),"SupportDirection");
        // A report revision supersedes this callback in Tick. Reuse only the current view's evidence.
        void Refresh(Action draw)
        {
            overlay.pendingDetailRefresh=()=>
            {
                if(!GodotObject.IsInstanceValid(menu) || !menu.IsVisibleInTree())return;
                overlay.Navigation.SaveRoomPosition();
                draw();
                if(overlay.rightScroll!=null)overlay.rightScroll.ScrollVertical=0;
                if(overlay.chartScroll!=null)overlay.chartScroll.ScrollVertical=0;
                overlay.Navigation.RememberRenderedRoom();
            };
        }
        void SelectDirection(bool received)
        {
            showReceivedSupport=received;
            supportFocus=null;
            Refresh(()=>
            {
                menu.GetParent().RemoveChild(menu);
                menu.QueueFree();
                HudRankings.ClearHudRows(overlay.content);
                overlay.leftScroll=overlay.rightScroll=overlay.chartScroll=null;
                DrawTeamSupport(battles,players,records);
            });
        }
        var actor=players.Find(p=>p.Id==overlay.selectedPlayer);
        var face=overlay.CharacterPortrait(actor?.CharacterId??"");
        foreach(bool received in new[]{false,true})
        {
            string peer=ModText.Get("team.teammate");
            string label=ModText.Get(received?"team.receivedImpact":"team.byGiver");
            string caption=face==null?label:received?peer+" →":"→ "+peer;
            var direction=RoomPage.RoomMenuButton(menu,received?"SupportReceived":"SupportByGiver",caption,
                showReceivedSupport==received,()=>SelectDirection(received));
            direction.Icon=face;
            direction.ExpandIcon=face!=null;
            direction.IconAlignment=received?HorizontalAlignment.Right:HorizontalAlignment.Left;
            direction.AddThemeConstantOverride("icon_max_width",30);
            direction.CustomMinimumSize=new Vector2(GameLabels.English?174:135,42);
            direction.AccessibilityName=actor==null?label:received?peer+" → "+Member(actor.Id):Member(actor.Id)+" → "+peer;
            ReportHints.Set(direction,direction.AccessibilityName);
        }
        if(records.Count==0 && players.Count<=1 && battles.All(b=>b.Players.Count==1))
        {
            Text(overlay.content,ModText.Get("team.noTeammates"),true);
            return;
        }
        string Member(string id)=>RoomPage.RoomPlayerName(players,id);

        if(overlay.selectedPlayer is not {} id)return;
        if(!showReceivedSupport && overlay.Accolades.PlayerBadge(id,overlay.ReportWidth<1200?32:165,'T') is {} titleBadge)
            menu.AddChild(titleBadge);
        var own=records.Where(r=>showReceivedSupport?r.Event.RecipientId==id && r.Event.GiverId!=id:r.Event.GiverId==id).ToList();
        var byKind=own.ToLookup(r=>r.Event.Kind);
        var totals=byKind.ToDictionary(g=>g.Key,g=>g.Sum(r=>r.Event.Amount));
        var metrics=EffectMetrics.TeamKeys(totals.Keys).ToList();
        if(supportFocus is {Axis:"rooms"} current && battles.All(b=>b.Id!=current.Key))supportFocus=null;
        if(selectedSupportKind==null || !metrics.Contains(selectedSupportKind))
        {
            supportFocus=null;
            selectedSupportKind=metrics.FirstOrDefault();
        }
        var (left,distribution,details)=overlay.Overview.OverviewColumns(overlay.content,"TeamSupportColumns","SupportMetrics","SupportChart","SupportDetails",true);
        var right=details!;
        var choices=new Dictionary<string,ReportSelectionRow>();
        void DrawMetric(string kind)
        {
            var selected=byKind[kind].ToList();
            distribution.AddChild(SupportTrend(battles,players,selected,id,kind));
            DrawSupportDetails(right,players,selected,id,kind);
        }
        foreach(string metric in metrics)
        {
            string title=SupportName(metric,battles);
            string amount=SupportAmount(metric,totals[metric]);
            var entry=new ReportSelectionRow(title+" "+amount,false,selectedSupportKind==metric,()=>
            {
                supportFocus=null;
                selectedSupportKind=metric;
                Refresh(()=>
                {
                    foreach(var (key,choice) in choices)
                    {
                        choice.SetSelected(key==metric);
                        choice.RefreshStyle(key==metric);
                    }
                    HudRankings.ClearHudRows(distribution);
                    if(right!=distribution)HudRankings.ClearHudRows(right);
                    DrawMetric(metric);
                });
            },horizontalPadding:10);
            choices.Add(metric,entry);
            left.AddChild(entry.Root);
            entry.AddTitle(title,UtilityMetricIcon(SupportIconKey(metric,showReceivedSupport),battles,id),iconSize:new(26,26));
            ReportMetricBadge.Add(entry.Content,"SupportMetric",null,MetricAmount(metric,totals[metric]),22);
            var pick=entry.Action;
            entry.SetSelected(selectedSupportKind==metric);
            pick.Name="Support_"+MetricNodeKey(metric);
            pick.SetMeta("metric",metric);
            pick.SetMeta(showReceivedSupport?"recipient_id":"giver_id",id);
            pick.SetMeta("amount",(double)totals[metric]);
            ReportHints.Set(pick,SupportExplanation(metric,Member(id)),beside:true);
        }
        var relics=own.GroupBy(r=>RelicProjection.Id(r.Battle,id,r.Event.Source))
            .Where(g=>g.Key!=null).OrderBy(g=>Display(battles,id,g.Key!)).ToList();
        if(!showReceivedSupport && relics.Count>0)
        {
            overlay.Section(left,"teamSupportRelics:"+overlay.Navigation.currentRange+":"+id,ModText.Get("team.supportFromRelics"),host=>
            {
                foreach(var relic in relics)
                {
                    SupportRelicLink(host,id,relic.Key!,Display(battles,id,relic.Key!));
                    var amounts=relic.GroupBy(r=>r.Event.Kind).ToDictionary(g=>g.Key,g=>g.Sum(r=>r.Event.Amount));
                    var badges=new HFlowContainer();
                    host.AddChild(badges);
                    CardDetails.AddMetricBadges(badges,metrics.Where(amounts.ContainsKey)
                        .Select(k=>(k,SupportName(k,battles),MetricAmount(k,amounts[k]))),battles,id);
                }
            },defaultOpen:false,viewState:supportEffectSections);
        }

        if(selectedSupportKind==null)
        {
            Text(left,ModText.Get(showReceivedSupport?"team.noReceivedImpact":"team.noSupportRecorded"),true);
            return;
        }
        DrawMetric(selectedSupportKind);
    }

    private void DrawSupportDetails(VBoxContainer right,List<PlayerReport> players,
        List<(BattleReport Battle,TeamSupportEvent Event)> selected,string owner,string kind)
    {
        if(supportFocus is {} focus)
        {
            selected=selected.Where(r=>focus.Axis=="members"?Peer(r.Event)==focus.Key:r.Battle.Id==focus.Key).ToList();
            right.AddChild(ActionButton(ModText.Get("chart.clearSelection"),()=>{supportFocus=null;overlay.refreshRequested=true;}));
        }
        DrawSupportPeers(right,players,selected,owner,kind);
    }

    private static void DrawSupportLoss(VBoxContainer host,BattleReport battle,TeamSupportEvent loss,string hint)
    {
        var enemy=battle.Enemies.Find(e=>e.Id==loss.EnemyId);
        var title=CardEventGroups.Join(RouteNavigation.FloorText(battle.Floor),loss.Round>0?GameLabels.Turn(loss.Round):"",
            enemy!=null?EnemyVitalsText.Name(battle,enemy):ModText.Get("common.unknownSource"));
        var row=new ReportDetailRow(host,title,null);
        string applied=CardEventGroups.Action(battle,loss.SourcePlayId,loss.Source,loss.GiverId);
        if(applied.Length>0)
            CardDetails.AddMetricBadges(row.Metrics,[("plays",ModText.Get("team.lossPlay"),applied)],[battle],loss.GiverId);
        if(loss.TriggerPlayId is {} trigger && battle.Plays.Find(p=>p.Id==trigger) is {} play)
        {
            var action=CardEventGroups.Action(battle,trigger,play.CardId,play.PlayerId);
            if(action.Length>0)
                hint+="\n"+ModText.Get("team.triggerPlay",CardEventGroups.Player(battle,play.PlayerId),
                    Display([battle],play.PlayerId,play.CardId),action);
        }
        AddSupportAmount(row.Metrics,[battle],loss.GiverId,loss.Kind,loss.Amount,hint,nodeName:"SupportLossAmount");
    }

    private string Peer(TeamSupportEvent e)=>showReceivedSupport?e.GiverId:e.RecipientId;

    private ChartPanel SupportTrend(List<BattleReport> battles,List<PlayerReport> players,
        List<(BattleReport Battle,TeamSupportEvent Event)> selected,string owner,string kind)
    {
        var members=players.Select(p=>p.Id).Where(id=>id!=owner).Concat(selected.Select(r=>Peer(r.Event))).Distinct().ToList();
        bool complete=battles.All(b=>TeamSupportHistory.Covers(b,kind)) &&
            !(overlay.Route.AggregateRange && overlay.Overview.MissingTrendRooms().Any());
        var contributions=selected.ToLookup(r=>Peer(r.Event));
        bool multiplePeers=contributions.Count(g=>g.Sum(r=>r.Event.Amount)>0)>1;
        ReportChart.Choice people=new("members",ModText.Get(showReceivedSupport?"chart.givers":"team.recipient"),
            ReportIcons.Metric(showReceivedSupport?"assist":"receivedAssist"),
            Categorical:true,DefaultKind:ChartKind.Horizontal);
        ReportChart.Choice rooms=new("rooms",ModText.Get("chart.rooms"),ReportIcons.Metric("rooms"));
        ReportChart.Choice[] axes=EffectMetrics.IsEnemyBenefit(kind)?[rooms]:battles.Count==1 && !overlay.Overview.MissingTrendRooms().Any()?[people]:
            multiplePeers?[people,rooms]:[rooms,people];
        var state=overlay.Contribution.TrendState("team:"+showReceivedSupport+":"+owner+":"+kind,ChartKind.Bars);
        ChartData Query(string metric,string axis)
        {
            if(supportFocus is {} focus && (focus.Axis!=axis ||
                (axis=="members"?!members.Contains(focus.Key):!battles.Any(b=>b.Id==focus.Key))))
            {
                supportFocus=null;
                overlay.refreshRequested=true;
            }
            if(axis=="members")
            {
                return new(members.Select(id=>new ChartPoint(id,RoomPage.RoomPlayerName(players,id),
                    contributions.Contains(id) || complete
                        ?contributions[id].Sum(r=>r.Event.Amount):null)).ToList(),Complete:complete);
            }
            var events=selected.ToLookup(r=>r.Battle);
            bool rate=overlay.preferences.ShowTurnRates;
            var points=battles.Select(b=>(Floor:b.Floor,Point:new ChartPoint(b.Id,RouteNavigation.FloorText(b.Floor),
                events.Contains(b) || TeamSupportHistory.Covers(b,kind)?events[b].Sum(r=>r.Event.Amount):null,
                BattleLabel(b),Weight:rate?overlay.ChartTurns(b,owner):null)));
            if(overlay.Route.AggregateRange)
                points=points.Concat(overlay.Overview.MissingTrendRooms().Select(s=>(s.Node.Floor,new ChartPoint(s.Id,RouteNavigation.FloorText(s.Node.Floor),null,RouteNavigation.RoomTitle(s)))));
            return new(points.OrderBy(p=>p.Floor).Select(p=>p.Point).ToList(),Weighted:rate);
        }
        var portraits=players.ToDictionary(p=>p.Id,p=>overlay.CharacterPortrait(p.CharacterId));
        var chart=ReportChart.Create([new(kind,SupportName(kind,battles),UtilityMetricIcon(SupportIconKey(kind,showReceivedSupport),battles,owner))],axes,Query,N,state,sharedKinds:overlay.Contribution.TrendState("teamChartKinds"),
            categoryIcon:id=>portraits.GetValueOrDefault(id),categoryColor:overlay.ReportPlayerColor,metricInSidebar:true);
        chart.Canvas.SelectedKey=supportFocus?.Key;
        chart.Canvas.PointSelected+=point=>
        {
            supportFocus=supportFocus==(state.Dimension,point.Key)?null:(state.Dimension,point.Key);
            if(supportFocus is {} focus)
                foreach(string member in members.Where(id=>focus.Axis!="members" || id==focus.Key))
                    supportEffectSections[PeerKey(owner,member,kind)]=true;
            if(overlay.chartScroll!=null)overlay.chartScroll.ScrollVertical=0;
            overlay.refreshRequested=true;
        };
        return chart;
    }

    private string PeerKey(string owner,string peer,string kind)=>$"supportPeer:{overlay.Navigation.currentRange}:{showReceivedSupport}:{owner}:{peer}:{kind}";

    private void DrawSupportPeers(VBoxContainer host,List<PlayerReport> players,
        List<(BattleReport Battle,TeamSupportEvent Event)> records,string owner,string kind)
    {
        bool enemyBenefit=EffectMetrics.IsEnemyBenefit(kind);
        if(enemyBenefit)
        {
            DrawSupportSources(host,players,records,owner,kind,"");
            return;
        }
        var byPeer=records.ToLookup(r=>Peer(r.Event));
        var peers=players.Select(p=>p.Id).Where(id=>id!=owner).Concat(byPeer.Select(g=>g.Key)).Distinct()
            .Where(id=>supportFocus is not {Axis:"members"} focus || id==focus.Key)
            .OrderByDescending(id=>byPeer[id].Sum(r=>r.Event.Amount)).ToList();
        foreach(string peer in peers)
        {
            string giver=showReceivedSupport?peer:owner;
            string recipient=showReceivedSupport?owner:peer;
            var rows=byPeer[peer].ToList();
            var battles=rows.Select(r=>r.Battle).Distinct().ToList();
            var total=rows.Sum(r=>r.Event.Amount);
            var summary=new HBoxContainer();
            if(showReceivedSupport && rows.Count>0 && overlay.Accolades.PlayerBadge(peer,overlay.ReportWidth<1600?32:144,'T') is {} title)
                summary.AddChild(title);
            if(rows.Count>0)summary.AddChild(overlay.CardDetails.CardDetailSummary(0,[(SupportIconKey(kind,showReceivedSupport),SupportName(kind,battles),MetricAmount(kind,total))],battles,giver));
            var toggle=overlay.Section(host,PeerKey(owner,peer,kind),RoomPage.RoomPlayerName(players,peer),
                body=>DrawSupportSources(body,players,rows,owner,kind,peer),
                defaultOpen:rows.Count>0 && (supportFocus!=null || peer==peers[0]),viewState:supportEffectSections,
                headerIcon:overlay.CharacterPortrait(players.Find(p=>p.Id==peer)?.CharacterId??""),
                headerRight:summary);
            toggle.Name=(showReceivedSupport?"ReceivedImpact_":"SupportRecipient_")+peer;
            toggle.SetMeta("giver_id",giver);
            toggle.SetMeta("recipient_id",recipient);
            toggle.SetMeta("metric",kind);
            toggle.SetMeta("amount",(double)total);
        }
    }

    private void DrawSupportSources(VBoxContainer body,List<PlayerReport> players,
        List<(BattleReport Battle,TeamSupportEvent Event)> rows,string owner,string kind,string peer)
    {
        bool enemyBenefit=EffectMetrics.IsEnemyBenefit(kind);
        string giver=showReceivedSupport?peer:owner;
        string recipient=showReceivedSupport?owner:peer;
        if(rows.Count==0)
            Text(body,ModText.Get(showReceivedSupport?"team.noReceivedFromPlayer":"team.noRecords"),true);
        foreach(var group in rows.GroupBy(r=>(r.Event.Source,r.Event.Subject,
            Relic:RelicProjection.Id(r.Battle,giver,r.Event.Source),
            Face:UtilitySource.For(giver,r.Event.Source,TeamSupportHistory.SourceFace(r.Battle,r.Event)).Variant,
            Card:r.Event.Card==null?null:(CardIdentity.FaceKey?)CardIdentity.Face(r.Event.Card)))
            .OrderByDescending(g=>g.Sum(r=>r.Event.Amount)))
        {
            var (source,subject,relic,face,card)=group.Key;
            var (battle,e)=group.First();
            string id=relic??source;
            var art=UtilityArt([battle],new UtilitySource(giver,id,face));
            string name=face==null?Display([battle],giver,id):ContributionPage.DeliverySourceName(battle,e);
            bool delivered=kind is "cardGiven" or "cardCreated" && subject.Length>0;
            Action? open=relic!=null?()=>overlay.Relic.OpenRelicDetails(giver,id):
                id.StartsWith("POTION.",StringComparison.Ordinal)?()=>overlay.Potion.OpenPotionDetails(recipient,new(giver,id)):null;
            Texture2D? icon=null;
            string label="";
            if(subject.Length>0 && (subject!=source || face!=card))
            {
                icon=delivered?art:UtilityArt([battle],new UtilitySource(recipient,subject));
                label=delivered?ModText.Get("common.from")+name:Display([battle],recipient,subject);
            }
            var direction=enemyBenefit?SupportExplanation(kind,RoomPage.RoomPlayerName(players,giver)):
                RoomPage.RoomPlayerName(players,giver)+" → "+RoomPage.RoomPlayerName(players,recipient);
            string mechanism=SupportMechanic(e);
            string hint=mechanism.Length>0?direction+"\n"+mechanism:direction;
            HBoxContainer metrics;
            if(kind==TeamSupportEvent.ExtraHpLoss || enemyBenefit)
            {
                metrics=new HBoxContainer();
                var key=PeerKey(owner,peer,kind)+":"+group.Key;
                var loss=overlay.Section(body,key,name,items=>
                {
                    foreach(var item in group)DrawSupportLoss(items,item.Battle,item.Event,hint);
                },defaultOpen:false,viewState:supportEffectSections,headerIcon:art,headerRight:metrics,local:true);
                loss.Name="SupportLossSource";
                ReportInspection.BindSourceInspection(loss,id,TeamSupportHistory.SourceFace(battle,e),art:art);
                loss.SetMeta("source",source);
                loss.SetMeta("subject",subject);
                loss.SetMeta("recipient_id",recipient);
                loss.SetMeta("giver_id",giver);
                if(open!=null)
                {
                    var link=ActionButton("›",open);
                    link.AccessibilityName=ModText.Get(relic!=null?"common.viewRelicDetails":"common.viewPotionDetails");
                    ReportHints.Set(link,link.AccessibilityName);
                    metrics.AddChild(link);
                }
            }
            else
            {
                var picture=delivered?RecordedCardArt(e.Card,subject):art;
                var line=new ReportDetailRow(body,delivered?UtilityCardName(e.Card,subject,e.Card?.UpgradeLevel??0):name,picture,open);
                ReportInspection.BindSourceInspection(line.Target,delivered?subject:id,
                    delivered?e.Card:TeamSupportHistory.SourceFace(battle,e),art:picture);
                metrics=line.Metrics;
            }
            AddSupportAmount(metrics,[battle],giver,kind,group.Sum(r=>r.Event.Amount),hint,id,
                showReceivedSupport?"ReceivedImpactMetric":"SupportAmount",icon,label,received:showReceivedSupport);
        }
    }
}
