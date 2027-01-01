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

internal sealed partial class ContributionPage
{
    internal UtilitySource? selectedUtilitySource;
    internal int selectedUtilityDetail;
    private static readonly string[] BlockSortKeys=[BlockContribution.Total,"blockGained","blockAbsorbed","summon","damagePrevented"];
    private string blockSort="blockGained";
    internal readonly Dictionary<string,bool> utilityActionFolds=new();

    internal void DrawUtility(List<BattleReport> battles,List<StatEntry> entries,bool block,List<ContributionSource> all)
    {
        if(overlay.selectedPlayer is not {} owner)return;
        var mode=block?Page.Block:Page.Utility;
        bool VisibleMetric(KeyValuePair<string,decimal> metric)=>metric.Value!=0 && InRanking(mode,metric.Key);
        var rows=all.Where(row=>
            overlay.DeckLinks.deckSource!=null && ReferenceEquals(row.Card,overlay.DeckLinks.deckSource) || row.Totals.Any(VisibleMetric)).ToList();
        var choices=BlockSortKeys.Where(metric=>metric is not ("summon" or "damagePrevented") ||
            rows.Any(row=>ContributionAmount(row,metric)>0)).Select(metric=>(metric,BlockMetricName(metric))).ToArray();
        if(block && !choices.Any(c=>c.metric==blockSort))blockSort=BlockContribution.Total;
        var (left,right,trends)=SourceColumns();
        ContributionSource? selected=null;
        ReportSelectionRow? selectedCardRow=null;
        decimal peak=0;
        VBoxContainer? ranking=null;
        var sort=block?ReportSortPicker.Create("BlockSort",blockSort,choices,ChangeSort):null;
        ranking=SourceRanking(left,()=>block?blockSort:effectFilter,sort);
        if(ranking!=null)ranking.Name="UtilityRanking";
        // On narrow screens the list and details share the outer scroll container.
        if(left==right)
        {
            right=new VBoxContainer();
            left.AddChild(right);
        }
        DrawResults();

        void ChangeSort(string key)
        {
            if(key==blockSort)return;
            blockSort=key;
            QueueDetailRefresh(right,()=>
            {
                if(ranking!=null)HudRankings.ClearHudRows(ranking);
                DrawResults();
            });
        }

        void DrawResults()
        {
            string order=block?blockSort:effectFilter;
            var groups=overlay.CardDetails.RankedFamilies(battles,all,rows,order);
            selected=SelectedContribution(groups,rows);
            selectedCardRow=null;
            if(ranking!=null)
            {
                peak=order=="summon"?groups.Max(group=>RankAmount(battles,group,order))??0:0;
                overlay.CardDetails.DrawRankedFamilies(ranking,groups,battles,selected,DrawRow,peak);
                if(rows.Count==0)Text(ranking,ModText.Get("utility.noPlaysOrUtilityEffectsRecorded"),true);
            }
            if(selected!=null)DrawContributionDetails(right,battles,entries,selected,trends);
        }

        Button DrawRow(VBoxContainer host,ContributionSource row)
        {
            var (rate,turns)=ContributionRate(battles,row);
            bool canSelectLocally=selectedCopy==null && selectedStage==null &&
                (block || row.Card!=null && row.Source.Id.StartsWith("CARD.",StringComparison.OrdinalIgnoreCase));
            ReportSelectionRow? entry=null;
            entry=RankingRow(host,battles,row,mode,row==selected,rate,turns,canSelectLocally?SelectCard:null,peak:peak);
            if(canSelectLocally && row==selected)selectedCardRow=entry;
            return entry.Action;

            void SelectCard()
            {
                if(selectedCardRow is not {} previous || overlay.DeckLinks.deckSource!=null || overlay.DeckLinks.revealDeckSource)
                {
                    SelectContributionSource(row);
                    return;
                }
                SelectContributionSource(row,refresh:false);
                QueueDetailRefresh(right,()=>
                {
                    previous.SetSelected(false);
                    selectedCardRow=entry!;
                    selectedCardRow.SetSelected(true);
                    DrawContributionDetails(right,battles,entries,row,trends);
                    overlay.Navigation.RememberRenderedRoom();
                });
            }
        }
    }

