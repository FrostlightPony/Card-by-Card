using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Charts;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class OverviewPage
{
    internal bool showBattleRewards=true;
    private bool battleRoomShown;

    internal IEnumerable<RouteNavigation.RouteStop> MissingTrendRooms()=>overlay.Route.scopedStops.Where(room=>overlay.Route.AggregateRange && room.BattleId.Length==0 && RouteNavigation.CombatStop(room));

    internal void DrawBattleOverviewMenu(VBoxContainer host)
    {
        var menu=RoomPage.RoomMenu(host,"BattleOverviewMenu");
        void SelectSection(bool rewards)
        {

            showBattleRewards=rewards;
            overlay.resetScroll=overlay.refreshRequested=true;
        }
        RoomPage.RoomMenuButton(menu,"BattleOverviewRewards",ModText.Get("rewards.enemiesAndRewards"),showBattleRewards,()=>SelectSection(true));
        RoomPage.RoomMenuButton(menu,"BattleOverviewStats",ModText.Get("common.playerStatistics"),!showBattleRewards,()=>SelectSection(false));
    }

    internal bool SplitOverview=>overlay.ReportWidth>=850;
    private bool EqualOverviewColumns=>overlay.ReportWidth<1180;

    internal (VBoxContainer First,VBoxContainer Second,VBoxContainer? Chart) OverviewColumns(VBoxContainer host,
        string name,string firstName,string secondName,string chartName,bool hasChart)
    {
        bool wide=SplitOverview;
        overlay.scroll.VerticalScrollMode=wide?ScrollContainer.ScrollMode.Disabled:ScrollContainer.ScrollMode.Auto;
        var layout=ReportColumns.Layout(host,name,wide,24,wide);
        var first=ReportColumns.Column(layout,firstName,1f,wide,out overlay.leftScroll,gapAfter:wide);
        bool separate=hasChart && overlay.ReportWidth>=1440;
        var second=ReportColumns.Column(layout,secondName,separate || EqualOverviewColumns?1f:2f,wide,out overlay.rightScroll,gapAfter:separate);
        var chart=separate?ReportColumns.Column(layout,chartName,1f,true,out overlay.chartScroll):hasChart?second:null;
        return(first,second,chart);
    }

    internal void DrawBattleRoom(VBoxContainer host,RouteNavigation.RouteStop? stop,BattleReport? battle)
        =>DrawBattleRoom(host,[(stop,battle)],aggregate:false);

    internal void DrawBattleRoom(VBoxContainer host,IReadOnlyList<(RouteNavigation.RouteStop? Stop,BattleReport? Battle)> rooms,bool aggregate)
    {
        var single=aggregate?default:rooms.Single();
        // On the first live opening, show enemies and results first. Tick drops
        // queued work if the player closes, navigates or the battle changes.
        bool deferDetails=!battleRoomShown && single.Battle is {Completed:false} && !overlay.History.BrowsingHistory;
        battleRoomShown=true;
        void Detail(Action draw)
        {
            if(deferDetails)overlay.pendingDetailRefresh+=draw;
            else draw();
        }
        var floors=aggregate && !overlay.Route.GroupSelected
            ?overlay.Route.scopedStops
                .GroupBy(s=>s.Node.Floor).OrderBy(g=>g.Key).Select(g=>g.Last()).ToList()
            :new List<RouteNavigation.RouteStop>();
        bool hasChart=overlay.selectedPlayer!=null && (aggregate?rooms.Count>0 || floors.Count>0:single.Battle?.Rounds is {Count:>0});
        VBoxContainer enemies,rewardColumn;
        VBoxContainer? chartColumn;
        if(aggregate)
        {
            overlay.scroll.VerticalScrollMode=ScrollContainer.ScrollMode.Auto;
            (enemies,rewardColumn,_,_)=ReportColumns.Add(host,"BattleRoomDetails","CombatEnemies","CombatRewards",
                SplitOverview,SplitOverview?24:12);

            chartColumn=hasChart?host:null;
        }
        else (enemies,rewardColumn,chartColumn)=OverviewColumns(host,"BattleRoomDetails","CombatEnemies","CombatRewards","CombatTrend",hasChart);
        if(aggregate)
        {
            DrawEncounterLoss(enemies,rooms);
            DrawCombatRewardSummary(rewardColumn,rooms);
        }
        else
        {
            overlay.Section(enemies,"combatEnemies",GameLabels.Enemies,group=>DrawRoomEnemies(group,single.Stop,single.Battle),
                viewState:overlay.Navigation.RoomFolds());
            var rewards=overlay.Section(rewardColumn,"combatRewards",ModText.Get("rewards.combatRewards"),
                group=>DrawRewards(group,single.Stop,single.Battle),viewState:overlay.Navigation.RoomFolds());
            if(single!=default)rewards.SetMeta("reward_room",single.Battle?.Id??single.Stop!.Id);
            if(single.Battle is {} fight && overlay.selectedPlayer is {} player)
            {
                var items=RouteRewards.CommandItems(single.Stop?.Room,fight,player).ToList();
                if(items.Count>0)overlay.Section(rewardColumn,"roomResults",ModText.Get("room.floorChanges"),
                    body=>overlay.Rooms.DrawCommandItems(body,items,fight.Players),viewState:overlay.Navigation.RoomFolds());
                if(fight.Players.Find(p=>p.Id==player)?.Life?.Commands is {Count:>0} changes)
                    overlay.Section(rewardColumn,"commandLife",GameLabels.Health,body=>
                    {
                        foreach(var change in changes)
                        {
                            var line=new ReportDetailRow(body,change.Round is int round?GameLabels.Turn(round):
                                ModText.Get("damage.unknownRound"),null);
                            overlay.Contribution.CommandLink(line.Metrics,fight,change.Issuer,change.CommandAction?.Command??change.Command,showPlayer:true);
                            ReportMetricBadge.Add(line.Metrics,"PlayerLifeChange",RoomPage.HealthIcon(),
                                $"{change.Before} → {change.After}",18);
                        }
                    },viewState:overlay.Navigation.RoomFolds());
                var sources=CardHighlight.Available(fight)?LeadingSources.Read(fight.Entries,player):null;
                overlay.Section(enemies,"combatSources",ModText.Get("overview.leadingDamageSources"),
                    group=>Detail(()=>DrawLeadingSources(group,null,[fight],player,fight.Entries,sources)),viewState:overlay.Navigation.RoomFolds());
                if(sources!=null)overlay.CardDetails.DrawCardHighlights(rewardColumn,fight,player,sources);
            }
        }
        if(chartColumn!=null && overlay.selectedPlayer is {} owner)
            overlay.Section(chartColumn,"combatRoundTrend",ModText.Get(floors.Count>0?"chart.routeTrend":aggregate?"chart.roomTrend":"chart.combatTrend"),
                group=>Detail(()=>DrawRoomTrend(group,rooms,floors,owner,aggregate)),viewState:overlay.Navigation.RoomFolds());

        void DrawRoomEnemies(VBoxContainer group,RouteNavigation.RouteStop? stop,BattleReport? battle)
        {
            if(stop?.Room.CommandAct is {} act)
                overlay.Rooms.DrawCommandVisit(group,act,battle?.Players??[],RouteNavigation.ActText(stop.Node.Act));
            if(stop?.Room.CommandVisit is {} visit)overlay.Rooms.DrawCommandVisit(group,visit,battle?.Players??[]);
            if(battle?.CommandEnd is {} ended)overlay.Rooms.DrawCommandVisit(group,ended,battle.Players);
            if(battle?.Enemies.Count>0)DrawEnemies(group,battle);
            else if(stop?.Room.MonsterIds.Count>0)
            {
                foreach(string name in RouteNavigation.MapEnemyNames(stop.Room))Text(group,name,true);
            }
            else Text(group,ModText.Get("common.enemyNamesUnavailable"),true);
        }

        void DrawRewards(VBoxContainer group,RouteNavigation.RouteStop? stop,BattleReport? battle)
        {
            if(battle is {Completed:false})
            {
                Text(group,ModText.Get("rewards.combatInProgress"),true);
                return;
            }
            var rewards=RouteRewards.ForCombat(stop?.Node,stop?.Room,overlay.selectedPlayer??"",battle);
            if(rewards is not {Count:>0})
            {
                Text(group,ModText.Get(rewards==null?"rewards.noRewardsRecorded":"rewards.noCombatRewards"),true);
                return;
            }

            float share=chartColumn!=null && chartColumn!=rewardColumn?1f/3:EqualOverviewColumns?.5f:2f/3;
            float available=SplitOverview?(overlay.ReportWidth-160)*share:overlay.ReportWidth-136;
            DrawRouteRewards(group,rewards,available);
        }
    }

    private static IEnumerable<ContributionTrend.Sample> Applications(BattleReport battle,string owner,string? metric=null)=>
        battle.Entries.Where(e=>e.PlayerId==owner && (metric==null?EffectMetrics.IsAppliedStacks(e.Metric):e.Metric==metric))
            .SelectMany(e=>ContributionTrend.Applications(battle,new(owner,e.Source,e.PlayId,e.TriggerPlayerId,e.Trigger,e.TriggerPlayId),
                e.Timing,e.Metric,e.Amount,e.AppliedByRound));

    private void DrawRoomTrend(VBoxContainer host,IReadOnlyList<(RouteNavigation.RouteStop? Stop,BattleReport? Battle)> rooms,
        IReadOnlyList<RouteNavigation.RouteStop> floors,string owner,bool aggregate)
    {
        var battles=rooms.Select(room=>room.Battle).OfType<BattleReport>().Distinct().ToList();
        var metrics=new[]{ContributionTrend.TotalDamage,"damage","blockGained","draw"}
            .Select(metric=>overlay.Contribution.SourceMetricChoice(metric,battles,new(owner,""),null)).ToList();
        var indirect=new Dictionary<BattleReport,List<ContributionTrend.Sample>>();
        metrics.Add(new("hp",GameLabels.Health,UiTexture(HeartIcon),IsBalance:true));
        metrics.Add(new("hpLost",ModText.Get("chart.hpLost"),ReportIcons.Health("loss")));
        metrics.Add(new("gold",GameLabels.Gold,UiTexture(GoldIcon),IsBalance:true));
        var state=overlay.Contribution.TrendState("roomOverview");
        var doom=new DoomChart(state,()=>overlay.refreshRequested=true);
        DoomTimeline? timeline=null;
        var applications=battles.ToDictionary(b=>b,b=>Applications(b,owner).ToLookup(row=>row.Metric));
        var stackKeys=applications.Values.SelectMany(groups=>groups).Select(group=>group.Key).Distinct().Order().ToList();
        foreach(string key in stackKeys)
            metrics.Add(new(key,MetricName(key),UtilityMetricIcon(key,battles,owner)));
        ChartData Read(string metric,string dimension)
        {
            if(dimension=="floors")
            {
                var latest=overlay.History.viewedArchive==null?overlay.Route.stops.LastOrDefault():null;
                return new(floors.Select(stop=>
                {
                    var snapshot=stop.Room.PlayerVitals.GetValueOrDefault(owner);
                    var floor=stop.Room==stop.Node.Rooms.LastOrDefault()?RecordedFloorVitals(stop.Node,owner):null;
                    var vitals=stop==latest?snapshot??floor:floor??snapshot;
                    string types=string.Join(" → ",overlay.Route.scopedStops.Where(s=>s.Node==stop.Node).Select(s=>RouteNavigation.RoomName(s.Room.RoomType)).Distinct());
                    if(types.Length==0)types=RouteNavigation.RoomName(stop.Node.MapType);
                    string detail=CardEventGroups.Join(types,metric=="gold"?GameLabels.Gold:GameLabels.Health);
                    return new ChartPoint(stop.Node.Id,RouteNavigation.FloorText(stop.Node.Floor),metric=="gold"?vitals?.Gold:vitals?.Hp,detail);
                }).ToList());
            }
            decimal? Value(BattleReport? battle,int round,string key)
            {
                if(battle==null || !battle.Players.Any(player=>player.Id==owner))return null;
                if(key is "hp" or "gold")
                {
                    var vitals=RoundStateProjection.Vitals(battle,owner,round);
                    if(round<=0)vitals??=battle.Players.Find(player=>player.Id==owner)?.Vitals;
                    return key=="hp"?vitals?.Hp:vitals?.Gold;
                }
                if(key=="hpLost")return RoundStateProjection.HealthLoss(battle,owner,round);
                var totals=RoundTotals.Read(battle,owner,round);
                if(EffectMetrics.IsAppliedStacks(key))
                {
                    var rows=applications[battle][key];
                    return round==0?rows.Sum(row=>row.Amount):ContributionTrend.RoundAmount(rows,round,totals!=null);
                }
                if(key is not ("damage" or ContributionTrend.TotalDamage))return key=="blockGained"?totals?.Block:totals?.Drawn;
                if(totals==null)return null;
                if(key==ContributionTrend.TotalDamage)return totals.Damage+(doom.ByApplication?[battle].Shift(round)??0);
                if(!indirect.TryGetValue(battle,out var payouts))
                    indirect[battle]=payouts=ContributionTrend.PlayerIndirectDamage(battle,owner);
                if(round>0 && payouts.Any(s=>s.Round is null or <=0))return null;
                return Math.Max(0,totals.Damage-payouts.Where(s=>round==0 || s.Round==round).Sum(s=>s.Amount));

            }
            if(metric==ContributionTrend.TotalDamage)
            {
                timeline??=DoomTimeline.ForPlayers(battles,id=>id==owner);
                doom.Select(timeline,battles,dimension!="rooms");
            }
            string? comparison=doom.Name;
            bool paired=comparison!=null;
            decimal? Comparison(BattleReport? battle,int round)=>battle!=null && battle.Players.Any(p=>p.Id==owner)
                ?doom.Value(battle,round==0?null:round):null;
            if(dimension=="roundMeans")
            {
                string name=metrics.First(choice=>choice.Key==metric).Name;
                string Detail(RoundAverages.Sample sample)=>sample.Count==0?ModText.Get("chart.missing"):
                    ModText.Get("chart.meanSample",sample.Count,N(sample.Total));
                var means=RoundAverages.Read(battles,(b,n)=>Value(b,n,metric),
                    paired?Comparison:null);
                return new(means.Select(p=>new ChartPoint("",GameLabels.Turn(p.Number),p.Primary.Mean,
                    paired?name+"  "+Detail(p.Primary)+"\n"+comparison+"  "+Detail(p.Secondary):Detail(p.Primary),
                    p.Secondary.Mean)).ToList(),paired?ModText.Get("chart.mean",comparison!):null);
            }
            bool rate=overlay.UseChartTurnRates(dimension,metric);
            ChartPoint Point(string id,string label,BattleReport? fight,int round,string detail="")=>
                new(id,label,Value(fight,round,metric),detail,Comparison(fight,round),
                    rate?overlay.ChartTurns(fight,owner):null);
            if(aggregate)
                return new(rooms.Select(room=>Point(room.Battle?.Id??room.Stop!.Id,
                    RouteNavigation.FloorText(room.Battle?.Floor??room.Stop!.Node.Floor),room.Battle,0,BattleEnemyTitle(room.Stop,room.Battle))).ToList(),comparison,Weighted:rate);
            var fight=battles.Single();
            var points=fight.Rounds!.OrderBy(round=>round.Number).Select(round=>
                Point(round.Number.ToString(),GameLabels.Turn(round.Number),fight,round.Number)).ToList();
            if(metric is "hp" or "gold")points.Add(new("latest",ModText.Get(fight.Completed?"roundState.ended":"roundState.currentRound"),Value(fight,0,metric)));
            string stackMetric=doom.Stacks?EffectMetrics.DoomStacks:metric;
            return new(points,comparison,ContributionPage.UnknownStackNote(stackMetric,applications[fight][stackMetric]));
        }
        string axis=aggregate?"rooms":"rounds";
        var battleAxis=new ReportChart.Choice(axis,ModText.Get("chart."+axis),ReportIcons.Metric(axis),IsRoundAxis:!aggregate);
        ReportChart.Choice[] axes=aggregate && rooms.Count>1 && battles.Any(b=>b.Rounds is {Count:>0})
            ?[battleAxis,new("roundMeans",ModText.Get("chart.rounds"),ReportIcons.Metric("rounds"),DefaultKind:ChartKind.Line,IsAverage:true)]
            :[battleAxis];
        ReportChart.Choice[] balanceAxes=floors.Count>0
            ?[new("floors",ModText.Get("chart.floors"),UiTexture(FloorIcon)),battleAxis]:[battleAxis];
        if(rooms.Count==0 && floors.Count>0)
        {
            metrics.RemoveAll(metric=>!metric.IsBalance);
            axes=balanceAxes=[balanceAxes[0]];
        }
        var chart=ReportChart.Create(metrics,axes,Read,N,state,
            choice=>choice.IsBalance?balanceAxes:axes,turnRates:overlay.preferences.ShowTurnRates,doom:doom);
        host.AddChild(chart);
        if(aggregate)chart.Canvas.PointSelected+=p=>{if(p.Key.Length>0)OpenChartRoom(rooms,p.Key,floors);};
    }

    private void OpenChartRoom(IReadOnlyList<(RouteNavigation.RouteStop? Stop,BattleReport? Battle)> rooms,string key,
        IReadOnlyList<RouteNavigation.RouteStop>? floors=null)
    {
        var stop=rooms.FirstOrDefault(r=>(r.Battle?.Id??r.Stop?.Id)==key).Stop??
            floors?.FirstOrDefault(s=>s.Node.Id==key);
        if(stop!=null){overlay.Navigation.RememberReport();overlay.Route.SelectStop(stop.Id);}
    }

    internal static float RewardTileWidth(float available)
    {
        // HFlowContainer wraps extra offers. Keep three cards readable on a typical wide screen.
        int count=Math.Clamp((int)((available-20)/164),1,3);
        return Math.Clamp(MathF.Floor((available-32-12*(count-1))/count),152,190);
    }

    internal static void DrawRouteRewards(VBoxContainer group,IReadOnlyList<RouteRewardReport> rewards,float available,
        List<PlayerReport>? players=null,string character="",bool groupedByRecipient=false)
    {
        float tileWidth=RewardTileWidth(available);
        static bool IsItem(RouteRewardReport r)=>r.ModelId.Length>0 && r.Kind is "RelicReward" or "PotionReward";
        static bool IsSharedGold(RouteRewardReport r)=>r.Kind=="GoldReward" && r.RecipientId.Length>0;
        var sharedGold=rewards.Where(IsSharedGold).ToList();
        if(sharedGold.Count>0 && !groupedByRecipient)
        {
            var gold=RewardShelf(group,"RewardGold");
            foreach(var reward in sharedGold)
                RoomPage.DrawOffer(gold,new ShopOffer {Slot=gold.GetChildCount().ToString(),Kind="choice",
                        Name=GameLabels.Gold+" "+N(reward.Amount)},tileWidth,reward.Status==RouteRewardStatus.Claimed,
                    showPrice:false,status:RewardStatus(reward,players),icon:RoomPage.ShopGoldTexture());
        }
        var goods=rewards.Where(r=>IsItem(r) || groupedByRecipient && IsSharedGold(r)).ToList();
        int cardGroups=rewards.Count(r=>r.Rounds.Count>0);
        int cardGroup=0;
        foreach(var reward in rewards.Where(r=>!IsItem(r) && !IsSharedGold(r)))
            DrawRouteReward(group,reward,tileWidth,reward.Rounds.Count>0 && cardGroups>1?++cardGroup:0,players);
        if(goods.Count==0)return;
        var shelf=RewardShelf(group,"RewardItems");
        foreach(var reward in goods.OrderByDescending(r=>r.Kind=="GoldReward"))
        {
            bool gold=reward.Kind=="GoldReward";
            string kind=gold?"choice":reward.Kind=="RelicReward"?"relic":"potion";
            var recipient=players?.Find(p=>p.Id==reward.RecipientId);
            RoomPage.DrawOffer(shelf,new ShopOffer {Slot=shelf.GetChildCount().ToString(),Kind=kind,ModelId=reward.ModelId,
                    Name=gold?GameLabels.Gold+" "+N(reward.Amount):""},
                tileWidth,reward.Status==RouteRewardStatus.Claimed,showPrice:false,
                status:groupedByRecipient?"":RewardStatus(reward,players),icon:gold?RoomPage.ShopGoldTexture():null,
                character:recipient?.CharacterId??character);
        }
    }

    private static string BattleEnemyTitle(RouteNavigation.RouteStop? stop,BattleReport? battle)
    {
        IEnumerable<string> names=battle?.Enemies.Count>0
            ?battle.Enemies.Select(enemy=>ModelLabel("MONSTER",enemy.ModelId,enemy.Name))
            :stop?.Room.MonsterIds.Select(id=>ModelLabel("MONSTER",id,id))??[];
        string title=string.Join(" · ",names.Where(name=>name.Length>0).Distinct());
        if(title.Length>0)return title;
        return battle!=null?ModelLabel("ENCOUNTER",battle.EncounterId,battle.Name):RouteNavigation.RoomTitle(stop!);
    }

    internal static HFlowContainer RewardShelf(VBoxContainer host,string name)
    {
        var shelf=new HFlowContainer {Name=name,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        shelf.AddThemeConstantOverride("h_separation",12);
        shelf.AddThemeConstantOverride("v_separation",6);
        host.AddChild(shelf);
        return shelf;
    }

    private static string RewardStatus(RouteRewardReport reward,List<PlayerReport>? players) => reward.Status switch
    {
        RouteRewardStatus.Claimed when reward.RecipientId.Length>0=>ModText.Get("rewards.claimedBy",
            RoomPage.RoomPlayerName(players,reward.RecipientId)),
        RouteRewardStatus.Claimed=>ModText.Get("rewards.claimed"),
        RouteRewardStatus.Skipped=>ModText.Get("rewards.skipped"),
        _=>""
    };

    private static void DrawRouteReward(VBoxContainer host,RouteRewardReport reward,float width,int cardGroup,List<PlayerReport>? players)
    {
        bool claimed=reward.Status==RouteRewardStatus.Claimed;
        bool closed=reward.Status!=RouteRewardStatus.Offered;
        if(reward.Rounds.Count==0)
        {
            string label=reward.ModelId.Length>0?Name(reward.ModelId):
                StringHelper.StripBbCode(GameLabels.Choice(reward.Label));
            var icon=reward.ModelId.Length>0?RoomPage.ItemTexture("",reward.ModelId):reward.Kind=="GoldReward"?RoomPage.ShopGoldTexture():null;
            if(reward.Kind=="GoldReward") label=GameLabels.Gold+"    "+N(reward.Amount);
            if(label.Length==0)label=reward.Kind;
            if(closed) label=RewardStatus(reward,players)+"    "+label;
            RoomPage.RoomLine(host,"CombatReward",label,icon,!claimed);
            return;
        }
        Text(host,(reward.Recovered?ModText.Get("rewards.recordedCards"):GameLabels.NativeTerm("static_hover_tips", "CARD_REWARD.title"))+(cardGroup>0?" "+cardGroup:""));
        for(int i=0;i<reward.Rounds.Count;i++)
        {
            var round=reward.Rounds[i];
            bool last=i==reward.Rounds.Count-1;
            if(i>0)Text(host,ModText.Get("rewards.afterReroll"),true);
            var cards=RewardShelf(host,"RewardCards");
            foreach(var card in round.Cards)
            {
                RoomPage.DrawOffer(cards,new ShopOffer {Slot=cards.GetChildCount().ToString(),Kind="card",ModelId=card.Face.CardId,
                    Name=card.Face.Name,UpgradeLevel=card.Face.UpgradeLevel,Card=card.Face},width,card.Selected,
                    showPrice:false,status:card.Selected?ModText.Get("rewards.cardGained"):
                        last && closed?ModText.Get("common.skippedCard"):"",provider:card.Provider,generation:card.Generation);
            }
            foreach(var action in round.Actions.Where(a=>a.Selected || last && !closed))
            {
                string label=StringHelper.StripBbCode(GameLabels.Choice(action.Label));
                RoomPage.RoomLine(host,"RewardAction",action.Selected?"✓  "+label:label,
                    action.Provider is {} p?RoomPage.ItemTexture("relic",p.Source,""):null,!action.Selected);
            }
        }
    }
}
