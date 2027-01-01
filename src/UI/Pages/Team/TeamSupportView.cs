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

internal sealed partial class TeamPage(CombatReportOverlay overlay)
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
        var selection=(showReceivedSupport,selectedSupportKind,focus,path);
        return ()=>(showReceivedSupport,selectedSupportKind,focus,path)=selection;
    }

    internal string? selectedSupportKind;
    internal bool showReceivedSupport;
    private (string Axis,string Key)? focus;
    internal (string Axis,string Key)? supportFocus
    {
        get=>focus;
        set {focus=value;path=new();}
    }
    private readonly Dictionary<string,bool> supportEffectSections=new();
    internal static string SupportName(string kind,List<BattleReport>? battles=null) => kind switch
    {
        BlockContribution.Total => MetricName(kind),
        TeamProtection.ActualKey => ModText.Get("team.actualProtection"),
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
        "summon" => GameLabels.SummonAmount,
        OrbChannels.Kind => GameLabels.OrbsChanneled,
        "cardGiven" => ModText.Get("team.cardGiven"),
        "draw" => ModText.Get("team.draw"),
        "cardCreated" => ModText.Get("team.cardCreated"),
        "cardReplayed" or "cardAutoPlayed"=>MetricName(kind),
        _ when EffectMetrics.IsEnemyBenefit(kind) || EffectMetrics.RuleMetrics.Contains(kind)=>MetricName(kind),
        _ when EffectMetrics.IsGain(kind)=>ResourceMetricName(kind,battles??[]),
        _ => kind
    };

    private static string SupportNumber(decimal amount)=>amount>=1000
        ?amount.ToString("#,0.##",System.Globalization.CultureInfo.InvariantCulture):N(amount);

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
        return unit.Length>0?SupportNumber(amount)+" "+unit:SupportNumber(amount);
    }

    private string SupportExplanation(string kind,string member)
    {
        string key="team."+kind+(showReceivedSupport?"ReceivedHint":"Hint");
        if(kind==TeamProtection.ActualKey)return ModText.Get(key,member);
        if(kind=="equivalentBlock")return ModText.Get(key,member,GameLabels.Weak,GameLabels.Strength);
        if(kind=="bonusDamage")return ModText.Get(key,member,GameLabels.Strength,GameLabels.Vulnerable);
        if(EffectMetrics.IsEnemyBenefit(kind))return ModText.Get(key,member);
        if(kind is TeamSupportEvent.ExtraHpLoss or BlockContribution.Total or "prevented" or "block" or "legacyPrevented" or "cardGiven" or "cardCreated")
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
        TeamProtection.ActualKey=>"damagePrevented",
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
        string value=kind=="bonusDamage"?SupportNumber(amount):MetricAmount(kind,amount);
        CardDetails.AddMetricBadges(host,[(icon,name,value)],battles,owner,provider,nodeName:nodeName,explanation:hint);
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
            if(caption!=direction.AccessibilityName)ReportHints.Set(direction,direction.AccessibilityName);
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
        var own=records.Where(r=>showReceivedSupport?r.Event.RecipientId==id && CommandSource.Issuer(r.Event.GiverId)!=id:r.Event.GiverId==id).ToList();
        var byKind=own.ToLookup(r=>r.Event.Kind);
        var totals=byKind.ToDictionary(g=>g.Key,g=>g.Sum(r=>r.Event.Amount));
        var metrics=EffectMetrics.TeamKeys(totals.Keys).ToList();
        var protection=own.Where(r=>BlockContribution.TeamPart(r.Event.Kind)).ToList();
        var actual=own.Where(r=>TeamProtection.ActualPart(r.Event.Kind)).ToList();
        const string total=BlockContribution.Total;
        string fold=$"supportProtection:{id}:{showReceivedSupport}";
        bool Nested(string metric)=>BlockContribution.TeamPart(metric) || metric==TeamProtection.ActualKey ||
            metric=="prevented" && totals.ContainsKey("block") || metric=="petHeal" && totals.ContainsKey("summon");
        if(protection.Count>0)
        {
            totals[total]=protection.Sum(r=>r.Event.Amount);
            metrics.Insert(metrics.FindIndex(Nested),total);
            if(actual.Count>0 && (byKind.Contains("block") || byKind.Contains("summon")))
            {
                totals[TeamProtection.ActualKey]=actual.Sum(r=>r.Event.Amount);
                metrics.Add(TeamProtection.ActualKey);
            }
            if(selectedSupportKind is {} active && Nested(active) && !supportEffectSections.GetValueOrDefault(fold,true))
            {
                selectedSupportKind=total;
                supportFocus=null;
            }
        }
        if(selectedSupportKind==null || !metrics.Contains(selectedSupportKind))
        {
            supportFocus=null;
            selectedSupportKind=metrics.FirstOrDefault();
        }
        var (left,distribution,right)=ReportColumns.Statistics(overlay,"TeamSupportColumns","SupportMetrics","SupportChart","SupportDetails",20,39);
        ReportColumns.StatisticsHeading(left,overlay);
        var choices=new Dictionary<string,ReportSelectionRow>();
        void DrawMetric(string kind)
        {
            var selected=kind switch {total=>protection,TeamProtection.ActualKey=>actual,_=>byKind[kind].ToList()};
            var other=kind switch {"block"=>"prevented","prevented"=>"block",_=>null};
            var body=new VBoxContainer {Name="SupportBreakdown"};
            var chart=SupportTrend(battles,players,selected,other!=null?byKind[other].ToList():[],id,kind,
                (rows,filter,clear)=>DrawSupportDetails(body,players,battles,rows,id,kind,filter,clear));
            distribution.AddChild(chart);
            right.AddChild(body);
        }
        ReportSelectionRow Choice(string metric,bool compact=false)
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
            },horizontalPadding:compact?6:12,flat:true);
            choices.Add(metric,entry);
            var icon=UtilityMetricIcon(SupportIconKey(metric,showReceivedSupport),battles,id);
            if(compact)
            {
                entry.Root.SizeFlagsHorizontal=Control.SizeFlags.ShrinkEnd;
                entry.Root.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
                ReportMetricBadge.Add(entry.Content,"SupportMetric",icon,amount,18);
            }
            else entry.AddMetric(title,icon,amount,"SupportMetric");
            var pick=entry.Action;
            entry.SetSelected(selectedSupportKind==metric);
            pick.Name="Support_"+MetricNodeKey(metric);
            pick.SetMeta("metric",metric);
            pick.SetMeta(showReceivedSupport?"recipient_id":"giver_id",id);
            pick.SetMeta("amount",(double)totals[metric]);
            if(compact)ReportHints.Set(pick,title,beside:true);
            else
            {
                ReportHints.SetDetails(pick,[new(SupportExplanation(metric,Member(id)),icon)],beside:true);
                if(entry.MetricValue!=null)
                {
                    var lines=new List<ReportHints.Detail>();
                    if(metric==TeamProtection.ActualKey || metric==total && !supportEffectSections.GetValueOrDefault(fold,true))
                        foreach(var part in metrics.Where(k=>metric==total?BlockContribution.TeamPart(k):TeamProtection.ActualPart(k)))
                            lines.Add(new(SupportName(part,battles),UtilityMetricIcon(part,battles,id),SupportAmount(part,totals[part])));
                    ReportHints.SetDetailArea(pick,entry.MetricValue,lines);
                }
            }
            return entry;
        }
        foreach(string metric in metrics.Where(m=>!Nested(m)))
        {
            var entry=Choice(metric);
            if(metric!=total){left.AddChild(entry.Root);continue;}
            overlay.Section(left,fold,SupportName(total),body=>
            {
                foreach(string part in metrics.Where(BlockContribution.TeamPart))
                {
                    var row=Choice(part);
                    body.AddChild(row.Root);
                    string? related=part switch {"block"=>"prevented","summon"=>"petHeal",_=>null};
                    if(related!=null && totals.ContainsKey(related))row.Content.AddChild(Choice(related,true).Root);
                }
                if(totals.ContainsKey(TeamProtection.ActualKey))body.AddChild(Choice(TeamProtection.ActualKey).Root);
            },viewState:supportEffectSections,headerRight:entry.Root,headerAction:entry.Action,leadingToggle:true)
                .Name="SupportProtectionFold";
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

        var issued=records.Where(r=>r.Event.GiverId==CommandSource.Account(id)).ToList();
        if(!showReceivedSupport && issued.Count>0)
            overlay.Section(left,"issuedSupport:"+id,ModText.Get("origin.console"),body=>
            {
                foreach(var peer in issued.GroupBy(r=>EffectMetrics.IsEnemyBenefit(r.Event.Kind)?(string?)null:r.Event.RecipientId))
                {
                    var (battle,e)=peer.First();
                    string title=peer.Key!=null?RoomPage.RoomPlayerName(players,peer.Key):
                        peer.All(r=>r.Battle==battle && r.Event.EnemyId==e.EnemyId) && battle.Enemies.Find(enemy=>enemy.Id==e.EnemyId) is {} target?
                            EnemyVitalsText.Name(battle,target):GameLabels.Enemies;
                    var link=new ReportDetailRow(body,title,peer.Key==null?null:
                        overlay.CharacterPortrait(players.Find(p=>p.Id==peer.Key)?.CharacterId??""),()=>overlay.Contribution.OpenCommand(id));
                    CardDetails.AddMetricBadges(link.Metrics,peer.GroupBy(r=>r.Event.Kind).Select(g=>
                        (SupportIconKey(g.Key,false),SupportName(g.Key,battles),MetricAmount(g.Key,g.Sum(r=>r.Event.Amount)))),battles,id);
                }
            },local:true,headerIcon:ReportIcons.Metric("command"));
        if(selectedSupportKind==null)
        {
            if(showReceivedSupport || issued.Count==0)
                Text(left,ModText.Get(showReceivedSupport?"team.noReceivedImpact":"team.noSupportRecorded"),true);
            return;
        }
        DrawMetric(selectedSupportKind);
    }

    private static void DrawSupportLoss(VBoxContainer host,BattleReport battle,TeamSupportEvent loss,string hint)
    {
        var title=CardEventGroups.Join(RouteNavigation.FloorText(battle.Floor),loss.Round>0?GameLabels.Turn(loss.Round):"",
            EnemyVitalsText.Target(battle,loss.EnemyId));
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

    private string PeerKey(string owner,string peer,string kind)=>$"supportPeer:{overlay.Navigation.currentRange}:{showReceivedSupport}:{owner}:{peer}:{kind}";

    private void DrawSupportPeers(VBoxContainer host,List<PlayerReport> players,
        List<(BattleReport Battle,TeamSupportEvent Event)> records,string owner,string kind,Action<string,SupportBreakdown.Group> open)
    {
        bool enemyBenefit=EffectMetrics.IsEnemyBenefit(kind);
        if(enemyBenefit)
        {
            DrawSupportSources(host,players,records,owner,kind,"",open);
            return;
        }
        var byPeer=records.ToLookup(r=>Peer(r.Event));
        var peers=players.Select(p=>p.Id).Where(id=>id!=owner).Concat(byPeer.Select(g=>g.Key)).Distinct()
            .Where(id=>supportFocus is not {Axis:"members"} focus || id==focus.Key)
            .OrderByDescending(id=>byPeer[id].Sum(r=>r.Event.Amount)).ToList();
        ReportColumns.Heading(host,ModText.Get(showReceivedSupport?"chart.givers":"team.recipient"),ModText.Get("team.playerCount",peers.Count));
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
            if(rows.Count>0)summary.AddChild(overlay.CardDetails.CardDetailSummary(0,[(SupportIconKey(kind,showReceivedSupport),SupportName(kind,battles),
                kind=="bonusDamage"?"+"+SupportNumber(total):MetricAmount(kind,total))],battles,giver));
            var toggle=overlay.Section(host,PeerKey(owner,peer,kind),RoomPage.RoomPlayerName(players,peer),
                body=>DrawSupportSources(body,players,rows,owner,kind,peer,open),local:true,
                defaultOpen:rows.Count>0 && (supportFocus!=null || peer==peers[0]),viewState:supportEffectSections,
                headerIcon:CommandSource.IsAccount(peer)?ReportIcons.Metric("command"):overlay.CharacterPortrait(players.Find(p=>p.Id==peer)?.CharacterId??""),
                headerRight:summary,headerTint:ReportPalette.Paper.Lerp(overlay.ReportPlayerColor(peer),.11f));
            toggle.Name=(showReceivedSupport?"ReceivedImpact_":"SupportRecipient_")+peer;
            toggle.SetMeta("giver_id",giver);
            toggle.SetMeta("recipient_id",recipient);
            toggle.SetMeta("metric",kind);
            toggle.SetMeta("amount",(double)total);
        }
    }

    private void DrawSupportSources(VBoxContainer body,List<PlayerReport> players,
        List<(BattleReport Battle,TeamSupportEvent Event)> rows,string owner,string kind,string peer,Action<string,SupportBreakdown.Group> drill)
    {
        bool enemyBenefit=EffectMetrics.IsEnemyBenefit(kind);
        string giver=showReceivedSupport?peer:owner;
        string recipient=showReceivedSupport?owner:peer;
        if(rows.Count==0)
            Text(body,ModText.Get(showReceivedSupport?"team.noReceivedFromPlayer":"team.noRecords"),true);
        if(kind=="bonusDamage" && rows.Count>0)SourceHeading(body);
        var sources=SupportBreakdown.Sources(rows);
        ReportPages.Draw(body,sources,path.Peer==peer?path.SourceIndex:0,(page,groups)=>
        {
            foreach(var group in groups)DrawSource(page,group);
        });

        void DrawSource(VBoxContainer page,SupportBreakdown.Group group)
        {
            var (provider,subject,card)=group.Key;
            var (battle,e)=group.Rows[0];
            string source=e.Source,id=provider.Id;
            string? relic=id.StartsWith("RELIC.",StringComparison.Ordinal)?id:null;
            var face=provider.Variant;
            var art=UtilityArt([battle],provider);
            string name=face==null?Display([battle],giver,id):ContributionPage.DeliverySourceName(battle,e);
            bool delivered=kind is "cardGiven" or "cardCreated" && subject.Length>0;
            Action? open=CommandSource.IsAccount(giver)?()=>overlay.Contribution.OpenCommand(CommandSource.Issuer(giver)):
                relic!=null?()=>overlay.Relic.OpenRelicDetails(giver,id):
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
                var loss=overlay.Section(page,key,name,items=>
                {
                    ReportPages.Rows(items,group.Rows,(list,item)=>DrawSupportLoss(list,item.Battle,item.Event,hint));
                },defaultOpen:false,viewState:supportEffectSections,headerIcon:art,headerRight:metrics,local:true);
                loss.Name="SupportLossSource";
                ReportInspection.BindSourceInspection(loss,id,TeamSupportHistory.SourceFace(battle,e),art:art);
                loss.SetMeta("source",source);
                loss.SetMeta("subject",subject);
                loss.SetMeta("recipient_id",recipient);
                loss.SetMeta("giver_id",giver);
            }
            else
            {
                var picture=delivered?RecordedCardArt(e.Card,subject):art;
                void Show()
                {
                    path=new() {Peer=peer,SourceIndex=sources.IndexOf(group),Source=group.Key};
                    drill(peer,group);
                }
                if(kind=="bonusDamage")
                {
                    BonusSource(page,group,name,art,CardEventGroups.Join(hint,label),Show,open);
                    return;
                }
                var line=new ReportDetailRow(page,delivered?UtilityCardName(e.Card,subject,e.Card?.UpgradeLevel??0):name,picture,
                    delivered?null:Show);
                ReportHints.SetDetails(line.Target,[new(hint,picture)]);
                var action=delivered?ActionButton("›",Show,clipText:false):(Button)line.Target;
                if(delivered)
                {
                    ReportPages.StyleArrow(action);
                    line.Metrics.AddChild(action);
                }
                action.Name="SupportSource_"+MetricNodeKey(source);
                action.SetMeta("source",source);
                action.SetMeta("amount",(double)group.Total);
                action.AccessibilityName=direction+"  "+name+"  "+SupportAmount(kind,group.Total);
                ReportInspection.BindSourceInspection(line.Target,delivered?subject:id,
                    delivered?e.Card:TeamSupportHistory.SourceFace(battle,e),art:picture);
                metrics=line.Metrics;
            }
            AddItemLink(metrics,relic!=null,open);
            AddSupportAmount(metrics,[battle],giver,kind,group.Total,hint,id,
                showReceivedSupport?"ReceivedImpactMetric":"SupportAmount",icon,label,received:showReceivedSupport);
        }
    }
}
