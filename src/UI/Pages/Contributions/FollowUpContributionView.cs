using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using Series=CombatStatistics.Application.Reports.FollowUpReport.Series;
using Fact=CombatStatistics.Application.Reports.FollowUpReport.Fact;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class ContributionPage
{
    internal sealed record FollowTrend(FollowUpReport Report,ReportChart.State State,List<ReportChart.Choice> Options,
        string? Selected,Action Changed,Action<BattleReport,int?> Select);
    internal (string Source,string Metric,string Axis,string Battle,int? Round)? followFocus;

    private static string FollowIcon(string metric)=>metric switch
    {
        "gain"=>"upgradeGain","held"=>"cardRetained",_=>metric
    };

    private static bool UsageMetric(string key)=>key is "used" or "plays" or "held" or "cardReplay"
        or "energySurcharge" or "starsSurcharge";

    private static bool IsGrant(Series s)=>(s.Group.Kind,s.Metric) is
        ("upgrade","cardUpgraded") or ("transformed","cardTransformed") or ("created","generated");

    private static string FollowLabel(Series series,List<BattleReport> battles,UtilitySource source)
    {
        string metric=series.Metric;
        if(IsGrant(series))return ModText.Get("follow.count."+series.Group.Kind);
        return metric switch
        {
            "gain"=>ModText.Get("follow.gain"),
            "used"=>ModText.Get("follow.count.used"),
            "plays"=>ModText.Get("hud.plays"),
            "held"=>ModText.Get("follow.count.held"),
            "cardReplay"=>ModText.Get("follow.count.replay"),
            "damage"=>GameLabels.Damage,
            "blockGained" or "blockAbsorbed"=>BlockMetricName(metric),
            "draw"=>ModText.Get("contributions.draw"),
            "petHeal"=>ModText.Get("follow.short.petHeal"),
            "summon"=>GameLabels.SummonAmount,
            _=>UtilityMetricName(metric,battles,source)
        };
    }

    private static string FollowName(Series series,List<BattleReport> battles,UtilitySource source)
    {
        string label=FollowLabel(series,battles,source);
        if(series.Metric is "gain" or "held" or "cardReplay" or "energySurcharge" or "starsSurcharge" ||
            IsGrant(series))return label;
        if(series.Metric=="used")return series.Group.Kind=="upgrade"?ModText.Get("follow.usage"):label;
        return ModText.Get("follow."+series.Group.Kind+"Metric",label);
    }

    private static List<ReportChart.Choice> FollowChoices(List<Series> metrics,List<BattleReport> battles,UtilitySource source)
    {
        bool multiple=metrics.Select(m=>m.Group).Distinct().Skip(1).Any();
        var options=new List<ReportChart.Choice>();
        foreach(var m in metrics.OrderBy(m=>m.Metric switch
        {
            "gain"=>0,_ when IsGrant(m)=>1,"used"=>2,_ when UsageMetric(m.Metric)=>3,
            "damage"=>4,"blockGained"=>5,"blockAbsorbed"=>6,"draw"=>7,"summon"=>8,"petHeal"=>9,_=>10
        }))
        {
            bool usage=UsageMetric(m.Metric) || IsGrant(m);
            string groupKey=usage?"usage":"results";
            string caption=ModText.Get("follow.menu."+groupKey);
            if(multiple)caption=ModText.Get("follow.section."+m.Group.Kind)+"  "+caption;
            var group=m.Metric=="gain"?null:new ReportChart.MetricGroup(m.Group.Kind+"_"+groupKey,
                caption,UtilityMetricIcon(usage?"plays":"damage",battles,source.Owner));
            options.Add(new(m.Key,FollowName(m,battles,source),
                UtilityMetricIcon(FollowIcon(m.Metric),battles,source.Owner),
                Group:group,MenuLabel:FollowLabel(m,battles,source)));
        }
        // A lone metric is already a complete choice.
        return options.Select(m=>!multiple && m.Group!=null && options.Count(o=>o.Group?.Key==m.Group.Key)==1
            ?m with {Group=null}:m).ToList();
    }

    private static (string,string,string) FollowBadge(Series series,List<Fact> facts,List<BattleReport> battles,
        UtilitySource source,bool header=false)
    {
        decimal amount=facts.Sum(f=>f.Value);
        if(series.Metric=="gain")
        {
            string value=header?ModText.Get("follow.extraEffect",N(amount)):"+"+N(amount);
            if(header)value+="  "+ModText.Get("follow.coverage",facts.Count,series.Group.Facts.Count(f=>f.Metric=="hits"));
            return ("upgradeGain",ModText.Get("follow.estimateHint"),value);
        }
        var label=FollowName(series,battles,source);
        var valueText=series.Metric switch
        {
            "plays"=>PlayCount(amount,true).Item3,
            "held"=>ModText.Get("follow.held",N(amount)),
            "used" or "generated" or "cardUpgraded" or "cardTransformed"=>ModText.Get("follow.cards",N(amount)),
            _=>UtilityAmount(series.Metric,amount)
        };
        if(header && series.Metric!="held")
        {
            if(series.Metric=="plays" && series.Group.Kind is "created" or "transformed")
                valueText=ModText.Get("follow.section.plays",N(amount));
            else valueText=(series.Metric=="plays"?ModText.Get("follow."+series.Group.Kind+"Plays"):label)+" "+valueText;
        }
        return (FollowIcon(series.Metric),label,valueText);
    }

    internal void DrawFollowUp(VBoxContainer host,List<BattleReport> battles,ContributionSource row,
        FollowUpReport report,bool first,bool separateResults=false,bool rawChanges=false,string? grantKey=null)
    {
        if(report.Groups.Count==0)return;
        string key="later:"+PlayDetailKey(row,Page.Utility);
        if(grantKey!=null)key+=":"+grantKey;
        string owner=row.Source.Owner;
        string filter=overlay.page==Page.Utility?effectFilter:overlay.page is Page.Block or Page.Damage?overlay.page.ToString():"";
        var state=TrendState(key+":"+overlay.scope+":"+filter);
        // The main damage and Block charts already expose these exact results.
        var metrics=report.Metrics.Where(m=>!separateResults || m.SourceMetric==null ||
            MetricPage(m.SourceMetric)==Page.Utility).ToList();
        var current=metrics.Find(m=>m.Key==state.Metric) ??
            metrics.Find(m=>m.SourceMetric==filter && m.Metric is not ("cardReplay" or "cardUpgraded" or "cardTransformed" or "generated")) ??
            metrics.FirstOrDefault();
        if(current!=null)state.Metric=current.Key;
        var group=current?.Group??report.Groups[0];
        var badges=new List<(string,string,string)>();
        if(group.Kind is "upgrade" or "created" or "transformed" && current?.Metric is not ("cardUpgraded" or "cardTransformed" or "generated"))
        {
            var usage=group.Complete?ModText.Get("follow.use",N(group.Used),N(group.Count)):ModText.Get("follow.unknown");
            badges.Add(("used",ModText.Get("follow.useHint"),ModText.Get("follow.usedLabel",usage)));
        }
        if(group.Kind=="retained")
            badges.Add(("cardRetained",ModText.Get("follow.retainedHint"),group.Complete && group.Count>0?
                ModText.Get("follow.rate",N(100*group.Used/group.Count)):ModText.Get("follow.unknown")));
        if(group.Kind is "replay" or "auto" && current?.Metric!="plays")
        {
            var count=PlayCount(group.Facts.Count(f=>f.Metric=="plays"),group.Complete);
            badges.Add((count.Item1,count.Item2,ModText.Get("follow."+group.Kind+"Plays")+" "+count.Item3));
        }
        if(group.Kind=="replay")
            foreach(var cost in metrics.Where(m=>m.Group==group && m.Metric is "energySurcharge" or "starsSurcharge"))
                badges.Add((cost.Metric,MetricName(cost.Metric),ModText.Get("follow.section.morePaid",N(cost.Amount))));
        if(current!=null && current.Metric is not ("used" or "energySurcharge" or "starsSurcharge" or "cardReplay"))
            badges.Add(FollowBadge(current,current.Facts,battles,row.Source,true));
        if(grantKey!=null && group.Kind=="auto" && row.Block.HasTotal)
        {
            badges.Clear();
            badges.Add(PlayCount(group.Facts.Count(f=>f.Metric=="plays"),group.Complete));
            badges.Add((BlockContribution.Total,MetricName(BlockContribution.Total),
                ModText.Get("follow.section.equivalent",N(row.Block.Equivalent))));
            if(row.Block.Absorbed>0)badges.Add(("blockAbsorbed",BlockMetricName("blockAbsorbed"),
                ModText.Get("follow.section.absorbed",N(row.Block.Absorbed))));
        }
        var summary=overlay.CardDetails.CardDetailSummary(0,badges,battles,owner,wrap:true);
        string heading=report.Groups.Count==1?"follow.section."+group.Kind:"follow.title";
        var toggle=overlay.Section(host,key+":"+first,ModText.Get(heading),body=>
        {
            if(current==null)
            {
                Text(body,ModText.Get("follow.unknown"),true);
                return;
            }
            var options=FollowChoices(metrics,battles,row.Source);
            string detailsKey=key+":details";
            void Clear(){followFocus=null;overlay.refreshRequested=true;}
            var focus=followFocus;
            if(focus is {} f && (f.Source!=key || f.Metric!=current.Key || f.Axis!=state.Dimension ||
                !current.Facts.Any(x=>x.Target.Battle.Id==f.Battle && (f.Round==null || x.Round==f.Round))))
                followFocus=focus=null;
            var selected=focus is {} point?battles.Find(b=>b.Id==point.Battle):null;
            string? highlight=selected==null?null:selected.Id+(focus?.Round is int n?":"+n:"");
            void Pick(BattleReport battle,int? round)
            {
                if(selected==battle && focus?.Round==round){Clear();return;}
                followFocus=(key,current.Key,state.Dimension,battle.Id,round);
                sourceFolds[detailsKey]=true;
                overlay.refreshRequested=true;
            }
            DrawSourceTrend(body,battles,row,follow:new(report,state,options,highlight,Clear,Pick));
            if(selected!=null)body.AddChild(ActionButton(ModText.Get("chart.clearSelection"),Clear));
            var facts=current.Select(selected,focus?.Round).ToList();
            var sub=selected==null?null:overlay.CardDetails.CardDetailSummary(0,[FollowBadge(current,facts,battles,row.Source)],battles,owner);
            string title=selected==null?ModText.Get(group.Kind=="created"?"follow.section.createdDetails":"follow.details"):GameLabels.Floor(selected.Floor)+
                (focus?.Round is int r?"  "+GameLabels.Turn(r):"");
            overlay.Section(body,detailsKey,title,inner=>
            {
                DrawFollowDetails(inner,key,current,facts,battles,row,selected,focus?.Round);
                if(rawChanges && selected==null)
                {
                    var changes=row.Effects.Where(e=>e.Change!=null && GeneratedOutcomes.OriginalMetric(e.Metric)==null).ToList();
                    if(changes.Count>0)overlay.Section(inner,key+":changes",ModText.Get("follow.section.raw"),list=>
                        DrawPlayDetails(list,utilityDetailSelection,details=>DrawUtilityDetails(details,battles,row.Source,changes,
                            OrbProjection.Totals(changes),false,null,row.Card?.Row)),false,sourceFolds);
                }
            },
                false,sourceFolds,sub).Name="FollowUpDetails";
        },first,sourceFolds,summary);
        toggle.Name="FollowUpContribution";
    }

    private void DrawFollowDetails(VBoxContainer host,string key,Series series,List<Fact> facts,List<BattleReport> battles,
        ContributionSource source,BattleReport? selected,int? round)
    {
        string owner=source.Source.Owner;
        var group=series.Group;
        if(!group.Complete)Text(host,ModText.Get("follow.partial"),true);
        void CreatedCards(VBoxContainer body)
        {
            var creations=source.Effects.Where(e=>e.Metric=="generated" || GeneratedOutcomes.IsCreatedOutcome(e.Metric)).ToList();
            GeneratedDetails(body,creations,source.Source,cardsOnly:true);
        }
        if(selected==null && group.Kind=="created" && series.Metric=="generated")
        {
            CreatedCards(host);
            return;
        }
        var cards=facts.GroupBy(f=>(f.Target.Recipient,f.Target.Face.CardId,f.Target.Face.UpgradeLevel,
                Name:f.Target.Face.ExternalModel?f.Target.Face.Name:""))
            .OrderByDescending(g=>g.Sum(f=>f.Value));
        foreach(var card in cards)
        {
            var first=card.First().Target;
            var face=first.Face;
            string label=UtilityCardName(face,face.CardId,face.UpgradeLevel);
            var targets=card.Select(f=>f.Target).Distinct().ToList();
            var values=new List<(string,string,string)>();
            var plays=targets.SelectMany(t=>t.Facts).Where(f=>f.Metric=="plays" && (round==null || f.Round==round)).Sum(f=>f.Value);
            if(series.Metric!="plays" && plays>0)values.Add(PlayCount(plays,true));
            if(series.Metric=="gain")
            {
                int hits=targets.SelectMany(t=>t.Facts).Count(f=>f.Metric=="hits" && (round==null || f.Round==round));
                if(hits>card.Count())values.Add(("hitCount",ModText.Get("follow.gain"),ModText.Get("follow.coverage",card.Count(),hits)));
            }
            values.Add(FollowBadge(series,card.ToList(),battles,source.Source));
            string cardKey=key+":"+series.Key+":"+card.Key;
            bool teammate=first.Recipient.Length>0 && first.Recipient!=owner;
            var right=overlay.CardDetails.CardDetailSummary(0,values,battles,owner,wrap:teammate || overlay.ReportWidth is >=765 and <1250);
            if(teammate)
            {
                var player=first.Battle.Players.Find(p=>p.Id==first.Recipient);
                var badge=ReportPlayerBadge.Caption(RoomPage.RoomPlayerName(first.Battle.Players,first.Recipient),
                    overlay.CharacterPortrait(player?.CharacterId??""));
                right.AddChild(badge);
                right.MoveChild(badge,0);
            }
            var fold=overlay.Section(host,cardKey,label,details=>
            {
                void DrawTurns(IEnumerable<Fact> entries)
                {
                    foreach(var fight in entries.GroupBy(f=>f.Target.Battle))
                    foreach(var turn in fight.GroupBy(f=>f.Round).OrderBy(g=>g.Key))
                    {
                        string time=GameLabels.Floor(fight.Key.Floor)+"  "+(turn.Key is >0?GameLabels.Turn(turn.Key.Value):ModText.Get("follow.unknown"));
                        DrawSettlementRow(details,time,[FollowBadge(series,turn.ToList(),battles,source.Source)],fight.Key,owner);
                    }
                }
                // One summary per card and level. Preserve the distinct faces under it.
                var versions=card.GroupBy(f=>CardIdentity.Face(f.Target.Face)).ToList();
                foreach(var version in versions)
                {
                    var after=version.First().Target.Face;
                    if(group.Kind=="transformed")
                    {
                        var shelf=OverviewPage.RewardShelf(details,"FollowTransitions");
                        foreach(var t in version.Select(f=>f.Target).DistinctBy(t=>t.Before==null?default:CardIdentity.Face(t.Before)))
                            CardDetails.DrawCardTransition(shelf,t.Before,after);
                    }
                    else if(versions.Count>1)CardDetails.DrawCardResult(OverviewPage.RewardShelf(details,"FollowFace"),after);
                    DrawTurns(version);
                }
                if(series.Metric is "plays" or "used")
                {
                    var outcomes=targets.SelectMany(t=>t.Facts).Where(f=>round==null || f.Round==round).ToList();
                    var totals=outcomes.Where(f=>f.Metric is not ("plays" or "hits" or "used" or "gain" or "cardUpgraded" or
                            "cardTransformed" or "held") && !(f.Metric=="generated" && group.Kind=="created"))
                        .GroupBy(f=>f.Metric).Select(g=>(g.Key,UtilityMetricName(g.Key,battles,source.Source),
                            UtilityAmount(g.Key,g.Sum(f=>f.Value)))).ToList();
                    if(totals.Count>0)
                    {
                        Text(details,ModText.Get("follow.playEffects"),true);
                        DrawSettledMetrics(details,totals,battles,owner);
                    }
                }
            },false,sourceFolds,right,RecordedCardArt(face,face.CardId));
            fold.SetMeta("card_id",face.CardId);
            ReportInspection.BindSourceInspection(fold,face.CardId,face,versions:targets.Select(t=>t.Face));
            fold.AddThemeFontSizeOverride("font_size",19);
        }
        if(selected!=null || series.SourceMetric is {} metricKey && MetricPage(metricKey)!=Page.Utility)return;
        if(group.Kind=="upgrade" && series.Metric!="cardUpgraded")
        {
            var playCount=PlayCount(group.Facts.Count(f=>f.Metric=="plays"),group.Complete);
            var summary=overlay.CardDetails.CardDetailSummary(0,[(playCount.Item1,playCount.Item2,ModText.Get("follow.playCount")+" "+playCount.Item3)],battles,owner);
            overlay.Section(host,key+":all",ModText.Get("follow.allUpgrades"),body=>
            {
                if(UpgradeBasis(source) is {} basis)
                    foreach(var (metric,value) in basis)
                        CardDetails.AddMetricBadges(new ReportDetailRow(body,MetricName(metric),null).Metrics,
                            [(metric,ModText.Get("upgrade.baseHint"),"+"+N(value))],battles,owner);
                foreach(var cards in group.Cards.GroupBy(c=>(c.Recipient,Face:CardIdentity.Face(c.Face))))
                {
                    var t=cards.First();
                    string name=UtilityCardName(t.Face,t.Face.CardId,t.Face.UpgradeLevel);
                    if(t.Recipient!=owner)name+="  → "+RoomPage.RoomPlayerName(t.Battle.Players,t.Recipient);
                    bool known=cards.All(c=>c.Complete);
                    int used=cards.Count(c=>c.Facts.Any(f=>f.Metric=="plays"));
                    string usage=known?ModText.Get("follow.use",used,cards.Count()):ModText.Get("follow.unknown");
                    var detail=new ReportDetailRow(body,name,RecordedCardArt(t.Face,t.Face.CardId));
                    CardDetails.AddMetricBadges(detail.Metrics,[("cardUpgraded",ModText.Get("follow.useHint"),usage),
                        PlayCount(cards.SelectMany(c=>c.Facts).Count(f=>f.Metric=="plays"),known)],battles,owner);
                }
            },false,sourceFolds,summary);
        }
        if(group.Kind=="created")
            overlay.Section(host,key+":generated",ModText.Get("follow.section.allCreated"),CreatedCards,
                false,sourceFolds,overlay.CardDetails.CardDetailSummary(group.Count));
    }
}
