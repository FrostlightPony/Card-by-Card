using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using CombatStatistics.Application.Reports;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class ContributionPage
{
    private readonly SourceDetails.Selection damageDetailSelection=new(),utilityDetailSelection=new(),blockDetailSelection=new();
    private readonly Dictionary<string,bool> playDetailFolds=new(),sourceFolds=new();
    internal void SelectAwardDetail(ContributionSource source,Page category,Accolade a)
    {
        string key=PlayDetailKey(source,category);
        foreach(var preferred in new[]{Page.Block,Page.Utility,Page.Damage})sourceFolds[$"sourceGroup:{preferred}:{key}"]=true;
        playDetailFolds[key]=true;
        var selection=category==Page.Damage?damageDetailSelection:category==Page.Block?blockDetailSelection:utilityDetailSelection;
        selection.Reset();
        selection.Battle=a.Battle;
        selection.Play=a.Play.Length==0?null:"play:"+a.Play;
        selection.Requested=true;
    }

    internal static string PlayDetailKey(ContributionSource row,Page category)=>
        $"playDetails:{category}:{row.Source}:{ContributionDefinition(row)}";

    internal void QueueDetailRefresh(VBoxContainer body,Action draw)
    {
        if(overlay.pendingDetailRefresh!=null)
        {
            overlay.refreshRequested=true;
            return;
        }
        overlay.pendingDetailRefresh=()=>
        {
            if(!GodotObject.IsInstanceValid(body) || !body.IsVisibleInTree())return;
            int outerPosition=overlay.scroll.ScrollVertical;
            int? detailPosition=overlay.rightScroll?.ScrollVertical;
            foreach(var child in body.GetChildren())
            {
                body.RemoveChild(child);
                child.QueueFree();
            }
            draw();
            Callable.From(()=>
            {
                if(!GodotObject.IsInstanceValid(body) || !body.IsVisibleInTree())return;
                if(detailPosition is int saved && overlay.rightScroll!=null)overlay.rightScroll.ScrollVertical=saved;
                overlay.scroll.ScrollVertical=outerPosition;
            }).CallDeferred();
        };
    }

    private void DrawPlayDetails(VBoxContainer parent,SourceDetails.Selection selection,Action<SourceDetails> draw)
    {
        var body=new VBoxContainer();
        parent.AddChild(body);
        void QueuePlayRefresh()
        {
            var focus=overlay.tree.Root.GuiGetFocusOwner();
            bool restoreFocus=focus?.GetParent() is {} playChoices && playChoices.Name=="DetailPlays" &&
                playChoices.GetParent()==body;
            QueueDetailRefresh(body,()=>
            {
                var updated=Draw();
                if(restoreFocus)Callable.From(()=>
                {
                    if(overlay.tree.Root.GuiGetFocusOwner()==null && GodotObject.IsInstanceValid(updated.SelectedPlayButton) &&
                        updated.SelectedPlayButton!.IsVisibleInTree())
                        updated.SelectedPlayButton!.GrabFocus();
                }).CallDeferred();
            });
        }

        SourceDetails Draw()
        {
            var details=new SourceDetails(body,()=>overlay.refreshRequested=true,QueuePlayRefresh,selection);
            draw(details);
            return details;
        }
        Draw();
    }

    internal void DrawContributionDetails(VBoxContainer parent,List<BattleReport> battles,List<StatEntry> entries,ContributionSource row)
    {
        if(selectedUtilitySource!=row.Source || selectedDamageVariant!=ContributionDefinition(row))
            overlay.DeckLinks.SelectContributionIdentity(row.Source,row.Card);
        var original=row;
        if(row.Card is {Row.Origin:"deck"} permanent)
        {
            var selection=SelectedPart(permanent,row.Source.Owner);
            if(selection!=permanent)
            {
                row=CardSource(row.Source.Owner,selection);
                battles=battles.Where(selection.Row.SourceIndices.ContainsKey).ToList();
            }
        }
        var art=row.Card!=null?RecordedCardArt(row.Card.Row,row.Source.Id):UtilityArt(battles,row.Source);
        var content=DetailBody(parent,"sourceDetails",ContributionName(battles,row,withBadges:true),art,
            CardDetails.FaceBadges(row.Card?.Row,battles,row.Source.Owner,ReferenceEquals(original,row)?overlay.Accolades.SourceBadge(row):null),
            row.SharedSources is {Count:>0}?null:row.Source.Id,row.Card?.Row);

        if(overlay.DeckLinks.revealDeckSource)overlay.DeckLinks.deckSourceDetails=content;
        var follow=FollowUpReport.Read(battles,row.Source,row.Card?.Row,row.Effects,row.Totals.GetValueOrDefault("cardRetained"));
        var delegated=follow.Metrics.Where(m=>m.SourceMetric is {} key && MetricPage(key)==Page.Utility &&
            (GeneratedOutcomes.OriginalMetric(key)!=null || row.Totals.GetValueOrDefault(key)==m.Amount)).Select(m=>m.SourceMetric!).ToHashSet();
        if(delegated.Contains("cardUpgraded") && UpgradeBasis(row) is {} basis)
            foreach(var (kind,amount) in basis)
                if(row.Totals.GetValueOrDefault(kind)==amount)delegated.Add(kind);
        var outcomes=follow.Metrics.Where(m=>m.SourceMetric is {} key && MetricPage(key)!=Page.Utility).ToList();
        bool Own(string metric,Page group)=>!delegated.Contains(metric) && MetricPage(metric)==group;
        Control? HeaderSummary(Page category)
        {
            var badges=category==Page.Utility && overlay.page==Page.Utility
                ?UtilityContributionBadges(battles,row,filter:effectFilter).ToList()
                :ContributionBadges(battles,row,category);
            if(category==Page.Damage)
            {
                if(row.Source.Id.StartsWith("ORB.",StringComparison.Ordinal))
                {
                    var payouts=OrbProjection.DamageByOrb(battles,row.Source,null).ToList();
                    if(payouts.Count>0 && payouts.All(p=>p.Settlement.Activation.Kind==OrbHistory.Evoke) &&
                        payouts.Sum(p=>p.Amount)==row.Dealt)
                        badges.Insert(0,(OrbProjection.Evoke,MetricName(OrbProjection.Evoke),N(payouts.Count)));
                }
                var hits=row.Card?.Row.DamageDetails.Select(d=>d.Hit)??battles.SelectMany(b=>b.Hits);
                var direct=hits.Where(h=>DetailGroups.IsDirectCardHit(h,row.Source.Owner,row.Source.Id)).Distinct().ToList();
                if(direct.Count>0)
                    badges.Insert(0,("hitCount",ModText.Get("damage.hitDetails"),N(direct.Count)));
                if(row.Damage?.Doom>0 && row.Card is {} card)
                {
                    int executions=card.Row.DamageDetails.Select(d=>d.Hit).Concat(card.Triggered.Keys.Select(k=>k.Item2))
                        .Where(h=>EffectMetrics.IsDoom(h.Source)).Distinct().Count();
                    if(row.Totals.GetValueOrDefault(EffectMetrics.DoomStacks) is >0 and var stacks)
                        badges.Add((EffectMetrics.DoomStacks,UtilityMetricName(EffectMetrics.DoomStacks,battles,row.Source),StackAmount(stacks)));
                    if(executions>0)badges.Add(("hitCount",GameLabels.DoomExecution,N(executions)));
                }
            }
            badges.RemoveAll(b=>delegated.Contains(b.Kind));
            if(category==Page.Block)
            {
                if(row.Block.SingleGain)
                    badges.RemoveAll(m=>m.Kind is "blockGained" or "summon" or "damagePrevented");
                for(int i=0;i<badges.Count;i++)
                {
                    var (kind,name,value)=badges[i];
                    var metric=GeneratedOutcomes.OriginalMetric(kind)??kind;
                    if(metric==BlockContribution.Total)badges[i]=(kind,name,ModText.Get("follow.section.equivalent",value));
                    if(metric is "blockGained" or "blockAbsorbed")
                        badges[i]=(kind,name,ModText.Get(metric=="blockGained"?"follow.section.gained":"follow.section.absorbed",value));
                }
            }
            if(category==Page.Utility && badges.Count>1 && follow.Groups.Any(g=>g.Kind=="upgrade" && g.Complete))
                badges.RemoveAll(b=>b.Kind=="cardUpgraded");
            if(badges.Count==0)
                badges=row.Totals.Where(m=>m.Value!=0 && m.Key!="petAdded" && Own(m.Key,category))
                    .Select(m=>(m.Key,UtilityMetricName(m.Key,battles,row.Source),UtilityAmount(m.Key,m.Value))).ToList();
            bool shared=badges.Any(b=>b.Kind=="allyTriggerDamage");
            return badges.Count==0?null:overlay.CardDetails.CardDetailSummary(0,badges.Take(shared || overlay.ReportWidth>=1250?3:2).ToList(),
                battles,row.Source.Owner,wrap:overlay.ReportWidth is >=765 and <1000 || shared && overlay.ReportWidth<1250,
                blockHint:category==Page.Block?BlockHint([row],false,null):null);
        }
        if(GeneratedCardOrigins.For(row.Card?.Row) is {} origins)
            DrawCreationSources(content,origins,row.Source.Owner);
        if(row.SharedSources is {Count:>0} sources)
        {
            var toggle=overlay.Section(content,"sharedPlays:"+row.Source,ModText.Get("origin.playedSources"),body=>
            {
                foreach(var source in sources)
                {
                    var detail=new ReportDetailRow(body,PlayedSourceName(battles,row.Source.Owner,source),
                        RecordedCardArt(source.Row,row.Source.Id));
                    CardDetails.AddMetricBadges(detail.Metrics,[("plays",ModText.Get("sort.plays"),ModText.Get("origin.plays",source.Plays))],
                        battles,row.Source.Owner,explanation:ModText.Get("origin.combinedHint"));
                }
            });
            ReportHints.Set(toggle,ModText.Get("origin.combinedHint"));
        }
        var created=row.Effects.Where(effect=>effect.Metric=="generated" ||
            GeneratedOutcomes.IsCreatedOutcome(effect.Metric)).ToList();

        bool damage=row.Dealt>0 || row.Provided>0 || row.Card?.Hits.Count>0 ||
            row.Effects.Any(e=>Own(e.Metric,Page.Damage)) || row.Damage?.OutcomeDamage.Keys.Any(k=>!delegated.Contains(k))==true;
        bool Has(Page group)=>group==Page.Damage?damage || row.RelicDamage!=default:
            row.Totals.Any(p=>p.Value!=0 && Own(p.Key,group)) || row.Effects.Any(e=>Own(e.Metric,group));
        var preferred=overlay.page==Page.Contributions?MetricPage(RankedMetric(combinedSort)):overlay.page;
        bool first=follow.Metrics.Count>0 && (overlay.page==Page.Utility && delegated.Contains(effectFilter) ||
            !Has(preferred) && delegated.Any(k=>MetricPage(k)==preferred) ||
            overlay.page==Page.Contributions && !damage && !Has(Page.Block));
        if(!Has(preferred))preferred=damage?Page.Damage:Has(Page.Block)?Page.Block:Page.Utility;
        void Follow(bool open)=>DrawFollowUp(content,battles,row,follow,open,separateResults:true,
            rawChanges:!Has(Page.Utility));
        if(first)Follow(true);
        void OtherResults()
        {
            if(!first)Follow(false);
            if(created.Count>0 && !follow.Groups.Any(g=>g.Kind=="created"))GeneratedDetails(content,created,row.Source);
        }
        void Category(Page group,Action<VBoxContainer> draw)
        {
            string key=$"sourceGroup:{(first?"follow":preferred.ToString())}:{PlayDetailKey(row,group)}";
            overlay.Section(content,key,overlay.Navigation.PageName(group),draw,defaultOpen:!first && group==preferred,viewState:sourceFolds,
                headerRight:HeaderSummary(group)).Name="SourceGroup"+group;
        }

        if(IsRelicContribution(battles,row.Source))
        {
            foreach(var category in new[]{Page.Damage,Page.Block,Page.Utility})
                if(Has(category))
                    Category(category,body=>
                        DrawSourceTrend(body,battles,row,category,category==Page.Damage?damageDetailSelection:
                            category==Page.Block?blockDetailSelection:utilityDetailSelection,delegated:delegated));
            OtherResults();
            overlay.Relic.Relics(content,battles,row.Source.Id);
            return;
        }

        // The standard chart controls the same per-card breakdown as the
        // relationship view. Only the selected result and time range are shown.
        void Results(VBoxContainer body,Page category,SourceDetails.Selection selection,Action<VBoxContainer> raw)
        {
            var series=outcomes.Where(m=>MetricPage(m.SourceMetric!)==category).ToList();
            string key=PlayDetailKey(row,category);
            string metric="";
            DrawSourceTrend(body,battles,row,category,selection,delegated:delegated,
                showSeries:series.Count==0 && category!=Page.Damage?null:m=>metric=m);
            bool combined=metric is ContributionTrend.TotalDamage or ContributionTrend.IndirectDamage;
            var active=series.Where(m=>m.SourceMetric==metric ||
                metric==BlockContribution.Total && m.Metric is ("blockGained" or "blockBonus" or "summon" or "damagePrevented" or "summonLost") ||
                combined && m.Metric=="damage" && (row.Card==null || row.Card.DamageOutcomes.Any(e=>e.Metric==m.SourceMetric))).ToList();
            bool own=active.Count==0 || metric==BlockContribution.Total && row.Effects.Any(e=>
                GeneratedOutcomes.OriginalMetric(e.Metric)==null && MetricPage(e.Metric)==Page.Block) || row.Damage is {} damageParts && metric switch
            {
                ContributionTrend.TotalDamage=>damageParts.Direct+damageParts.Triggered>damageParts.Doom,
                ContributionTrend.IndirectDamage=>damageParts.EffectiveTriggered>damageParts.Doom,
                _=>false
            };
            var selected=selection.Battle;
            int? round=selection.AllRounds?null:selection.Round;
            if(category==Page.Damage && metric is ContributionTrend.TotalDamage or ContributionTrend.IndirectDamage
                or OrbProjection.Damage or "triggeredDamage" or "damage")
                DrawOrbDamage(body,battles,row,selected,round,metric);
            string title=active.Count==0?ModText.Get(category==Page.Damage && row.Source.Id.StartsWith("ORB.",StringComparison.Ordinal)
                ?"damage.hitDetails":"details.playBreakdown"):selected==null?
                ModText.Get(active.Count==1 && active[0].Group.Kind=="created"?"follow.section.createdDetails":"follow.details"):
                GameLabels.Floor(selected.Floor)+(round is int r?"  "+GameLabels.Turn(r):"");
            overlay.Section(body,key,title,list=>
            {
                foreach(var m in active)
                {
                    var facts=m.Select(selected,round).ToList();
                    if(combined && row.Card is {} provider)
                        facts.RemoveAll(f=>f.Evidence==null || !provider.DamageOutcomes.Contains(f.Evidence));
                    if(facts.Count==0)continue;
                    if(active.Count>1 || own)Text(list,FollowName(m,battles,row.Source),true);
                    DrawFollowDetails(list,key,m,facts,battles,row,selected,round);
                }
                if(own)raw(list);
            },false,playDetailFolds).Name="SourceDetails"+category;
        }
        if(damage)
            Category(Page.Damage,body=>Results(body,Page.Damage,damageDetailSelection,list=>
                DrawPlayDetails(list,damageDetailSelection,details=>DrawDamageDetails(details,battles,entries,row))));
        var utility=row.Effects.Except(created).ToList();
        if(utility.Count>0 || created.Count>0)
        {
            var (rate,turns)=ContributionRate(battles,row);
            foreach(var category in new[]{Page.Block,Page.Utility})
            {
                var filtered=utility.Where(e=>MetricPage(e.Metric)==category).ToList();
                if(!Has(category))continue;
                var selection=category==Page.Block?blockDetailSelection:utilityDetailSelection;
                Category(category,body=>
                {
                    Results(body,category,selection,list=>
                        DrawPlayDetails(list,selection,details=>DrawUtilityDetails(details,battles,row.Source,
                            filtered,OrbProjection.Totals(filtered),rate,turns,row.Card?.Row)));
                });
            }
        }
        OtherResults();
        if(!damage && utility.Count==0 && created.Count==0 && follow.Groups.Count==0 && row.Card?.Row.CreationDetails.Count is not >0)
            Text(content,ModText.Get(row.Card?.Row.Plays==0?"utility.noCardResultsRecorded":"utility.noUtilityEffectsRecorded"),true);
    }

    private void DrawCreationSources(VBoxContainer host,GeneratedCardOrigins origins,string owner)
    {
        overlay.Section(host,"createdBy",ModText.Get("cardEvents.creationSources"),body=>
        {
            bool expandable=origins.Sources.Any(source=>source.Fights.Count>1);
            foreach(var source in origins.Sources)
            {
                var fights=source.Fights.Select(f=>f.Battle).ToList();
                var art=source.Id.Length==0?null:UtilityArt(fights,new(source.Owner,source.Id));
                string title=source.Name;
                if(source.Owner!=owner && fights[0].Players.Any(p=>p.Id==source.Owner))
                    title=CardEventGroups.Join(CardEventGroups.Player(fights[0],source.Owner),title);
                (string,string,string) Count(decimal value)=>("generated",MetricName("generated"),GameLabels.CardCount((int)value));
                if(fights.Count==1)
                {
                    var line=expandable?ReportDetailRow.Aligned(body,title,art):new ReportDetailRow(body,title,art);
                    CardDetails.AddMetricBadges(line.Metrics,[Count(source.Total)],fights,owner,nodeName:"GeneratedOriginCount");
                    continue;
                }
                var fold=overlay.Section(body,$"origin:{owner}:{source.Owner}:{source.Id}:{source.Name}",title,details=>
                {
                    foreach(var (battle,count) in source.Fights)
                    {
                        var row=new ReportDetailRow(details,BattleLabel(battle),null);
                        CardDetails.AddMetricBadges(row.Metrics,[Count(count)],[battle],owner,nodeName:"GeneratedBattleCount");
                    }
                },defaultOpen:false,viewState:sourceFolds,headerIcon:art,leadingToggle:true,local:true,
                    headerRight:overlay.CardDetails.CardDetailSummary(0,[Count(source.Total)],fights,owner));
                fold.Name="GeneratedOrigin";
                fold.SetMeta("source",source.Id);
                fold.SetMeta("owner",source.Owner);
                fold.SetMeta("count",(double)source.Total);
            }
        },local:true);
    }
}

