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
    private string contributionOrigin="all";

    private static string OriginOf(ContributionSource item) => item.Card is {} card
        ? CardPerformance.Origin(card.Row,item.Source.Owner) : "other";
    private static string OriginFilter(ContributionSource item) => OriginOf(item) is "gift" or "transfer"?"team":OriginOf(item);

    private List<ContributionSource> FilterSources(Container tabs,List<ContributionSource> all)
    {
        var available=all.Select(OriginFilter).ToHashSet();
        if(!available.Contains(contributionOrigin) || available.Count<2 ||
            overlay.DeckLinks.deckSource!=null && all.Any(r=>r.Card==overlay.DeckLinks.deckSource && OriginFilter(r)!=contributionOrigin) ||
            contributionTarget!=null)contributionOrigin="all";
        if(available.Count<2)return all;
        var choices=new[]{"all","deck","created","team","other"}.Where(k=>k=="all" || available.Contains(k))
            .Select(k=>(k,ModText.Get("origin."+k)));
        var picker=ContributionSortPicker("ContributionOrigin",contributionOrigin,choices,k=>
        {
            contributionOrigin=k;
            overlay.DeckLinks.deckSource=null;
            overlay.showUnplayedCard=false;
            overlay.Acts.comparisonCards=null;
            overlay.resetScroll=true;
        });
        picker.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        tabs.AddChild(picker);
        return contributionOrigin=="all"?all:all.Where(r=>OriginFilter(r)==contributionOrigin).ToList();
    }

    private static string CardQualifier(DeckCardRow row,bool withBadges)=>row switch
    {
        {FamilyOnly:true}=>"  "+ModText.Get("origin.unassigned"),
        {HistoricalOnly:true,LeftDeck:DeckCardRow.Departure.Transformed}=>"  "+ModText.Get("origin.transformed"),
        {HistoricalOnly:true,LeftDeck:DeckCardRow.Departure.Removed}=>"  "+ModText.Get("origin.removed"),
        _ when !withBadges && UnknownCardOrigin(row)=>"  "+ModText.Get("common.unknownSource"),
        _=>""
    };

    private static string OriginCaption(DeckCardRow row,string owner)
    {
        string origin=CardPerformance.Origin(row,owner);
        string count=row.CountKnown && (row.Count>1 || row.Count==1 && row.Origin=="deck" && !row.IsFallback)?" ×"+row.Count:"";
        return origin switch
        {
            "deck"=>count,
            "created"=>"  "+ModText.Get("origin.generated")+count,
            "gift" or "transfer"=>"  "+ModText.Get("origin."+origin)+count,
            _=>row.Origin=="generated"?"  "+GameLabels.CardsGenerated+count:count
        };
    }

    internal string SourceCaption(List<BattleReport> battles,ContributionSource source,bool withBadges=false)
    {
        string name=ContributionName(battles,source,withBadges);
        if(source.Card?.Row is not {} row)return name;
        string label=name+OriginCaption(row,source.Source.Owner);
        if(row.ExternalModel && row.OriginalFace!=null && row.Played.Count>0)
        {
            var floors=row.Played.Select(x=>x.Battle.Floor).Distinct().ToList();
            if(floors.Count==1)
            {
                label+="  "+RouteNavigation.FloorText(floors[0]);
                if(row.Played.Count==1 && row.Played[0].Play.Round is int round)label+=" "+GameLabels.Turn(round);
            }
        }
        return label;
    }

    private string SourceHint(List<BattleReport> battles,ContributionSource item,string fallback)
    {
        if(item.SharedSources is {Count:>0} sources)
            return ModText.Get("origin.combinedHint")+"\n"+string.Join("\n",sources.Select(s=>
                PlayedSourceName(battles,item.Source.Owner,s)+"  "+ModText.Get("origin.plays",s.Plays)));
        if(item.Card?.Row is not {} row)return fallback;
        var lines=new List<string>();
        string owner=item.Source.Owner;
        string peer=CardPerformance.Peer(row,owner);
        string origin=OriginOf(item);
        if(peer.Length>0)
        {
            var players=battles.SelectMany(x=>x.Players).DistinctBy(p=>p.Id).ToList();
            lines.Add(ModText.Get(origin=="transfer"?"origin.by":"origin.from",RoomPage.RoomPlayerName(players,peer)));
        }
        if(origin=="deck" && row.CountKnown && !row.IsFallback && row.Count>0)
            lines.Add(ModText.Get("origin.endCount",row.Count));
        if(row.FamilyOnly)lines.Add(ModText.Get("origin.unassignedHint",DamageName(battles,item.Source.Id,row)));
        if(origin=="deck" && row.Count==1 && row.FloorAddedToDeck is >0 and var acquired)
        {
            lines.Add(ModText.Get("origin.acquired",acquired));
            if(row.UpgradeLevel>0 && row.Played.Any(p=>p.Play.Card?.UpgradeLevel<row.UpgradeLevel))
            {
                var upgrades=(overlay.History.viewedRoute??ModRuntime.Route)
                    .Where(n=>n.Floor>=acquired && n.Floor<=battles[^1].Floor && n.Players.Any(p=>p.PlayerId==owner &&
                        p.Results.Any(r=>r.Kind=="UpgradedCards" && r.ModelId==row.CardId))).Take(2).ToList();
                if(upgrades.Count==1 && !battles.Any(b=>b.Players.Any(p=>p.Id==owner &&
                    p.Deck?.Count(c=>c.CardId==row.CardId)>1)))
                    lines.Add(ModText.Get("origin.upgraded",upgrades[0].Floor));
            }
        }
        if(row.GenerationSource.Length>0)lines.Add(ModText.Get("origin.from",Display(battles,owner,row.GenerationSource)));
        if(row.Origin=="generated" && row.Count>0 && row.CountKnown)lines.Add(ModText.Get("origin.effects",row.Count));
        if(row.Plays>0)lines.Add(ModText.Get("origin.plays",row.Plays));
        if(row.Plays>0 && item.Dealt>0)lines.Add(AverageHint("eachDamage",item.Dealt,row.Plays));
        decimal block=item.Block.Absorbed;
        if(row.Plays>0 && block>0)lines.Add(AverageHint("eachBlock",block,row.Plays));
        if(!overlay.rateRangeIncomplete && CardPerformance.HeldTurns([row]) is int turns)
        {
            lines.Add(ModText.Get("origin.copyTurns",turns));
            if(item.Dealt>0)lines.Add(AverageHint("heldDamage",item.Dealt,turns));
            if(block>0)lines.Add(AverageHint("heldBlock",block,turns));
        }
        if(row.ExternalModel && row.Played.Count>0)
        {
            var first=row.Played[0];
            lines.Add(CardEventGroups.Join(BattleLabel(first.Battle),first.Play.Round>0?ModText.Get("damage.round",first.Play.Round):""));
        }
        return lines.Count>0?string.Join("\n",lines):fallback;
    }

    private static string PlayedSourceName(List<BattleReport> battles,string owner,CardPerformance.PlayedSource source)
    {
        var card=source.Row;
        string name=UtilityCardName(card,card.CardId,card.UpgradeLevel);
        if(card.Origin=="deck")return name+"  "+ModText.Get("origin.deck");
        string label=card.GenerationSource.Length>0?ModText.Get("origin.from",Display(battles,owner,card.GenerationSource)):
            ModText.Get("origin.generated");
        return name+"  "+label+(source.Created>1?" ×"+N(source.Created):"");
    }

    private static readonly string[] AverageSorts=["eachDamage","eachBlock","heldDamage","heldBlock"];
    internal static bool IsAverage(string key)=>AverageSorts.Contains(key);
    private static string AverageHint(string key,decimal total,int count)
    {
        decimal result=total/count;
        bool exact=decimal.Round(total,2)==total && decimal.Round(result,2)==result;
        return ModText.Get("origin.average",ModText.Get("origin."+key),N(total),count,exact?"=":"≈",N(result));
    }
    private static string RankedMetric(string key)=>key switch
    {
        "eachDamage" or "heldDamage"=>"damage",
        "eachBlock" or "heldBlock"=>"blockAbsorbed",
        _=>key
    };
    internal decimal? RankedValue(IReadOnlyList<ContributionSource> items,string key)=>RankedResult(items,key).Value;
    private (decimal? Value,decimal Overlap,decimal Total,int? Denominator) RankedResult(
        IReadOnlyList<ContributionSource> items,string key)
    {
        string metric=RankedMetric(key);
        decimal overlap=metric=="damage" && items.Count>1
            ?OrbProjection.Overlap(items.Select(i=>i.Card).OfType<DeckContributions>().ToList()):0;
        decimal total=items.Sum(i=>ContributionAmount(i,metric))-overlap;
        if(!IsAverage(key))return (total,overlap,total,null);
        if(items.Any(i=>i.Card==null))return (null,overlap,total,null);
        var cards=items.Select(i=>i.Card!.Row).ToList();
        int? denominator=key.StartsWith("each",StringComparison.Ordinal)
            ?cards.Sum(c=>c.Plays):overlay.rateRangeIncomplete?null:CardPerformance.HeldTurns(cards);
        return (CardPerformance.Rate(total,denominator),overlap,total,denominator);
    }

    internal static IEnumerable<List<ContributionSource>> Families(IEnumerable<ContributionSource> rows)
    {
        // Non-card rows are deliberately kept separate, including unowned effects.
        return rows.GroupBy(r=>r.Card==null?(object)r:CardPerformance.Identity(r.Card.Row)).Select(g=>g.ToList());
    }

    internal void DrawFamily(VBoxContainer parent,List<ContributionSource> group,List<BattleReport> battles,
        ContributionSource? selected,Action<VBoxContainer,ContributionSource> draw,string context)
    {
        if(group.Count==1 && group[0].Card?.Row.FamilyOnly!=true){draw(parent,group[0]);return;}
        var first=group.MinBy(r=>r.Card!.Row.UpgradeLevel)!;
        var rows=group.Select(r=>r.Card!.Row).ToList();
        var face=first.Card!.Row;
        string title=DamageName(battles,first.Source.Id,face);
        int count=rows.Where(r=>r.Origin=="deck" && !r.IsFallback && r.CountKnown).Sum(r=>r.Count);
        int generated=rows.Where(r=>r.Origin=="generated").Sum(r=>r.Count);
        if(count>0)
        {
            if(rows.Any(r=>r.HistoricalOnly && !r.FamilyOnly || r.Origin=="observed"))title+="  "+ModText.Get("origin.deck");
            title+="  ×"+count;
        }
        if(generated>0)title+="  "+ModText.Get(rows.All(r=>CardPerformance.Origin(r,first.Source.Owner)=="gift")
            ?"origin.gift":"origin.generated")+" ×"+generated;
        var header=new VBoxContainer();
        bool rate=overlay.preferences.ShowTurnRates && !IsAverage(RankingKey(overlay.page));
        int? turns=rate && !overlay.rateRangeIncomplete?overlay.reports.CardTurns(battles,first.Source.Owner,rows):null;
        var entry=RankingRow(header,battles,first,overlay.page,false,rate,turns,family:group,familyTitle:title);
        string fold=$"family:{context}:{overlay.page}:{first.Source.Owner}:{CardPerformance.Identity(face)}";
        if(overlay.DeckLinks.revealDeckSource && group.Contains(selected!))contributionTypeFolds[fold]=true;
        overlay.Section(parent,fold,title,body=>
        {
            var children=group.Where(r=>!r.Card!.Row.FamilyOnly).OrderBy(r=>OriginOf(r)=="deck"?0:1)
                .ThenBy(r=>r.Card!.Row.HistoricalOnly).ThenBy(r=>r.Card!.Row.UpgradeLevel)
                .GroupBy(r=>(r.Card!.Row.Origin,r.Card.Row.GeneratedCreator,r.Card.Row.GenerationSource,r.Card.Row.UpgradeLevel))
                .Select(g=>(Key:g.Key.ToString(),Rows:g.ToList()))
                .ToList();
            // Keep each ambiguous result selectable, after all known copies and inside the same pager.
            if(children.Count==1)
                children=children[0].Rows.Select(item=>("",new List<ContributionSource>{item})).ToList();
            foreach(var item in group.Where(r=>r.Card!.Row.FamilyOnly))children.Add(("",[item]));
            ReportPages.Draw(body,children,children.FindIndex(g=>g.Rows.Contains(selected!)),(list,page)=>
            {
                foreach(var (key,items) in page)
                    if(items.Count==1)draw(list,items[0]);
                    else DrawFamily(list,items,battles,selected,draw,fold+key);
            });
        },defaultOpen:false,viewState:contributionTypeFolds,headerRight:header,headerAction:entry.Action,leadingToggle:true);
    }
}
