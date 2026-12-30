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
    private sealed record DamagePart(string Owner,Color Color,decimal Amount,Texture2D? Icon,string Value,string? Hint,
        string Caption,IReadOnlyList<ReportHints.Share>? Shares=null);

    private string DamageOwner(List<BattleReport> battles,string owner)
    {
        if(CommandSource.IsAccount(owner))
            return CommandSource.Issuer(owner)==overlay.selectedPlayer?ModText.Get("origin.console"):
                RoomPage.RoomPlayerName(battles.SelectMany(b=>b.Players).DistinctBy(p=>p.Id).ToList(),owner);
        return owner==overlay.selectedPlayer?ModText.Get("damage.self"):
            battles.SelectMany(r=>r.Players).Where(p=>p.Id==owner).Select(PlayerLabel).LastOrDefault()??ModText.Get("damage.ally");
    }

    private List<DamagePart> DamageParts(List<BattleReport> battles,CardBreakdown b,Func<decimal,string> format,int? turns)
    {
        var parts=new List<(Color Color,decimal Amount,string Caption,string Owner,string Effect,string Icon)>();
        void Part(Color color,decimal amount,string caption,string owner="",string effect="",string icon="damage")
        {
            if(amount!=0)parts.Add((color,amount,caption,owner,effect,icon));
        }
        Part(ReportPalette.BaseDamage,b.Base,ModText.Get("common.baseDamage"));
        foreach(var (origin,value) in b.Bonuses.OrderByDescending(x=>x.Key.PlayerId==overlay.selectedPlayer)
            .ThenBy(x=>x.Key.PlayerId).ThenBy(x=>x.Key.Effect).ThenBy(x=>x.Key.Source))
        {
            string effect=Display(battles,origin.PlayerId,origin.Effect);
            string provider=Display(battles,origin.PlayerId,origin.Source);
            Part(BonusColor(origin with {Source=origin.Effect}),value,
                DamageOwner(battles,origin.PlayerId)+"  "+effect+(provider==effect || origin.Source==CommandSource.Id?"":" ("+provider+")"),
                origin.PlayerId,origin.Effect);
        }
        foreach(var (effect,amount) in b.UnownedEffects)
        {
            string caption=effect.Length>0?Display(battles,"",effect):
                ModText.Get(amount<0?"damage.unattributedReduction":"damage.unattributedBonusDamage");
            Part(UnownedColor,amount,caption,effect:effect);
        }
        foreach(var related in b.OutcomeDamage)
            Part(ReportPalette.TriggerSource(b.Id),related.Value,MetricName(related.Key),icon:related.Key);
        Part(UnsplitColor,b.Unsplit,ModText.Get("damage.unallocatedDamage"));
        foreach (var (origin, amount) in b.TriggerParts.OrderBy(x => x.Key.Source, StringComparer.Ordinal).ThenBy(x => x.Key.Effect, StringComparer.Ordinal)
            .ThenBy(x => x.Key.Owner, StringComparer.Ordinal))
        {
            string effectId = origin.Effect.Length > 0 ? origin.Effect : origin.Source;
            string effectSource = Display(battles, origin.Owner, origin.Source);
            if (effectId != origin.Source)
                effectSource = Display(battles, origin.Owner, effectId) + " (" + effectSource + ")";
            if(origin.Doom)
                Part(ReportPalette.Get("ChartDoom"),amount,EffectMetrics.IsDoom(effectId)?GameLabels.DoomExecution:
                    effectSource+"  "+GameLabels.DoomExecution,origin.Owner,icon:"effectiveDoom");
            else Part(ReportPalette.TriggerSource(effectId),amount,
                effectSource+"  "+ModText.Get("damage.triggeredDamageLabel"),origin.Owner,icon:effectId);
        }
        // Group providers of the same effect, retaining their separate tooltips.
        return parts.GroupBy(p=>p.Owner).SelectMany(group=>group.Select((part,index)=>(part,index))
            .GroupBy(x=>(x.part.Effect,Index:x.part.Effect.Length>0?-1:x.index))
            .Select(terms=>
            {
                var part=terms.First().part;
                decimal amount=terms.Sum(t=>t.part.Amount);
                var icon=UtilityMetricIcon(part.Effect.Length>0?part.Effect:part.Icon,battles,group.Key);
                string hint=string.Join("\n",terms.Select(t=>turns is >0
                    ?AverageHint(t.part.Caption,t.part.Amount,turns.Value):t.part.Caption+" "+format(t.part.Amount)));
                return new DamagePart(group.Key,part.Color,amount,icon,format(amount),hint,part.Caption);
            })).ToList();
    }

    private void DrawDamageLegend(VBoxContainer host,List<BattleReport> battles,List<DamagePart> parts,bool captions=false)
    {
        foreach(var group in parts.GroupBy(p=>p.Owner))
        {
            var legend=new HFlowContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
            legend.AddThemeConstantOverride("h_separation",14);
            host.AddChild(legend);
            if(CommandSource.IsAccount(group.Key))
            {
                string issuer=CommandSource.Issuer(group.Key);
                CommandLink(legend,battles.FirstOrDefault(b=>b.Players.Exists(p=>p.Id==issuer)),issuer,
                    showPlayer:issuer!=overlay.selectedPlayer);
            }
            else if(group.Key.Length>0)legend.AddChild(ReportPlayerBadge.Caption(DamageOwner(battles,group.Key),
                overlay.CharacterPortrait(battles.SelectMany(b=>b.Players).FirstOrDefault(p=>p.Id==group.Key)?.CharacterId??"")));
            foreach(var part in group)
            {
                Container cell=legend;
                bool labeled=captions && group.Key.Length==0;
                if(labeled)
                {
                    cell=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
                    legend.AddChild(cell);
                    cell.AddChild(HudRankings.HudText(part.Caption,17));
                }
                var label=ReportMetricBadge.Add(cell,"DamageLegendMetric",part.Icon,part.Value,18);
                label.AddThemeColorOverride("font_color",part.Color);
                if(part.Hint==null || labeled && part.Hint==part.Caption+" "+part.Value)continue;
                var badge=label.GetParent<Control>();
                if(part.Icon!=null && (captions || part.Shares!=null))
                    ReportHints.SetMetric(badge,part.Hint,part.Icon,part.Value,part.Color,part.Shares);
                else ReportHints.Set(badge,part.Hint);
            }
        }
    }

    private void DrawDamageComposition(VBoxContainer host,List<BattleReport> battles,ContributionSource source,
        BattleReport? fight,int? round,List<ContributionTrend.Sample> samples,bool rate,int? turns,DoomTimeline? byApplication)
    {
        var damage=SegmentDamage(battles,source,fight,round,byApplication);
        decimal Sum(string metric)=>samples.Where(s=>s.Metric==metric && (fight==null || s.Battle==fight) &&
            (round==null || s.Round==round)).Sum(s=>s.Amount);
        decimal total=source.Results!=null?Sum(ContributionTrend.TotalDamage):damage?.Total??Sum(ContributionTrend.TotalDamage);
        if((damage==null || source.Results!=null) && byApplication!=null && fight!=null && round is int n)total+=byApplication[fight].Shift(n);
        // A fully transferred hit still has an actual amount and a known zero credit.
        if(total<=0 && !(source.Credit && source.Results?.DamageAt(fight,round).Any(l=>l.Actual>0)==true))return;
        decimal direct=source.Results!=null?Sum("damage"):damage?.DirectDamage??Sum("damage"),indirect=total-direct;
        var body=new VBoxContainer {Name="DamageComposition"};
        host.AddChild(body);
        ReportColumns.Heading(body,ModText.Get("navigation.damageBreakdown"),TrendScope(battles,fight,round));
        var icon=UtilityMetricIcon("damage",battles,source.Source.Owner);
        string result=rate?ModText.Get("guide.perTurn"):DamageName(source,battles);
        if(rate && turns is not >0)
        {
            var missing=new ReportDetailRow(body,result,null);
            ReportMetricBadge.Add(missing.Metrics,"DamageCompositionValue",icon,"—",21,RateHint(turns));
            return;
        }
        decimal Value(decimal amount)=>CardPerformance.Rate(amount,turns)??amount;
        string Format(decimal amount)=>N(Value(amount));
        string? Hint(string label,decimal amount)=>turns is int n?AverageHint(label,amount,n):null;
        string primary=ResultName(source,"damage",ModText.Get("chart.directDamage"),battles);
        string secondary=ResultName(source,ContributionTrend.IndirectDamage,ModText.Get("damage.indirect"),battles);
        if(source.Results is {} results)
        {
            var groups=results.DamageGroups(source.Credit,battles,fight,round);
            // Some historical totals have no hit ledger. A Doom timeline can
            // also display an earlier application instead of the payout turn.
            if(groups.Count>0 && groups.Sum(g=>g.Total)==total &&
                (round==null || byApplication==null || fight==null || byApplication[fight].Shift(round.Value)==0))
            {
                DrawDamageGroups(body,battles,source,groups,icon,total,turns);
                return;
            }
        }
        if(direct>0 && indirect>0 || total>0 && rate && source.Family!=null)
        {
            DrawSum(body,"DamageCompositionFormula",
                [(icon,primary,direct),(ReportIcons.Metric("indirectDamage"),secondary,indirect)],
                (icon,result,total),turns,grouped:source.Family!=null);
        }
        else
        {
            string title=source.Results!=null?DamageName(source,battles):direct>0?primary:secondary;
            var line=new ReportDetailRow(body,title,null);
            ReportMetricBadge.Add(line.Metrics,"DamageCompositionValue",icon,FormatContributionAmount("damage",total,rate,turns),
                21,Hint(title,total),emphasized:true);
        }
        if(damage==null || source.Results!=null)return;
        var parts=RankParts(battles,source,damage,Format,turns,fight,round);
        if(parts.Count>1 || indirect>0)DrawDamageLegend(body,battles,parts,captions:true);
    }

    private void DrawDamageGroups(VBoxContainer body,List<BattleReport> battles,ContributionSource row,
        List<SourceResults.DamageGroup> groups,Texture2D? icon,decimal total,int? turns)
    {
        string title=DamageName(row,battles);
        bool single=groups.Count==1 && groups[0].Hits.Count==1;
        if(turns is >0 && CardPerformance.Rate(total,turns) is decimal average)
        {
            DrawRatio(body,new(icon,N(total),title),TurnTerm(turns.Value),
                new(icon,N(average),ModText.Get("rates.perTurn")),average);
        }
        else if(groups.Count>1 || single && (row.Credit || groups[0].Hits[0].Hit is not {Raw:not null,Steps.Count:>0}))
        {
            var line=new ReportDetailRow(body,title,null);
            ReportMetricBadge.Add(line.Metrics,"DamageCompositionValue",icon,N(total),21,emphasized:true);
        }
        if(single)
        {
            DrawHitSteps(body,groups[0].Hits[0]);
            return;
        }
        foreach(var group in groups)
        {
            string name=Display(battles,group.Effect.Owner,group.Effect.Id);
            string heading=groups.Count>1 || turns!=null?name:title;
            if(groups.Any(g=>g.Effect.Id==group.Effect.Id && g.Effect.Owner!=group.Effect.Owner))
                heading=CardEventGroups.Join(DamageOwner(battles,group.Effect.Owner),heading);
            var host=new VBoxContainer();
            body.AddChild(host);
            var formula=HitSum(host,heading,name,group);
            if(group.Hits.Count==1)DrawHitSteps(host,group.Hits[0]);
            if(group.Hits.Count>1)formula.CollapseWhenWrapped(host,summary=>
            {
                bool byPlay=group.ByPlay;
                var rows=group.Details(byPlay);
                var counts=new List<(string Kind,string Name,string Value)>();
                if(byPlay)counts.Add(("plays",MetricName("plays"),N(rows.Count)));
                if(!group.SeparateTriggers)counts.Add(("hitCount",ModText.Get("guide.hits"),N(group.Hits.Count)));
                var badge=overlay.CardDetails.CardDetailSummary(0,counts,battles,group.Effect.Owner);
                if(group.SeparateTriggers)
                    ReportMetricBadge.Add(badge,"DamageTriggerCount",ReportIcons.Line("repeat",ReportPalette.Muted),
                        N(group.Hits.Count),20,ModText.Get("source.triggers"));
                ReportMetricBadge.Add(badge,"DamageCompositionValue",icon,N(group.Total),20,emphasized:true);
                overlay.Section(summary,"calculation",heading,list=>
                {
                    bool floors=rows.Any(r=>r.Hits[0].Battle!=rows[0].Hits[0].Battle);
                    ReportPages.Rows(list,rows,(page,part)=>
                    {
                        var first=part.Hits[0];
                        string label=first.Hit.Round is int r?GameLabels.Turn(r):ModText.Get("damage.unknownRound");
                        if(byPlay)
                        {
                            int number=first.Battle.Plays.TakeWhile(p=>p.Id!=first.Hit.PlayId)
                                .Count(p=>p.PlayerId==group.Effect.Owner && p.CardId==group.Effect.Id)+1;
                            label=CardEventGroups.Join(label,ModText.Get("damage.playNumber",number));
                        }
                        if(floors)label=CardEventGroups.Join(GameLabels.Floor(first.Battle.Floor),label);
                        HitSum(page,label,name,part);
                        if(part.Hits.Count==1)DrawHitSteps(page,first);
                        else DrawHitModifiers(page,part);
                    });
                },defaultOpen:false,viewState:new(),headerRight:badge,local:true).Name="DamageCalculationFold";
            },DrawHitModifiers(host,group));
        }
    }

    private static ReportMetricFormula HitSum(VBoxContainer host,string title,string name,SourceResults.DamageGroup group)
    {
        var parts=new List<AmountPart>();
        CountLabels unit=group.SeparateTriggers
            ?new(ModText.Get("source.perTrigger"),ModText.Get("source.triggers"))
            :new(ModText.Get("source.perHit"),ModText.Get("guide.hits"),ReportIcons.Metric("hitCount"));
        foreach(var part in group.Terms)
        {
            int count=part.Hits.Count;
            var hint=new List<string>{name+"  "+N(part.Amount*count),ModText.Get("damage.hitCount",count)};
            foreach(var visit in part.Hits.GroupBy(x=>(x.Battle,x.Hit.Trigger,x.Hit.TriggerPlayerId,x.Hit.TargetId)))
            {
                var (battle,trigger,owner,target)=visit.Key;
                string from=trigger!=group.Effect.Id && SourceIdentity.Known(trigger)?Display([battle],owner,trigger)+" → ":"";
                hint.Add(GameLabels.Floor(battle.Floor)+"  "+from+EnemyVitalsText.Target(battle,target)+"  ×"+visit.Count());
            }
            string caption=count==1?ModText.Get("damage.hitNumber",group.Hits.IndexOf(part.Hits[0])+1):"";
            parts.Add(new(part.Amount,count,caption,string.Join("\n",hint)));
        }
        return CompositionSum(host,"DamageCompositionFormula","damage",ReportIcons.Metric("damage"),title,unit,parts);
    }
}