    private static bool IsRelicContribution(List<BattleReport> battles,UtilitySource source)=>
        battles.Any(battle=>RelicProjection.Id(battle,source.Owner,source.Id)!=null);

    private static bool UsesPlayBreakdown(UtilitySource source,DeckCardRow? card,IEnumerable<UtilityEffect> effects)=>
        card!=null?card.Plays>0:SourceIdentity.ModId(source.Id)==null &&
            (!source.Id.StartsWith("POWER.",StringComparison.Ordinal) || effects.Any(e=>UtilityDetailPlay(e).Length>0));

    private void DrawUtilityDetails(SourceDetails details,List<BattleReport> battles,UtilitySource source,
        List<UtilityEffect> selected,Dictionary<string,decimal> totals,bool rate,int? turns,DeckCardRow? card)
    {
        var host=details.Content;
        host.Name="UtilityDetails";
        host.SetMeta("utility_source",source.Id);
        bool relic=rate && card==null && IsRelicContribution(battles,source);
        foreach(string kind in UtilityProjection.Metrics(totals.Keys))
        {
            if(!CardStatsVo.IsPreviewMetric(kind) && kind!="petAdded" || GeneratedOutcomes.IsCreatedOutcome(kind) || kind=="generated")continue;
            if(!totals.TryGetValue(kind,out decimal amount) || amount==0)continue;
            string value=FormatContributionAmount(kind,amount,rate,turns);
            string name=UtilityMetricName(kind,battles,source);
            string hint=rate?RateBasis(name,kind,amount,turns,team:card==null,temporary:card?.IsTemporary==true,relic:relic):name;
            details.AddMetric(value,"Metric_"+MetricNodeKey(kind),UtilityMetricIcon(kind,battles,source.Owner,source.Id),
                hint,"UtilityStats",
                CardStatsVo.IsSelfDamage(kind)?ReportPalette.Harm:null);
        }
        var eventGroups=selected.GroupBy(e=>(e.Battle,Play:UtilityDetailPlay(e)))
            .ToDictionary(g=>g.Key,g=>g.ToList());
        var actionsByBattle=battles.SelectMany(battle=>battle.Plays.Where(p=>p.PlayerId==source.Owner &&
            (card!=null?card.Matches(battle,p.CardId,p.Id):
                UtilitySource.For(source.Owner,p.CardId,p.Card)==source))
            .Select(p=>(Key:(Battle:battle,Play:p.Id),p.Round)))
            .DistinctBy(p=>p.Key).ToDictionary(p=>p.Key,p=>p.Round);
        var legacyBattles=battles.Where(b=>!b.Plays.Any(p=>p.PlayerId==source.Owner && p.CardId==source.Id) &&
            b.Entries.Any(e=>e.PlayerId==source.Owner && e.Source==source.Id && e.Metric=="plays"))
            .Select(b=>(Battle:b,Play:""));
        var choices=eventGroups.Keys.Concat(actionsByBattle.Keys).Concat(legacyBattles).Distinct()
            .OrderBy(k=>battles.IndexOf(k.Battle))
            .ThenBy(k=>{int index=k.Battle.Plays.FindIndex(p=>p.Id==k.Play);return index<0?int.MaxValue:index;})
            .Select((key,index)=>new SourceDetails.Choice(key.Battle,
                actionsByBattle.GetValueOrDefault(key)??DetailGroups.UtilityRound(key.Battle,key.Play,eventGroups.GetValueOrDefault(key)??[]),
                key.Play.Length>0?"play:"+key.Play:"unknown:",index)).ToList();
        var chosen=details.Select(choices,selectedUtilityDetail,index=>selectedUtilityDetail=index,showPlays:UsesPlayBreakdown(source,card,selected));
        if(choices.Count>0 && chosen.Count==0)return;
        var chosenPlays=chosen.Select(c=>(c.Battle,c.Play)).ToHashSet();
        bool Includes(BattleReport battle,string play)=>choices.Count==0 ||
            chosenPlays.Contains((battle,play.Length>0?"play:"+play:"unknown:"));
        foreach(var battle in battles)
        {
            if(choices.Count>0 && !chosen.Any(c=>c.Battle==battle))continue;
            var effectsHere=selected.Where(e=>e.Battle==battle && Includes(battle,UtilityDetailPlay(e))).ToList();
            var orbEffects=effectsHere.Where(e=>e.Orb!=null).ToList();
            if(orbEffects.Count>0)DrawOrbRecords(host,battle,orbEffects,showBattle:false);
            var playsHere=battle.Plays.Select((p,i)=>(Play:p,Number:i+1))
                .Where(p=>Includes(battle,p.Play.Id) && p.Play.PlayerId==source.Owner && (card!=null
                    ?card.Matches(battle,p.Play.CardId,p.Play.Id)
                    :UtilitySource.For(source.Owner,p.Play.CardId,p.Play.Card)==source)).ToList();
            var groups=effectsHere.Where(e=>e.Orb==null).GroupBy(UtilityDetailPlay)
                .OrderBy(g=>
                {
                    int index=battle.Plays.FindIndex(p=>p.Id==g.Key);
                    return index>=0?index:int.MaxValue;
                }).ToList();
            var linked=groups.Select(g=>g.Key).Where(id=>id.Length>0).ToHashSet();
            linked.UnionWith(orbEffects.Select(e=>e.PlayId).Where(id=>id.Length>0));
            foreach(var effect in effectsHere)
                if(effect.Change is {Metric:"cardReplayed",SourcePlayId.Length:>0} replay)linked.Add(replay.SourcePlayId);
            var otherPlays=playsHere.Where(p=>!linked.Contains(p.Play.Id)).ToList();
            decimal oldPlays=Includes(battle,"") && playsHere.Count==0 && (card==null || card.Matches(battle,source.Id))?battle.Entries.Where(e=>e.PlayerId==source.Owner &&
                e.Source==source.Id && e.Metric=="plays").Sum(e=>e.Amount):0;
            if(groups.Count==0 && otherPlays.Count==0 && oldPlays==0)continue;
            string location=battles.Count>1?BattleLabel(battle):"";
            foreach(var batch in groups)
            {
                string action=CardEventGroups.Join(location,CardEventGroups.Action(battle,batch.Key,source.Id,source.Owner,compact:true));
                location="";
                var pieces=batch.ToList();
                var actions=pieces.Where(e=>e.Delivery==null && e.Change==null &&
                    GeneratedOutcomes.OriginalMetric(e.Metric)==null && e.Metric is not ("generated" or "exhaust" or "receivedExhaust" or "selfExhaust"))
                    .GroupBy(e=>(e.Original,e.Trigger,e.TriggerOwner,e.PlayId,e.Timing)).ToList();
                if(action.Length>0 && actions.Sum(part=>part.Count())==pieces.Count &&
                    actions.Select(part=>part.Key.PlayId).Distinct().Count()==1 &&
                    actions.Sum(part=>part.Select(e=>e.Metric).Distinct().Count())<=3)
                {
                    var row=new ReportDetailRow(host,action,null);
                    foreach(var part in actions)
                        CardDetails.AddMetricBadges(row.Metrics,ActionMetrics(part),battles,source.Owner,explanation:ActionContext(part.First()));
                    continue;
                }
                if(action.Length>0)Text(host,action,true);
                foreach(var records in actions.GroupBy(part=>(part.Key.Original,part.Key.Trigger,
                    part.Key.TriggerOwner,part.Key.Timing)))
                {
                    var occurrences=records.ToList();
                    if(occurrences.Count==1)
                    {
                        DrawAction(host,occurrences[0]);
                        continue;
                    }
                    var (original,trigger,triggerOwner,timing)=records.Key;
                    string cause=CardEventGroups.Cause(battle,batch.Key,trigger,original,source.Id,source.Owner,triggerOwner);
                    if(cause.Length==0)cause=Display(battles,source.Owner,original.Length>0?original:source.Id);
                    var amounts=records.SelectMany(x=>x).GroupBy(e=>e.Metric)
                        .ToDictionary(g=>g.Key,g=>g.Sum(e=>e.Amount));
                    var metrics=UtilityProjection.Metrics(amounts.Keys).Distinct().Where(m=>amounts.ContainsKey(m) && (CardStatsVo.IsPreviewMetric(m) || m=="petAdded"))
                        .Select(m=>(m,UtilityMetricName(m,battles,source),UtilityAmount(m,amounts[m]))).Take(2).ToList();
                    var badges=new HBoxContainer();
                    badges.AddThemeConstantOverride("separation",10);
                    CardDetails.AddMetricBadges(badges,metrics,battles,source.Owner,source.Id);
                    string foldKey=$"utilityAction:{source}:{battle.Id}:{batch.Key}:{original}:{trigger}:{triggerOwner}:{timing}";
                    overlay.Section(host,foldKey,cause,body=>NumberedDetails.Draw(body,occurrences,0,DrawAction,
                        part=>CardEventGroups.Action(battle,part.Key.PlayId,source.Id,source.Owner)),
                        defaultOpen:false,viewState:utilityActionFolds,
                        headerRight:badges);
                }

                void DrawAction(VBoxContainer target,IGrouping<(string Original,string Trigger,string TriggerOwner,
                    string PlayId,EffectTiming Timing),UtilityEffect> part)
                {
                    var row=new ReportDetailRow(target,ActionContext(part.First()),null);
                    CardDetails.AddMetricBadges(row.Metrics,ActionMetrics(part),battles,source.Owner);
                }

                IEnumerable<(string,string,string)> ActionMetrics(IEnumerable<UtilityEffect> part)=>
                    part.GroupBy(e=>e.Metric).Select(g=>(g.Key,UtilityMetricName(g.Key,battles,source),
                        UtilityAmount(g.Key,g.Sum(e=>e.Amount))));

                string ActionContext(UtilityEffect first)
                {
                    if(EffectMetrics.IsEnemyBenefit(first.Metric))
                        return CardEventGroups.Join(Name(first.Trigger),string.Join(", ",pieces
                            .Where(e=>e.Trigger==first.Trigger && EffectMetrics.IsEnemyBenefit(e.Metric))
                            .Select(e=>battle.Enemies.Find(enemy=>enemy.Id==e.RecipientId)).OfType<EnemyReport>()
                            .Distinct().Select(enemy=>EnemyVitalsText.Name(battle,enemy))));
                    string why=CardEventGroups.Cause(battle,batch.Key,first.Trigger,first.Original,source.Id,source.Owner,first.TriggerOwner);
                    if(first.PlayId.Length>0 && first.PlayId!=batch.Key)
                        why=CardEventGroups.Join(why,CardEventGroups.Action(battle,first.PlayId,source.Id,source.Owner));
                    if(first.Timing==EffectTiming.TurnStart)
                        why=CardEventGroups.Join(why,ModText.Get("utility.turnStart"));
                    else if(first.Timing==EffectTiming.Deferred)
                        why=CardEventGroups.Join(why,ModText.Get("utility.delayedEffect"));
                    return why;
                }
                var transformed=pieces.Where(e=>(GeneratedOutcomes.IsTransformedOutcome(e.Metric) || GeneratedOutcomes.IsExtraPlayOutcome(e.Metric))).ToLookup(e=>e.Change);
                overlay.CardDetails.DrawCardChanges(host,battle,pieces.Where(e=>!GeneratedOutcomes.IsTransformedOutcome(e.Metric))
                    .Select(e=>e.Change).OfType<CardChangeReport>().Distinct(),(target,change)=>
                {
                    DrawOutcomeBadges(target,battle,source,transformed[change]);
                });
                foreach(var transfers in pieces.Where(e=>e.Delivery!=null && e.Metric!="generated").GroupBy(e=>e.Metric))
                    overlay.Section(host,"teamCards:"+transfers.Key,MetricName(transfers.Key),rows=>DrawDeliveredCards(rows,transfers));
                if(pieces.Any(e=>e.Metric is "exhaust" or "receivedExhaust" or "selfExhaust"))overlay.CardDetails.AddExhaustSection(host,pieces,source,battles);
            }
            if(otherPlays.Count>0)
            {
                string numbers=string.Join(ModText.Get("common.listSeparator"),otherPlays.Select(p=>p.Number));
                Text(host,CardEventGroups.Join(location,ModText.Get(otherPlays.Count==1?"details.combatPlay":"utility.plays",numbers)),true);
            }
            if(oldPlays>0)Text(host,CardEventGroups.Join(location,ModText.Get("utility.playsLabel")+N(oldPlays)),true);
        }
    }

