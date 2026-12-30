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

internal sealed partial class TeamPage
{
    private sealed class SupportPath
    {
        internal string Peer="";
        internal SupportBreakdown.Source? Source;
        internal UtilitySource? Target;
        internal int SourceIndex,TargetIndex,First,Expanded=-1;
        internal bool ShowingItems;
    }
    private SupportPath path=new();

    private static void HitCount(Container host,List<BattleReport> battles,string player,int count)=>
        CardDetails.AddMetricBadges(host,[("hitCount",ModText.Get("accolade.metric.hits"),SupportNumber(count))],battles,player);

    private void DrawSupportDetails(VBoxContainer host,List<PlayerReport> players,List<BattleReport> battles,
        List<(BattleReport Battle,TeamSupportEvent Event)> rows,string owner,string kind,string filter,Action clear)
    {
        // Keep the chart and the other columns alive, even in the two-column layout.
        void ResetBody()
        {
            HudRankings.ClearHudRows(host);
            if(overlay.chartScroll!=null)overlay.chartScroll.ScrollVertical=0;
            if(filter.Length>0)ReportChart.AddSelection(host,"SupportClear",filter,clear);
        }
        void Peers()
        {
            ResetBody();
            path.Source=null;
            path.ShowingItems=false;
            DrawSupportPeers(host,players,rows,owner,kind,Open);
        }
        void Open(string peer,SupportBreakdown.Group source)
        {
            var (battle,e)=source.Rows[0];
            var giver=e.GiverId;
            var recipient=e.RecipientId;
            var provider=source.Key.Provider;
            var origin=provider.Variant!=null?ContributionPage.DeliverySourceName(battle,e):Display([battle],giver,provider.Id);
            var direction=RoomPage.RoomPlayerName(players,giver)+" → "+RoomPage.RoomPlayerName(players,recipient);
            var targets=kind=="bonusDamage"?SupportBreakdown.Targets(source.Rows):source.Rows.GroupBy(r=>r.Battle)
                .Select(g=>new SupportBreakdown.Target(new(recipient,g.Key.Id),null,
                    g.Select(r=>new SupportBreakdown.Settlement(r.Battle,r.Event,null,r.Event.Amount)).ToList())).ToList();

            void Bar(string title,Action back,decimal total)
            {
                ResetBody();
                var row=new HBoxContainer {Name="SupportPath"};
                host.AddChild(row);
                var button=ActionButton("‹",back,clipText:false);
                ReportPages.StyleArrow(button);
                button.Name="SupportBack";
                button.AccessibilityName=ModText.Get("navigation.previous");
                ReportHints.Set(button,button.AccessibilityName);
                row.AddChild(button);
                var caption=ActionButton(title,Peers);
                caption.Name="SupportPlayers";
                caption.Alignment=HorizontalAlignment.Left;
                caption.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
                caption.Icon=CommandSource.IsAccount(peer)?ReportIcons.Metric("command"):overlay.CharacterPortrait(players.Find(p=>p.Id==peer)?.CharacterId??"");
                caption.ExpandIcon=caption.Icon!=null;
                caption.AddThemeConstantOverride("icon_max_width",32);
                ReportHints.Set(caption,title==direction?ModText.Get("team.players"):direction+"\n"+ModText.Get("team.players"));
                ReportHints.WhenClipped(caption);
                row.AddChild(caption);
                AddSupportAmount(row,[battle],giver,kind,total,direction,provider.Id,"SupportSubtotal",received:showReceivedSupport);
            }
            void Targets()
            {
                path.ShowingItems=false;
                Bar(direction,Peers,source.Total);
                var title=new ReportDetailRow(host,origin,UtilityArt([battle],provider),
                    SourceIdentity.Known(provider.Id)?()=>overlay.Contribution.OpenProvider(battles,provider,battle,e.SourcePlayId):null);
                ReportInspection.BindSourceInspection(title.Target,provider.Id,TeamSupportHistory.SourceFace(battle,e));
                if(kind=="bonusDamage")
                {
                    if(targets.All(t=>t.Items.All(item=>item.Hit!=null)))
                        HitCount(title.Metrics,[battle],giver,targets.Sum(t=>t.Items.Count));
                    Text(host,ModText.Get(targets.All(t=>t.Source.Id.StartsWith("CARD.",StringComparison.Ordinal))?
                        "team.boostedCards":"team.boostedSources"),true);
                }
                ReportPages.Draw(host,targets,path.TargetIndex,(page,batch)=>
                {
                    var shelf=kind=="bonusDamage"?OverviewPage.RewardShelf(page,"SupportTargets"):null;
                    foreach(var target in batch)
                    {
                        if(shelf!=null)DrawSupportCard(shelf,target,()=>Items(target));
                        else
                        {
                            var fight=target.Items[0].Battle;
                            var room=new ReportDetailRow(page,BattleLabel(fight),null,()=>Items(target));
                            room.Target.Name="SupportRoom";
                            AddSupportAmount(room.Metrics,[fight],giver,kind,target.Total,direction,received:showReceivedSupport);
                        }
                    }
                },first=>path.TargetIndex=first);
            }
            void Items(SupportBreakdown.Target target)
            {
                if(path.Target!=target.Source || path.Source!=source.Key){path.First=0;path.Expanded=-1;}
                path.Target=target.Source;
                path.ShowingItems=true;
                string name=kind=="bonusDamage"?TargetName(target):RouteNavigation.FloorText(target.Items[0].Battle.Floor);
                Bar(origin+" → "+name,Targets,target.Total);
                var list=new VBoxContainer {Name="SupportSettlements"};
                host.AddChild(list);
                ReportPages.Draw(list,target.Items,path.First,(page,batch)=>DrawSettlements(page,batch,origin,direction),first=>
                {
                    if(first!=path.First)path.Expanded=-1;
                    path.First=first;
                });
            }
            if(path.ShowingItems && targets.Find(t=>t.Source==path.Target) is {} target)Items(target);
            else Targets();
        }
        if(path.Source!=null && SupportBreakdown.Sources(rows.Where(r=>Peer(r.Event)==path.Peer).ToList())
            .Find(g=>g.Key==path.Source) is {} source)Open(path.Peer,source);
        else Peers();
    }

