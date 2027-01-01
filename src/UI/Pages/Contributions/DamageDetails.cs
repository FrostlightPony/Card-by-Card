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
        var (ranking,details,trends)=SourceColumns();
        var host=SourceRanking(ranking,()=>damageSortMode=="bonus"?"bonus":"totalDamage",DamageSortPicker());
        var source=Cards(host,range,sources);
        if(source!=null)DrawContributionDetails(details,range,myEntries,source,trends);
    }

    private ContributionSource? Cards(VBoxContainer? host,List<BattleReport> battles,List<ContributionSource> sources)
    {
        var ranked=sources.Where(row=>row.Dealt>0 || row.Provided>0 || row.RelicDamage!=default ||
            row.Results?.Lines.Any(l=>l.Metric=="damage")==true || row.DoomStacks>0 || row.OutcomeBonuses.Any() ||
            overlay.DeckLinks.deckSource!=null && ReferenceEquals(row.Card,overlay.DeckLinks.deckSource)).ToList();
        string metric=RankingKey(Page.Damage);
        var groups=overlay.CardDetails.RankedFamilies(battles,sources,ranked,damageSortMode=="name"?"name":metric);
        var selected=SelectedContribution(groups,ranked);
        if(host==null)return selected;
        if(groups.Count==0)
        {
            Text(host,ModText.Get("damage.noDamageSourcesRecordedYet"),true);
            return selected;
        }
        // Compare top-level rows only. Opening a family must not rescale the ranking.
        decimal peak=groups.Max(group=>RankAmount(battles,group,metric))??0;
        overlay.CardDetails.DrawRankedFamilies(host,groups,battles,selected,DrawSource,peak);
        return selected;

        Button DrawSource(VBoxContainer list,ContributionSource source)
        {
            var (rate,turns)=ContributionRate(battles,source);
            var variant=ContributionDefinition(source);
            bool focusedFromDeck=overlay.DeckLinks.deckSource!=null && source.Card!=null && DamageDefinition(overlay.DeckLinks.deckSource.Row)==variant;
            bool active=source==selected && (source.Card==null || SelectedPart(source.Card,source.Source.Owner)==source.Card);
            var id=source.Source.Id;
            bool legendOpen=active && (SplitTrends || hiddenDamageLegend!=(id,variant));
            var pick=RankingRow(list,battles,source,Page.Damage,
                legendOpen && (!focusedFromDeck || overlay.DeckLinks.deckSourceManualPick),rate,turns,()=>
            {
                hiddenDamageLegend=!SplitTrends && legendOpen?(id,variant):null;
                if(!active)SelectContributionSource(source);
                else if(focusedFromDeck)overlay.DeckLinks.deckSourceManualPick=true;
                overlay.refreshRequested=true;
            },peak:peak).Action;
            if(focusedFromDeck || contributionTarget is {} target && target.Id==id && active)overlay.DeckLinks.deckSourceButton=pick;
            return pick;
        }
    }

    private void DrawRankBar(VBoxContainer host,List<BattleReport> battles,ContributionSource source,
        string key,decimal total,decimal peak,bool rate,int? turns,bool selected,int? denominator)
    {
        if(key=="summon")
        {
            if(rate && turns is not >0)return;
            SegmentedBar.Segment Part(string metric,string name,Color color,decimal amount)=>
                new(color,amount,Icon:UtilityMetricIcon(metric,battles,source.Source.Owner),Hint:name,
                    BadgeValue:FormatContributionAmount(metric,amount,rate,turns));
            host.AddChild(SegmentedBar.Create(peak*(rate?turns!.Value:1),[
                Part("summon",GameLabels.Summon,ReportPalette.MetricInk("#8865BD"),source.Block.Summoned),
                Part("petHeal",ModText.Get("source.extraHealing"),ReportPalette.MetricInk("#228D77"),source.ExtraHealing)]));
            return;
        }
        if(RankedMetric(key)=="damage" && source.Results is {} results)
        {
            // Compare raw shares against the same denominator as the displayed rank.
            int? divisor=IsAverage(key)?denominator:rate?turns:1;
            if(divisor is not >0 || source.Dealt<=0)return;
            string Value(decimal amount)=>IsAverage(key)?N(amount/divisor.Value):FormatContributionAmount(key,amount,rate,turns);
            var segments=SourceDamageParts(battles,source,results,Value);
            host.AddChild(SegmentedBar.Create(peak*divisor.Value,segments.Select(p=>new SegmentedBar.Segment(
                p.Color,p.Amount,Icon:p.Icon,Hint:p.Hint,BadgeValue:p.Value,Shares:p.Shares))));
            if(!SplitTrends && selected && overlay.page==Page.Damage && segments.Count>=2)
                DrawDamageLegend(host,battles,segments);
            return;
        }
        if(ContributionSortValue(total,rate,turns) is not decimal width || width<=0)return;
        string Format(decimal amount)=>FormatContributionAmount(key,amount,rate,turns);
        var parts=key=="damage"?RankParts(battles,source,source.Damage,Format,turns):[];
        var fills=parts.Where(p=>p.Amount>0).ToList();
        if(fills.Count==0)
        {
            var color=key=="bonus"?ReportPalette.TriggerSource(key):ReportPalette.BaseDamage;
            host.AddChild(SegmentedBar.Create(peak,[new(color,width)]));
            return;
        }
        decimal positive=fills.Sum(p=>p.Amount);
        host.AddChild(SegmentedBar.Create(peak,fills.Select(p=>new SegmentedBar.Segment(p.Color,
            width*p.Amount/positive,Icon:p.Icon,Hint:p.Hint,BadgeValue:p.Value))));
        if(!SplitTrends && selected && fills.Count>=2)DrawDamageLegend(host,battles,parts);
    }

    private static List<(string Kind,string Name,string Value)> DamageSummary(CardBreakdown damage,Func<decimal,string> format)
    {
        var result=new List<(string Kind,string Name,string Value)>();
        if(damage.Total>0)
        {
            string label=ModText.Get("chart.totalDamage");
            decimal direct=damage.DirectDamage;
            var parts=new List<string>();
            void Part(string name,decimal value)
            {
                if(value>0)parts.Add(name+" "+format(value));
            }
            Part(ModText.Get("chart.directDamage"),direct);
            Part(ModText.Get("damage.shortDoom",GameLabels.Doom),damage.Doom);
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
            if(damage.Doom==damage.Total)label+="\n"+ModText.Get("damage.includedDoom",GameLabels.Doom,format(damage.Doom));
            else if(parts.Count>1 || direct==0)label+="\n"+string.Join(" + ",parts);
            result.Add(("damage",label,format(damage.Total)));
        }
        if(damage.Provided>0)result.Add(("bonus",ModText.Get("sort.provided"),format(damage.Provided)));
        if(damage.Doom>0 && damage.Doom!=damage.Total)
            result.Add(("effectiveDoom",ModText.Get("damage.shortDoom",GameLabels.Doom),format(damage.Doom)));
        return result;
    }

    private string DamageName(List<BattleReport> battles,string id,DeckCardRow? row) => row switch
    {
        null=>Display(battles,overlay.selectedPlayer!,id),
        {UpgradeLevel:<0}=>CardEventGroups.Join(ModelLabel("CARD",id,id),ModText.Get("common.cardVariantUnavailable")),
        _=>UtilityCardName(row,id,row.UpgradeLevel)
    };

    private void DrawDamageDetails(SourceDetails details,List<BattleReport> battles,List<StatEntry> entries,ContributionSource source,DoomTimeline? byApplication)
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
        if(byApplication!=null)
            damageDetails=damageDetails.SelectMany(item=>item.Shares!=null && EffectMetrics.IsDoom(item.Hit.Source)
                ?item.Shares.GroupBy(p=>byApplication.Turn(item.Hit,p)).Select(g=>item with {Shares=g.ToList()})
                :[item]).ToList();
        hits=damageDetails.Select(item=>(item.Battle,item.Hit)).ToList();
        selectedHit = Math.Clamp(selectedHit, 0, hits.Count - 1);
        bool Direct(BattleReport battle,HitReport hit) => DetailGroups.IsDirectCardHit(hit,overlay.selectedPlayer!,id) &&
            (focused==null || focused.Row.DamageDetails.Any(d=>d.Battle==battle && d.Hit==hit));
        var playKeys=damageDetails.Select(item=>item.Play).ToArray();
        var playRounds=hits.Select((x,i)=>(x.Battle,x.Hit,Play:playKeys[i]))
            .Where(x=>x.Play.StartsWith("play:",StringComparison.Ordinal) && Direct(x.Battle,x.Hit))
            .GroupBy(x=>(x.Battle,x.Play)).ToDictionary(g=>g.Key,g=>g.First().Hit.Round);
        var choices=hits.Select((x,i)=>new SourceDetails.Choice(x.Battle,
            EffectMetrics.IsDoom(x.Hit.Source)?byApplication?.Turn(x.Hit,damageDetails[i].Shares?.FirstOrDefault())??x.Hit.Round:
                playRounds.GetValueOrDefault((x.Battle,playKeys[i]),x.Hit.Round),
            playKeys[i],i)).ToList();
        var playNumbers=choices.Select(choice=>choice.Battle).Distinct().ToDictionary(battle=>battle,battle=>
            battle.Plays.Where(play=>play.PlayerId==overlay.selectedPlayer && play.CardId==id &&
                (focused==null || focused.Row.Matches(battle,play.CardId,play.Id)))
            .Select((play,index)=>(Key:"play:"+play.Id,Number:index+1)).DistinctBy(play=>play.Key)
            .ToDictionary(play=>play.Key,play=>play.Number));
        var selectedChoices=details.Select(choices,selectedHit,index=>selectedHit=index,
            choice=>playNumbers[choice.Battle].TryGetValue(choice.Play,out int number)?number:null,showPlays:focused?.Row.Plays>0);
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
                item=>selectedHit=item.Index,ModText.Get("damage.hitSequence"));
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
            details.AddMetric(hitCount,"Metric_HitCount",UtilityMetricIcon("hitCount",battles,overlay.selectedPlayer!),ModText.Get("guide.hits"));
            details.AddMetric(average,"Metric_AverageDamage",UtilityMetricIcon("averageDamage",battles,overlay.selectedPlayer!),ModText.Get("damage.perHit"));
            var formulas=direct.Select(item=>HitCalculation(item.Hit)).Distinct().ToList();
            if(formulas.Count==1 && formulas[0].Length>0)
                Text(group,ModText.Get("damage.formula")+formulas[0]);
            var terms=direct.GroupBy(item=>item.Hit.Blocked+item.Hit.HpLoss)
                .Select(hit=>hit.Count()==1?N(hit.Key):N(hit.Key)+" × "+hit.Count()).ToList();
            var icon=UtilityMetricIcon("damage",battles,overlay.selectedPlayer!);
            ReportMetricFormula.Add(group,"PlayDamageFormula",
                direct.Count==1?[]:terms.Select(term=>new ReportMetricFormula.Term(icon,term)).ToList(),
                new(icon,N(damage)),ModText.Get("damage.thisPlay"));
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
                            .Select(PlayerLabel).FirstOrDefault()??ModText.Get("common.playerUnrecorded");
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
        string location=EnemyVitalsText.ForHit(selectedBattle,h);
        if(h.Contributions.Any(p=>p.PlayerId==overlay.selectedPlayer && CardBreakdown.CardSource(selectedBattle,p.PlayerId,p.Source)==id) &&
            h.Source.Length>0 && CardBreakdown.CardSource(selectedBattle,h.PlayerId,h.Source)!=id)
            location=CardEventGroups.Join(location,Display(battles,h.PlayerId,h.Source));
        if(location.Length>0)
            new ReportDetailRow(group,location,null,hint:CardEventGroups.Join(BattleLabel(selectedBattle),
                h.Round is int round?GameLabels.Turn(round):ModText.Get("damage.unknownRound")));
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
        foreach(var origin in h.Contributions.Concat(h.DamageOwners).Where(p=>p.Amount>0 && CommandSource.IsAccount(p.PlayerId))
            .GroupBy(p=>(p.PlayerId,p.EffectSource,p.CommandAction)))
        {
            var line=new HBoxContainer();
            group.AddChild(line);
            var issuer=CommandSource.Issuer(origin.Key.PlayerId);
            CommandLink(line,selectedBattle,issuer,origin.Key.CommandAction?.Command,showPlayer:selectedBattle.Players.Count>1);
            string effect=origin.Key.EffectSource;
            if(effect.Length>0)Text(line,Display([selectedBattle],issuer,effect));
            CardDetails.AddMetricBadges(line,[("damage",GameLabels.Damage,N(origin.Sum(c=>c.Amount)))],[selectedBattle],issuer);
        }
        if (TryRenderPayout(group,battles,selectedBattle,h,id,focused?.Row,shares)) return;
        bool throughTrigger=h.Trigger==id && (focused==null?
            CardBreakdown.CardSource(selectedBattle,h.PlayerId,h.Source)!=id:
            focused.Triggered.ContainsKey((selectedBattle,h)) && !focused.Row.DamageDetails.Any(d=>d.Battle==selectedBattle && d.Hit==h));
        var modifierNames = h.Steps.Select(s => EffectName(s.Source) + " " +
            (s.Operation == "min" ? ModText.Get("damage.cap") : s.Operation) + N(s.Value)).ToList();
        if (modifierNames.Count == 0)
            modifierNames.AddRange(h.Contributions.Select(c => Display(battles, c.PlayerId, c.Source)).Distinct());
        if (throughTrigger && h.Source.Length > 0) modifierNames.Add(Display(battles, h.PlayerId, h.Source)+
            (h.Raw.HasValue ? " "+N(h.Raw.Value) : ""));
        if(h.AttributionStatus is "unresolved" or "limit")modifierNames.Add(ModText.Get("damage.breakdownUnavailable"));
        string formula = HitCalculation(h);
        decimal provided = focused?.Bonuses.GetValueOrDefault((selectedBattle,h)) ?? h.Contributions.Where(p=>p.PlayerId==overlay.selectedPlayer &&
            CardBreakdown.CardSource(selectedBattle,p.PlayerId,p.Source)==id).Sum(p=>p.Amount);
        if(throughTrigger && h.Steps.Count==0 && h.Raw.HasValue)
            formula="0 + "+Display(battles,h.PlayerId,h.Source)+" "+N(h.Raw.Value)+" = "+N(h.Modified??h.Raw.Value);
        string basis=ModText.Get("damage.rawDamage")+(throughTrigger?ModText.Get("damage.0ThisCard"):
            h.Raw is {} raw?N(raw):"—");
        if(modifierNames.Count>0)basis+="\n"+ModText.Get("damage.modifiers")+string.Join("  ",modifierNames);
        if(formula.Length>0)
            ReportHints.Set(Text(group,formula),basis);
        else if(h.Raw!=null && h.Raw!=h.Blocked+h.HpLoss)
            Text(group,basis,true);
        var outcome=DrawHitOutcome(group,h,battles,basis);
        if(provided!=0)
            Text(outcome,ModText.Get("damage.includes")+selectedName+
                ModText.Get("damage.bonusDamageLabel")+N(provided),true);
    }

    private static VBoxContainer DrawHitOutcome(Container group,HitReport h,List<BattleReport> battles,string? basis=null)
    {
        var outcome=new VBoxContainer {Name="HitOutcome"};
        outcome.AddThemeConstantOverride("separation",2);
        group.AddChild(outcome);
        string actual=N(h.Blocked+h.HpLoss);
        var split=new HFlowContainer {Name="HitSplit"};
        split.AddThemeConstantOverride("h_separation",10);
        outcome.AddChild(split);
        CardDetails.AddMetricBadges(split,[("damage",MetricName("damage"),actual)],battles,h.PlayerId,
            nodeName:"ActualDamage",explanation:basis);
        if(h.Blocked>0 || h.HpLoss>0)split.AddChild(HudRankings.HudText("→",20));
        if(h.Blocked>0)
            CardDetails.AddMetricBadges(split,[("blockAbsorbed",GameLabels.BlockAbsorbed,N(h.Blocked))],battles,h.PlayerId,nodeName:"BlockedDamage");
        if(h.HpLoss>0)
            CardDetails.AddMetricBadges(split,[("loss",ModText.Get("damage.hpLost").Trim(),"−"+N(h.HpLoss))],battles,h.PlayerId,nodeName:"HpLoss");
        return outcome;
    }

    internal static string HitCalculation(HitReport hit)
    {
        if(!hit.Raw.HasValue || hit.Steps.Count==0)
            return hit.Raw.HasValue && hit.Modified==hit.Raw?"":hit.Formula;
        string formula=N(hit.Raw.Value);
        foreach(var step in hit.Steps)
            formula=step.Operation switch
            {
                "min"=>"min("+formula+", "+N(step.Value)+")",
                "+" when step.Value<0=>"("+formula+" − "+N(-step.Value)+")",
                _=>"("+formula+" "+step.Operation+" "+N(step.Value)+")"
            };
        return formula+(hit.Modified.HasValue?" = "+N(hit.Modified.Value):"");
    }

    private bool TryRenderPayout(VBoxContainer group, List<BattleReport> battles, BattleReport battle, HitReport hit,string card,DeckCardRow? focus,List<Contribution>? shares=null)
    {
        bool Applied(Contribution p)=>p.PlayerId==overlay.selectedPlayer && focus!.Matches(battle,
            CardBreakdown.CardSource(battle,p.PlayerId,p.Source),p.PlayId,p.SourceInstanceId??"");
        var view = StatusPayoutView.For(battle,hit,overlay.selectedPlayer!,card,
            shares!=null?p=>shares.Contains(p):focus!=null?p=>StatusPayoutView.Matches(battle,hit,p,overlay.selectedPlayer!,card,focus):null);
        if (view == null) return false;
        bool doom=EffectMetrics.IsDoom(hit.Source);
        // A whole hit from one provider needs the ordinary damage and HP rows.
        // There is no stack ratio to explain for an independent effect.
        if (!doom && hit.TotalStatusStacks==null && hit.TriggerShares==null &&
            hit.DamageOwners.Count==1 && view.SelectedDamage==view.TotalDamage) return false;
        string eventName = doom ? GameLabels.DoomExecution : Display(battles,hit.PlayerId,hit.Source);
        string raw = doom ? N(hit.HpLoss) + ModText.Get("damage.hpAtExecution") :
            hit.Raw.HasValue ? N(hit.Raw.Value) : "—";
        Text(group,ModText.Get("damage.rawDamage") + raw);
        var names = view.Selected.GroupBy(p => (p.PlayerId,p.Source)).Select(g =>
            (focus!=null && g.All(Applied) && g.Key.Source==card ? UtilityCardName(focus,card,focus.UpgradeLevel) :
                !SourceIdentity.Known(g.Key.Source) && view.SelectedStacks.HasValue?ModText.Get("damage.applierUnrecorded"):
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