    internal void DrawOutcomeBadges(VBoxContainer host,BattleReport battle,UtilitySource source,IEnumerable<UtilityEffect> effects)
    {
        var badges=OrbProjection.Totals(effects).Where(p=>p.Value!=0)
            .Select(p=>(p.Key,UtilityMetricName(p.Key,[battle],source),UtilityAmount(p.Key,p.Value))).ToList();
        if(badges.Count==0)return;
        var row=new HFlowContainer();
        host.AddChild(row);
        CardDetails.AddMetricBadges(row,badges,[battle],source.Owner);
    }

    internal static string UtilityDetailPlay(UtilityEffect effect) =>
        effect.TriggerPlayId.Length>0?effect.TriggerPlayId:effect.PlayId;

    private static IEnumerable<(string Kind,string Name,string Value)> UtilityContributionBadges(List<BattleReport> battles,
        ContributionSource row,bool rate=false,int? turns=null,string? filter=null)
    {
        if(!string.IsNullOrEmpty(filter))
        {
            if(row.Totals.TryGetValue(filter,out var value) && value!=0)
                yield return (filter,UtilityMetricName(filter,battles,row.Source),SummaryValue(filter,FormatContributionAmount(filter,value,rate,turns),rate));
            yield break;
        }
        var preview=row.Totals.Where(metric=>MetricPage(metric.Key)==Page.Utility)
            .ToDictionary(metric=>metric.Key,metric=>metric.Value);
        if(UpgradeBasis(row) is {} moved)
            foreach(var (kind,value) in moved)
                if(preview.GetValueOrDefault(kind)==value)preview.Remove(kind);
        foreach(var kind in PreviewUtilityKinds(UtilityProjection.Metrics(preview.Keys),preview))
        {
            var amount=preview[kind];
            yield return (kind,UtilityMetricName(kind,battles,row.Source),
                SummaryValue(kind,FormatContributionAmount(kind,amount,rate,turns),rate));
        }
    }