    private static string TargetName(SupportBreakdown.Target target)
    {
        string id=target.Source.Id;
        if(!SourceIdentity.Known(id))return ModText.Get("follow.unknown");
        return id.StartsWith("CARD.",StringComparison.Ordinal)?UtilityCardName(target.Card,id,target.Card?.UpgradeLevel??0):
            Display([target.Items[0].Battle],target.Source.Owner,id);
    }

    private void DrawSupportCard(HFlowContainer shelf,SupportBreakdown.Target target,Action open)
    {
        var (battle,e,_,_)=target.Items[0];
        var source=target.Source;
        string name=TargetName(target);
        var action=ActionButton("",open);
        action.Name="SupportTarget_"+MetricNodeKey(source.Id);
        action.SetMeta("source",source.Id);
        action.SetMeta("amount",(double)target.Total);
        var column=source.Id.StartsWith("CARD.",StringComparison.Ordinal)
            ?CardDetails.DrawCardResult(shelf,target.Card??new DeckCardSnapshot {CardId=source.Id,Name=name,UpgradeLevel=-1},open:action)
            :RoomPage.DrawOffer(shelf,new ShopOffer {Slot=shelf.GetChildCount().ToString(),Kind="choice",Name=name,ModelId=source.Id},
                132,false,showPrice:false,icon:UtilityArt([battle],source),tileAction:action);
        var values=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ShrinkCenter,MouseFilter=Control.MouseFilterEnum.Ignore};
        column.AddChild(values);
        CardDetails.AddMetricBadges(values,[(SupportIconKey(e.Kind,showReceivedSupport),SupportName(e.Kind),"+"+SupportNumber(target.Total))],
            [battle],e.GiverId,open:open,nodeName:"SupportTargetAmount");
        if(target.Items.All(item=>item.Hit!=null))HitCount(values,[battle],e.GiverId,target.Items.Count);
    }

    private void DrawSettlements(VBoxContainer page,IEnumerable<SupportBreakdown.Settlement> batch,string origin,string direction)
    {
        Button? expanded=null;
        int next=path.First;
        var folds=new Dictionary<string,bool>();
        foreach(var item in batch)
        {
            int index=next++;
            var (battle,e,hit,amount)=item;
            string turn=item.Round>0?GameLabels.Turn(item.Round):ModText.Get("follow.unknown");
            var enemy=battle.Enemies.Find(m=>m.Id==(hit?.TargetId??e.EnemyId));
            string location=RouteNavigation.FloorText(battle.Floor)+"  "+turn;
            if(enemy!=null)location+="  "+EnemyVitalsText.Name(battle,enemy);
            void Amount(Container row)=>AddSupportAmount(row,[battle],e.GiverId,e.Kind,amount,direction,
                nodeName:"SupportSettlementAmount",received:showReceivedSupport);
            if(hit==null)
            {
                string play=CardEventGroups.Action(battle,e.SourcePlayId,e.Source,e.GiverId);
                var row=new ReportDetailRow(page,location,null,hint:CardEventGroups.Join(BattleLabel(battle),play));
                if(e.Kind=="bonusDamage")Text(row.Metrics,ModText.Get("follow.unknown"),true);
                else if(e.Subject.Length>0 && e.Subject!=e.Source)
                {
                    var art=e.Card!=null?RecordedCardArt(e.Card,e.Subject):UtilityArt([battle],new UtilitySource(e.RecipientId,e.Subject));
                    var label=e.Card!=null?UtilityCardName(e.Card,e.Subject,e.Card.UpgradeLevel):Display([battle],e.RecipientId,e.Subject);
                    ReportMetricBadge.Add(row.Metrics,"SupportSubject",art,art==null?label:"",22,label);
                }
                Amount(row.Metrics);
                continue;
            }
            var badges=new HBoxContainer();
            decimal damage=hit.Blocked+hit.HpLoss;
            CardDetails.AddMetricBadges(badges,[("damage",MetricName("damage"),N(damage))],[battle],e.RecipientId);
            Amount(badges);
            var button=overlay.Section(page,index.ToString(),location,body=>
            {
                decimal other=damage-amount;
                bool raw=hit.Raw==other;
                var rest=new ReportMetricFormula.Term(UtilityMetricIcon("damage",[battle],e.RecipientId),N(other),
                    ModText.Get(raw?"damage.rawDamage":"team.remaining"),Hint:raw?null:ModText.Get("team.remainingHint"));
                var bonus=new ReportMetricFormula.Term(UtilityMetricIcon(SupportIconKey(e.Kind,showReceivedSupport),[battle],e.GiverId),
                    N(amount),SupportName(e.Kind),Hint:origin);
                var result=new ReportMetricFormula.Term(UtilityMetricIcon("damage",[battle],e.RecipientId),N(damage),MetricName("damage"));
                ReportMetricFormula.Add(body,"SupportFormula",[rest,bonus],result,direction);
            },path.Expanded==index,folds,badges,local:true);
            button.Name="SupportHit_"+index;
            button.SetMeta("amount",(double)amount);
            button.SetMeta("damage",(double)damage);
            button.AddThemeFontSizeOverride("font_size",18);
            ReportHints.Set(button,CardEventGroups.Join(BattleLabel(battle),turn,EnemyVitalsText.ForHit(battle,hit)));
            if(button.ButtonPressed)expanded=button;
            button.Toggled+=on=>
            {
                if(on && expanded!=null && expanded!=button)expanded.ButtonPressed=false;
                expanded=on?button:null;
                path.Expanded=on?index:-1;
            };
        }
    }
}