internal sealed class GeneratedCardOrigins
{
    internal sealed record Origin(string Owner,string Id,string Name,List<(BattleReport Battle,decimal Count)> Fights)
    {
        internal decimal Total=>Fights.Sum(f=>f.Count);
    }

    internal required List<Origin> Sources { get;init; }

    internal static GeneratedCardOrigins? For(DeckCardRow? row)
    {
        if(row is not {CreationDetails.Count:>0})return null;
        var groups=row.CreationDetails.GroupBy(item=>(Owner:item.Event.PlayerId,
            Source:SourceIdentity.Known(item.Event.Source)?item.Event.Source:"",
            Fallback:SourceIdentity.Known(item.Event.Source)?"":CardEventGroups.GeneratorName(item.Battle,item.Event)));
        var sources=groups.Select(group=>
        {
            var first=group.First();
            return new Origin(group.Key.Owner,group.Key.Source,CardEventGroups.GeneratorName(first.Battle,first.Event),
                group.GroupBy(item=>item.Battle).Select(g=>(g.Key,g.Sum(x=>x.Count))).ToList());
        }).OrderByDescending(x=>x.Total).ToList();
        return new() {Sources=sources};
    }

    internal void SetHint(Control target,string action="")
    {
        var names=Sources.Select(s=>s.Name).Distinct().ToList();
        string highlighted=string.Join(GameLabels.English?", ":"、",names.Take(2));
        string key=names.Count>2?"cardEvents.createdByOthersCount":"cardEvents.createdByCount";
        string hint=ModText.Get(key,highlighted,GameLabels.CardCount((int)Sources.Sum(row=>row.Total)));
        ReportHints.Set(target,action.Length>0?action+"\n"+hint:hint,accent:highlighted);
    }
}