    private static IEnumerable<string> PreviewUtilityKinds(IEnumerable<string> kinds,Dictionary<string,decimal> preview)
    {
        string generatedDamage=GeneratedOutcomes.Metric("damage");
        var order=preview.GetValueOrDefault("generated")>0?new[]{"generated",generatedDamage}.Concat(kinds):kinds;
        return order.Distinct()
            .Where(kind=>preview.GetValueOrDefault(kind)>0 && CardStatsVo.IsPreviewMetric(kind))
            .Select(kind=>(Kind:kind,StatusPriority:CardStatsVo.StatusPreviewPriority(kind)))
            .Where(metric=>metric.StatusPriority.HasValue || metric.Kind==generatedDamage ||
                metric.Kind==GeneratedOutcomes.TransformMetric("damage") || GeneratedOutcomes.IsExtraPlayOutcome(metric.Kind) || GeneratedOutcomes.OriginalMetric(metric.Kind)==null)
            .OrderBy(metric=>metric.StatusPriority.GetValueOrDefault())
            .ThenByDescending(metric=>metric.Kind=="summon")
            .ThenBy(metric=>CardStatsVo.IsCost(metric.Kind,preview[metric.Kind]))
            .Take(2).Select(metric=>metric.Kind);
    }

    private string UtilityName(List<BattleReport> battles,UtilitySource source)
    {
        if(overlay.DeckLinks.IsDeckUtility(source))return UtilityCardName(overlay.DeckLinks.deckSource!.Row,source.Id,overlay.DeckLinks.deckSource.Row.UpgradeLevel);
        string? captured = source.Variant?.Name;
        if (source.Variant.HasValue && string.IsNullOrEmpty(captured))
            captured = UtilityFaces(battles,source).Select(face => face.Name).FirstOrDefault(name => name.Length > 0);
        string name = string.IsNullOrEmpty(captured) ? Display(battles,source.Owner,source.Id) : captured;
        if(source.Variant==null && source.Id.StartsWith("CARD.",StringComparison.Ordinal) &&
            ConflictingUtilityFaces(UtilityFaces(battles,source)))
            name=ModText.Get("common.cardVariantUnavailable")+"  "+source.Id;
        if(source.Id.StartsWith("ENCHANTMENT.",StringComparison.OrdinalIgnoreCase))
            name+=ModText.Get("utility.enchantment");
        if(source.Owner.Length==0 || source.Owner==overlay.selectedPlayer)return name;
        var ally=battles.SelectMany(b=>b.Players).FirstOrDefault(p=>p.Id==source.Owner);
        return (ally!=null?PlayerLabel(ally):source.Owner)+"  "+name;
    }

