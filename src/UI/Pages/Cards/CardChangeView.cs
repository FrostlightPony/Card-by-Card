using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class CardDetails
{
    internal void DrawRelicChanges(VBoxContainer host,BattleReport battle,string owner,string relic,
        List<CardChangeReport> changes,bool severalFights,bool showLocation)
    {
        var rounds=changes.GroupBy(c=>c.Round).ToList();
        string key=$"relicChanges:{owner}:{relic}:{battle.Id}";
        Control Summary(IEnumerable<CardChangeReport> records)
        {
            var totals=records.GroupBy(c=>c.Metric)
                .Select(g=>(Metric:g.Key,Amount:g.Sum(c=>Math.Abs(c.After-c.Before))))
                .Where(x=>x.Amount>0 && CardStatsVo.IsPreviewMetric(x.Metric))
                .OrderBy(x=>CardStatsVo.RelicSummaryOrder(x.Metric)).Take(2)
                .Select(x=>(x.Metric,MetricName(x.Metric),ContributionPage.RelicSummaryValue(x.Metric,x.Amount,false,false))).ToList();
            return CardDetailSummary(0,totals,[battle],owner);
        }
        void DrawChanges(VBoxContainer list,IEnumerable<CardChangeReport> records,string location,bool roundInHeader=false)
        {
            foreach(var batch in records.GroupBy(c=>c.PlayId))
            {
                string caption=CardEventGroups.Join(location,CardEventGroups.Action(battle,batch.Key,relic,owner));
                if(caption.Length>0)Text(list,caption,true);
                location="";
                if(IsHandExchange(batch))
                {
                    foreach(var group in batch.GroupBy(c=>c.Metric))
                    {
                        string heading=CardEventGroups.Join(MetricName(group.Key),GameLabels.CardCount(group.Count()));
                        new ReportDetailRow(list,heading,UtilityMetricIcon(group.Key,[battle],owner));
                        DrawCardChangeRows(list,battle,group,roundInHeader:true,groupedCards:true);
                    }
                }
                else DrawCardChanges(list,battle,batch,roundInHeader:roundInHeader);
            }
        }
        void DrawRounds(VBoxContainer list)
        {
            if(rounds.Count<=1 || changes.Count<=6)
            {
                DrawChanges(list,changes,!severalFights && showLocation?BattleLabel(battle):"");
                return;
            }
            foreach(var round in rounds.OrderBy(r=>r.Key>0?r.Key:int.MaxValue))
                overlay.Section(list,key+":"+round.Key,round.Key>0?GameLabels.Turn(round.Key):ModText.Get("damage.unknownRound"),
                    rows=>DrawChanges(rows,round,"",roundInHeader:true),defaultOpen:false,viewState:overlay.Contribution.utilityActionFolds,
                    headerRight:Summary(round),local:true).Name="RelicChangeRound";
        }
        if(severalFights || changes.Count>6 && showLocation)
            overlay.Section(host,key,BattleLabel(battle),DrawRounds,defaultOpen:false,viewState:overlay.Contribution.utilityActionFolds,
                headerRight:Summary(changes),local:true).Name="RelicChangeBattle";
        else DrawRounds(host);
    }

    internal static bool IsHandExchange(IEnumerable<CardChangeReport> changes)=>
        changes.All(c=>c.Metric is "cardDiscarded" or "draw" && Math.Abs(c.After-c.Before)==1) &&
        changes.Any(c=>c.Metric=="cardDiscarded") && changes.Any(c=>c.Metric=="draw") &&
        changes.Select(c=>(c.Round,c.PlayId,c.RecipientId)).Distinct().Count()==1;

    internal static string ChangedKeywordName(string metric)
    {
        int split=metric.IndexOf(':');
        string key=metric[(split+1)..];
        string name=GameLabels.TryNativeTerm("card_keywords", StringHelper.Slugify(key)+".title") ?? key;
        return metric[..split] switch
        {
            "turnKeyword"=>ModText.Get("cardChanges.grantedThisTurnFormat", name),
            "removedKeyword"=>ModText.Get("cardChanges.removedFormat", name),
            _=>ModText.Get("cardChanges.grantedFormat", name)
        };
    }

    internal void DrawCardChanges(VBoxContainer host,BattleReport battle,IEnumerable<CardChangeReport> changes,
        Action<VBoxContainer,CardChangeReport>? drawOutcome=null,bool roundInHeader=false)
    {
        var records=changes.ToList();
        DrawCardChangeRows(host,battle,records.Where(c=>c.Metric!="cardTransformed"),drawOutcome,roundInHeader);
        var transforms=records.Where(c=>c.Metric=="cardTransformed").ToList();
        if(transforms.Count==0)return;

        var first=transforms[0];
        string key=$"cardTransforms:{battle.Id}:{first.PlayerId}:{first.Source}:{first.PlayId}:{first.Round}";
        overlay.Section(host,key,MetricName("cardTransformed"),rows=>
        {
            var transitions=transforms.GroupBy(change=>(
                Before:change.BeforeCard==null?(CardIdentity.FaceKey?)null:CardIdentity.Face(change.BeforeCard),
                After:CardIdentity.Face(change.Card)));
            foreach(var transition in transitions)
            {
                var items=transition.ToList();
                var sample=items[0];
                var face=sample.BeforeCard??sample.Card;
                string title=UtilityCardName(sample.Card,sample.Card.CardId,sample.Card.UpgradeLevel);
                if(sample.BeforeCard is {} before)
                    title=UtilityCardName(before,before.CardId,before.UpgradeLevel)+" → "+title;
                CardDetailFold(rows,key+":"+transition.Key,title,face,face.CardId,items.Count,items,
                    (body,change)=>
                    {
                        DrawCardChangeRows(body,battle,[change]);
                        drawOutcome?.Invoke(body,change);
                    },
                    change=>change.Round>0?GameLabels.Turn(change.Round):BattleLabel(battle));
            }
        },headerRight:CardDetailSummary(transforms.Count));
    }

    internal void DrawCardChangeRows(VBoxContainer host,BattleReport? battle,IEnumerable<CardChangeReport> changes,
        Action<VBoxContainer,CardChangeReport>? drawOutcome=null,bool roundInHeader=false,bool groupedCards=false,
        List<string>? targetCopies=null,List<BattleReport>? scope=null)
    {
        string lastSource="";
        int lastRound=0;
        HFlowContainer? cards=null;
        foreach(var change in changes)
        {
            if(!roundInHeader && (targetCopies!=null || change.PlayId.Length==0) && change.Round>0 && change.Round!=lastRound)
            {
                Text(host,GameLabels.Turn(change.Round),true);
                cards=null;
            }
            lastRound=change.Round;
            if(targetCopies==null && change.SourceCard is {ExternalModel:true} source && (lastSource.Length==0 || source.InstanceId!=lastSource))
            {
                var from=new HBoxContainer {Name="CardChangeSource"};
                host.AddChild(from,true);
                AddUtilityCardArt(from,source,source.CardId);
                Text(from,ModText.Get("common.from")+UtilityCardName(source,source.CardId,source.UpgradeLevel),true);
                lastSource=source.InstanceId;
                cards=null;
            }
            var face=change.Card;
            if(targetCopies==null && change.Metric is "cardUpgraded" or "cardTransformed" or "cardAutoPlayed" or "combatCardAdded" or "deckAdded" or "deckRemoved" or "cardFetched" or "cardDiscarded" or "draw")
            {
                cards??=OverviewPage.RewardShelf(host,"CardChangeResults");
                var detail=DrawCardTransition(cards,
                    change.Metric is "cardUpgraded" or "cardTransformed"?change.BeforeCard:null,face);
                detail.SetMeta("card_id",face.CardId);
                detail.SetMeta("instance_id",face.InstanceId);
                detail.SetMeta("change_metric",change.Metric);
                detail.SetMeta("play_id",change.PlayId);
                string value=change.Metric=="cardUpgraded"?N(change.Before)+" → "+N(change.After):change.Metric is "combatCardAdded" or "deckAdded" or "deckRemoved"?UtilityAmount(change.Metric,Math.Abs(change.After-change.Before)):"1";
                if(!groupedCards)
                    AddMetricBadges(detail,[(change.Metric,MetricName(change.Metric),value)],
                        battle==null?[]:[battle],change.PlayerId,nodeName:"CardChangeMetric",explanation:change.Subject);
                if(change.PlayerId!=change.RecipientId)
                    Text(detail,battle==null?change.RecipientId:CardEventGroups.Player(battle,change.RecipientId),true);
                if(battle!=null && change.Metric=="cardAutoPlayed")
                    Text(detail,CardEventGroups.Action(battle,change.PlayId,face.CardId,change.RecipientId),true);
                drawOutcome?.Invoke(detail,change);
                continue;
            }
            cards=null;
            var row=new HBoxContainer {Name="CardChange",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
            row.SetMeta("card_id",face.CardId);
            row.SetMeta("instance_id",face.InstanceId);
            row.SetMeta("change_metric",change.Metric);
            row.SetMeta("play_id",change.PlayId);
            row.SetMeta("before",(double)change.Before);
            row.SetMeta("after",(double)change.After);
            host.AddChild(row,true);
            string title=UtilityCardName(face,face.CardId,face.UpgradeLevel);
            if(targetCopies==null)AddUtilityCardArt(row,face,face.CardId);
            if(targetCopies!=null && battle!=null)
            {
                string provider=!SourceIdentity.Known(change.Source)?ModText.Get("cardEvents.modifierUnrecorded"):
                    change.Source.StartsWith("MONSTER.",StringComparison.Ordinal)?Name(change.Source):Display([battle],change.PlayerId,change.Source);
                string sender=change.PlayerId.Length>0 && change.PlayerId!=change.RecipientId && !CommandSource.IsAccount(change.PlayerId)?CardEventGroups.Player(battle,change.PlayerId):"";
                if(change.Source==CommandSource.Id)provider="";
                string copy=targetCopies.Count>1?ModText.Get("common.cardCopy",targetCopies.IndexOf(face.InstanceId)+1):"";
                title=CardEventGroups.Join(copy,sender,provider);
            }
            else if(change.PlayerId!=change.RecipientId)title=(battle==null?change.RecipientId:CardEventGroups.Player(battle,change.RecipientId))+" · "+title;
            if(change.Metric is "playLimitTurn" or "playBlocked")
            {
                string label=change.Metric=="playLimitTurn"?GameLabels.Turn(change.Round):
                    ModText.Get(change.Origin=="auto"?"cardChanges.autoBlocked":"cardChanges.manualBlocked");
                AddMetricBadges(row,[(change.Metric,MetricName(change.Metric),label)],battle==null?[]:[battle],change.PlayerId,
                    nodeName:"CardChangeMetric",explanation:title);
                continue;
            }
            if(change.Metric is "energySaved" or "starsSaved" or "energySurcharge" or "starsSurcharge")
            {
                string value=UtilityAmount(change.Metric,Math.Abs(change.After-change.Before));
                string detail=title+"  "+N(change.Before)+" → "+N(change.After);
                AddMetricBadges(row,[(change.Metric,MetricName(change.Metric),value)],battle==null?[]:[battle],change.PlayerId,
                    nodeName:"CardChangeMetric",explanation:detail);
                if(change.Paid is int paid)
                {
                    string currency=change.Metric is "starsSaved" or "starsSurcharge"?"stars":"energy";
                    AddMetricBadges(row,[(currency+"Unit",MetricName(currency),ModText.Get("cardChanges.paid",N(paid)))],
                        battle==null?[]:[battle],change.PlayerId,nodeName:"ActualPayment",explanation:detail);
                }
                continue;
            }
            if(battle!=null && change.Metric=="cardReplayed")
            {
                string extra=change.ReplayIndex>0?ModText.Get("cardChanges.extraPlayFormat", change.ReplayIndex):ModText.Get("cardChanges.extraPlay");
                string cause=change.Subject.Length>0?ModText.Get("cardChanges.triggeredBy", Display([battle],change.PlayerId,change.Subject)):"";
                Text(row,CardEventGroups.Join(title,extra,cause));
                ReplaySources(host,battle,change);
                drawOutcome?.Invoke(host,change);
                continue;
            }
            string measure=change.Metric switch
            {
                "cardReplay" or "cardReplayDecrease"=>ModText.Get("cardChanges.replays"),
                "cardCostIncrease" or "cardCostDecrease"=>ModText.Get("cardChanges.cardEnergyCost"),
                "cardDamageIncrease" or "cardDamageDecrease"=>ModText.Get("common.baseDamage"),
                "cardBlockIncrease" or "cardBlockDecrease"=>ModText.Get("cardChanges.baseBlock"),
                "enchantmentBlockGrowth"=>ModText.Get("cardChanges.blockFromEnchantment"),
                "cardEnchanted"=>change.Subject.Length>0?Name(change.Subject):ModText.Get("cardChanges.enchantmentStacks"),
                _=>MetricName(change.Metric)
            };
            Action? open=null;
            if(targetCopies!=null && battle!=null && scope!=null && change.PlayerId.Length>0 &&
                change.Source!=CommandSource.Id && SourceIdentity.Known(change.Source) &&
                (change.Source.StartsWith("CARD.",StringComparison.Ordinal) || change.Source.StartsWith("RELIC.",StringComparison.Ordinal) ||
                    SourceIdentity.ModId(change.Source)!=null))
            {
                string play=change.SourcePlayId.Length>0?change.SourcePlayId:change.PlayId;
                open=()=>overlay.Contribution.OpenProvider(scope,new(change.PlayerId,change.Source),battle,play,focusEffect:true);
            }
            var icon=open!=null && battle!=null?UtilityArt([battle],new(change.PlayerId,change.Source)):null;
            var cardRow=new ReportDetailRow(row,title,icon,open,compact:open==null);
            if(open!=null)cardRow.Target.Name="CardChangeProvider";
            if(targetCopies!=null && change.Source==CommandSource.Id && CommandSource.IsAccount(change.PlayerId))
                overlay.Contribution.CommandLink(cardRow.Metrics,battle,CommandSource.Issuer(change.PlayerId),change.CommandAction?.Command);
            var valueText=EffectMetrics.IsKeyword(change.Metric)?measure:N(change.Before)+" → "+N(change.After);
            bool enchantment=change.Metric=="cardEnchanted" && change.Subject.StartsWith("ENCHANTMENT.",StringComparison.Ordinal);
            if(enchantment)valueText=measure+"  "+valueText;
            AddMetricBadges(cardRow.Metrics,[(enchantment?change.Subject:change.Metric,enchantment?MetricName(change.Metric):measure,valueText)],battle==null?[]:[battle],change.PlayerId,
                nodeName:"CardChangeMetric");
            if(enchantment)
            {
                ReportInspection.BindSourceInspection(cardRow.Metrics.GetChild<Control>(0),change.Subject,amount:change.After);
                if(battle==null)drawOutcome?.Invoke(host,change);
            }
        }
    }

    private void ReplaySources(VBoxContainer host,BattleReport battle,CardChangeReport change)
    {
        int source=change.SourcePlayId.Length>0?battle.Plays.FindIndex(p=>p.Id==change.SourcePlayId):-1;
        if(source>=0)
        {
            var play=battle.Plays[source];
            Text(host,CardEventGroups.Join(ModText.Get("cardChanges.sourcePlay",source+1),
                UtilityCardName(play.Card,play.CardId,play.UpgradeLevel)),true);
            return;
        }
        if(change.ReplayOrigins is not {Count:>1} origins)return;
        foreach(var origin in origins)
        {
            var at=origin.PlayId.Length>0?battle.Plays.FindIndex(p=>p.Id==origin.PlayId):-1;
            string action=at>=0?ModText.Get("details.combatPlay",at+1):"";
            string name=at>=0 && battle.Plays[at] is {} played && played.CardId==origin.Source
                ?UtilityCardName(played.Card,played.CardId,played.UpgradeLevel):Display([battle],origin.PlayerId,origin.Source);
            string stacks=origin.Amount>0?StackAmount(origin.Amount):"";
            Text(host,ModText.Get("common.powerOrigin")+CardEventGroups.Join(CardEventGroups.Player(battle,origin.PlayerId),name,action,stacks),true);
        }
    }
}
