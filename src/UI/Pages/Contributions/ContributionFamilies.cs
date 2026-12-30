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

    private CardPerformance.PlaySummary CardPlays(IEnumerable<ContributionSource> members)=>
        CardPerformance.SummarizePlays(members.Select(m=>m.Card!.Row),overlay.rateRangeIncomplete,ModRuntime.Current);

    private void DrawEmptyCardResult(VBoxContainer body,IEnumerable<ContributionSource> members)
    {
        var plays=CardPlays(members);
        // DetailBody keeps the card heading outside the body. Only an unplayed card
        // can use its acquisition or modification details in place of the empty state.
        if(plays.Count==0 && body.GetChildren().OfType<Control>().Any(c=>c.Visible))return;
        Text(body,ModText.Get(plays switch
        {
            {Count:0}=>"compare.notPlayed",
            {Count:>0,EffectsKnown:true}=>"utility.noEffect",
            _=>"compare.missing"
        }),true);
    }

    private static string OriginOf(ContributionSource item) => item.Card is {} card
        ? CardPerformance.Origin(card.Row,item.Source.Owner) : "other";
    private static string OriginFilter(ContributionSource item) => item.Commands!=null?"all":
        item.ReceivedBy!=null || OriginOf(item) is "gift" or "transfer"?"team":OriginOf(item);

    private List<ContributionSource> FilterSources(Container tabs,List<ContributionSource> all)
    {
        var available=all.Where(r=>r.Commands==null).Select(OriginFilter).ToHashSet();
        bool showPicker=available.Count>1 || available.Contains("console");
        if(!available.Contains(contributionOrigin) || !showPicker ||
            overlay.DeckLinks.deckSource!=null && all.Any(r=>r.Card==overlay.DeckLinks.deckSource && OriginFilter(r)!=contributionOrigin) ||
            contributionTarget!=null)contributionOrigin="all";
        if(!showPicker)return all;
        var choices=new[]{"all","deck","created","combatTransform","combatAdded","team","console","other"}.Where(k=>k=="all" || available.Contains(k))
            .Select(k=>(k,ModText.Get(k=="console"?"origin.consoleFilter":"origin."+k)));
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
        _ when !withBadges && UnknownCardOrigin(row)=>"  "+ModText.Get("cardEvents.originUnrecorded"),
        _=>""
    };

    private static string CaptionOrigin(DeckCardRow row,string owner)
    {
        if(!row.FromConsole && row.GeneratedCreator=="enemy")return "enemy";
        if(row.Origin=="generated" && row.GeneratedCreator=="unknown")return "generated";
        return CardPerformance.Origin(row,owner);
    }

    private static string RankingOrigin(List<BattleReport> battles,DeckCardRow card,string owner,string origin,
        out PlayerReport? teammate)
    {
        teammate=null;
        if(card.AllPlaysAttributed && card.PlayProviders is {} plays)
        {
            var first=plays[0].Change;
            if(plays.Any(p=>p.Change.Metric!=first.Metric))return ModText.Get("origin.autoAndReplay");
            bool replay=first.Metric=="cardReplayed";
            if(plays.Any(p=>p.Change.PlayerId!=first.PlayerId || p.Change.Source!=first.Source))
                return ModText.Get(replay?"source.part.replay":"source.part.auto");
            if(first.PlayerId!=owner)teammate=battles.SelectMany(b=>b.Players).FirstOrDefault(p=>p.Id==first.PlayerId);
            return ModText.Get(replay?"origin.replayedBy":"origin.autoPlayedBy",Display(battles,first.PlayerId,first.Source));
        }
        if(origin is "gift" or "transfer")
        {
            string peer=CardPerformance.Peer(card,owner);
            var players=battles.SelectMany(b=>b.Players).DistinctBy(p=>p.Id).ToList();
            teammate=players.Find(p=>p.Id==peer);
            return teammate!=null?MemberName(players,teammate):ModText.Get("origin.team");
        }
        if(origin=="enemy")
        {
            // An enemy row may contain multiple monsters or powers.
            var first=card.CreationDetails.FirstOrDefault();
            if(first.Event!=null && SourceIdentity.Known(first.Event.Source) &&
                card.CreationDetails.All(c=>c.Event.Source==first.Event.Source))
                return CardEventGroups.GeneratorName(first.Battle,first.Event);
            return ModText.Get("origin.enemy");
        }
        if(origin is "created" or "combatTransform" or "combatAdded" && card.GenerationSource.Length>0)
        {
            string peer=CardPerformance.Peer(card,owner);
            if(peer.Length>0)teammate=battles.SelectMany(b=>b.Players).FirstOrDefault(p=>p.Id==peer);
            string name=Display(battles,peer.Length>0?peer:owner,card.GenerationSource);
            return origin=="created" && card.GenerationSource==card.CardId?OriginProvider(origin,name):name;
        }
        return origin=="other"?ModText.Get("cardEvents.originUnrecorded"):ModText.Get("origin."+origin);
    }

    private static Color OriginColor(string origin)=>ReportPalette.CardOrigin(origin is not ("deck" or "created"));

    private static void AppendOrigin(ReportTitle title,string origin,int? count)
    {
        title.Append("  ");
        title.Append(ModText.Get("origin."+origin),OriginColor(origin));
        if(count>0)title.Append(" ×"+count);
    }

    internal string SourceCaption(List<BattleReport> battles,ContributionSource source,bool withBadges=false)
        =>SourceTitle(battles,source,withBadges).Text;

    private ReportTitle SourceTitle(List<BattleReport> battles,ContributionSource source,bool withBadges,bool showOrigin=true)
    {
        var label=new ReportTitle(ContributionName(battles,source,withBadges));
        if(source.Card?.Row is not {} row || row.FamilyOnly)return label;
        string origin=CaptionOrigin(row,source.Source.Owner);
        int? count=row.CountKnown && (row.Count>1 || row.Count==1 &&
            (row.FromConsole || row.Origin=="deck" && !row.IsFallback || !showOrigin && row.IsTemporary))?row.Count:null;
        if(!showOrigin || origin=="deck" || origin=="other" && row.Origin!="generated")
        {
            if(count>0)label.Append(" ×"+count);
        }
        else AppendOrigin(label,origin,count);
        if(row.ExternalModel && row.OriginalFace!=null && row.Played.Count>0)
        {
            var floors=row.Played.Select(x=>x.Battle.Floor).Distinct().ToList();
            if(floors.Count==1)
            {
                label.Append("  "+RouteNavigation.FloorText(floors[0]));
                if(row.Played.Count==1 && row.Played[0].Play.Round is int round)label.Append(" "+GameLabels.Turn(round));
            }
        }
        return label;
    }

    private static string OriginProvider(string origin,string name)=>ModText.Get(origin switch
    {
        "combatTransform"=>"origin.transformedBy",
        "combatAdded"=>"origin.addedBy",
        "transfer"=>"origin.by",
        _=>"origin.from"
    },name);

    private static string ProviderName(List<BattleReport> battles,string owner,DeckCardRow row)
    {
        string peer=CardPerformance.Peer(row,owner);
        return OriginProvider(row.Origin,Display(battles,peer.Length>0?peer:owner,row.GenerationSource));
    }

    private string SourceHint(List<BattleReport> battles,ContributionSource item,string fallback,bool showPlays=false)
    {
        if(SourceIdentity.ModId(item.Source.Id)!=null)return ModText.Get("source.modMechanic")+"\n"+fallback;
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
            lines.Add(OriginProvider(origin,RoomPage.RoomPlayerName(players,peer)));
        }
        if(row.FamilyOnly)lines.Add(ModText.Get("origin.unassignedHint",DamageName(battles,item.Source.Id,row)));
        if(row.GenerationSource.Length>0)lines.Add(ProviderName(battles,owner,row));
        if(row.Origin=="generated" && !row.FromConsole && row.Count>0 && row.CountKnown)lines.Add(ModText.Get("origin.effects",row.Count));
        if(showPlays && row.Plays>0)lines.Add(ModText.Get("origin.plays",row.Plays));
        if(row.ExternalModel && row.Played.Count>0)
        {
            var first=row.Played[0];
            lines.Add(CardEventGroups.Join(BattleLabel(first.Battle),first.Play.Round>0?ModText.Get("damage.round",first.Play.Round):""));
        }
        return string.Join("\n",lines);
    }

    private void DrawCardSummary(VBoxContainer host,List<BattleReport> battles,ContributionSource item)
    {
        if(item.Card?.Row is not {} row || row.FamilyOnly)return;
        string owner=item.Source.Owner;
        var lines=new List<string>();
        if(row.Origin=="deck" && row.Count==1 && row.FloorAddedToDeck is >0 and var acquired)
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
        if(lines.Count>0)Text(host,string.Join("    ",lines),true);
        if(row.Plays>0)Result(ModText.Get("origin.plays",row.Plays),row.Plays,true);
        if(!overlay.rateRangeIncomplete && CardPerformance.HeldTurns([row]) is int turns &&
            (item.Dealt>0 || item.Block.Absorbed>0))
            Result(ModText.Get(row.Count>1?"origin.copyTotal":"guide.turns")+"  "+turns,turns,false);

        void Result(string title,int count,bool play)
        {
            var line=new ReportDetailRow(host,title,null);
            Add("damage",item.Dealt,play?"eachDamage":"heldDamage");
            Add("blockAbsorbed",item.Block.Absorbed,play?"eachBlock":"heldBlock");
            void Add(string kind,decimal total,string key)
            {
                if(total<=0)return;
                string value=ModText.Get(play?"origin.perPlay":"origin.perTurn",N(total/count));
                CardDetails.AddMetricBadges(line.Metrics,[(kind,MetricName(kind),value)],battles,owner,
                    nodeName:"Average_"+key,configureHint:target=>ReportHints.Set(target,AverageHint(ModText.Get("origin."+key),total,count)));
            }
        }
    }

    private static string PlayedSourceName(List<BattleReport> battles,string owner,CardPerformance.PlayedSource source)
    {
        var card=source.Row;
        string name=UtilityCardName(card,card.CardId,card.UpgradeLevel);
        if(card.FromConsole)
        {
            var title=new ReportTitle(name);
            AppendOrigin(title,"console",card.CountKnown?card.Count:null);
            return title.Text;
        }
        if(card.Origin=="deck")return name+"  "+ModText.Get("origin.deck");
        string label=card.GenerationSource.Length>0?ProviderName(battles,owner,card):ModText.Get("origin."+card.Origin);
        return name+"  "+label+(source.Created>1?" ×"+N(source.Created):"");
    }

    private static readonly string[] AverageSorts=["eachDamage","eachBlock","heldDamage","heldBlock"];
    internal static bool IsAverage(string key)=>AverageSorts.Contains(key);
    private static string AverageHint(string caption,decimal total,int count)
    {
        decimal result=total/count;
        bool exact=decimal.Round(total,2)==total && decimal.Round(result,2)==result;
        return ModText.Get("origin.average",caption,N(total),count,exact?"=":"≈",N(result));
    }
    private static string RankedMetric(string key)=>key switch
    {
        "eachDamage" or "heldDamage"=>"damage",
        "eachBlock" or "heldBlock"=>"blockAbsorbed",
        _=>key
    };
    internal decimal? RankAmount(List<BattleReport> battles,List<ContributionSource> group,string key)
    {
        var value=RankedValue(group,key);
        if(value==null || IsAverage(key) || !overlay.preferences.ShowTurnRates || key=="plays")return value;
        int? turns=group.Count==1?ContributionRate(battles,group[0]).Turns:FamilyTurns(battles,group);
        return CardPerformance.Rate(value.Value,turns);
    }

    internal decimal? RankedValue(IReadOnlyList<ContributionSource> items,string key)=>RankedResult(items,key).Value;
    private (decimal? Value,decimal Overlap,decimal Total,int? Denominator) RankedResult(
        IReadOnlyList<ContributionSource> items,string key)
    {
        string metric=RankedMetric(key);
        if(metric=="plays" && items.Count>0 && items[0].Card!=null)
        {
            int? count=CardPlays(items).Count;
            return (count,0,count??0,null);
        }
        decimal overlap=metric=="damage" && items.Count>1 && items[0].Results==null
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

    private static (string Origin,string Creator,string Source,int Upgrade) Branch(ContributionSource row)
    {
        var card=row.Card!.Row;
        return (card.Origin,card.GeneratedCreator,card.GenerationSource,card.UpgradeLevel);
    }

    private static List<List<ContributionSource>> FamilyChildren(List<ContributionSource> group)
    {
        var children=group.Where(r=>!r.Card!.Row.FamilyOnly).OrderBy(r=>OriginOf(r)=="deck"?0:1)
            .ThenBy(r=>r.Card!.Row.HistoricalOnly).ThenBy(r=>r.Card!.Row.UpgradeLevel)
            .GroupBy(Branch).Select(g=>g.ToList()).ToList();
        if(children.Count==1)children=children[0].Select(item=>new List<ContributionSource>{item}).ToList();
        // Unassigned contributions stay selectable without being attributed to a copy.
        foreach(var item in group.Where(r=>r.Card!.Row.FamilyOnly))children.Add([item]);
        return children;
    }

    internal int? FamilyTurns(List<BattleReport> battles,List<ContributionSource> group,BattleReport? fight=null)
    {
        string owner=group[0].Source.Owner;
        if(fight==null?overlay.rateRangeIncomplete:!fight.Players.Any(p=>p.Id==owner))return null;
        return overlay.reports.CardTurns(fight==null?battles:[fight],owner,group.Select(r=>r.Card!.Row));
    }

    internal sealed record FamilyChoice(CardPerformance.Family Identity,(string,string,string,int)? Part)
    {
        internal static FamilyChoice For(ContributionSource row,bool nested=false)=>
            new(CardPerformance.Identity(row.Card!.Row),nested?Branch(row):null);
        internal bool Contains(ContributionSource row)=>row.Card is {} card &&
            CardPerformance.Identity(card.Row)==Identity && (Part==null || !card.Row.FamilyOnly && Branch(row)==Part.Value);
    }

    internal FamilyChoice? selectedFamily;
    private readonly SourceDetails.Selection familyDetailSelection=new();

    private static ContributionSource CombinedSource(List<ContributionSource> members)
    {
        var effects=members.SelectMany(r=>r.Effects).ToList();
        var combined=new ContributionSource(members[0].Source,null,effects,OrbProjection.Totals(effects)){Family=members};
        var results=new SourceResults();
        foreach(var item in members)if(item.Results!=null)results.Lines.AddRange(item.Results.Lines);
        return members[0].Results!=null?WithResults(combined,results,members[0].Credit):combined;
    }

    private ReportTitle FamilyTitle(List<BattleReport> battles,List<ContributionSource> group)
    {
        var first=group.MinBy(r=>r.Card!.Row.UpgradeLevel)!;
        var rows=group.Select(r=>r.Card!.Row).ToList();
        var face=first.Card!.Row;
        var title=new ReportTitle(DamageName(battles,first.Source.Id,face));
        int count=rows.Where(r=>!r.FromConsole && r.Origin=="deck" && !r.IsFallback && r.CountKnown).Sum(r=>r.Count);
        if(count>0)
        {
            if(rows.Any(r=>r.HistoricalOnly && !r.FamilyOnly || r.Origin!="deck" || r.FromConsole))AppendOrigin(title,"deck",count);
            else title.Append("  ×"+count);
        }
        foreach(var copies in rows.Where(r=>!r.FamilyOnly && (r.FromConsole || r.IsTemporary || r.GeneratedCreator.StartsWith("transfer:")))
            .GroupBy(r=>CaptionOrigin(r,first.Source.Owner)).OrderBy(g=>g.Key=="created"?0:g.Key=="console"?2:1))
            AppendOrigin(title,copies.Key,copies.All(r=>r.CountKnown)?copies.Sum(r=>r.Count):null);
        return title;
    }

    // Keep the list and chart headings short. The detail heading breaks down the same total by origin.
    private string FamilyHeading(List<BattleReport> battles,List<ContributionSource> group)
    {
        var first=group.MinBy(r=>r.Card!.Row.UpgradeLevel)!;
        var copies=group.Select(r=>r.Card!.Row).Where(c=>!c.FamilyOnly && !c.HistoricalOnly).ToList();
        int count=copies.Sum(c=>c.Count);
        return DamageName(battles,first.Source.Id,first.Card!.Row)+
            (count>0 && copies.All(c=>c.CountKnown && !c.IsFallback)?" ×"+count:"");
    }

    internal void DrawFamily(VBoxContainer parent,List<ContributionSource> group,List<BattleReport> battles,
        ContributionSource? selected,Action<VBoxContainer,ContributionSource> draw,string context,decimal peak)
    {
        if(group.Count==1 && group[0].Card?.Row.FamilyOnly!=true){draw(parent,group[0]);return;}
        var first=group.MinBy(r=>r.Card!.Row.UpgradeLevel)!;
        var face=first.Card!.Row;
        var title=FamilyTitle(battles,group);
        var header=new VBoxContainer();
        bool rate=overlay.preferences.ShowTurnRates && !IsAverage(RankingKey(overlay.page));
        int? turns=rate?FamilyTurns(battles,group):null;
        bool active=selected?.Family is {} current && current.Count==group.Count && current.Contains(first);
        var entry=RankingRow(header,battles,first,overlay.page,active,rate,turns,
            ()=>SelectContributionSource(first,family:group.Count>1?FamilyChoice.For(first,context!="root"):null),
            family:group,familyTitle:title,peak:peak);
        if(context=="root" && overlay.page==Page.Damage)
        {
            entry.Action.SetMeta("damage_family",first.Source.Id);
            entry.Action.SetMeta("metric_damage",(double)(RankedValue(group,"damage")??0));
            entry.Action.SetMeta("metric_bonus",(double)(RankedValue(group,"bonus")??0));
        }
        if(active && overlay.DeckLinks.revealDeckSource)overlay.DeckLinks.deckSourceButton=entry.Action;
        string fold=$"family:{context}:{overlay.page}:{first.Source.Owner}:{CardPerformance.Identity(face)}";
        var target=selected?.Family?.FirstOrDefault()??selected;
        if(overlay.DeckLinks.revealDeckSource && group.Contains(target!))contributionTypeFolds[fold]=true;
        overlay.Section(parent,fold,title.Text,body=>
        {
            var children=FamilyChildren(group);
            ReportPages.Draw(body,children,children.FindIndex(g=>g.Contains(target!)),(list,page)=>
            {
                foreach(var items in page)
                    if(items.Count==1)draw(list,items[0]);
                    else DrawFamily(list,items,battles,selected,draw,fold+Branch(items[0]),peak);
            });
        },defaultOpen:false,viewState:contributionTypeFolds,headerRight:header,headerAction:entry.Action,leadingToggle:true);
    }
}
