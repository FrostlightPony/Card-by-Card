using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CombatStatistics.Core;
using CombatStatistics.Game;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class RoomPage(CombatReportOverlay overlay)
{
    internal void ResetReport()
    {
        shopSteps.Clear();
        treasureSections.Clear();
    }

    private (string Id,bool Phobia,string Portrait,string PhobiaPortrait) lastIllustration;
    private Texture2D? eventIllustration;
    private readonly Dictionary<string,bool> treasureSections=new();
    internal static Texture2D? HealthIcon()=>UiTexture(OverviewPage.HeartIcon);

    private Texture2D? Illustration(RouteRoomReport room)
    {
        string id = room.ModelId;
        var key=(id,SaveManager.Instance.IsPrefsLoaded && SaveManager.Instance.PrefsSave.PhobiaMode,
            room.PortraitPath,room.PhobiaPortraitPath);
        if(lastIllustration==key && (eventIllustration==null || GodotObject.IsInstanceValid(eventIllustration)))
            return eventIllustration;
        lastIllustration=key;
        eventIllustration=null;
        try
        {
            var model=ModelDb.GetByIdOrNull<EventModel>(new ModelId("EVENT",id[6..]));
            if(model!=null && model is not AncientEventModel)
            {
                bool phobia=key.Item2 && model.HasPhobiaModePortrait;
                var nativePath=RoomCapture.EventPortraitPath(model,phobia);
                if(nativePath.Length>0 && ResourceLoader.Exists(nativePath))
                {
                    var portrait=phobia?model.CreateInitialPhobiaModePortrait():model.CreateInitialPortrait();
                    if(GodotObject.IsInstanceValid(portrait))eventIllustration=portrait;
                }
            }
        }
        catch(Exception e) { GD.PushWarning("[CombatStatistics] Event portrait "+id+": "+e.Message); }
        if (eventIllustration == null)
        {
            string path=key.Item2 && room.PhobiaPortraitPath.Length>0?room.PhobiaPortraitPath:room.PortraitPath;
            if(!path.StartsWith("res://",StringComparison.Ordinal) || !ResourceLoader.Exists(path))
            {
                string stem="events/"+id[6..].ToLowerInvariant();
                path=ImageHelper.GetImagePath(stem+(key.Item2?"_phobia_mode.png":".png"));
                if(key.Item2 && !ResourceLoader.Exists(path)) path=ImageHelper.GetImagePath(stem+".png");
            }
            if(path.StartsWith("res://",StringComparison.Ordinal) && ResourceLoader.Exists(path)) eventIllustration=GD.Load<Texture2D>(path);
        }
        // The Lantern Key uses the knight encounter scene in game and ships no event portrait.
        if(eventIllustration==null && id=="EVENT.THE_LANTERN_KEY")
            eventIllustration=RecordedCardArt(null,"CARD.LANTERN_KEY");
        return eventIllustration;
    }

    private static string ResultTitle(string kind) => kind switch
    {
        "StolenLoot" => ModText.Get("room.stolenLoot"), "CardsGained" => ModText.Get("room.cardsGained"),
        "CardsSkipped" => ModText.Get("common.skippedCard"),
        "RelicsGained" => ModText.Get("room.relicsGained"), "PotionsGained" => ModText.Get("room.potionsGained"),
        "PotionDiscarded" => ModText.Get("room.potionsDiscarded"),
        "BoughtRelics" => ModText.Get("room.relicsPurchased"), "BoughtPotions" => ModText.Get("room.potionsPurchased"),
        "BoughtColorless" => ModText.Get("room.colorlessCardsPurchased"),
        _ => kind
    };

    internal void DrawRoom(VBoxContainer parent,RouteNavigation.RouteStop stop,List<PlayerReport> players)
    {
        var actor=stop.Node.Players.Find(p=>p.PlayerId==overlay.selectedPlayer);
        var actors=actor==null ? stop.Node.Players : new List<RoutePlayerReport>{actor};
        bool rest=stop.Room.RoomType=="RestSite";
        bool restDeck=rest && actor!=null && stop.Room.EntryDecks?.GetValueOrDefault(actor.PlayerId)?.Cards.Count>0;
        Texture2D? art=rest?RestArt(stop.Room.ActModelId):stop.Room.ModelId.StartsWith("EVENT.")?Illustration(stop.Room):null;
        bool wide=overlay.ReportWidth>=850;
        bool separate=restDeck && wide && !RelicProjection.RoomEntries(stop.Room,actor!.PlayerId).Any()
            && !stop.Room.CardChanges.Any(c=>c.PlayerId==actor.PlayerId) && !RoomContributions.CardEffects(stop.Room,actor.PlayerId).Any();
        var sideBySide=ReportColumns.Layout(parent,"RoomDetail",wide,24,separate);
        sideBySide.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        var detail=ReportColumns.Column(sideBySide,"RoomResults",1,separate,out var resultsScroll,gapAfter:separate);
        detail.AddThemeConstantOverride("separation",11);
        VBoxContainer? sidebar=null;
        if(restDeck)
        {
            sidebar=ReportColumns.Column(sideBySide,"RestSiteDeck",1,separate,out var deckScroll);
            if(separate)
            {
                overlay.scroll.VerticalScrollMode=ScrollContainer.ScrollMode.Disabled;
                overlay.leftScroll=resultsScroll;
                overlay.rightScroll=deckScroll;
            }
        }
        if(art!=null)
        {
            float imageWidth=sideBySide is HBoxContainer?Mathf.Clamp(overlay.ReportWidth*.28f,220,420):0;
            var picture=RoomImage(rest?"RestSiteArt":"EventArt",art,new Vector2(imageWidth,Mathf.Clamp(overlay.panel.Size.Y*.38f,160,420)));
            picture.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            picture.SizeFlagsVertical=Control.SizeFlags.ShrinkBegin;
            if(sidebar!=null)sidebar.AddChild(picture);
            else sideBySide.AddChild(picture);
        }
        var title = new Label {Text=RouteNavigation.RoomTitle(stop),AutowrapMode=TextServer.AutowrapMode.WordSmart};
        title.AddThemeFontSizeOverride("font_size",40);
        title.AddThemeColorOverride("font_color",ReportPalette.Ink);
        detail.AddChild(title);
        if(stop.Room.CommandAct is {} act)DrawCommandVisit(detail,act,players,RouteNavigation.ActText(stop.Node.Act));
        if(stop.Room.CommandVisit is {} visit)DrawCommandVisit(detail,visit,players);
        if(stop.Room.RoomType=="Shop" && DrawShop(detail,stop,players))
        {
            if(stop.Room.CommandEffects is {Count:>0} entries)
                overlay.Section(detail,"roomResults",ModText.Get("room.floorChanges"),g=>DrawCommandItems(g,entries,players),
                    viewState:overlay.Navigation.RoomFolds());
            return;
        }
        var facts = new List<string>();
        if(!restDeck)facts.Add(RouteNavigation.FloorText(stop.Node.Floor));
        if(!restDeck && stop.Room.RoomType!="Unassigned") facts.Add(RouteNavigation.RoomName(stop.Room.RoomType));
        if(stop.Room.TurnsTaken>0) facts.Add(GameLabels.NativeTerm("run_history", "MAP_POINT_HISTORY.turnsTaken", "Turns", stop.Room.TurnsTaken));
        var roomFacts=OverviewPage.RewardShelf(detail,"RoomFacts");
        roomFacts.Visible=facts.Count>0;
        foreach(string fact in facts)
        {
            var label=new Label {Text=fact};
            label.AddThemeColorOverride("font_color",ReportPalette.Muted);
            roomFacts.AddChild(label);
        }
        bool combat=RouteNavigation.CombatStop(stop);
        if(!combat && stop.Room.MonsterIds.Count>0)
            Text(detail,RouteNavigation.MapEnemies(stop.Room));
        bool any=false;
        bool treasure=stop.Room.RoomType=="Treasure";
        float available=wide && (art!=null || restDeck)?(overlay.ReportWidth-160)/2:overlay.ReportWidth-136;
        if(treasure)
        {
            var allRewards=RouteRewards.ForTreasure(stop.Node,stop.Room);
            if(allRewards.Count>0)
            {
                any=true;
                overlay.Section(detail,"roomRewards",ModText.Get("room.rewards"),g=>
                {
                    foreach(var recipient in allRewards.Where(r=>r.RecipientId.Length>0).GroupBy(r=>r.RecipientId))
                        overlay.Section(g,stop.Id+":"+recipient.Key,RoomPlayerName(players,recipient.Key),row=>
                            OverviewPage.DrawRouteRewards(row,recipient.ToList(),available,players:players,groupedByRecipient:true),
                            viewState:treasureSections,headerIcon:overlay.CharacterPortrait(players.Find(p=>p.Id==recipient.Key)?.CharacterId??""));
                    var shared=allRewards.Where(r=>r.RecipientId.Length==0).ToList();
                    if(shared.Count>0)OverviewPage.DrawRouteRewards(g,shared,available);
                },viewState:overlay.Navigation.RoomFolds());
            }
        }
        foreach(var p in actors)
        {
            bool singleRoom=stop.Node.Rooms.Count==1;
            var rewards=combat || treasure?new List<RouteRewardReport>():stop.Room.Rewards.GetValueOrDefault(p.PlayerId)?.ToList()??new();
            bool floorRewards=singleRoom && stop.Room.RoomType is "Event" or "Treasure" or "RestSite";
            var commandItems=RouteRewards.CommandItems(stop.Room,null,p.PlayerId).ToList();
            var remaining=RouteResultReport.Remaining(p.Results,RouteRewards.NonRewards(stop.Room,null,p.PlayerId)).ToList();
            if(floorRewards && !treasure)rewards.AddRange(RouteRewards.FromFloorResults(remaining,rewards));
            var options=RoomOptions(stop,p);
            var restActions=rest?stop.Room.RestActions.ToList():new();
            int healed=restActions.SelectMany(a=>a.Value).SelectMany(a=>a.Healing)
                .Where(h=>h.RecipientId==p.PlayerId).Sum(h=>h.Amount);
            var upgrades=restActions.Where(a=>a.Key==p.PlayerId).SelectMany(a=>a.Value).SelectMany(a=>a.Cards)
                .Where(c=>c.After!=null).GroupBy(c=>c.Before.CardId).ToDictionary(g=>g.Key,g=>g.Count());
            var results=new List<RouteResultReport>();
            var floorResults=singleRoom?RouteResultReport.Remaining(remaining,options.SelectMany(page=>page.Results)):RouteRewards.UnmatchedFloorResults(remaining,stop.Node.Rooms
                .SelectMany(room=>room.Rewards.GetValueOrDefault(p.PlayerId)??[]).Where(r=>!r.Recovered));
            foreach(var result in floorResults)
            {
                if(singleRoom && (combat || floorRewards) && RouteRewards.RewardKind(result.Kind).Length>0)
                    continue;
                int covered=0;
                if(result.Kind=="HpHealed")
                {
                    covered=Math.Min(healed,result.Amount);
                    healed-=covered;
                }
                else if(result.Kind=="UpgradedCards" && upgrades.TryGetValue(result.ModelId,out int count))
                {
                    covered=Math.Min(count,result.Amount);
                    upgrades[result.ModelId]-=covered;
                }
                if(covered==0)results.Add(result);
                else if(covered<result.Amount)results.Add(result.WithAmount(result.Amount-covered));
            }
            var entry=restDeck?stop.Room.EntryDecks?.GetValueOrDefault(p.PlayerId):null;
            bool hasChoices=options.Count>0 || rewards.Count>0 || restActions.Count>0;
            if(!hasChoices && results.Count==0 && entry==null && commandItems.Count==0)continue;
            any=true;
            if(actors.Count>1)Text(detail,RoomPlayerName(players,p.PlayerId));
            bool projected=false;
            if(entry!=null && sidebar!=null)
            {
                projected=overlay.DeckLinks.DrawRestDeck(sidebar,entry,stop,p.PlayerId,available);
                if(!hasChoices && results.Count==0)Text(detail,ModText.Get("room.noChoicesOrChangesRecorded"),true);
            }
            string character=players.Find(member=>member.Id==p.PlayerId)?.CharacterId??"";
            void DrawChoices(VBoxContainer g)
            {
                DrawRoomOptions(g,stop,options,rewards,restActions,p.PlayerId,available,character,players);
                OverviewPage.DrawRouteRewards(g,rewards,available,character:character);
                DrawRestActions(g,restActions,p.PlayerId,players,available,stop,projected,showAllHealing:actors.Count==1,
                    ownMendShown:options.Any(page=>page.Options.Any(o=>o.Selected && o.OptionId=="MEND")));
            }
            if(hasChoices)
            {
                if(restDeck)DrawChoices(detail);
                else overlay.Section(detail,rest?"restDetails":"roomRewards",ModText.Get(rest?"room.restDetails":"room.rewards"),DrawChoices,viewState:overlay.Navigation.RoomFolds());
            }
            if(results.Count>0 || commandItems.Count>0)
                overlay.Section(detail,"roomResults", ModText.Get("room.floorChanges"),g=>
                {
                    for(int i=0;i<results.Count;i++) DrawRoomResult(g,results[i],i);
                    DrawCommandItems(g,commandItems,players);
                },viewState:overlay.Navigation.RoomFolds());
        }
        if(!any && !combat)Text(detail,ModText.Get("room.noChoicesOrChangesRecorded"),true);
    }

    internal void DrawCommandVisit(Container host,CommandVisit visit,List<PlayerReport> players,string? destination=null)
    {
        var line=new ReportDetailRow(host,CardEventGroups.Join(destination??"",RoomPlayerName(players,CommandSource.Account(visit.Issuer))),
            ReportIcons.Metric("command"),()=>overlay.Contribution.OpenCommand(visit.Issuer),hint:visit.Command);
        line.Target.Name="CommandVisit";
    }

    internal void DrawCommandItems(VBoxContainer host,List<StatEntry> entries,List<PlayerReport> players)
    {
        foreach(var e in entries)
        {
            var issuer=CommandSource.Issuer(e.PlayerId);
            string title=RoomPlayerName(players,e.PlayerId);
            if(e.Potion!=null)title=CardEventGroups.Join(title,e.Potion.Name);
            if(e.RelicId!=null)title=CardEventGroups.Join(title,Name(e.RelicId));
            var line=new ReportDetailRow(host,title,e.RelicId!=null?ItemTexture("relic",e.RelicId):
                e.Potion!=null?ItemTexture("potion",e.Potion.Id):ReportIcons.Metric("command"),
                ()=>overlay.Contribution.OpenCommand(issuer),hint:e.CommandAction?.Command);
            CardDetails.AddMetricBadges(line.Metrics,[(e.Metric,MetricName(e.Metric),UtilityAmount(e.Metric,e.Amount))],[],issuer);
        }
    }

    internal static string RoomPlayerName(List<PlayerReport>? players,string id)
    {
        if(CommandSource.IsAccount(id))return RoomPlayerName(players,CommandSource.Issuer(id))+"  "+ModText.Get("origin.console");
        var player=players?.Find(p=>p.Id==id);
        if(player==null)return id;
        return MemberName(players!,player);
    }

    private static string RoomChoiceName(RouteChoiceReport choice)=>StringHelper.StripBbCode(GameLabels.Choice(choice));

    // Live event templates can still be resolved elsewhere. An archived card has
    // only its saved text, so keep the readable part when a variable is missing.
    internal static string CardDescriptionText(string raw)=>
        PlainDescription(raw.Contains('{')?Regex.Replace(raw,@"\{[^{}\r\n]*\}","?"):raw,false);

    internal static string DescriptionText(string raw,bool showEnergyCount=false)=>
        raw.Contains('{')?"":PlainDescription(raw,showEnergyCount);

    private static string PlainDescription(string raw,bool showEnergyCount)
    {
        if(raw.Length==0)return "";
        if(raw.Contains("[img",StringComparison.OrdinalIgnoreCase))
        {
            // Mods supply their own sprite directories. Strip the image payload together
            // with its tags, without asking Godot to load resources from an imported report.
            const string image=@"\[img(?:[ =][^\]]*)?\]";
            // Match the sprite filename, never an energy directory or energy_shield.
            const string energy=@"res://(?:[^\[\]]*/)?(?:[\w-]+[_-])?energy(?:[_-]?(?:text[_-])?icon)?\.png";
            raw=Regex.Replace(raw,"("+image+energy+@"\[/img\])+",
                match=>
                {
                    int count=match.Groups[1].Captures.Count;
                    if(showEnergyCount)return ModText.Get("common.energyCount",count,GameLabels.Energy);
                    return (count>1?count.ToString():"")+GameLabels.Energy;
                },RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            raw=Regex.Replace(raw,image+@"([^\[\]]*)\[/img\]",match=>
                match.Groups[1].Value=="res://"+OverviewPage.StarIcon?GameLabels.Stars:"?",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        return StringHelper.StripBbCode(raw);
    }

    private static string EventText(RouteChoiceReport? text)=>text==null?"":DescriptionText(GameLabels.Choice(text,null,false));

    private static string DerivedEventText(RouteChoiceReport choice,bool page)
    {
        int end=page?choice.Key.LastIndexOf(".options.",StringComparison.Ordinal):choice.Key.LastIndexOf(".title",StringComparison.Ordinal);
        if(end<0)return "";
        var description=new RouteChoiceReport {Table=choice.Table,Key=choice.Key[..end]+".description",Variables=choice.Variables};
        string eventId=choice.Key.Split('.')[0];
        // These events declare fixed option values. Other events can roll new
        // values each round, so only recorded variables are safe for them.
        if(choice.Table=="events" && eventId is ("TINKER_TIME" or "POTION_COURIER") && RoomModel("EVENT."+eventId) is EventModel model)
            return DescriptionText(GameLabels.Choice(description,loc=> {
                loc.Add("energyPrefix","colorless");
                model.DynamicVars.AddTo(loc);
            },false));
        return EventText(description);
    }

    private static string EventRelic(RouteChoiceReport choice)
    {
        int start=choice.Key.LastIndexOf(".options.",StringComparison.Ordinal);
        if(start<0)return "";
        string key=choice.Key[(start+9)..].Split('.')[0];
        if(key.EndsWith("_LOCKED",StringComparison.Ordinal))key=key[..^7];
        return RoomModel("RELIC."+key) is RelicModel relic?relic.Id.ToString():"";
    }

    private static string AncientRelicId(RouteChoiceReport choice)
    {
        // Old ancient history keeps the title and can use an event option key
        // rather than a relic localization key.
        foreach(string part in choice.Key.Split('.').Reverse())
            if(RoomModel("RELIC."+part) is RelicModel relic)return relic.Id.ToString();
        string title=RoomChoiceName(choice);
        if(title.Length==0)return "";
        var matches=ModelDb.AllRelics.Where(r=>r.Title.Exists() &&
            StringHelper.StripBbCode(r.Title.GetFormattedText())==title).Take(2).ToList();
        return matches.Count==1?matches[0].Id.ToString():"";
    }

    internal static List<RouteEventPage> RoomOptions(RouteNavigation.RouteStop stop,RoutePlayerReport player)
    {
        var room=stop.Room;
        if(room.RoomType=="RestSite" && room.RestOptions.GetValueOrDefault(player.PlayerId) is {Count:>0} rest)
            return [new(rest)];
        var pages=room.RoomType=="Event"?room.EventPages.GetValueOrDefault(player.PlayerId):null;
        if(pages?.Any(p=>p.Options.Count>0)==true)
            return pages;
        var legacyChoices=player.Choices.Where(c=>room.RoomType=="RestSite"?c.Kind=="RestSite":
            room.RoomType=="Event" && c.Kind is "Ancient" or "Event").ToList();
        if(room.RoomType=="Event" && stop.Node.Rooms.Count(r=>r.RoomType=="Event")>1)
        {
            int dot=room.ModelId.IndexOf('.');
            if(dot<0)return pages??[];
            string prefix=room.ModelId[(dot+1)..]+".";
            legacyChoices=legacyChoices.Where(c=>c.Key.StartsWith(prefix,StringComparison.Ordinal)).ToList();
        }
        bool ancient=legacyChoices.Any(c=>c.Kind=="Ancient");
        if(pages is {Count:>0} && !ancient)return pages;
        if(ancient)legacyChoices=legacyChoices.Where(c=>c.Kind=="Ancient").ToList();
        var legacy=legacyChoices
            .Select(c=>
            {
                string option=c.Kind=="RestSite"?c.Key.Split('.')[0]:"";
                string relic=c.Kind=="Ancient" || c.Table=="relics"?AncientRelicId(c):"";
                return new RouteEventOption(c,c.Key.Contains("_LOCKED.",StringComparison.Ordinal),c.Chosen)
                {
                    OptionId=option.StartsWith("OPTION_",StringComparison.Ordinal)?option[7..]:option,
                    IconPath=option.Length>0?"images/ui/rest_site/"+option.ToLowerInvariant()+".png":"",
                    RelicId=relic
                };
            }).ToList();
        if(ancient)return pages is {Count:>0}?[new(legacy),pages[^1]]:[new(legacy)];
        if(legacy.Count==0)return [];
        if(legacy.Count==1 && LegacyRelicOptions(room.ModelId,legacy[0]) is {Count:>0} known)
            return [new(known)];
        if(room.ModelId=="EVENT.SLIPPERY_BRIDGE")
            return legacy.Select((option,index)=>
            {
                // Native history can serialize the final dynamic values for every choice.
                var title=option.Title;
                var label=new RouteChoiceReport {Kind=title.Kind,Table=title.Table,Key=title.Key,Text=title.Text,Chosen=title.Chosen};
                string? previous=index>0?legacy[index-1].Title.Key.Split('.').Reverse().Skip(1).FirstOrDefault():null;
                return new RouteEventPage([option with {Title=label}])
                {
                    Description=previous?.StartsWith("HOLD_ON_",StringComparison.Ordinal)==true?new()
                        {Table="events",Key="SLIPPERY_BRIDGE.pages."+previous+".description"}:null
                };
            }).ToList();
        return room.RoomType=="Event" && legacyChoices.All(c=>c.Kind=="Event")
            ?legacy.Select(o=>new RouteEventPage([o])).ToList():[new(legacy)];
    }

    private static List<RouteEventOption> LegacyRelicOptions(string eventId,RouteEventOption recorded)
    {
        string[] keys=eventId switch
        {
            "EVENT.HUNGRY_FOR_MUSHROOMS"=>["BIG_MUSHROOM","FRAGRANT_MUSHROOM"],
            "EVENT.TEA_MASTER"=>["BONE_TEA","EMBER_TEA","TEA_OF_DISCOURTESY"],
            _=>[]
        };
        if(keys.Length==0)return [];
        string prefix=eventId[6..]+".pages.INITIAL.options.";
        if(!keys.Any(key=>recorded.Title.Key==prefix+key+".title"))return [];
        return keys.Select(key=>
        {
            string title=prefix+key+".title";
            return recorded.Title.Key==title?recorded:new RouteEventOption(new() {Kind="Event",Table="events",Key=title,Chosen=false},false,false)
                {AvailabilityUnknown=eventId=="EVENT.TEA_MASTER" && key!="TEA_OF_DISCOURTESY"};
        }).ToList();
    }

    private void DrawRoomOptions(VBoxContainer host,RouteNavigation.RouteStop stop,List<RouteEventPage> pages,List<RouteRewardReport> rewards,
        List<KeyValuePair<string,List<RouteRestAction>>> actions,string actor,float available,string character,List<PlayerReport> players)
    {
        float width=OverviewPage.RewardTileWidth(available);
        var pendingChoices=stop.Room.CardChoices.Where(c=>c.PlayerId==actor && c.Candidates.Count>0 &&
            c.Source.StartsWith("RELIC.",StringComparison.Ordinal)).ToList();
        foreach(var page in pages)
        {
            var group=host;
            if(stop.Room.RoomType=="Event")
            {
                group=new VBoxContainer();
                group.AddThemeConstantOverride("separation",6);
                host.AddChild(group);
                host.AddThemeConstantOverride("separation",14);
            }
            var outcomes=RouteRewards.TakePageRewards(rewards,page.Results);
            var optionRewards=page.Results.Count>0?outcomes:rewards;
            string narrative=EventText(page.Description);
            if(narrative.Length==0)
                narrative=page.Options.Select(o=>DerivedEventText(o.Title,true)).LastOrDefault(t=>t.Length>0)??"";
            if(narrative.Length>0)Text(group,narrative);
            var shelf=OverviewPage.RewardShelf(group,"RoomChoiceTiles");
            shelf.Visible=page.Options.Count>0;
            bool settled=page.Options.Any(o=>o.Selected);
            foreach(var option in page.Options)
            {
                string title=RoomChoiceName(option.Title),id=option.RelicId;
                string knownCard=LegacyOptionCard(stop.Room.ModelId,option.OptionId.Length>0?option.OptionId:option.Title.Key);
                string cardId=option.CardId.Length>0?option.CardId:knownCard;
                DeckCardSnapshot? face=option.Card??(cardId.Length>0?new() {CardId=cardId}:null);
                bool claimedCard=false;
                // Bugslayer grants the exact card previewed by the selected option.
                // Use that tile for its recorded acquisition as well.
                if(option.Selected && stop.Room.ModelId=="EVENT.BUGSLAYER" && knownCard.Length>0)
                    claimedCard=TakeOptionCard(optionRewards,knownCard,out face);
                if(id.Length==0 && stop.Node.MapType=="Ancient")id=AncientRelicId(option.Title);
                if(id.Length==0 && stop.Room.RoomType=="Event")id=EventRelic(option.Title);
                var expected=option.Selected?RouteRewardStatus.Claimed:RouteRewardStatus.Skipped;
                int matching=settled && !option.Locked?optionRewards.FindIndex(r=>r.Kind=="RelicReward" && r.Status==expected &&
                    (id.Length>0?r.ModelId==id:Name(r.ModelId)==title)):-1;
                if(matching>=0)
                {
                    id=optionRewards[matching].ModelId;
                    optionRewards.RemoveAt(matching);
                }
                var icon=id.Length>0?ItemTexture("relic",id,character):
                    option.IconPath.Length>0?UiTexture(option.IconPath.StartsWith("res://",StringComparison.Ordinal)?
                        option.IconPath[6..]:option.IconPath):null;
                string status=claimedCard?ModText.Get("rewards.cardGained"):
                    matching>=0 && option.Selected?ModText.Get("rewards.claimed"):option.Selected?ModText.Get("room.optionChosen"):
                option.Locked?ModText.Get("room.optionLocked"):option.AvailabilityUnknown?ModText.Get("room.optionAvailabilityUnknown"):
                settled?ModText.Get("rewards.skipped"):"";
                string note="";
                var healing=option.Selected && option.OptionId=="MEND"?actions.Where(a=>a.Key==actor).SelectMany(a=>a.Value)
                    .Where(a=>a.OptionId=="MEND").SelectMany(a=>a.Healing).ToList():null;
                if(healing is {Count:0})note=ModText.Get("room.restRecipientUnknown");
                bool showCard=id.Length==0 && face!=null;
                string description=EventText(option.Description);
                if(description.Length==0 && stop.Room.RoomType=="Event")description=DerivedEventText(option.Title,false);
                // A relic tile shows the item's rules on hover. Event-specific
                // terms (for example a tea's price) still belong to the choice.
                if(id.Length>0 && (option.Title.Table=="relics" || option.Description?.Table=="relics" ||
                    description==ItemDescription(id,eventOption:true) || description==ItemDescription(id)))description="";
                note=string.Join("\n",new[]{showCard?title:"",description,note}.Where(value=>value.Length>0));
                bool textOption=stop.Room.RoomType=="Event" && !showCard && icon==null;
                Button? toggle=null;
                if(option.Selected && id.Length>0 && pendingChoices.Any(c=>c.Source==id))
                {
                    var state=overlay.Navigation.RoomFolds();
                    string key="choices:"+stop.Id+":"+actor+":"+id;
                    toggle=new Button {Name="ToggleCardChoices",ToggleMode=true};
                    toggle.SetPressedNoSignal(state.GetValueOrDefault(key));
                    toggle.Toggled+=expanded=>{state[key]=expanded;overlay.refreshRequested=true;};
                    foreach(var choice in pendingChoices.Where(c=>c.Source==id).ToList())
                    {
                        if(toggle.ButtonPressed)CardDetails.DrawCardChoice(group,choice);
                        pendingChoices.Remove(choice);
                    }
                }
                var tile=DrawOffer(shelf,new ShopOffer {Slot=shelf.GetChildCount().ToString(),Kind=showCard?"card":"choice",Name=title,
                        ModelId=showCard?face!.CardId:id,UpgradeLevel=showCard?face!.UpgradeLevel:0,Card=showCard?face:null},
                    textOption?Math.Min(235,available):width,option.Selected,
                    showPrice:false,status:status,icon:icon,note:note,character:character,textOption:textOption,
                    provider:option.SourceRelic.Length>0?new(option.SourceRelic,option.SourcePlayer,stop.Room.RoomType=="Event"?"eventOption":"restOption"):null,
                    tileAction:toggle);
                if(healing!=null)foreach(var heal in healing)DrawRestHealing(tile,actor,heal,players,inOption:true);
            }
            OverviewPage.DrawRouteRewards(group,outcomes,available,character:character);
            for(int i=0;i<page.Results.Count;i++)
                if(RouteRewards.RewardKind(page.Results[i].Kind).Length==0)DrawRoomResult(group,page.Results[i],i);
        }
    }

    private static string LegacyOptionCard(string room,string key)
    {
        if(room=="EVENT.THE_LANTERN_KEY" && key.StartsWith("THE_LANTERN_KEY.pages.INITIAL.options.",StringComparison.Ordinal))
            return "CARD.LANTERN_KEY";
        return room=="EVENT.BUGSLAYER"?key.Replace(".title","",StringComparison.Ordinal) switch
        {
            "BUGSLAYER.pages.INITIAL.options.EXTERMINATION"=>"CARD.EXTERMINATE",
            "BUGSLAYER.pages.INITIAL.options.SQUASH"=>"CARD.SQUASH",
            _=>""
        }:"";
    }

    private static bool TakeOptionCard(List<RouteRewardReport> rewards,string id,out DeckCardSnapshot face)
    {
        face=new() {CardId=id};
        for(int i=0;i<rewards.Count;i++)
        {
            var reward=rewards[i];
            if(!reward.Recovered || reward.Kind!="CardReward" || reward.Rounds.Count!=1)continue;
            var round=reward.Rounds[0];
            int picked=round.Cards.FindIndex(c=>c.Selected && c.Face.CardId==id);
            if(picked<0)continue;
            face=round.Cards[picked].Face;
            var rest=round.Cards.ToList();
            rest.RemoveAt(picked);
            if(rest.Count==0)rewards.RemoveAt(i);
            else rewards[i]=reward with {Rounds=[round with {Cards=rest}]};
            return true;
        }
        return false;
    }

    private void DrawRestHealing(Container host,string actor,RouteRestHeal heal,List<PlayerReport> players,bool inOption=false)
    {
        string giver=RoomPlayerName(players,actor),recipient=RoomPlayerName(players,heal.RecipientId);
        var row=new ReportDetailRow(host,actor==heal.RecipientId || inOption?recipient:giver+" → "+recipient,
            overlay.CharacterPortrait(players.Find(p=>p.Id==heal.RecipientId)?.CharacterId??""),compact:true);
        string hint=actor==heal.RecipientId?ModText.Get("room.restHealSelf",giver,heal.Amount):
            ModText.Get("room.restHeal",giver,recipient,heal.Amount);
        CardDetails.AddMetricBadges(row.Metrics,[("heal",MetricName("heal"),N(heal.Amount))],[],actor,nodeName:"RestHeal",explanation:hint);
    }

    private void DrawRestActions(VBoxContainer host,
        List<KeyValuePair<string,List<RouteRestAction>>> actions,string visitor,List<PlayerReport> players,float available,
        RouteNavigation.RouteStop stop,bool projected,bool showAllHealing,bool ownMendShown)
    {
        float width=OverviewPage.RewardTileWidth(available);
        foreach(var (actor,records) in actions)
        foreach(var action in records)
        {
            foreach(var heal in action.Healing.Where(h=>!(ownMendShown && actor==visitor && action.OptionId=="MEND") &&
                (showAllHealing || actor==visitor || h.RecipientId==visitor)))
                DrawRestHealing(host,actor,heal,players);
            if(actor!=visitor || action.Cards.Count==0)continue;
            foreach(var chosen in action.Cards.Where(c=>c.After!=null))
                overlay.Contribution.DrawSmith(host,actor,stop.Node.Floor,chosen,false,stop.Room);
            if(projected)continue;
            Text(host,ModText.Get("room.restUpgradeChoices"));
            var shelf=OverviewPage.RewardShelf(host,"RestUpgradeCards");
            foreach(var card in action.Cards)
            {
                var face=card.After??card.Before;
                DrawOffer(shelf,new ShopOffer {Slot=shelf.GetChildCount().ToString(),Kind="card",ModelId=face.CardId,
                    Name=face.Name,UpgradeLevel=face.UpgradeLevel,Card=face},width,card.After!=null,
                    showPrice:false,status:card.After==null?ModText.Get("room.restUpgradeAvailable"):
                        ModText.Get("room.restUpgradeApplied",card.Before.UpgradeLevel,face.UpgradeLevel));
            }
        }
    }

    private static void DrawRoomResult(VBoxContainer host,RouteResultReport result,int index)
    {
        string model=result.ModelId.Length==0?"":Name(result.ModelId);
        if(result.UpgradeLevel>0)model+="+"+(result.UpgradeLevel>1?result.UpgradeLevel.ToString():"");
        string related=result.RelatedId.Length>0?Name(result.RelatedId):"";
        string? native=GameLabels.HistoryResult(result,model,related);
        if(related.Length>0)model+="  →  "+related;
        string amount=model.Length==0?result.Amount.ToString():model+(result.Amount>1?" ×"+result.Amount:"");
        Texture2D? image=result.ModelId.Length>0?ItemTexture("",result.ModelId):result.Kind.Contains("Gold")
            ?ShopGoldTexture()
            :result.Kind switch
            {
                "HpHealed"=>ReportIcons.Health("heal"),
                "DamageTaken"=>ReportIcons.Health("loss"),
                "MaxHpGained"=>ReportIcons.Health("maxHpGained"),
                "MaxHpLost"=>ReportIcons.Health("maxHpLost"),
                _=>result.Kind.Contains("Hp")?HealthIcon():null
            };
        RoomLine(host,"RoomResult_"+index,native??ResultTitle(result.Kind)+"    "+amount,image,result.Kind=="CardsSkipped");
    }

    internal static void RoomLine(VBoxContainer host,string name,string text,Texture2D? texture,bool subtle=false)
    {
        var row=new HBoxContainer {Name=name};
        row.AddThemeConstantOverride("separation",12);
        host.AddChild(row);
        if(texture!=null)row.AddChild(RoomImage("Icon",texture,new Vector2(36,36)));
        Text(row,text,subtle);
    }

    internal static Texture2D? RestArt(string actId)
    {
        try
        {
            if(RoomModel(actId) is ActModel act)
            {
                string biome=act.Id.Entry.ToLowerInvariant();
                var image=UiTexture("images/rooms/rest_sites/"+biome+"/"+biome+"_rest_site_bg.png");
                if(image!=null)return image;
                // A custom act can supply a different background scene. Read only its
                // backdrop resource, without entering the scene or starting its scripts.
                if(ResourceLoader.Exists(act.RestSiteBackgroundPath))
                {
                    var state=GD.Load<PackedScene>(act.RestSiteBackgroundPath)?.GetState();
                    for(int i=0;state!=null && i<state.GetNodeCount();i++)
                    {
                        string name=state.GetNodeName(i).ToString();
                        if(!name.Contains("background",StringComparison.OrdinalIgnoreCase) &&
                            !name.EndsWith("bg",StringComparison.OrdinalIgnoreCase))continue;
                        for(int j=0;j<state.GetNodePropertyCount(i);j++)
                            if(state.GetNodePropertyName(i,j)=="texture" &&
                                state.GetNodePropertyValue(i,j).AsGodotObject() is Texture2D texture)return texture;
                    }
                }
            }
        }
        catch(Exception e){ GD.PushWarning("[CombatStatistics] Rest site artwork: "+e.Message); }
        return UiTexture("images/ui/run_history/rest_site.png");
    }
}
