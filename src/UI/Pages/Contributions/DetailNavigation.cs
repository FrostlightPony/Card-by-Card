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
            var scroll=overlay.chartScroll??overlay.rightScroll;
            int? detailPosition=scroll?.ScrollVertical;
            foreach(var child in body.GetChildren())
            {
                body.RemoveChild(child);
                child.QueueFree();
            }
            draw();
            Callable.From(()=>
            {
                if(!GodotObject.IsInstanceValid(body) || !body.IsVisibleInTree())return;
                if(detailPosition is int saved && GodotObject.IsInstanceValid(scroll))scroll!.ScrollVertical=saved;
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
            int slot=focus?.GetParent() is { } choices && choices.Name=="DetailPlays" &&
                body.IsAncestorOf(choices)?focus.GetIndex():-1;
            QueueDetailRefresh(body,()=>
            {
                var plays=Draw().PlaySequence;
                if(slot>=0 && plays!=null)Callable.From(()=>
                {
                    if(overlay.tree.Root.GuiGetFocusOwner()!=null || !GodotObject.IsInstanceValid(plays) || !plays.IsVisibleInTree())return;
                    var target=plays.GetChild<Control>(slot);
                    if(target is Button {Disabled:true})target=plays.GetNode<LineEdit>("PageNumber");
                    target.GrabFocus();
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

    // The active plot belongs to the middle column. Folding its details must not resize the report.
    private Button SourceSection(VBoxContainer host,string key,string title,bool primary,Control? summary,SourcePlot? plot,
        Action<VBoxContainer> chart,Action<VBoxContainer> details)
    {
        if(plot!=null)chart(plot.Host);
        return overlay.Section(host,key,title,body=>
        {
            if(plot==null)chart(body);
            details(body);
        },primary,sourceFolds,summary,local:plot!=null);
    }

    private void DrawContributionDetails(VBoxContainer parent,List<BattleReport> battles,List<StatEntry> entries,
        ContributionSource row,VBoxContainer? trends)
    {
        if(trends!=null)HudRankings.ClearHudRows(trends);
        if(row.Family is {} family)
        {
            DrawFamilyDetails(parent,battles,row,family,trends);
            return;
        }
        if(selectedUtilitySource!=row.Source || selectedDamageVariant!=ContributionDefinition(row))
            overlay.DeckLinks.SelectContributionIdentity(row.Source,row.Card);
        var original=row;
        if(row.Card is {Row.Origin:"deck"} permanent)
        {
            var selection=SelectedPart(permanent,row.Source.Owner);
            if(selection!=permanent)
            {
                row=PartSource(row,selection);
                battles=battles.Where(selection.Row.SourceIndices.ContainsKey).ToList();
            }
        }
        var art=row.Card!=null?RecordedCardArt(row.Card.Row,row.Source.Id):UtilityArt(battles,row.Source);
        var content=DetailBody(parent,"sourceDetails",ContributionName(battles,row,withBadges:true),art,
            CardDetails.FaceBadges(row.Card?.Row,battles,row.Source.Owner,row.ReceivedBy==null && row.Commands==null && ReferenceEquals(original,row)?overlay.Accolades.SourceBadge(row):null),
            row.SharedSources is {Count:>0}?null:row.Source.Id,row.Card?.Row,EnchantmentSources.For(battles,row.Source)?.Amount);

        if(overlay.DeckLinks.revealDeckSource)overlay.DeckLinks.deckSourceDetails=content;
        if(row.ReceivedBy!=null)
        {
            DrawReceived(content,trends,battles,row);
            return;
        }
        if(row.Commands is {} commands)
        {
            DrawCommands(content,trends,battles,row,commands);
            return;
        }
        DrawCardSummary(content,battles,row);
        DrawResultPair(content,row);
        var follow=FollowUpReport.Read(battles,row.Source,row.Card?.Row,row.Effects,row.Totals.GetValueOrDefault("cardRetained"),ModRuntime.Current);
        var delegated=follow.Metrics.Where(m=>m.SourceMetric is {} key && MetricPage(key)==Page.Utility &&
            (GeneratedOutcomes.OriginalMetric(key)!=null || row.Totals.GetValueOrDefault(key)==m.Amount)).Select(m=>m.SourceMetric!).ToHashSet();
        if(delegated.Contains("cardUpgraded") && UpgradeBasis(row) is {} basis)
            foreach(var (kind,amount) in basis)
                if(row.Totals.GetValueOrDefault(kind)==amount)delegated.Add(kind);
        var outcomes=follow.Metrics.Where(m=>m.SourceMetric is {} key && MetricPage(key)!=Page.Utility).ToList();
        bool Own(string metric,Page group)=>!(metric=="petHeal" && row.Results!=null) &&
            !delegated.Contains(metric) && MetricPage(metric)==group;
        Control? HeaderSummary(Page category)
        {
            var badges=category==DetailCategory && overlay.page==Page.Utility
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
                    badges.Insert(0,("hitCount",ModText.Get("guide.hits"),N(direct.Count)));
                if(row.DoomStacks>0)
                    badges.Add((EffectMetrics.DoomStacks,UtilityMetricName(EffectMetrics.DoomStacks,battles,row.Source),StackAmount(row.DoomStacks)));
                if(row.Damage?.Doom>0 && row.Card is {} card)
                {
                    int executions=card.Row.DamageDetails.Select(d=>d.Hit).Concat(card.Triggered.Keys.Select(k=>k.Item2))
                        .Concat(card.DamageOutcomes.Select(e=>e.OutcomeHit).OfType<HitReport>())
                        .Where(h=>EffectMetrics.IsDoom(h.Source)).Distinct().Count();
                    if(executions>0)badges.Add(("kills",ModText.Get("damage.doomExecutions",GameLabels.Doom),N(executions)));
                }
            }
            badges.RemoveAll(b=>delegated.Contains(b.Kind));
            if(category==Page.Block)
            {
                if(row.Block.SingleGain && row.ExtraHealing==0 && badges.Any(m=>m.Kind==BlockContribution.Total))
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
            bool doom=category==Page.Damage && (row.DoomStacks>0 || row.Damage?.Doom>0);
            return badges.Count==0?null:overlay.CardDetails.CardDetailSummary(0,doom?badges:badges.Take(shared || overlay.ReportWidth>=1250?3:2).ToList(),
                battles,row.Source.Owner,wrap:trends!=null || doom || overlay.ReportWidth is >=765 and <1000 || shared && overlay.ReportWidth<1250,
                blockHint:category==Page.Block?BlockHint([row],false,null):null);
        }
        if(GeneratedCardOrigins.For(row.Card?.Row) is {} origins)
            DrawCreationSources(content,origins,row.Source.Owner,row.Card!);
        else if(row.Card?.Row is {Origin:"combatTransform" or "combatAdded"} temporary)
            DrawCombatOrigins(content,temporary,row.Source.Owner,battles);
        else if(row.Card?.Row is {ConsoleCommand:{} command} consoleCard)
            overlay.Section(content,"cardCommand",ModText.Get("origin.acquisition"),body=>
            {
                string hint=string.Join("\n",consoleCard.Visits.Select(v=>v.Face.ConsoleCommand).OfType<string>().Prepend(command).Distinct());
                string title=CardEventGroups.CommandOrigin(consoleCard.Origin=="deck"?"Deck":null);
                var line=CommandOriginRow(body,title,hint,row.Source.Owner,row.Card);
                if(consoleCard.CountKnown && consoleCard.Count>0)
                    CardDetails.AddMetricBadges(line.Metrics,[CommandCount(consoleCard.Count)],battles,row.Source.Owner);
            },local:true);
        if(row.Card?.Row.PlayProviders is {Count:>0} actions)
            overlay.Section(content,"playProviders:"+PlayDetailKey(row,Page.Utility),ModText.Get("origin.playProviders"),body=>
            {
                ReportPages.Rows(body,actions,(list,item)=>
                {
                    var (battle,change)=item;
                    var source=new UtilitySource(change.PlayerId,change.Source);
                    string peer=source.Owner==row.Source.Owner?"":CardEventGroups.Player(battle,source.Owner);
                    string title=CardEventGroups.Join(battles.Count>1?RouteNavigation.FloorText(battle.Floor):"",peer,
                        ModText.Get(change.Metric=="cardReplayed"?"origin.replayedBy":"origin.autoPlayedBy",Display([battle],source.Owner,source.Id)));
                    var link=new ReportDetailRow(list,title,UtilityArt([battle],source),
                        ()=>OpenProvider(battles,source,battle,change.SourcePlayId,focusEffect:true),
                        hint:CardEventGroups.Action(battle,change.SourcePlayId,source.Id,source.Owner));
                    link.Target.Name="PlayProvider";
                    if(change.Round>0)CardDetails.AddMetricBadges(link.Metrics,
                        [("rounds",MetricName(change.Metric),GameLabels.Turn(change.Round))],[battle],row.Source.Owner);
                });
            },local:true,viewState:sourceFolds);
        if(row.Card?.Row.Modifications is {Count:>0} changes)
            overlay.Section(content,"modifications:"+PlayDetailKey(row,Page.Utility),ModText.Get("cardChanges.title"),body=>
            {
                var fights=changes.GroupBy(x=>x.Battle).ToList();
                foreach(var fight in fights)
                {
                    if(fights.Count>1)Text(body,BattleLabel(fight.Key),true);
                    var cards=fight.Select(x=>x.Change.Card.InstanceId).Distinct().ToList();
                    overlay.CardDetails.DrawCardChangeRows(body,fight.Key,fight.Select(x=>x.Change),targetCopies:cards,scope:battles);
                }
            },defaultOpen:true,viewState:sourceFolds,local:true).Name="CardModifications";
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

        bool damage=row.Dealt>0 || row.Provided>0 || row.DoomStacks>0 || row.Card?.Hits.Count>0 || row.OutcomeBonuses.Any() ||
            row.Effects.Any(e=>Own(e.Metric,Page.Damage)) || row.Damage?.OutcomeDamage.Keys.Any(k=>!delegated.Contains(k))==true;
        bool Has(Page group)=>group==Page.Damage?damage || row.RelicDamage!=default:
            row.Totals.Any(p=>p.Value!=0 && Own(p.Key,group)) || row.Effects.Any(e=>Own(e.Metric,group));
        var preferred=overlay.page==Page.Contributions?MetricPage(RankedMetric(combinedSort)):DetailCategory;
        bool first=follow.Metrics.Count>0 && (overlay.page==Page.Utility && delegated.Contains(effectFilter) ||
            !Has(preferred) && delegated.Any(k=>MetricPage(k)==preferred) ||
            overlay.page==Page.Contributions && !damage && !Has(Page.Block));
        if(!Has(preferred))preferred=damage?Page.Damage:Has(Page.Block)?Page.Block:Page.Utility;
        var plot=PreparePlot(trends,battles,row,preferred,first,Has,delegated,follow);
        void Follow(bool open)=>DrawFollowUp(content,battles,row,follow,open,separateResults:true,
            rawChanges:!Has(Page.Utility),plot:plot);
        if(first)Follow(true);
        void OtherResults()
        {
            if(!first)Follow(false);
            if(created.Count>0 && !follow.Groups.Any(g=>g.Kind=="created"))GeneratedDetails(content,created,row.Source);
        }
        DoomTimeline? byApplication=null;
        void Category(Page group,SourceDetails.Selection selection,Action<VBoxContainer,string>? draw=null)
        {
            string key=$"sourceGroup:{(first?"follow":preferred.ToString())}:{PlayDetailKey(row,group)}";
            string metric=plot?.Options.FirstOrDefault(c=>MetricPage(c.Key)==group)?.Key??"";
            void Plot(VBoxContainer host)=>DrawSourceTrend(host,battles,row,group,selection,delegated:delegated,plot:plot,
                showSeries:draw!=null && (group==Page.Damage || outcomes.Any(m=>MetricPage(m.SourceMetric!)==group))?m=>metric=m:null,
                sectionKey:key,attribution:group==Page.Damage?value=>byApplication=value:null);
            // Relics already render their own detail rows below the chart.
            if(draw==null && plot!=null){Plot(plot.Host);return;}
            SourceSection(content,key,overlay.Navigation.PageName(group),!first && group==preferred,HeaderSummary(group),plot,
                Plot,body=>draw?.Invoke(body,metric)).Name="SourceGroup"+group;
        }

        if(IsRelicContribution(battles,row.Source))
        {
            foreach(var category in new[]{Page.Damage,Page.Block,Page.Utility})
                if(Has(category))
                    Category(category,category==Page.Damage?damageDetailSelection:
                        category==Page.Block?blockDetailSelection:utilityDetailSelection);
            OtherResults();
            overlay.Relic.Relics(content,battles,row.Source.Id);
            return;
        }

        // The standard chart controls the same per-card breakdown as the
        // relationship view. Only the selected result and time range are shown.
        void Results(VBoxContainer body,Page category,string metric,SourceDetails.Selection selection,Action<VBoxContainer> raw)
        {
            var series=outcomes.Where(m=>MetricPage(m.SourceMetric!)==category).ToList();
            string key=PlayDetailKey(row,category);
            bool combined=metric is ContributionTrend.TotalDamage or ContributionTrend.IndirectDamage;
            var active=series.Where(m=>m.SourceMetric==metric ||
                metric==BlockContribution.Total && BlockContribution.CountsTowardTotal(m.Metric) ||
                combined && m.Metric=="damage" && (row.Card==null || row.Card.DamageOutcomes.Any(e=>e.Metric==m.SourceMetric))).ToList();
            bool own=active.Count==0 || metric==BlockContribution.Total && row.Effects.Any(e=>
                GeneratedOutcomes.OriginalMetric(e.Metric)==null && MetricPage(e.Metric)==Page.Block) || row.Damage is {} damageParts && metric switch
            {
                ContributionTrend.TotalDamage=>damageParts.Direct+damageParts.Triggered>0,
                ContributionTrend.IndirectDamage=>damageParts.EffectiveTriggered>0,
                _=>false
            };
            var selected=selection.Battle;
            int? round=selection.AllRounds?null:selection.Round;
            if(category==Page.Damage && metric is ContributionTrend.TotalDamage or ContributionTrend.IndirectDamage
                or OrbProjection.Damage or "triggeredDamage" or "damage")
                DrawOrbDamage(body,battles,row,selected,round,metric);
            if(own)
            {
                bool plays=category==Page.Damage?row.Card?.Row.Plays>0:
                    UsesPlayBreakdown(row.Source,row.Card?.Row,row.Effects.Where(e=>MetricPage(e.Metric)==category));
                string title=ModText.Get(category==Page.Damage && row.Source.Id.StartsWith("ORB.",StringComparison.Ordinal)
                    ?"damage.hitDetails":plays?"details.playBreakdown":"details.effectBreakdown");
                overlay.Section(body,key,title,raw,false,playDetailFolds).Name="SourceDetails"+category;
            }
            var credited=metric==BlockContribution.Total && active.Count>0
                ?BlockContribution.Credited(row.Effects).ToHashSet():null;
            bool shown=own;
            foreach(var m in active)
            {
                var facts=m.Select(selected,round,combined?byApplication:null).ToList();
                if(credited!=null)facts.RemoveAll(f=>f.Evidence!=null && !credited.Contains(f.Evidence));
                if(combined && row.Card is {} provider)
                    facts.RemoveAll(f=>f.Evidence==null || !provider.DamageOutcomes.Contains(f.Evidence));
                if(facts.Count==0)continue;
                if(active.Count>1 || own || selected!=null)
                    ReportColumns.Heading(body,FollowName(m,battles,row.Source),FollowScope(selected,round));
                DrawFollowDetails(body,key,m,facts,battles,row,selected,round);
                shown=true;
            }
            if(!shown)Text(body,ModText.Get("details.emptySelection"),true);
        }
        if(damage)
            Category(Page.Damage,damageDetailSelection,(body,metric)=>Results(body,Page.Damage,metric,damageDetailSelection,list=>
                DrawPlayDetails(list,damageDetailSelection,details=>DrawDamageDetails(details,battles,entries,row,byApplication))));
        var utility=row.Effects.Except(created).Where(e=>row.Credit || !SourceResults.IsOutgoing(e)).ToList();
        if(row.Results!=null)
        {
            // Preserve the play and trigger on the original detail. Only the
            // independent HP change is added to the action's Summon badge.
            var heals=utility.Where(e=>e.Metric=="petHeal").ToLookup(e=>(e.Battle,e.PlayId));
            utility.RemoveAll(e=>e.Metric=="petHeal");
            foreach(var extra in row.Results.Lines.Where(l=>l.ExtraHealing && l.Value(row.Credit)>0))
            {
                var heal=heals[(extra.Battle,extra.Play)].FirstOrDefault(e=>e.RecipientId==extra.Recipient);
                if(heal==null)continue;
                utility.Add(heal with {Metric="summon",Amount=extra.Value(row.Credit),RecordedRound=extra.Round,AppliedByRound=null});
            }
        }
        if(utility.Count>0 || created.Count>0 || row.Results?.Lines.Count>0)
        {
            var (rate,turns)=ContributionRate(battles,row);
            foreach(var category in new[]{Page.Block,Page.Utility})
            {
                var filtered=utility.Where(e=>MetricPage(e.Metric)==category).ToList();
                if(!Has(category))continue;
                var selection=category==Page.Block?blockDetailSelection:utilityDetailSelection;
                Category(category,selection,(body,metric)=>
                {
                    Results(body,category,metric,selection,list=>
                        DrawPlayDetails(list,selection,details=>DrawUtilityDetails(details,battles,row.Source,
                            filtered,OrbProjection.Totals(filtered),rate,turns,row.Card?.Row)));
                });
            }
        }
        OtherResults();
        if(!damage && row.Results?.Lines.Count is not >0 && row.Effects.Count==0 && follow.Groups.Count==0)
        {
            if(row.Card!=null)DrawEmptyCardResult(content,[row]);
            else Text(content,ModText.Get("utility.noUtilityEffectsRecorded"),true);
        }
    }

    private static (string,string,string) CommandCount(decimal value)=>("cards",ModText.Get("origin.consoleFilter"),"×"+N(value));

    private void DrawCombatOrigins(VBoxContainer host,DeckCardRow row,string owner,List<BattleReport> battles)
    {
        var copies=row.TemporaryCopies?.Where(c=>c.Change!=null).ToList();
        if(copies is not {Count:>0})return;
        var first=copies[0].Change!;
        bool known=row.GenerationSource.Length>0;
        string title=known?ProviderName(battles,owner,row):ModText.Get("origin.acquisition");
        var icon=known?UtilityArt(battles,new(first.PlayerId,row.GenerationSource)):null;
        overlay.Section(host,"combatOrigin:"+row.Origin+":"+row.GenerationSource,title,body=>
        {
            ReportPages.Rows(body,copies,(list,copy)=>
            {
                var battle=copy.Battle;
                var change=copy.Change!;
                var before=change.BeforeCard;
                string name=before==null?BattleLabel(battle):UtilityCardName(before,before.CardId,before.UpgradeLevel);
                if(before!=null && battles.Count>1)name=CardEventGroups.Join(RouteNavigation.FloorText(battle.Floor),name);
                var history=new List<string>();
                for(var prior=copy.Previous;prior!=null;prior=prior.Previous)
                {
                    if(prior.Creation is {} created)
                    {
                        string provider=CardEventGroups.GeneratorName(battle,created);
                        if(created.PlayerId!=owner && GeneratedCardHistory.CreatorGroup(created)=="player:"+created.PlayerId &&
                            battle.Players.Find(p=>p.Id==created.PlayerId) is {} giver)
                        {
                            string peer=MemberName(battle.Players,giver);
                            // The original card is already named on this line, including self-copying gifts.
                            if(created.Source!=before?.CardId)peer=CardEventGroups.Join(peer,provider);
                            history.Add(OriginProvider("created",peer));
                        }
                        else history.Add(ModText.Get("cardEvents.createdByFormat",provider));
                    }
                    else if(prior.Change is {} earlier && SourceIdentity.Known(earlier.Source))
                        history.Add(OriginProvider(earlier.IsCombatTransform?"combatTransform":"combatAdded",
                            Display([battle],earlier.PlayerId,earlier.Source)));
                }
                if(history.Count>0)name=CardEventGroups.Join(name,history[0]);
                var line=new ReportDetailRow(list,name,before==null?null:RecordedCardArt(before,before.CardId),
                    SourceIdentity.ModId(change.Source)!=null?()=>OpenProvider(battles,new(owner,change.Source),battle,""):null,
                    hint:history.Count>1?string.Join("\n",history):null);
                if(line.Target is Button)line.Target.Name="MechanismSourceLink";
                string turn=change.Round>0?GameLabels.Turn(change.Round):ModText.Get("damage.unknownRound");
                CardDetails.AddMetricBadges(line.Metrics,[("rounds",MetricName(change.Metric),turn)],[battle],owner,
                    nodeName:"CombatOriginTurn");
            });
        },defaultOpen:copies.Count<=4,viewState:sourceFolds,headerIcon:icon,local:true).Name="CombatOrigin";
    }

    private void DrawCreationSources(VBoxContainer host,GeneratedCardOrigins origins,string owner,DeckContributions card)
    {
        overlay.Section(host,"createdBy",ModText.Get(origins.FromConsole?"origin.acquisition":"cardEvents.creationSources"),body=>
        {
            bool expandable=origins.Sources.Any(source=>source.Fights.Count>1);
            foreach(var source in origins.Sources)
            {
                var fights=source.Fights.Select(f=>f.Battle).ToList();
                var art=source.Id.Length==0?null:UtilityArt(fights,new(source.Owner,source.Id));
                if(art==null && source.EnemyKind.Length>0)art=ReportIcons.Metric(source.EnemyKind+"Monster");
                string title=source.Name;
                if(source.Owner!=owner && fights[0].Players.Any(p=>p.Id==source.Owner))
                    title=CardEventGroups.Join(CardEventGroups.Player(fights[0],source.Owner),title);
                (string,string,string) Count(decimal value)=>origins.FromConsole?CommandCount(value):
                    ("generated",MetricName("generated"),GameLabels.CardCount((int)value));
                ReportDetailRow CreationRow(Control list,string label,Texture2D? icon,BattleReport battle,bool aligned=false)
                {
                    string provider=source.Owner.Length>0?source.Owner:owner;
                    var line=new ReportDetailRow(list,label,icon,SourceIdentity.ModId(source.Id)!=null?
                        ()=>OpenProvider(fights,new(provider,source.Id),battle,""):null,aligned:aligned);
                    if(line.Target is Button)line.Target.Name="MechanismSourceLink";
                    return line;
                }
                if(fights.Count==1)
                {
                    var line=origins.FromConsole?CommandOriginRow(body,title,source.Commands,owner,card):
                        CreationRow(body,title,art,fights[0],expandable);
                    if(source.Commands.Length>0 && line.Caption!=null)ReportHints.Set(line.Caption,source.Commands);
                    CardDetails.AddMetricBadges(line.Metrics,[Count(source.Total)],fights,owner,nodeName:"GeneratedOriginCount");
                    continue;
                }
                var fold=overlay.Section(body,$"origin:{owner}:{source.Owner}:{source.Id}:{source.Name}:{source.EnemyKind}",title,details=>
                {
                    foreach(var (battle,count) in source.Fights)
                    {
                        var row=origins.FromConsole?CommandOriginRow(details,BattleLabel(battle),source.Commands,owner,card,battle):
                            CreationRow(details,BattleLabel(battle),null,battle);
                        CardDetails.AddMetricBadges(row.Metrics,[Count(count)],[battle],owner,nodeName:"GeneratedBattleCount");
                    }
                },defaultOpen:false,viewState:sourceFolds,headerIcon:art,leadingToggle:true,local:true,
                    headerRight:overlay.CardDetails.CardDetailSummary(0,[Count(source.Total)],fights,owner));
                fold.Name="GeneratedOrigin";
                if(source.Commands.Length>0)ReportHints.Set(fold,source.Commands);
                fold.SetMeta("source",source.Id);
                fold.SetMeta("owner",source.Owner);
                fold.SetMeta("count",(double)source.Total);
            }
        },local:true);
    }
}

internal sealed class GeneratedCardOrigins
{
    internal sealed record Origin(string Owner,string Id,string Name,string EnemyKind,List<(BattleReport Battle,decimal Count)> Fights)
    {
        internal decimal Total=>Fights.Sum(f=>f.Count);
        internal string Commands {get;init;}="";
        internal bool MissingCreator {get;init;}
    }

    internal required List<Origin> Sources { get;init; }
    internal bool FromConsole { get;init; }

    internal static GeneratedCardOrigins? For(DeckCardRow? row,DeckCardSnapshot? variant=null)
    {
        if(row is not {CreationDetails.Count:>0})return null;
        var groups=row.CreationDetails.Where(c=>variant==null || c.Face.RecordedEnergyCost==variant.RecordedEnergyCost)
            .GroupBy(item=>(Owner:item.Event.PlayerId,
            EnemyKind:GeneratedCardHistory.CreatorGroup(item.Event)=="enemy"?EnemyKind(item.Battle):"",
            Source:SourceIdentity.Known(item.Event.Source)?item.Event.Source:"",
            Fallback:SourceIdentity.Known(item.Event.Source)?"":CardEventGroups.GeneratorName(item.Battle,item.Event)));
        var sources=groups.Select(group=>
        {
            var first=group.First();
            return new Origin(group.Key.Owner,group.Key.Source,CardEventGroups.GeneratorName(first.Battle,first.Event),group.Key.EnemyKind,
                group.GroupBy(item=>item.Battle).Select(g=>(g.Key,g.Sum(x=>x.Count))).ToList())
                {
                    Commands=row.FromConsole?string.Join("\n",group.Select(item=>item.Event.Card?.ConsoleCommand).OfType<string>().Distinct()):"",
                    MissingCreator=!row.FromConsole && group.Key.Source.Length==0 && GeneratedCardHistory.CreatorGroup(first.Event)=="unknown" &&
                        !first.Battle.Players.Exists(p=>p.Id==group.Key.Owner)
                };
        }).OrderByDescending(x=>x.Total).ToList();
        return new() {Sources=sources,FromConsole=row.FromConsole};
    }

    internal static string EnemyKind(BattleReport battle)=>battle.BattleKind.Length>0?battle.BattleKind:
        GameLabels.ClassifyEncounter("",battle.EncounterId);

    internal string Hint()
    {
        var names=Sources.Select(s=>FromConsole?s.Commands:s.Name).Distinct().ToList();
        if(Sources.All(s=>s.MissingCreator))return ModText.Get("cardEvents.generatorUnrecorded");
        string highlighted=string.Join(GameLabels.English?", ":"、",names.Take(2));
        string key=names.Count>2?"cardEvents.createdByOthersCount":"cardEvents.createdByCount";
        string count=GameLabels.CardCount((int)Sources.Sum(row=>row.Total));
        return FromConsole?ModText.Get("origin.commandCount",count)+"\n"+highlighted:ModText.Get(key,highlighted,count);
    }
}
