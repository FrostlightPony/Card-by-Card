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
    private static string BlockMetricName(string metric)=>metric switch
    {
        "blockAbsorbed"=>ModText.Get("compare.effective"),
        "summon"=>GameLabels.SummonAmount,
        _=>MetricName(metric)
    };

    private string RankingKey(Page mode)=>mode switch
    {
        Page.Damage=>damageSortMode=="bonus"?"bonus":"damage",
        Page.Block=>blockSort,
        Page.Utility=>effectFilter,
        _=>combinedSort
    };

    private static HBoxContainer PlaySubtitle(int? plays,bool byPlays)
    {
        const int size=16;
        var line=new HBoxContainer {Name="ContributionPlays",MouseFilter=Control.MouseFilterEnum.Ignore};
        line.AddThemeConstantOverride("separation",0);
        if(plays is not {} count)
        {
            line.AddChild(ReportSelectionRow.Subtitle(MetricName("plays")+"  —",size));
            return line;
        }

        // Keep the spacing and position of the number from the localized caption.
        var parts=ModText.Get(PlayCountKey(count)).Split("{0}",2);
        if(parts[0].Length>0)line.AddChild(ReportSelectionRow.Subtitle(parts[0],size));
        var number=ReportSelectionRow.Subtitle(N(count),size);
        if(byPlays)number.ThemeTypeVariation=ReportMetricBadge.PrimaryValue;
        line.AddChild(number);
        if(parts[1].Length>0)line.AddChild(ReportSelectionRow.Subtitle(parts[1],size));
        return line;
    }

    // A family uses the same title, summary, emphasis and spacing as a single source.
    // Only a single source can link a badge directly to a detail page.
    private ReportSelectionRow RankingRow(VBoxContainer host,List<BattleReport> battles,ContributionSource row,
        Page mode,bool selected,bool rate,int? turns,Action? select=null,
        List<ContributionSource>? family=null,string? familyTitle=null,string? partTitle=null,decimal peak=0)
    {
        var source=row.Source;
        var face=row.Card?.Row;
        bool relic=family==null && face==null && IsRelicContribution(battles,source);
        bool ambiguous=family==null && face?.FamilyOnly==true;
        string title=ambiguous?ModText.Get("origin.unassigned"):partTitle??familyTitle??SourceCaption(battles,row,withBadges:true);
        bool highlighted=selected && (mode is Page.Contributions or Page.Damage || !overlay.DeckLinks.IsDeckUtility(source) || overlay.DeckLinks.deckSourceManualPick);
        if(partTitle==null && selected && row.Card is {} current && SelectedPart(current,source.Owner)!=current)highlighted=false;
        if(family==null)select??=()=>SelectContributionSource(row);
        var entry=new ReportSelectionRow(title,false,highlighted,select,style:ReportNavigation.StyleRankingRow);
        var pick=entry.Action;
        if(partTitle!=null || family!=null)entry.SetSelected(selected);
        else
        {
            if(selected && overlay.DeckLinks.revealDeckSource || contributionTarget==source)overlay.DeckLinks.deckSourceButton=pick;
            entry.SetSelected(highlighted);
            pick.SetMeta(mode==Page.Damage?"damage_source":"utility_source",source.Id);
            pick.SetMeta("player_id",source.Owner);
            if(relic)pick.SetMeta("relic_id",source.Id);
            if(mode==Page.Damage)
            {
                pick.SetMeta("metric_damage",(double)row.Dealt);
                pick.SetMeta("metric_bonus",(double)row.Provided);
            }
            if(mode==Page.Block && row.Block.HasTotal)pick.SetMeta("metric_totalBlock",(double)row.Block.Equivalent);
            if(mode is Page.Block or Page.Utility)
                foreach(var (metric,amount) in row.Totals.Where(m=>m.Value!=0 && MetricPage(m.Key)==mode))
                    pick.SetMeta("metric_"+MetricNodeKey(metric),(double)amount);
        }
        host.AddChild(entry.Root);
        var line=entry.Content;
        var art=face==null?UtilityArt(battles,source):RecordedCardArt(face,source.Id);
        if(family!=null && face?.ExternalModel==true)
        {
            var faces=family.Select(r=>r.Card!.Row).ToList();
            if(ConflictingUtilityFaces(faces) && !CardIdentity.SharedPortrait(faces))art=null;
        }
        var stacked=overlay.ReportWidth is >=765 and <1150 || SplitTrends && overlay.ReportWidth<1860;
        string key=RankingKey(mode);
        var members=family??[row];
        var summary=new HBoxContainer {Name=mode==Page.Contributions?"ContributionSummary":"UtilityBadges",
            MouseFilter=Control.MouseFilterEnum.Ignore,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
            SizeFlagsStretchRatio=SplitTrends?1f:mode==Page.Contributions?2.2f:1.55f};
        Control? belowTitle=stacked?summary:null;
        int? recordedPlays=null;
        if(face!=null)
        {
            int plays=family?.Sum(r=>r.Card!.Row.Plays)??face.Plays;
            bool unknown=plays==0 && (overlay.rateRangeIncomplete || members.Any(r=>r.Card!.Row is
                {FamilyOnly:true} or {IsFallback:true} or {SourceIndices.Count:0} ||
                r.Card.Row.SourceIndices.Keys.Any(b=>b.JoinedMidCombat || b.Plays.Count==0)));
            if(!unknown)recordedPlays=plays;
            var count=PlaySubtitle(recordedPlays,key=="plays");
            // In narrow columns the subtitle and right-aligned effects share the second line.
            if(stacked)summary.AddChild(count);
            else belowTitle=count;
        }
        var caption=new HFlowContainer {Name="UtilitySummary",Alignment=stacked && face==null?FlowContainer.AlignmentMode.Begin:FlowContainer.AlignmentMode.End,
            SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,MouseFilter=Control.MouseFilterEnum.Ignore};
        summary.AddChild(caption);
        var badge=!ambiguous && partTitle==null && mode==Page.Contributions && family==null?overlay.Accolades.SourceBadge(row,select!):null;
        if(family==null && face!=null && CardPerformance.Peer(face,source.Owner) is {Length:>0} giver &&
            battles.SelectMany(b=>b.Players).FirstOrDefault(p=>p.Id==giver) is {} teammate &&
            overlay.CharacterPortrait(teammate.CharacterId) is {} portrait)
        {
            var identity=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
            identity.AddChild(RoomPage.RoomImage("SourcePlayer",portrait,new(24,24)));
            if(badge!=null)identity.AddChild(badge);
            badge=identity;
        }
        if(family==null)badge=CardDetails.FaceBadges(face,battles,source.Owner,badge);
        var icon=ambiguous?ReportIcons.Metric("unknownCopy"):art;
        var name=entry.AddTitle(title,icon,iconSize:new Vector2(56,42),badge:badge,belowTitle:belowTitle);
        if(!stacked)line.AddChild(summary);
        if(ambiguous)name.AddThemeColorOverride("font_color",ReportPalette.Muted);
        else if(face?.Origin=="generated")name.AddThemeColorOverride("font_color",ReportPalette.InProgress);
        summary.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        summary.AddThemeConstantOverride("separation",stacked?6:12);
        caption.AddThemeConstantOverride("h_separation",stacked?5:8);

        string metricKey=RankedMetric(key);
        bool average=IsAverage(key);
        var (value,overlap,rawTotal,denominator)=RankedResult(members,key);
        var secondary=new List<(string Kind,string Name,string Value)>();
        if(family==null && mode==Page.Contributions)
        {
            secondary.AddRange(ContributionBadges(battles,row,Page.Damage,rate,turns));
            if(partTitle==null)
            {
                secondary.AddRange(ContributionBadges(battles,row,Page.Block,rate,turns));
                secondary.AddRange(ContributionBadges(battles,row,Page.Utility,rate,turns));
            }
        }
        else if(family==null && partTitle==null && mode!=Page.Utility)
            secondary.AddRange(ContributionBadges(battles,row,mode,rate,turns));

        string? damageLabel=secondary.FirstOrDefault(m=>m.Kind=="damage").Name;
        secondary.RemoveAll(m=>m.Kind=="plays" || !average && m.Kind==metricKey);
        if(mode==Page.Damage && family==null && row.DoomStacks>0 && row.Damage?.Doom is not >0)
            secondary.Add((EffectMetrics.DoomStacks,MetricName(EffectMetrics.DoomStacks),
                FormatContributionAmount(EffectMetrics.DoomStacks,row.DoomStacks,rate,turns)));
        // A single positive component would repeat the same figure beside the total.
        if(family==null && row.Block.SingleGain)
        {
            if(metricKey==BlockContribution.Total)
                secondary.RemoveAll(m=>m.Kind is "blockGained" or "summon" or "damagePrevented");
            else secondary.RemoveAll(m=>m.Kind==BlockContribution.Total);
        }
        foreach(var metric in secondary.DistinctBy(m=>m.Kind).Take(2))
            Add(caption,metric,false);
        bool knownZero=metricKey=="damage" && members.Any(r=>r.Results?.Lines.Any(l=>l.Metric=="damage")==true);
        if(key is not ("" or "name" or "plays") && (value!=0 || average || knownZero ||
            metricKey==BlockContribution.Total && members.Any(r=>r.Block.HasTotal)))
        {
            var rank=new HBoxContainer {Name="ContributionRankValue",
                MouseFilter=Control.MouseFilterEnum.Ignore,SizeFlagsVertical=Control.SizeFlags.ShrinkBegin};
            summary.AddChild(rank);
            string label=average?ModText.Get("origin."+key):key switch
            {
                "damage"=>damageLabel??ModText.Get("chart.totalDamage"),
                "blockGained" or "blockAbsorbed" or "summon"=>BlockMetricName(key),
                _=>UtilityMetricName(key,battles,source)
            };
            string amount=value==null?"—":average?N(value.Value):
                FormatContributionAmount(metricKey,value.Value,rate,turns);
            Add(rank,(metricKey,label,amount),true);
        }
        summary.Visible=caption.GetChildCount()>0 || summary.GetChildCount()>1;
        string hint=IsCapabilitySource(source.Id)?source.Id:"";
        if(rate && family==null)hint+="\n"+RateHint(turns,relic:relic);
        if(overlap>0)hint+="\n"+ModText.Get("orbs.sharedHit");
        if(family==null)hint=SourceHint(battles,row,hint);
        if(recordedPlays is {} totalPlays)hint+="\n"+ModText.Get("origin.plays",totalPlays);
        ReportHints.Set(pick,hint.TrimStart(),beside:true);
        if(row.SharedSources is not {Count:>0})
            ReportInspection.BindSourceInspection(pick,source.Id,face,entry.Root,art,
                amount:UtilityProjection.EnchantmentAmount(battles,source),
                versions:family?.Select(item=>item.Card!.Row));
        if(peak>0 && value is >0)
            DrawRankBar(host,battles,family==null?row:CombinedSource(family),key,value.Value,peak,rate,turns,selected);
        return entry;

        void Add(Container parent,(string Kind,string Name,string Value) metric,bool emphasized)
        {
            void Open()
            {
                var destination=MetricPage(metric.Kind);
                if(row.Card is {} card)overlay.DeckLinks.FocusContributionCard(card,destination);
                else OpenContributionSource(source,destination);
                if(destination==Page.Utility)effectFilter=metric.Kind;
                if(destination==Page.Block && BlockSortKeys.Contains(metric.Kind))blockSort=metric.Kind;
            }
            decimal? total=emphasized?value:metric.Kind switch
            {
                "effectiveDoom"=>row.Damage?.Doom,
                "extraTriggers"=>row.Card?.ExtraTriggerCount,
                "allyTriggerDamage"=>row.Card?.AllyTriggerDamage,
                _=>ContributionAmount(row,metric.Kind)
            };
            string? basis=rate && !average && total is {} raw
                ?RateBasis(metric.Name.Split('\n')[0],metric.Kind,raw,turns,team:row.Card==null,
                    generated:family?.Any(r=>r.Card?.Row.Origin=="generated")??face?.Origin=="generated",relic:relic):null;
            if(emphasized && average && denominator is >0)
                basis=AverageHint(ModText.Get("origin."+key),rawTotal,denominator.Value)+"\n"+
                    ModText.Get(key.StartsWith("each",StringComparison.Ordinal)?"origin.plays":"origin.copyTurns",denominator.Value);
            if(metric.Kind==BlockContribution.Total && basis!=null && turns is >0 &&
                BlockHint(members,false,null) is {Length:>0} parts)
                basis+="\n"+parts;
            if(overlap>0 && emphasized)
                basis=(basis==null?"":basis+"\n")+ModText.Get("orbs.sharedHit");
            CardDetails.AddMetricBadges(parent,[metric],battles,source.Owner,source.Id,
                open:partTitle!=null || family!=null?select:mode==Page.Contributions?Open:null,emphasized:emphasized,
                explanation:metric.Kind==BlockContribution.Total?BlockHint(members,rate,turns):null,
                configureHint:basis==null?null:target=>ReportHints.Set(target,basis));
        }
    }
}
