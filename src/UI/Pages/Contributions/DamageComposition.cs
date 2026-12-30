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
        if(total<=0)return;
        decimal direct=source.Results!=null?Sum("damage"):damage?.DirectDamage??Sum("damage"),indirect=total-direct;
        var body=new VBoxContainer {Name="DamageComposition"};
        host.AddChild(body);
        ReportColumns.Heading(body,ModText.Get("navigation.damageBreakdown"),TrendScope(battles,fight,round));
        var icon=UtilityMetricIcon("damage",battles,source.Source.Owner);
        string result=ModText.Get(rate?"guide.perTurn":"chart.totalDamage");
        if(rate && turns is not >0)
        {
            var missing=new ReportDetailRow(body,result,null);
            ReportMetricBadge.Add(missing.Metrics,"DamageCompositionValue",icon,"—",21,RateHint(turns));
            return;
        }
        decimal Value(decimal amount)=>CardPerformance.Rate(amount,turns)??amount;
        string Format(decimal amount)=>N(Value(amount));
        string? Hint(string label,decimal amount)=>turns is int n?AverageHint(label,amount,n):null;
        string primary=ModText.Get("chart.directDamage"),secondary=ModText.Get("damage.indirect");
        if(direct>0 && indirect>0 || rate && source.Family!=null)
        {
            DrawSum(body,"DamageCompositionFormula",
                [(icon,primary,direct),(ReportIcons.Metric("indirectDamage"),secondary,indirect)],
                (icon,result,total),turns,grouped:source.Family!=null);
        }
        else
        {
            var line=new ReportDetailRow(body,direct>0?primary:secondary,null);
            ReportMetricBadge.Add(line.Metrics,"DamageCompositionValue",icon,FormatContributionAmount("damage",total,rate,turns),
                21,Hint(result,total)??result,emphasized:true);
        }
        if(damage==null)return;
        var parts=RankParts(battles,source,damage,Format,turns,fight,round);
        if(parts.Count>1 || indirect>0)DrawDamageLegend(body,battles,parts,captions:true);
    }
}
