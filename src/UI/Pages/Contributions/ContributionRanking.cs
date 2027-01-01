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
            line.AddChild(ReportSelectionRow.Subtitle("—",size));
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

    private Control CardSubtitle(List<ContributionSource> members,bool byPlays,List<BattleReport> battles,Button pick)
    {
        var count=PlaySubtitle(CardPlays(members).Count,byPlays);
        var owner=members[0].Source.Owner;
        var faces=members.Select(m=>m.Card!.Row).Where(c=>!c.FamilyOnly).ToList();
        if(faces.Count==0)return count;
        // Upgrade and enchantment variants can have the same origin. The
        // acquisition of each permanent copy belongs in the Deck tooltip.
        var groups=faces.GroupBy(c=>(Origin:CaptionOrigin(c,owner),c.GeneratedCreator,c.GenerationSource)).ToList();
        var lines=new List<ReportHints.Detail>();
        string origin=groups[0].Key.Origin;
        PlayerReport? teammate=null;
        string text;
        if(groups.Count==1)
        {
            text=RankingOrigin(battles,faces[0],owner,origin,out teammate);
            if(owner==overlay.selectedPlayer && overlay.deck is {} deck)
                foreach(var face in faces)
                {
                    if(faces.Count>1 && origin=="deck")
                        lines.Add(new(UtilityCardName(face,face.CardId,face.UpgradeLevel),RecordedCardArt(face,face.CardId)));
                    deck.AddOriginDetails(lines,face);
                }
        }
        else
        {
            origin="created";
            bool unknown=false;
            foreach(var group in groups)
            {
                var face=group.First();
                string name=RankingOrigin(battles,face,owner,group.Key.Origin,out var giver);
                var icon=giver!=null?overlay.CharacterPortrait(giver.CharacterId):group.Key.Origin=="deck"?
                    ReportIcons.Metric("deck"):face.GenerationSource.Length>0?UtilityArt(battles,new(owner,face.GenerationSource)):null;
                string amount=group.All(c=>c.CountKnown)?"×"+group.Sum(c=>c.Count):"";
                lines.Add(new(name,icon,amount));
                unknown|=group.Key.Origin is "other" or "generated";
            }
            text=unknown?ModText.Get("origin.mixed"):ModText.Get("origin.sourceCount",groups.Count);
        }
        return ProviderSubtitle(text,teammate,origin,count,pick,lines);
    }

    private Control ProviderSubtitle(string text,PlayerReport? teammate,string origin,Control? count=null,
        Button? pick=null,List<ReportHints.Detail>? lines=null)
    {
        const int size=16, gap=4;
        var caption=ReportSelectionRow.Subtitle(text,size);
        caption.Name="ContributionCardOrigin";
        caption.AddThemeColorOverride("font_color",OriginColor(origin));
        if(pick!=null && lines!=null)ReportHints.SetDetailArea(pick,caption,lines);
        var line=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        line.AddThemeConstantOverride("separation",12);
        if(count!=null)line.AddChild(count);
        var source=line;
        int available=142;
        if(teammate!=null && overlay.CharacterPortrait(teammate.CharacterId) is {} portrait)
        {
            source=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
            source.AddThemeConstantOverride("separation",gap);
            line.AddChild(source);
            var icon=RoomPage.RoomImage("SourcePlayer",portrait,new(size,size));
            icon.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            source.AddChild(icon);
            available-=size+gap;
        }
        caption.CustomMinimumSize=new(Math.Min(available,caption.GetCombinedMinimumSize().X),0);
        caption.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
        source.AddChild(caption);
        return line;
    }

    // A family uses the same title, summary, emphasis and spacing as a single source.
    // Only a single source can link a badge directly to a detail page.
    private ReportSelectionRow RankingRow(VBoxContainer host,List<BattleReport> battles,ContributionSource row,
        Page mode,bool selected,bool rate,int? turns,Action? select=null,
        List<ContributionSource>? family=null,ReportTitle? familyTitle=null,string? partTitle=null,decimal peak=0)
    {
        var source=row.Source;
        var face=row.Card?.Row;
        bool relic=family==null && face==null && IsRelicContribution(battles,source);
        bool ambiguous=family==null && face?.FamilyOnly==true;
        var title=ambiguous?new ReportTitle(ModText.Get("origin.unassigned")):
            partTitle!=null?new ReportTitle(partTitle):familyTitle??SourceTitle(battles,row,withBadges:true);
        bool highlighted=selected && (mode is Page.Contributions or Page.Damage || !overlay.DeckLinks.IsDeckUtility(source) || overlay.DeckLinks.deckSourceManualPick);
        if(partTitle==null && selected && row.Card is {} current && SelectedPart(current,source.Owner)!=current)highlighted=false;
        if(family==null)select??=()=>SelectContributionSource(row);
        var entry=new ReportSelectionRow(title.Text,false,highlighted,select,style:ReportNavigation.StyleRankingRow);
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
                foreach(var (metric,amount) in row.Totals.Where(m=>m.Value!=0 && (MetricPage(m.Key)==mode || InRanking(mode,m.Key))))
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
        var origins=source.Owner==overlay.selectedPlayer?overlay.deck?.Origins:null;
        var enchanted=EnchantmentSources.For(battles,source,origins);
        var lines=new List<ReportHints.Detail>();
        if(enchanted is {Faces.Count:>0})
        {
            foreach(var group in enchanted.Faces.GroupBy(c=>origins?.Enchantment(c,source.Id,PermanentDeckIdentity.Enchantment(c).Amount)))
            {
                if(group.Key is {} grant)
                {
                    var provider=grant.Source.StartsWith("EVENT.",StringComparison.Ordinal)
                        ?UiTexture("images/ui/run_history/event.png"):UtilityArt(battles,new(grant.Owner,grant.Source));
                    lines.Add(new(ModText.Get("origin.enchantedBy",DeckView.GrantName(grant)),provider,GameLabels.Floor(grant.Floor)));
                }
                if(enchanted.Faces.Count>1)
                    foreach(var card in group)
                        lines.Add(new(UtilityCardName(card,card.CardId,card.UpgradeLevel),RecordedCardArt(card,card.CardId)));
            }
        }
        if(face!=null)
        {
            var count=CardSubtitle(members,key=="plays",battles,pick);
            // In narrow columns the subtitle and right-aligned effects share the second line.
            if(stacked)summary.AddChild(count);
            else belowTitle=count;
        }
        else if(row.ReceivedBy==null && enchanted is {Faces.Count:>0})
        {
            var first=enchanted.Faces[0];
            string label=enchanted.Faces.Count==1?UtilityCardName(first,first.CardId,first.UpgradeLevel):
                enchanted.CountKnown?GameLabels.CardCount(enchanted.Faces.Count):ModText.Get("origin.mixed");
            Control count=enchanted.Plays is {} plays?PlaySubtitle(plays,false):ReportSelectionRow.Subtitle(
                enchanted.Turns is {} turnsActive?ModText.Get(turnsActive==1?"navigation.totalTurns.one":"navigation.totalTurns.other",turnsActive):
                ModText.Get(enchanted.Fights==1?"common.battleCount.one":"common.battleCount.other",enchanted.Fights),16);
            var provider=ProviderSubtitle(CardEventGroups.Join(ModText.Get("inspection.ENCHANTMENT"),label),null,"created",count,pick,[..lines]);
            if(stacked)summary.AddChild(provider);
            else belowTitle=provider;
        }
        else if(ObjectSubtitle(battles,row,pick,relic) is {} provider)
        {
            if(stacked)summary.AddChild(provider);
            else belowTitle=provider;
        }
        var caption=new HFlowContainer {Name="UtilitySummary",Alignment=stacked && summary.GetChildCount()==0?FlowContainer.AlignmentMode.Begin:FlowContainer.AlignmentMode.End,
            SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,MouseFilter=Control.MouseFilterEnum.Ignore};
        summary.AddChild(caption);
        var badge=row.ReceivedBy==null && row.Commands==null && !ambiguous && partTitle==null && mode==Page.Contributions && family==null?overlay.Accolades.SourceBadge(row,select!):null;
        if(family==null)badge=CardDetails.FaceBadges(face,battles,source.Owner,badge);
        var icon=ambiguous?ReportIcons.Metric("unknownCopy"):art;
        string heading=title.Text;
        if(!ambiguous && face!=null && partTitle==null)
            heading=family!=null?FamilyHeading(battles,family):SourceTitle(battles,row,withBadges:true,showOrigin:false).Text;
        var name=entry.AddTitle(heading,icon,iconSize:new Vector2(56,42),badge:badge,belowTitle:belowTitle);
        if(source.Id==CommandSource.Id)name.AddThemeColorOverride("font_color",OriginColor("console"));
        if(!stacked)line.AddChild(summary);
        if(ambiguous)name.AddThemeColorOverride("font_color",ReportPalette.Muted);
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
        if(family==null && row.Block.SingleGain && row.ExtraHealing==0)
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
        if(hint.Trim().Length>0)lines.Add(new(hint.Trim(),art));
        ReportHints.SetDetails(pick,lines,beside:true);
        if(row.SharedSources is not {Count:>0})
            ReportInspection.BindSourceInspection(pick,source.Id,face,entry.Root,art,
                amount:enchanted?.Amount,
                versions:family?.Select(item=>item.Card!.Row));
        if(peak>0 && value is >0)
            DrawRankBar(host,battles,family==null?row:CombinedSource(family),key,value.Value,peak,rate,turns,selected,denominator);
        return entry;

        void Add(Container parent,(string Kind,string Name,string Value) metric,bool emphasized)
        {
            void Open()
            {
                var destination=MetricPage(metric.Kind);
                if(row.ReceivedBy!=null)
                {
                    overlay.Navigation.RememberReport();
                    overlay.Navigation.SetPage(destination);
                    SelectContributionSource(row);
                }
                else if(row.Card is {} card)overlay.DeckLinks.FocusContributionCard(card,destination);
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
                    temporary:members.Any(r=>r.Card?.Row.IsTemporary==true),relic:relic):null;
            if(emphasized && average && denominator is >0)
                basis=AverageHint(ModText.Get("origin."+key),rawTotal,denominator.Value)+"\n"+
                    ModText.Get(key.StartsWith("each",StringComparison.Ordinal)?"origin.plays":"origin.copyTurns",denominator.Value);
            if(metric.Kind==BlockContribution.Total && basis!=null && turns is >0 &&
                BlockHint(members,false,null) is {Length:>0} parts)
                basis+="\n"+parts;
            if(overlap>0 && emphasized)
                basis=(basis==null?"":basis+"\n")+ModText.Get("orbs.sharedHit");
            string? explanation=metric.Kind==BlockContribution.Total?BlockHint(members,rate,turns):null;
            if(metric.Kind=="summon")
            {
                decimal healed=members.Sum(r=>r.ExtraHealing);
                if(healed>0)
                {
                    decimal summoned=members.Sum(r=>r.Block.Summoned);
                    explanation=(summoned>0?GameLabels.Summon+"  "+FormatContributionAmount("summon",summoned,rate,turns)+"\n":"")+
                        ModText.Get("source.extraHealing")+"  "+FormatContributionAmount("petHeal",healed,rate,turns);
                    if(basis!=null)basis+="\n"+explanation;
                }
            }
            CardDetails.AddMetricBadges(parent,[metric],battles,source.Owner,source.Id,
                open:partTitle!=null || family!=null?select:mode==Page.Contributions?Open:null,emphasized:emphasized,
                explanation:explanation,
                configureHint:basis==null?null:target=>ReportHints.Set(target,basis));
        }
    }
}