    internal Button GeneratedDetails(VBoxContainer host,List<UtilityEffect> selected,UtilitySource source,
        (string Key,decimal Count)? allCards=null)
    {
        bool cardsOnly=allCards!=null;
        var creations=selected.Where(e=>e.Metric=="generated").ToList();
        var outcomes=selected.Where(e=>!cardsOnly && GeneratedOutcomes.IsCreatedOutcome(e.Metric)).ToList();
        var generated=creations.Concat(outcomes).Where(e=>e.Generated!=null)
            .GroupBy(e=>(e.Battle,Card:e.Generated!)).ToList();
        var battles=selected.Select(e=>e.Battle).Distinct().ToList();
        string key=allCards?.Key??"utilityGeneratedOutcomes:"+source;

        List<(string Kind,string Name,string Value)> Metrics(IEnumerable<UtilityEffect> evidence,bool preview=false)
        {
            var totals=OrbProjection.Totals(evidence);
            string damage=GeneratedOutcomes.Metric("damage");
            return new[]{damage}.Concat(UtilityProjection.Metrics(totals.Keys)).Distinct()
                .Where(metric=>totals.GetValueOrDefault(metric)!=0 && (!preview || CardStatsVo.IsPreviewMetric(metric)))
                .Select(metric=>
                {
                    string original=GeneratedOutcomes.OriginalMetric(metric)??metric;
                    string label=original=="damage"?GameLabels.Damage:UtilityMetricName(original,battles,source);
                    return (original,label,UtilityAmount(original,totals[metric]));
                }).ToList();
        }

        static string MetricText((string Kind,string Name,string Value) metric)=>metric.Name+" "+metric.Value;
        Control Summary(decimal count,IEnumerable<UtilityEffect> evidence) =>
            overlay.CardDetails.CardDetailSummary(count,Metrics(evidence,preview:true).Take(1).ToList(),battles,source.Owner);

        var groups=generated.GroupBy(g=>
        {
            var c=g.Key.Card;
            var face=(cardsOnly?c.Card:null)??GeneratedOutcomes.CreatedFace(c)??new DeckCardSnapshot {CardId=c.CardId};
            return CardIdentity.Face(face);
        }).ToList();
        decimal total=allCards?.Count??creations.Sum(e=>e.Amount);
        Control Counts()
        {
            var counts=overlay.CardDetails.CardDetailSummary(total);
            if(groups.Count==0 || creations.Any(e=>e.Generated==null) || groups.Any(g=>g.Key.Card.Length==0))return counts;
            var faces=HudRankings.HudText(ModText.Get("follow.faceCount",groups.Count),18);
            ReportHints.Set(faces,ModText.Get("follow.faceHint"));
            counts.AddChild(faces);
            return counts;
        }
        if(cardsOnly || outcomes.Count==0)
            return overlay.Section(host,key,ModText.Get("follow.section.allCreated"),DrawCards,
                viewState:utilityActionFolds,headerRight:Counts(),local:true);
        return overlay.Section(host,key,ModText.Get("utility.generatedOutcomes"),rows=>
        {
            var merged=new HFlowContainer {Name="GeneratedTotals"};
            merged.AddThemeConstantOverride("h_separation",18);
            rows.AddChild(merged);
            foreach(var metric in Metrics(outcomes,preview:true))
                OverviewPage.GameStat(merged,"GeneratedMetric_"+MetricNodeKey(metric.Kind),
                    UtilityMetricIcon(metric.Kind,battles,source.Owner),metric.Value,20,MetricText(metric));
            overlay.Section(rows,key+":cards",ModText.Get("follow.section.allCreated"),DrawCards,
                defaultOpen:false,viewState:utilityActionFolds,headerRight:Counts(),local:true);
        },viewState:utilityActionFolds,headerRight:Summary(total,outcomes));

        void DrawCards(VBoxContainer parent)
        {
            parent.Name="GeneratedEvents";
            ReportPages.Draw(parent,groups,0,(rows,page)=>
            {
                var shelf=OverviewPage.RewardShelf(rows,"GeneratedCardResults");
                foreach(var group in page)
                {
                    var instances=group.ToList();
                    var first=instances[0].Key.Card;
                    var face=(cardsOnly?first.Card:null)??GeneratedOutcomes.CreatedFace(first);
                    string cardId=face?.CardId??first.CardId;
                    string title=UtilityCardName(face,cardId,face?.UpgradeLevel??0);
                    decimal count=instances.SelectMany(g=>g).Where(e=>e.Metric=="generated").Sum(e=>e.Amount);
                    var evidence=instances.SelectMany(g=>g).Where(e=>GeneratedOutcomes.OriginalMetric(e.Metric)!=null).ToList();
                    var result=CardDetails.DrawCardResult(shelf,face??new DeckCardSnapshot {CardId=cardId});
                    result.AddChild(Summary(count,evidence));
                    var toggle=overlay.CardDetails.CardDetailFold(rows,key+":"+group.Key,title,face,cardId,count,instances,(target,instance)=>
                    {
                        var lines=CardEventGroups.Generated(instance.Where(e=>e.Metric=="generated")
                            .Select(e=>(e.Battle,e.Generated!,e.Amount)),source.Owner).ToList();
                        if(lines.Count>0)DrawCardEvents(target,lines,source,"GeneratedCard");
                        else if(instance.Key.Card.RecipientId is {Length:>0} recipient)
                            Text(target,CardEventGroups.Player(instance.Key.Battle,recipient),true);
                        var metrics=Metrics(instance.Where(e=>GeneratedOutcomes.OriginalMetric(e.Metric)!=null));
                        if(metrics.Count>0)target.AddChild(overlay.CardDetails.CardDetailSummary(0,metrics,battles,source.Owner));
                    },instance=>BattleLabel(instance.Key.Battle),Metrics(evidence,preview:true),battles,source.Owner);
                    toggle.Name="GeneratedCardGroup";
                    toggle.SetMeta("card_id",cardId);
                    toggle.SetMeta("amount",(double)count);
                }
            });
            DrawDeliveredCards(parent,creations.Where(e=>e.Delivery!=null));
            foreach(var e in creations.Where(e=>e.Generated==null && e.Delivery==null))
                Text(parent,ModText.Get("common.cardNameUnavailable")+" ×"+N(e.Amount),true);
        }
    }

