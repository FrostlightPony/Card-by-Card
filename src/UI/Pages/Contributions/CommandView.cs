using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class ContributionPage
{
    private (DamageVariant Variant,BattleReport? Battle)? commandFocus;

    internal CommandVisit? RunEnd=>overlay.History.viewedArchive is {} archive?archive.CommandEnd:ModRuntime.CommandEnd;
    internal static string EndName(CommandVisit action)=>ModText.Get(action.Command=="die"?"history.defeat":"history.victory");

    internal void OpenCommand(string issuer,DeckContributions? card=null,BattleReport? battle=null)
    {
        bool fromRoom=overlay.viewingRoom;
        OpenContributionSource(new(issuer,CommandSource.Id),Page.Contributions,rememberSource:true);
        if(fromRoom)overlay.scope=Scope.Run;
        commandFocus=card==null?null:(DamageDefinition(card.Row),battle);
        contributionOrigin="all";
        if(IsAverage(combinedSort))combinedSort="damage";
    }

    internal void CommandLink(Container host,BattleReport? battle,string issuer,string? hint=null,bool showPlayer=false,string? instance=null)
    {
        string title=ModText.Get("origin.console");
        if(showPlayer && battle!=null)title=CardEventGroups.Join(CardEventGroups.Player(battle,issuer),title);
        void Open()
        {
            OpenCommand(issuer);
            if(instance==null)return;
            bool Matches(StatEntry e)=>e.PlayerId==CommandSource.Account(issuer) && e.Potion?.InstanceId==instance;
            var all=overlay.History.viewedArchive?.Battles??ModRuntime.History;
            var stops=overlay.Route.stops.Where(s=>s.Room.CommandEffects?.Exists(Matches)==true ||
                all.Any(b=>b.Id==s.BattleId && b.Entries.Exists(Matches))).Take(2).ToArray();
            if(stops.Length!=1)return;
            var stop=stops[0];
            if(stop!=null && !overlay.Route.scopedStops.Contains(stop))
            {
                if(stop.BattleId.Length>0)overlay.Route.SelectStop(stop.Id);
                else overlay.scope=Scope.Run;
            }
        }
        var button=ActionButton(title,Open,clipText:false);
        button.Name="CommandSourceLink";
        button.Icon=ReportIcons.Metric("command");
        button.ExpandIcon=true;
        button.AddThemeConstantOverride("icon_max_width",21);
        button.AddThemeColorOverride("font_color",OriginColor("console"));
        button.SetMeta("player_id",issuer);
        if(!string.IsNullOrEmpty(hint))ReportHints.Set(button,hint);
        host.AddChild(button);
    }

    private ReportDetailRow CommandOriginRow(VBoxContainer host,string title,string hint,string owner,
        DeckContributions card,BattleReport? battle=null)
    {
        var row=card.Row;
        bool known=row.CreationDetails.Any(c=>c.Event.Card?.FromConsole==true && c.Event.InstanceId.Length>0 &&
            c.Event.RecipientId==owner && (battle==null || battle==c.Battle)) ||
            row.Origin=="deck" && (row.RunInstanceId.Length>0 || row.Visits.Any(v=>v.Face.RunInstanceId.Length>0));
        if(!known)return new(host,title,null,hint:hint);
        var link=new ReportDetailRow(host,title,ReportIcons.Metric("command"),()=>OpenCommand(owner,card,battle),hint:hint);
        link.Target.Name="CommandOrigin";
        link.Target.AddThemeColorOverride("font_color",OriginColor("console"));
        return link;
    }

    private void DrawCommands(VBoxContainer host,VBoxContainer? trends,List<BattleReport> battles,
        ContributionSource row,CommandReport report)
    {
        string issuer=row.Source.Owner;
        bool Used(string id)=>battles.Any(b=>b.PotionUses.Exists(u=>u.Potion?.InstanceId==id)) ||
            overlay.Rooms.EffectRooms(battles).Any(s=>s.Room.PotionUses.Exists(u=>u.Potion?.InstanceId==id));
        var players=battles.SelectMany(b=>b.Players).DistinctBy(p=>p.Id).ToList();
        if(players.Count>1)
            _=new ReportDetailRow(host,RoomPage.RoomPlayerName(players,issuer),
                overlay.CharacterPortrait(players.Find(p=>p.Id==issuer)?.CharacterId??""));
        DrawResultPair(host,row);
        var category=overlay.page;
        var selection=category==Page.Block?blockDetailSelection:category==Page.Damage?damageDetailSelection:utilityDetailSelection;
        if(battles.Count>0 && (row.Results?.Lines.Count>0 || row.Effects.Count>0))
            DrawSourceTrend(trends??host,battles,row,category==Page.Contributions?null:category,selection);
        bool Visible(BattleReport battle,int? round)=>(selection.Battle==null || selection.Battle==battle) &&
            (selection.AllRounds || round==selection.Round);
        string When(int floor,int? round)=>CardEventGroups.Join(battles.Count>1 || round==null?RouteNavigation.FloorText(floor):"",
            round is >0?GameLabels.Turn(round.Value):"");
        void Visit(VBoxContainer body,RouteNavigation.RouteStop? stop,string title,CommandVisit action)
        {
            void Open()
            {
                overlay.Navigation.RememberReport();
                overlay.page=Page.Overview;
                overlay.Route.SelectStop(stop!.Id);
                overlay.resetScroll=overlay.refreshRequested=true;
            }
            _=new ReportDetailRow(body,title,null,stop==null?null:Open,hint:action.Command);
        }
        if(report.RunEnd is {} runEnd)Visit(host,null,EndName(runEnd),runEnd);
        if(report.Visits.Count+report.Endings.Count>0)
            overlay.Section(host,"commandRooms",ModText.Get("contributions.group.rooms"),body=>
            {
                foreach(var (room,visit) in report.Visits)
                    if(overlay.Route.stops.Find(s=>s.Room==room) is {} stop)
                        Visit(body,stop,room.CommandAct==visit?RouteNavigation.ActText(stop.Node.Act):RouteNavigation.RouteCaption(stop),visit);
                foreach(var (battle,end) in report.Endings)
                    Visit(body,overlay.Route.stops.Find(s=>s.BattleId==battle.Id),
                        CardEventGroups.Join(BattleLabel(battle),EndName(end)),end);
            },local:true);
        if(report.Cards.Count>0)
            overlay.Section(host,"commandCards",ModText.Get("origin.consoleFilter"),body=>
            {
                foreach(var card in report.Cards.OrderByDescending(c=>commandFocus?.Variant==DamageDefinition(c.Row)))
                {
                    var face=card.Row;
                    void Draw(string place,string? hint,decimal? count)
                    {
                        string title=CardEventGroups.Join(DamageName(battles,face.CardId,face),place);
                        var line=new ReportDetailRow(body,title,RecordedCardArt(face,face.CardId),
                            ()=>overlay.DeckLinks.FocusContributionCard(card,Page.Contributions,owner:issuer),hint:hint);
                        line.Target.Name="CommandCard";
                        line.Target.SetMeta("card_id",face.CardId);
                        if(count>0)CardDetails.AddMetricBadges(line.Metrics,[CommandCount(count.Value)],battles,issuer);
                    }
                    if(face.CreationDetails.Count==0)
                        Draw(ModText.Get("origin.deck"),face.ConsoleCommand,face.CountKnown?face.Count:null);
                    else foreach(var group in face.CreationDetails.Where(c=>Visible(c.Battle,c.Event.Round))
                        .GroupBy(c=>(c.Battle,c.Event.Round,c.Event.ConsolePile,c.Event.Card?.ConsoleCommand))
                        .OrderByDescending(g=>commandFocus?.Battle==g.Key.Battle))
                    {
                        var (battle,round,pile,hint)=group.Key;
                        string destination=GameLabels.Pile(pile??"");
                        Draw(CardEventGroups.Join(destination is "" or "—"?"":"→ "+destination,When(battle.Floor,round)),
                            hint,group.Sum(c=>c.Count));
                    }
                }
            },local:true);
        if(report.Changes.Count+report.DeckChanges.Count>0)
            overlay.Section(host,"commandChanges",ModText.Get("cardChanges.title"),body=>
            {
                foreach(var (floor,change) in report.DeckChanges)
                {
                    Text(body,RouteNavigation.FloorText(floor),true);
                    overlay.CardDetails.DrawCardChangeRows(body,null,[change]);
                }
                foreach(var (battle,change) in report.Changes.Where(c=>Visible(c.Battle,c.Change.Round)))
                {
                    var face=change.Card;
                    var card=overlay.reports.Contributions(battles,change.RecipientId,splitGeneratedBySource:true)
                        .Find(c=>c.Row.Modifications?.Any(m=>m.Change==change)==true);
                    var line=new ReportDetailRow(body,CardEventGroups.Join(When(battle.Floor,change.Round),
                        UtilityCardName(face,face.CardId,face.UpgradeLevel)),RecordedCardArt(face,face.CardId),
                        card==null?null:()=>overlay.DeckLinks.FocusContributionCard(card,Page.Contributions,owner:change.RecipientId),hint:change.CommandAction?.Command);
                    CardDetails.AddMetricBadges(line.Metrics,[(change.Metric,MetricName(change.Metric),
                        N(change.Before)+" → "+N(change.After))],[battle],issuer);
                }
            },local:true);
        if(report.Hits.Count>0)
            overlay.Section(host,"commandDamage",GameLabels.Damage,body=>
            {
                foreach(var (battle,hit,direct,extra) in report.Hits.Where(h=>Visible(h.Battle,h.Hit.Round)))
                {
                    string target=EnemyVitalsText.Target(battle,hit.TargetId);
                    string source=hit.Source==CommandSource.Id?"":Display([battle],hit.PlayerId,hit.Source);
                    if(direct>0)
                    {
                        var line=new ReportDetailRow(body,CardEventGroups.Join(When(battle.Floor,hit.Round),source,target),
                            UtilityArt([battle],new(issuer,hit.Source)),hint:hit.CommandAction?.Command);
                        CardDetails.AddMetricBadges(line.Metrics,[("damage",GameLabels.Damage,N(direct))],[battle],issuer);
                    }
                    if(extra<=0)continue;
                    foreach(var share in hit.Contributions.Where(p=>p.PlayerId==CommandSource.Account(issuer) && p.Amount>0))
                    {
                        string power=share.EffectSource.Length>0?share.EffectSource:share.Source;
                        var title=CardEventGroups.Join(When(battle.Floor,hit.Round),Display([battle],issuer,power),"→",
                            CardEventGroups.Player(battle,hit.PlayerId),source);
                        var line=new ReportDetailRow(body,title,UtilityArt([battle],new(issuer,power)),
                            ()=>OpenProvider(battles,new(hit.PlayerId,hit.Source),battle,hit.PlayId),hint:CardEventGroups.Join(target,share.CommandAction?.Command??""));
                        CardDetails.AddMetricBadges(line.Metrics,[("bonus",ModText.Get("sort.provided"),"+"+N(share.Amount))],[battle],issuer);
                    }
                }
            },local:true);
        if(report.Powers.Count>0)
            overlay.Section(host,"commandPowers",ModText.Get("command.powers"),body=>
            {
                foreach(var (battle,p) in report.Powers.Where(p=>Visible(p.Battle,p.Change.Round)))
                {
                    string target=p.Enemy?EnemyVitalsText.Target(battle,p.Recipient):RoomPage.RoomPlayerName(players,p.Recipient);
                    var line=new ReportDetailRow(body,CardEventGroups.Join(When(battle.Floor,p.Round),
                        Display([battle],issuer,p.Power),"→",target),UtilityArt([battle],new(issuer,p.Power)),hint:p.Action.Command);
                    ReportMetricBadge.Add(line.Metrics,"PowerChange",null,$"{p.Before} → {p.After}",18);
                }
            },local:true);
        bool HasPowerDetail(StatEntry e)=>e.CommandAction?.ExecutionId is {} id &&
            (EffectMetrics.IsBuff(e.Metric) || EffectMetrics.IsDebuff(e.Metric) || e.Metric=="powerStacksReduced") &&
            report.Powers.Exists(p=>p.Change.Action.ExecutionId==id);
        if(report.Items.Any(i=>!HasPowerDetail(i.Entry)))
            overlay.Section(host,"commandEffects",ModText.Get("details.effectBreakdown"),body=>
            {
                foreach(var (floor,battle,e) in report.Items)
                {
                    if(HasPowerDetail(e))continue;
                    string recipient=e.RecipientId??issuer;
                    string target=battle!=null && EffectMetrics.IsEnemyBenefit(e.Metric)?EnemyVitalsText.Target(battle,recipient):
                        recipient!=issuer?RoomPage.RoomPlayerName(players,recipient):"";
                    string name=e.RelicId!=null?Display(battles,recipient,e.RelicId):e.Potion?.Name??
                        UtilityMetricName(e.Metric,battles,row.Source);
                    var icon=e.RelicId!=null?RoomPage.ItemTexture("relic",e.RelicId):
                        e.Potion!=null?RoomPage.ItemTexture("potion",e.Potion.Id):UtilityMetricIcon(e.Metric,battles,issuer);
                    Action? open=e.RelicId!=null?()=>overlay.Relic.OpenRelicDetails(recipient,e.RelicId):
                        e.Potion is {InstanceId.Length:>0} bottle && Used(bottle.InstanceId)
                            ?()=>overlay.Potion.OpenPotionDetails(recipient,new(recipient,bottle.Id)):null;
                    void Draw(int? round,decimal amount)
                    {
                        if(battle!=null && !Visible(battle,round))return;
                        var line=new ReportDetailRow(body,CardEventGroups.Join(When(floor,round),name,
                            target.Length>0?"→ "+target:""),icon,open,hint:e.CommandAction?.Command);
                        CardDetails.AddMetricBadges(line.Metrics,[(e.Metric,UtilityMetricName(e.Metric,battles,row.Source),
                            UtilityAmount(e.Metric,amount))],battles,issuer);
                    }
                    if(e.AppliedByRound!=null && e.AppliedByRound.Values.Sum()==e.Amount)
                        foreach(var (round,amount) in e.AppliedByRound)Draw(round,amount);
                    else Draw(null,e.Amount);
                }
            },local:true);
        foreach(var (battle,change,recipient) in report.PlayerHealth)
        {
            if(!Visible(battle,change.Round))continue;
            var line=new ReportDetailRow(host,CardEventGroups.Join(When(battle.Floor,change.Round),
                RoomPage.RoomPlayerName(players,recipient)),null,hint:change.CommandAction?.Command??change.Command);
            ReportMetricBadge.Add(line.Metrics,"PlayerLifeChange",RoomPage.HealthIcon(),$"{change.Before} → {change.After}",18);
        }
        if(report.Health.Count>0)
            overlay.Section(host,"commandHealth",ModText.Get("enemy.healthChanges"),body=>
            {
                foreach(var (battle,change) in report.Health.Where(h=>Visible(h.Battle,h.Change.Round)))
                {
                    var line=new ReportDetailRow(body,CardEventGroups.Join(When(battle.Floor,change.Round),EnemyVitalsText.Target(battle,change.TargetId)),
                        null,hint:change.CommandAction?.Command??change.Command);
                    ReportMetricBadge.Add(line.Metrics,"HealthChange",RoomPage.HealthIcon(),$"{change.Before} → {change.After}",18);
                }
            },local:true);
    }
}
