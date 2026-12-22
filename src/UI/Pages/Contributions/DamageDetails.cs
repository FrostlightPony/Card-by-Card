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
    internal void ResetColors()=>originColors.Clear();

    internal string? selectedCard;
    internal (string Card,DamageVariant? Variant)? hiddenDamageLegend;
    internal readonly record struct DamageVariant(string Origin,string Battle,bool HistoricalOnly,DeckCardRow.Departure Departure,string Creator,
        string GenerationSource,string? Mod,CardIdentity.FaceKey Definition);
    internal static DamageVariant DamageDefinition(DeckCardRow row) =>
        new(row.Origin,row.BattleId,row.HistoricalOnly,row.LeftDeck,row.GeneratedCreator,row.GenerationSource,row.SourceMod,CardIdentity.Definition(row));
    internal DamageVariant? selectedDamageVariant;
    internal int selectedHit;
    private readonly Dictionary<string,bool> hitDetailSections=new();
    private static Color UnsplitColor=>ReportPalette.Unsplit;
    private static Color UnownedColor=>ReportPalette.Unowned;
    internal readonly Dictionary<(bool Self,BonusOrigin Origin),Color> originColors=new();

    private Color BonusColor(BonusOrigin origin)
    {
        bool self=origin.PlayerId==overlay.selectedPlayer;
        if(originColors.TryGetValue((self,origin),out var color))return color;
        int index=originColors.Keys.Count(k=>k.Self==self);
        color=ReportPalette.Bonus(self,index);
        originColors[(self,origin)]=color;
        return color;
    }

    private string damageSortMode="";
    private OptionButton DamageSortPicker()=>ContributionSortPicker("DamageSort",damageSortMode,
        DefaultSortOptions().Concat(new[]{("damage",ModText.Get("sort.damage")),("bonus",ModText.Get("sort.provided"))}),
        mode=>damageSortMode=mode);

    internal void DrawDamage(List<BattleReport> range,List<StatEntry> myEntries,List<ContributionSource> sources)
    {
        var (ranking,details)=overlay.CreateColumns();
        ContributionSource? source=null;
        overlay.Section(ranking,"cards",ModText.Get("contributions.sources"),g=>source=Cards(g,range,sources),headerRight:DamageSortPicker());
        if(!overlay.preferences.Sections.GetValueOrDefault("cards",true))source=Cards(null,range,sources);
        if(source!=null)DrawContributionDetails(details,range,myEntries,source);
    }

    private ContributionSource? Cards(VBoxContainer? host,List<BattleReport> battles,List<ContributionSource> sources)
    {
        var bars=sources.Where(row=>row.Damage!=null &&
            (row.Dealt>0 || row.Provided>0 || row.Damage.Doom>0 || overlay.DeckLinks.deckSource!=null && ReferenceEquals(row.Card,overlay.DeckLinks.deckSource))).Select(row=>
        {
            var (rate,turns)=ContributionRate(battles,row);
            decimal? width=ContributionSortValue(row.Dealt,rate,turns);
            return (Source:row,UseRate:rate,Turns:turns,Width:width);
        }).ToList();
        var ranked=bars.Select(bar=>bar.Source).Concat(sources.Where(row=>row.RelicDamage!=default)).Distinct().ToList();
        if(damageSortMode!="name")
            ranked=ranked.OrderByDescending(row=>ContributionSortValue(damageSortMode switch
                {"bonus"=>row.Provided,_=>row.Dealt},
                overlay.preferences.ShowTurnRates,ContributionRate(battles,row).Turns)).ToList();
        else ranked=ranked.OrderBy(row=>ContributionName(battles,row),StringComparer.CurrentCulture).ToList();
        var tree=new CardDetails.GeneratedContributionRows(sources,ranked);
        var selected=SelectedContribution(tree.Roots,ranked);
        if(host==null)return selected;
        if(tree.Roots.Count==0)
        {
            Text(host,ModText.Get("damage.noDamageSourcesRecordedYet"),true);
            return selected;
        }
        decimal max=Math.Max(1,bars.Select(row=>row.Width).DefaultIfEmpty().Max()??0);
        var bySource=bars.ToDictionary(bar=>bar.Source);
        overlay.CardDetails.DrawRankedFamilies(host,tree,battles,selected,DrawSource,damageSortMode==""?"damage":damageSortMode);
        return selected;

        Button DrawSource(VBoxContainer list,ContributionSource row)
        {
            if(bySource.TryGetValue(row,out var bar))return DrawRow(list,bar);
            var (rate,turns)=ContributionRate(battles,row);
            return RankingRow(list,battles,row,Page.Damage,row==selected,rate,turns).Action;
        }

        Button DrawRow(VBoxContainer list,(ContributionSource Source,bool UseRate,int? Turns,decimal? Width) row)
        {
            var (source,useRate,turns,width)=row;
            var b=source.Damage!;
            var stats=source.Card;
            var variant=ContributionDefinition(source);
            var focused=stats?.Row;
            bool focusedFromDeck=overlay.DeckLinks.deckSource!=null && focused!=null && DamageDefinition(overlay.DeckLinks.deckSource.Row)==variant;
            bool active=source==selected && (stats==null || SelectedPart(stats,source.Source.Owner)==stats);
            bool legendOpen=active && hiddenDamageLegend!=(b.Id,variant);
            string Value(decimal value)=>useRate?RateText("damage",value,turns):N(value);
            var parts=new List<(Color Color,decimal Value,decimal Amount,string Label,string Owner,string Effect,string Icon)>();
            string OwnerName(string owner)=>owner==overlay.selectedPlayer?ModText.Get("damage.self"):
                battles.SelectMany(r=>r.Players).Where(p=>p.Id==owner).Select(PlayerLabel)
                    .LastOrDefault()??ModText.Get("damage.ally");
            void Part(Color color,decimal value,string caption,string owner="",string effect="",string icon="damage")
            {
                if(value!=0)parts.Add((color,
                    useRate?(turns is >0?value/turns.Value:0):value,value,caption+" "+Value(value),owner,effect,icon));
            }
            Part(ReportPalette.BaseDamage,b.Base,ModText.Get("common.baseDamage"));
            foreach(var (origin,value) in b.Bonuses.OrderByDescending(x=>x.Key.PlayerId==overlay.selectedPlayer)
                .ThenBy(x=>x.Key.PlayerId).ThenBy(x=>x.Key.Effect).ThenBy(x=>x.Key.Source))
            {
                string effect=Display(battles,origin.PlayerId,origin.Effect);
                string provider=Display(battles,origin.PlayerId,origin.Source);
                Part(BonusColor(origin with {Source=origin.Effect}),value,
                    OwnerName(origin.PlayerId)+"  "+effect+(provider==effect?"":" ("+provider+")"),
                    origin.PlayerId,origin.Effect);
            }
            Part(UnownedColor,b.UnownedBonus,ModText.Get("damage.unattributedBonusDamage"));
            foreach(var related in b.OutcomeDamage)
                Part(ReportPalette.TriggerSource(b.Id),related.Value,MetricName(related.Key),icon:related.Key);
            Part(UnsplitColor,b.Unsplit,ModText.Get("damage.unallocatedDamage"));
            foreach (var (origin, amount) in b.TriggerParts.Where(x=>!x.Key.Doom).OrderBy(x => x.Key.Source, StringComparer.Ordinal).ThenBy(x => x.Key.Effect, StringComparer.Ordinal)
                .ThenBy(x => x.Key.Owner, StringComparer.Ordinal))
            {
                string effectId = origin.Effect.Length > 0 ? origin.Effect : origin.Source;
                string effectSource = Display(battles, origin.Owner, origin.Source);
                if (effectId != origin.Source)
                    effectSource = Display(battles, origin.Owner, effectId) + " (" + effectSource + ")";
                Part(ReportPalette.TriggerSource(effectId), amount,
                    effectSource+"  "+ModText.Get("damage.triggeredDamageLabel"),origin.Owner,icon:effectId);
            }
            var pick=RankingRow(list,battles,source,Page.Damage,
                legendOpen && (!focusedFromDeck || overlay.DeckLinks.deckSourceManualPick),useRate,turns,()=>
            {
                hiddenDamageLegend=legendOpen?(b.Id,variant):null;
                if(!active)SelectContributionSource(source);
                else if(focusedFromDeck)overlay.DeckLinks.deckSourceManualPick=true;
                overlay.refreshRequested=true;
            }).Action;
            if(focusedFromDeck || contributionTarget is {} target && target.Id==b.Id && active)overlay.DeckLinks.deckSourceButton=pick;
            if(width is not >0)return pick;
            var groups=parts.GroupBy(p=>p.Owner).Select(group=>
                (Owner:group.Key,Metrics:group.Select((part,index)=>(part,index))
                    .GroupBy(x=>x.part.Effect.Length>0?(Effect:x.part.Effect,Index:-1):(Effect:"",Index:x.index))
                    .Select(terms=>
                    {
                        var part=terms.First().part;
                        string metric=part.Effect.Length>0?part.Effect:part.Icon;
                        string value=Value(terms.Sum(x=>x.part.Amount));
                        return (part.Color,Width:terms.Sum(x=>x.part.Value),
                            Icon:UtilityMetricIcon(metric,battles,group.Key),Value:value,
                            Hint:string.Join("\n",terms.Select(x=>x.part.Label)));
                    }).ToList())).ToList();
            var fills=groups.SelectMany(g=>g.Metrics).Where(metric=>metric.Width>0).ToList();
            decimal positive=fills.Sum(metric=>metric.Width);
            decimal scale=positive>0?Math.Min(1,width.Value/positive):1;
            list.AddChild(SegmentedBar.Create(max,fills.Select(metric=>new SegmentedBar.Segment(metric.Color,
                metric.Width*scale,Icon:metric.Icon,Hint:metric.Hint,BadgeValue:metric.Value))));
            if(!legendOpen || fills.Count<2)return pick;

            var legendGroups=new VBoxContainer();
            legendGroups.AddThemeConstantOverride("separation",6);
            list.AddChild(legendGroups);
            foreach(var group in groups)
            {
                var legend=new HFlowContainer {MouseFilter=Control.MouseFilterEnum.Ignore,
                    SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
                legend.AddThemeConstantOverride("h_separation",10);
                legendGroups.AddChild(legend);
                if(group.Owner.Length>0)legend.AddChild(ReportPlayerBadge.Caption(OwnerName(group.Owner),
                    overlay.CharacterPortrait(battles.SelectMany(b=>b.Players).FirstOrDefault(p=>p.Id==group.Owner)?.CharacterId??"")));
                foreach(var part in group.Metrics)
                {
                    var label=ReportMetricBadge.Add(legend,"DamageLegendMetric",part.Icon,part.Value,18);
                    label.AddThemeColorOverride("font_color",part.Color);
                    var badge=label.GetParent<Control>();
                    if(part.Icon!=null)ReportHints.SetMetric(badge,part.Hint,part.Icon,part.Value,part.Color);
                    else ReportHints.Set(badge,part.Hint);
                }
            }
            return pick;
        }
    }

    private static List<(string Kind,string Name,string Value)> DamageSummary(CardBreakdown damage,Func<decimal,string> format)
    {
        var result=new List<(string Kind,string Name,string Value)>();
        if(damage.Total>0)
        {
            string label=ModText.Get("chart.totalDamage");
            decimal direct=damage.Direct-damage.IndirectOwned;
            var parts=new List<string>();
            void Part(string name,decimal value)
            {
                if(value>0)parts.Add(name+" "+format(value));
            }
            Part(ModText.Get("chart.directDamage"),direct);
            decimal remaining=damage.EffectiveTriggered-damage.Doom;
            foreach(var group in damage.TriggerParts.Where(p=>!p.Key.Doom).GroupBy(p=>
                (p.Key.Effect.Length>0?p.Key.Effect:p.Key.Source) switch
                {
                    "POISON" or "POWER.POISON" or "POWER.POISON_POWER"=>"poison",
                    var id when id.StartsWith("RELIC.",StringComparison.Ordinal)=>"damage.shortRelic",
                    _=>"damage.triggeredDamageLabel"
                }))
            {
                decimal amount=Math.Min(remaining,group.Sum(p=>p.Value));
                Part(group.Key=="poison"?GameLabels.Poison:ModText.Get(group.Key),amount);
                remaining-=amount;
            }
            Part(ModText.Get("damage.triggeredDamageLabel"),remaining);
            foreach(var part in damage.OutcomeDamage)Part(MetricName(part.Key),part.Value);
            if(parts.Count>1 || direct==0)label+="\n"+string.Join(" + ",parts);
            result.Add(("damage",label,format(damage.Total)));
        }
        if(damage.Provided>0)result.Add(("bonus",ModText.Get("sort.provided"),format(damage.Provided)));
        if(damage.Doom>0)result.Add(("effectiveDoom",ModText.Get("damage.shortDoom",GameLabels.Doom),format(damage.Doom)));
        return result;
    }

    private string DamageName(List<BattleReport> battles,string id,DeckCardRow? row) => row switch
    {
        null=>Display(battles,overlay.selectedPlayer!,id),
        {UpgradeLevel:<0}=>CardEventGroups.Join(ModelLabel("CARD",id,id),ModText.Get("common.cardVariantUnavailable")),
        _=>UtilityCardName(row,id,row.UpgradeLevel)
    };

    private void DrawDamageDetails(SourceDetails details,List<BattleReport> battles,List<StatEntry> entries,ContributionSource source)
    {
        string id=source.Source.Id;
        var focused=source.Card;
        // A channeling card and an evoking card can point to the same hit. Keep the hit ledger as the only damage total.
        var orbHits=focused==null?OrbProjection.SourceHits(source.Effects).ToHashSet():null;
        var hits=focused?.Hits ?? battles.SelectMany(b=>b.Hits.Where(h=>
            (h.PlayerId==overlay.selectedPlayer && CardBreakdown.CardSource(b,h.PlayerId,h.Source)==id) ||
            ((h.TriggerPlayerId.Length>0 ? h.TriggerPlayerId : h.PlayerId)==overlay.selectedPlayer && h.Trigger==id) ||
            h.Contributions.Any(p=>p.PlayerId==overlay.selectedPlayer && CardBreakdown.CardSource(b,p.PlayerId,p.Source)==id && p.Amount!=0) ||
            StatusPayoutView.Parts(h).Any(p=>StatusPayoutView.Matches(b,h,p,overlay.selectedPlayer!,id)) || orbHits!.Contains((b,h)))
            .Select(h=>(Battle:b,Hit:h))).ToList();
        string selectedName=DamageName(battles,id,focused?.Row);
        var group=details.Content;
        if(hits.Count==0)
        {
            var totals=focused?.Totals ?? entries.Where(e=>e.Source==id || e.Trigger==id)
                .GroupBy(e=>e.Metric).ToDictionary(metric=>metric.Key,metric=>metric.Sum(e=>e.Amount));
            foreach(var (metric,value) in totals.Where(pair=>DeckContributions.IsDamage(pair.Key) && pair.Value>0))
                details.AddMetric(N(value),"Metric_"+MetricNodeKey(metric),UtilityMetricIcon(metric,battles,overlay.selectedPlayer!),
                    MetricName(metric)+" "+N(value));
            return;
        }
        var outcomes=focused?.DamageOutcomes??ContributionTrend.AdditionalDamage(source.Source,null,source.Effects);
        var damageDetails=DetailGroups.DamageDetails(hits,overlay.selectedPlayer!,id,focused?.Row,outcomes);
        hits=damageDetails.Select(item=>(item.Battle,item.Hit)).ToList();
        selectedHit = Math.Clamp(selectedHit, 0, hits.Count - 1);
        bool Direct(BattleReport battle,HitReport hit) => DetailGroups.IsDirectCardHit(hit,overlay.selectedPlayer!,id) &&
            (focused==null || focused.Row.DamageDetails.Any(d=>d.Battle==battle && d.Hit==hit));
        var playKeys=damageDetails.Select(item=>item.Play).ToArray();
        var playRounds=hits.Select((x,i)=>(x.Battle,x.Hit,Play:playKeys[i]))
            .Where(x=>x.Play.StartsWith("play:",StringComparison.Ordinal) && Direct(x.Battle,x.Hit))
            .GroupBy(x=>(x.Battle,x.Play)).ToDictionary(g=>g.Key,g=>g.First().Hit.Round);
        var choices=hits.Select((x,i)=>new SourceDetails.Choice(x.Battle,
            playRounds.GetValueOrDefault((x.Battle,playKeys[i]),x.Hit.Round),playKeys[i],i)).ToList();
        var playNumbers=choices.Select(choice=>choice.Battle).Distinct().ToDictionary(battle=>battle,battle=>
            battle.Plays.Where(play=>play.PlayerId==overlay.selectedPlayer && play.CardId==id &&
                (focused==null || focused.Row.Matches(battle,play.CardId,play.Id)))
            .Select((play,index)=>(Key:"play:"+play.Id,Number:index+1)).DistinctBy(play=>play.Key)
            .ToDictionary(play=>play.Key,play=>play.Number));
        var selectedChoices=details.Select(choices,selectedHit,index=>selectedHit=index,
            choice=>playNumbers[choice.Battle].TryGetValue(choice.Play,out int number)?number:null);
        if(selectedChoices.Count==0)return;
        // One settlement can contribute to several plays. Reunite its selected shares
        // for the All plays view without duplicating either its hit count or its shares.
        var selectedShares=new Dictionary<int,List<Contribution>?>();
        var chargeDamage=new Dictionary<int,decimal>();
        var selectedPlay=selectedChoices.GroupBy(c=>(c.Battle,Hit:hits[c.Index].Hit)).Select(g=>
        {
            int index=g.Any(c=>c.Index==selectedHit)?selectedHit:g.First().Index;
            var portions=g.Select(c=>damageDetails[c.Index].Shares).ToList();
            if(damageDetails[index].ChargeDamage!=null)
                chargeDamage[index]=g.Sum(c=>damageDetails[c.Index].ChargeDamage??0);
            selectedShares[index]=portions.Any(p=>p==null)?null:portions.SelectMany(p=>p!).Distinct().ToList();
            return (g.Key.Battle,g.Key.Hit,Index:index);
        }).ToList();
        var direct=selectedPlay.Where(x=>Direct(x.Battle,x.Hit)).ToList();
        var additional=selectedPlay.Where(x=>!Direct(x.Battle,x.Hit)).ToList();
        void DrawHitChoices(VBoxContainer body,List<(BattleReport Battle,HitReport Hit,int Index)> items)
        {
            NumberedDetails.Draw<(BattleReport Battle,HitReport Hit,int Index)>(body,items,items.FindIndex(x=>x.Index==selectedHit),
                (target,item)=>DrawHit(target,battles,item.Battle,item.Hit,id,focused,selectedName,selectedShares[item.Index],
                    chargeDamage.GetValueOrDefault(item.Index)),
                item=>CardEventGroups.Join(details.AllRounds?(item.Hit.Round is {} round?
                        ModText.Get("damage.round",round):ModText.Get("damage.unknownRound")):"",
                    EnemyVitalsText.ForHit(item.Battle,item.Hit),
                    N(Credited(item.Index,item.Hit))),
                item=>{selectedHit=item.Index;overlay.refreshRequested=true;});
        }
        decimal Credited(int index,HitReport hit)=>chargeDamage.TryGetValue(index,out var amount)?amount:
            selectedShares[index]?.Sum(p=>p.Amount)??(hit.Blocked+hit.HpLoss);
        Control HitSummary(List<(BattleReport Battle,HitReport Hit,int Index)> items,bool showProvided=true)
        {
            decimal bonus=0, damage=0;
            foreach(var (battle,hit,index) in items)
            {
                damage+=Credited(index,hit);
                if(!showProvided || selectedShares[index]!=null)continue;
                if(focused!=null)bonus+=focused.Bonuses.GetValueOrDefault((battle,hit));
                else foreach(var contribution in hit.Contributions)
                    if(contribution.PlayerId==overlay.selectedPlayer &&
                        CardBreakdown.CardSource(battle,contribution.PlayerId,contribution.Source)==id)
                        bonus+=contribution.Amount;
            }
            var metrics=new List<(string Kind,string Name,string Value)>
            {
                ("hitCount",ModText.Get("damage.hitDetails"),N(items.Count)),
                (bonus!=0?"bonus":"damage",bonus!=0?ModText.Get("sort.provided"):showProvided?GameLabels.Damage:ModText.Get("chart.directDamage"),N(bonus!=0?bonus:damage))
            };
            var badges=new HBoxContainer();
            badges.AddThemeConstantOverride("separation",10);
            CardDetails.AddMetricBadges(badges,metrics,battles,overlay.selectedPlayer!);
            return badges;
        }
        if(direct.Count>0)
        {
            var current=direct.Find(x=>x.Index==selectedHit);
            if(current.Hit==null)current=direct[0];
            decimal damage=direct.Sum(x=>x.Hit.Blocked+x.Hit.HpLoss);
            string hitCount=N(direct.Count);
            string average=N(damage/direct.Count);
            string playHint=ModText.Get("damage.playSummary",direct.Count,average);
            details.AddMetric(hitCount,"Metric_HitCount",UtilityMetricIcon("hitCount",battles,overlay.selectedPlayer!),playHint);
            details.AddMetric(average,"Metric_AverageDamage",UtilityMetricIcon("averageDamage",battles,overlay.selectedPlayer!),playHint);
            var formulas=direct.Select(item=>HitCalculation(item.Hit)).Distinct().ToList();
            if(formulas.Count==1 && formulas[0].Length>0)
                Text(group,ModText.Get("damage.formula")+formulas[0]);
            var terms=direct.GroupBy(item=>item.Hit.Blocked+item.Hit.HpLoss)
                .Select(hit=>hit.Count()==1?N(hit.Key):N(hit.Key)+" × "+hit.Count()).ToList();
            var icon=UtilityMetricIcon("damage",battles,overlay.selectedPlayer!);
            ReportMetricFormula.Add(group,"PlayDamageFormula",
                direct.Count==1?[]:terms.Select(term=>new ReportMetricFormula.Term(icon,term)).ToList(),
                new(icon,N(damage)),ModText.Get("damage.playDamageFormula",string.Join(" + ",terms),N(damage)));
            string detailKey="hitDetails:"+overlay.selectedPlayer+":"+id+":"+current.Battle.Id+":"+details.ScopeKey;
            overlay.Section(group,detailKey,ModText.Get("damage.hitDetails"),body=>DrawHitChoices(body,direct),
                defaultOpen:false,viewState:hitDetailSections,headerRight:HitSummary(direct,showProvided:false)).Name="HitDetailsFold";
        }
        if(additional.Count>0)
        {
            var choice=choices[selectedHit];
            string key="hitExtra:"+overlay.selectedPlayer+":"+id+":"+choice.Battle.Id+":"+details.ScopeKey;
            overlay.Section(group,key,ModText.Get("damage.additionalEffects"),details=>
            {
                foreach(var ownerGroup in additional.GroupBy(item=>
                {
                    if(item.Hit.PlayerId.Length>0)return item.Hit.PlayerId;
                    var owners=selectedShares[item.Index]?.Select(p=>p.PlayerId).Where(p=>p.Length>0).Distinct().ToList();
                    return owners?.Count==1?owners[0]:owners?.Contains(overlay.selectedPlayer!)==true?overlay.selectedPlayer!:"";
                }))
                {
                    string owner=ownerGroup.Key==overlay.selectedPlayer?ModText.Get("damage.self"):
                        battles.SelectMany(b=>b.Players).Where(p=>p.Id==ownerGroup.Key)
                            .Select(PlayerLabel).FirstOrDefault()??ModText.Get("common.unknownSource");
                    string ownerKey=key+":owner:"+ownerGroup.Key;
                    overlay.Section(details,ownerKey,owner,ownerBody=>
                    {
                        foreach(var sourceGroup in ownerGroup.GroupBy(item=>item.Hit.Source))
                        {
                            string effect=sourceGroup.Key.Length>0?Display(battles,ownerGroup.Key,sourceGroup.Key):
                                ModText.Get("common.unknownSource");
                            var items=sourceGroup.ToList();
                            overlay.Section(ownerBody,ownerKey+":source:"+sourceGroup.Key,effect,body=>DrawHitChoices(body,items),
                                defaultOpen:false,viewState:hitDetailSections,headerRight:HitSummary(items));
                        }
                    },defaultOpen:false,viewState:hitDetailSections,headerRight:HitSummary(ownerGroup.ToList()));
                }
            },defaultOpen:false,viewState:hitDetailSections,headerRight:HitSummary(additional));
        }
    }

    private void DrawHit(VBoxContainer group,List<BattleReport> battles,BattleReport selectedBattle,HitReport h,
        string id,DeckContributions? focused,string selectedName,List<Contribution>? shares=null,decimal chargeDamage=0)
    {
        string location=CardEventGroups.Join(battles.Count>1?BattleLabel(selectedBattle):"",
            EnemyVitalsText.ForHit(selectedBattle,h));
        if(h.Contributions.Any(p=>p.PlayerId==overlay.selectedPlayer && CardBreakdown.CardSource(selectedBattle,p.PlayerId,p.Source)==id) &&
            h.Source.Length>0 && CardBreakdown.CardSource(selectedBattle,h.PlayerId,h.Source)!=id)
            location=CardEventGroups.Join(location,Display(battles,h.PlayerId,h.Source));
        if(location.Length>0)Text(group,location,true);
        if(h.OrbActivationId>0 && OrbHistory.Activation(selectedBattle,h.OrbActivationId) is {} activation &&
            selectedBattle.Orbs.Find(o=>o.Id==activation.OrbId) is {} orb)
        {
            Text(group,CardEventGroups.Join(OrbTitle(selectedBattle,orb),ActivationTitle(activation)));
            OrbCauseRows(group,selectedBattle,GameLabels.ChannelSource,orb.Generator);
            if(activation.Trigger!=null)OrbCauseRows(group,selectedBattle,ModText.Get("common.triggerSource"),activation.Trigger);
        }
        if(chargeDamage>0)
        {
            string title=ModText.Get("orbs.fromCharge",Display(battles,h.PlayerId,h.Source));
            var row=new ReportDetailRow(group,title,null);
            AddChargeDamage(row.Metrics,battles,h.PlayerId,title,chargeDamage);
            DrawHitOutcome(group,h,battles);
            return;
        }
        if (TryRenderPayout(group,battles,selectedBattle,h,id,focused?.Row,shares)) return;
        bool throughTrigger=h.Trigger==id && (focused==null?
            CardBreakdown.CardSource(selectedBattle,h.PlayerId,h.Source)!=id:
            focused.Triggered.ContainsKey((selectedBattle,h)) && !focused.Row.DamageDetails.Any(d=>d.Battle==selectedBattle && d.Hit==h));
        Text(group, ModText.Get("damage.rawDamage") + (throughTrigger ? ModText.Get("damage.0ThisCard") :
            h.Raw.HasValue ? N(h.Raw.Value) : "—"));
        var modifierNames = h.Steps.Select(s => EffectName(s.Source) + " " +
            (s.Operation == "min" ? ModText.Get("damage.cap") : s.Operation) + N(s.Value)).ToList();
        if (modifierNames.Count == 0)
            modifierNames.AddRange(h.Contributions.Select(c => Display(battles, c.PlayerId, c.Source)).Distinct());
        if (throughTrigger && h.Source.Length > 0) modifierNames.Add(Display(battles, h.PlayerId, h.Source)+
            (h.Raw.HasValue ? " "+N(h.Raw.Value) : ""));
        if(h.AttributionStatus is "unresolved" or "limit")modifierNames.Add(ModText.Get("damage.breakdownUnavailable"));
        Text(group, ModText.Get("damage.modifiers") + (modifierNames.Count > 0 ? string.Join("  ", modifierNames) :
            h.Raw.HasValue && h.Modified==h.Raw ? GameLabels.NativeTerm("gameplay_ui", "CARD_TYPE.NONE") : "—"));
        string formula = HitCalculation(h);
        decimal provided = focused?.Bonuses.GetValueOrDefault((selectedBattle,h)) ?? h.Contributions.Where(p=>p.PlayerId==overlay.selectedPlayer &&
            CardBreakdown.CardSource(selectedBattle,p.PlayerId,p.Source)==id).Sum(p=>p.Amount);
        if(throughTrigger && h.Steps.Count==0 && h.Raw.HasValue)
            formula="0 + "+Display(battles,h.PlayerId,h.Source)+" "+N(h.Raw.Value)+" = "+N(h.Modified??h.Raw.Value);
        if(formula.Length>0)Text(group,ModText.Get("damage.formula")+formula);
        var outcome=DrawHitOutcome(group,h,battles);
        if(provided!=0)
            Text(outcome,ModText.Get("damage.includes")+selectedName+
                ModText.Get("damage.bonusDamageLabel")+N(provided),true);
    }

    private static VBoxContainer DrawHitOutcome(Container group,HitReport h,List<BattleReport> battles)
    {
        var outcome=new VBoxContainer {Name="HitOutcome"};
        outcome.AddThemeConstantOverride("separation",2);
        group.AddChild(outcome);
        string actual=N(h.Blocked+h.HpLoss);
        var total=ReportMetricBadge.Add(outcome,"ActualDamage",UtilityMetricIcon("damage",battles,h.PlayerId),
            actual,24,ModText.Get("damage.damageDealt")+actual);
        total.AddThemeColorOverride("font_color",ReportPalette.Accent);
        var split=new HFlowContainer {Name="HitSplit"};
        split.AddThemeConstantOverride("h_separation",16);
        outcome.AddChild(split);
        OverviewPage.GameStat(split,"BlockedDamage",ReportIcons.Metric("blockAbsorbed"),BlockAbsorbed(h.Blocked));
        OverviewPage.GameStat(split,"HpLoss",ReportIcons.Health("loss"),HealthLost(h.HpLoss));
        return outcome;
    }

    private static string BlockAbsorbed(decimal amount) =>
        GameLabels.BlockAbsorbed+" "+N(amount);
    private static string HealthLost(decimal amount) => ModText.Get("damage.hpLost")+N(amount);
    internal static string HitSplit(HitReport hit) => BlockAbsorbed(hit.Blocked)+"  +  "+HealthLost(hit.HpLoss);

    internal static string HitCalculation(HitReport hit)
    {
        if(!hit.Raw.HasValue || hit.Steps.Count==0)
            return hit.Raw.HasValue && hit.Modified==hit.Raw?"":hit.Formula;
        string formula=N(hit.Raw.Value);
        foreach(var step in hit.Steps)
            formula=step.Operation=="min"?"min("+formula+", "+N(step.Value)+")":"("+formula+" "+step.Operation+" "+N(step.Value)+")";
        return formula+(hit.Modified.HasValue?" = "+N(hit.Modified.Value):"");
    }

    private bool TryRenderPayout(VBoxContainer group, List<BattleReport> battles, BattleReport battle, HitReport hit,string card,DeckCardRow? focus,List<Contribution>? shares=null)
    {
        bool Applied(Contribution p)=>p.PlayerId==overlay.selectedPlayer && focus!.Matches(battle,
            CardBreakdown.CardSource(battle,p.PlayerId,p.Source),p.PlayId);
        var view = StatusPayoutView.For(battle,hit,overlay.selectedPlayer!,card,
            shares!=null?p=>shares.Contains(p):focus!=null?p=>StatusPayoutView.Matches(battle,hit,p,overlay.selectedPlayer!,card,focus):null);
        if (view == null) return false;
        bool doom = hit.Source.EndsWith("DOOM_POWER",StringComparison.OrdinalIgnoreCase) ||
                    hit.Source.Equals("DOOM",StringComparison.OrdinalIgnoreCase);
        string eventName = doom ? GameLabels.DoomExecution : Display(battles,hit.PlayerId,hit.Source);
        string raw = doom ? N(hit.HpLoss) + ModText.Get("damage.hpAtExecution") :
            hit.Raw.HasValue ? N(hit.Raw.Value) : "—";
        Text(group,ModText.Get("damage.rawDamage") + raw);
        var names = view.Selected.GroupBy(p => (p.PlayerId,p.Source)).Select(g =>
            (focus!=null && g.All(Applied) && g.Key.Source==card ? UtilityCardName(focus,card,focus.UpgradeLevel) :
                Display(battles,g.Key.PlayerId,g.Key.Source)) + (view.SelectedStacks.HasValue ?
                " " + StackAmount(g.Sum(p => p.StatusStacks!.Value)) : ""));
        string explanation = string.Join(" + ", names);
        if (!view.SelectedStacks.HasValue) explanation += ModText.Get("damage.stackCountsUnavailable");
        Text(group,ModText.Get("damage.modifiers") + explanation);
        string formula = eventName + " " + N(view.TotalDamage);
        formula += view.SelectedStacks.HasValue
            ? " × (" + N(view.SelectedStacks.Value) + " / " + N(view.TotalStacks!.Value) + ") = " + N(view.SelectedDamage)
            : ModText.Get("damage.damageCreditedToThisCard") + N(view.SelectedDamage);
        Text(group,ModText.Get("damage.formula") + formula);
        return true;
    }

    internal static string CardOutcomeLabel(string metric,string original,string label)
    {
        if(GeneratedOutcomes.IsExtraPlayOutcome(metric))
            return ModText.Get(GeneratedOutcomes.IsReplayOutcome(metric)?"metric.replayOutcome":"metric.autoPlayOutcome",label);
        if(GeneratedOutcomes.IsTransformedOutcome(metric))
            return original=="damage"?ModText.Get("metric.transformedCardDamage",label):
                ModText.Get("metric.transformedOutcome",GameLabels.Transform,label);
        return ModText.Get(original=="damage"?"metric.createdCardDamage":"metric.generatedOutcome",label);
    }
}