    private void DrawDeliveredCards(VBoxContainer rows,IEnumerable<UtilityEffect> effects)
    {
        foreach(var group in effects.GroupBy(e=>
        {
            var g=e.Delivery!;
            return (e.Battle,g.GiverId,g.RecipientId,g.Source,g.Subject,g.Pile,g.SourcePlayId,
                SubjectFace:g.Card==null?null:(CardIdentity.FaceKey?)CardIdentity.Face(g.Card),
                SourceFace:UtilitySource.For(g.GiverId,g.Source,TeamSupportHistory.SourceFace(e.Battle,g)).Variant);
        }))
        {
            var effect=group.First();
            var gift=effect.Delivery!;
            var battle=effect.Battle;
            decimal amount=group.Sum(e=>e.Amount);
            var line=new HBoxContainer{Name="DeliveredCard"};
            line.SetMeta("giver_id",gift.GiverId);
            line.SetMeta("recipient_id",gift.RecipientId);
            line.SetMeta("source_id",gift.Source);
            line.SetMeta("card_id",gift.Subject);
            line.SetMeta("metric",effect.Metric);
            line.SetMeta("amount",(double)amount);
            rows.AddChild(line,true);
            AddUtilityCardArt(line,gift.Card,gift.Subject);
            var info=new VBoxContainer{SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
            line.AddChild(info);
            string title=gift.Subject.Length==0?ModText.Get("common.cardNameUnavailable"):UtilityCardName(gift.Card,gift.Subject,gift.Card?.UpgradeLevel??0);
            var cardRow=new ReportDetailRow(info,title,null);
            TeamPage.AddSupportAmount(cardRow.Metrics,[battle],gift.GiverId,gift.Kind,amount);
            string people=CardEventGroups.Player(battle,gift.GiverId)+" → "+CardEventGroups.Player(battle,gift.RecipientId);
            string source=ModText.Get("utility.source")+DeliverySourceName(battle,gift);
            Text(info,CardEventGroups.Join(people,source,gift.Pile.Length>0?GameLabels.Pile(gift.Pile):""),true);
        }
    }

    internal static string DeliverySourceName(BattleReport battle,TeamSupportEvent gift) =>
        TeamSupportHistory.SourceFace(battle,gift) is {ExternalModel:true,Name.Length:>0} face
            ? face.Name:Display([battle],gift.GiverId,gift.Source);

    internal void DrawCardEvents(VBoxContainer host,IEnumerable<CardEventGroups.CardLine> cards,UtilitySource source,string node)
    {
        string? lastContext=null;
        foreach(var card in cards)
        {
            string context=CardEventGroups.Join(CardEventGroups.Cause(card.Battle,card.PlayId,card.Trigger,card.Source,source.Id,card.SourceOwner,card.TriggerOwner),card.Group);
            if(context.Length>0 && context!=lastContext)
            {
                if(card.Source!=source.Id && SourceIdentity.ModId(card.Source) is {} mod)
                {
                    var link=new ReportDetailRow(host,context,ReportIcons.Metric("effects"),
                        ()=>OpenProvider([card.Battle],new(source.Owner,card.Source),card.Battle,card.PlayId),
                        hint:ModText.Get("source.modExhaust",mod,UtilityCardName(card.Face,card.Id,card.Level),N(card.Amount)));
                    link.Target.Name="MechanismSourceLink";
                }
                else Text(host,context,true);
            }
            lastContext=context;
            var line=new HBoxContainer {Name=node,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
            line.SetMeta("card_id",card.Id);
            line.SetMeta("amount",(double)card.Amount);
            host.AddChild(line,true);
            AddUtilityCardArt(line,card.Face,card.Id);
            string name=UtilityCardName(card.Face,card.Id,card.Level)+(card.Amount!=1?" ×"+N(card.Amount):"");
            Text(line,CardEventGroups.Join(name,card.Note));
        }
    }
}
