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

internal sealed partial class AccoladesPage(CombatReportOverlay overlay)
{
    internal void ResetReport()
    {
        awardCategory="cards";
        focusedSeries=null;
    }

    private ReportAccolades? accolades;
    private BattleReport[] accoladeRange=[];
    private (int Floor,RouteRoomReport Room)[] accoladeRooms=[];
    private (string Owner,long Revision,long RouteRevision,bool Finished) accoladeContext;
    internal string awardCategory="cards";

    internal string? focusedSeries;
    private readonly Dictionary<string,ReportAccolades> otherOwners=new();
    internal readonly HBoxContainer soloAwardHost=new() {Name="SoloAccolade",Visible=false};
    internal bool AwardsEnabled=>overlay.preferences.CardAccolades || overlay.preferences.PlayerAccolades ||
        overlay.preferences.PairAccolades || overlay.preferences.RelicAccolades;

    internal void PrepareAccolades(List<BattleReport> range,bool missing)
    {
        overlay.deck!.Awards=null;
        if(!overlay.preferences.CardAccolades)overlay.deck.ClearAwardFilter();
        if(overlay.selectedPlayer is not {} owner || range.Any(b=>!b.Completed) || !AwardsEnabled)
        {
            otherOwners.Clear();

            accolades=null;
            accoladeRange=[];
            accoladeRooms=[];
            return;
        }
        var outcome=overlay.History.viewedArchive==null?ModRuntime.Outcome:
            overlay.History.viewedArchive.Outcome!=RunOutcome.Unknown?overlay.History.viewedArchive.Outcome:overlay.History.viewedInfo?.Outcome??RunOutcome.Unknown;
        bool finished=overlay.scope==Scope.Run && !missing && outcome!=RunOutcome.Unknown;
        var context=(owner,overlay.History.viewedArchive==null?ModRuntime.Revision:0L,overlay.History.viewedArchive==null?ModRuntime.RouteRevision:0L,finished);
        var rooms=overlay.Route.scopedStops.DistinctBy(s=>s.Room).Select(s=>(s.Node.Floor,s.Room)).ToArray();
        if(accolades==null || context!=accoladeContext || !range.SequenceEqual(accoladeRange) || !rooms.SequenceEqual(accoladeRooms))
        {
            otherOwners.Clear();
            accoladeContext=context;
            accoladeRange=range.ToArray();
            accoladeRooms=rooms;
            accolades=new(overlay.reports,owner,range,overlay.History.viewedRoute??ModRuntime.Route,rooms,finished);
        }
        if(overlay.preferences.CardAccolades && overlay.page==Page.Deck && range.Count>0)
            overlay.deck.Awards=row=>VisibleAwards(accolades.ForCard(row));
    }

    private static bool Playful(string code)=>code is "C10" or "C17" or "C21" or "C22" or "S05" or "S06" or "S07"
        or "S12" or "S13" or "P01" or "P02" or "P05" or "P06" or "P19" or "F13" or "F15" or "F16";

    private IEnumerable<Accolade> AllowedAwards(IEnumerable<Accolade> records)=>
        records.Where(a=>overlay.preferences.PlayfulAccolades || !Playful(a.Code));

    private List<Accolade> VisibleAwards(IEnumerable<Accolade> records)=>
        ReportAccolades.Highlights(AllowedAwards(records)).ToList();

    private static string AwardText(Accolade a,string suffix="")
    {
        string key="accolade."+a.Code+suffix;
        if(a.Code is "F04" or "F05")return ModText.Get(key,GameLabels.Osty);
        return suffix==".flavor"?ModText.Get(key,N(a.Amount)):ModText.Get(key);
    }
    private static string AwardName(Accolade a)=>AwardText(a);
    private static string AwardMetric(Accolade award)=>award.Code switch
    {
        "T13"=>ModText.Get("team.bonusDamage"),
        "S15"=>ModText.Get("accolade.metric.netHeal"),
        "F12" or "F15"=>ModText.Get("accolade.metric.shopSpend"),
        "T07" or "D05" or "C07" or "R02"=>ModText.Get("accolade.metric.supplied"),
        "S05"=>ModText.Get("accolade.metric.shield"),
        "T08"=>ModText.Get("accolade.metric.aidDraw"),
        "D07" or "D10" or "T10"=>ModText.Get("accolade.metric.deliver"),
        "D06" or "T06"=>ModText.Get("accolade.metric.teamHeal"),
        "D04" or "T04" or "C15"=>ModText.Get("accolade.metric.prevent"),
        _=>AwardMetricName(award.Metric)
    };
    internal static string AwardMetricName(string metric)=>metric switch
    {
        "powers" or "targets" or "kills" or "hits" or "fights" or "turns" or "growth" or "changes" or
        "damageShare" or "teammates" or "revives" or "effects" or "hp" or "potions" or "gold"
            => ModText.Get("accolade.metric."+metric),
        "orbs"=>GameLabels.OrbsChanneled,
        "hpLost"=>ModText.Get("chart.hpLost"),
        "personalContribution"=>OverviewPage.PersonalContributionName,
        "blockAbsorbed"=>GameLabels.BlockAbsorbed,
        "blockGained"=>GameLabels.Block,
        _=>MetricName(metric)
    };
    private static string AwardIcon(string metric)=>metric switch
    {
        "powers"=>"typePower","hits"=>"hitCount","orbs"=>OrbChannels.Kind,
        "turns"=>"rounds","fights"=>"rooms","hpLost"=>"selfHpLoss","potions"=>"potion",
        _=>metric
    };
    private static string AwardValue(Accolade a)=>a.Metric switch
    {
        "fights" when a.Code=="R09"=>ModText.Get("accolade.activeFights",a.Active,a.Held),
        "fights" when a.Code=="C08"=>ModText.Get("accolade.consecutiveFights",N(a.Amount)),
        "growth"=>"×"+N(a.Amount),"damageShare"=>N(a.Amount)+"%",
        _=>a.Reverse is decimal other?N(a.Amount)+" ⇄ "+N(other):N(a.Amount)
    };
    private string PeerLabel(Accolade a)
    {
        if(a.Peer.Length==0 || a.Battle==null)return "";
        string peer=RoomPage.RoomPlayerName(a.Battle.Players,a.Peer);
        string sign=a.Code is "D01" or "D02" or "D07" or "D09" or "D10"?"↔":a.Incoming?"←":"→";
        return sign+" "+peer;
    }
    private static string AwardRule(Accolade a)
    {
        string key="accolade."+a.Code+".rule";
        return a.Code switch
        {
            "C07" or "C23" or "C24" or "C25" or "C26" or "P12" or "P16" or "T07" or "D05" or "R02"
                =>ModText.Get(key,GameLabels.Energy),
            "C04" or "C15" or "C17" or "S01" or "S02" or "S03" or "S04" or "S05" or "S13" or
            "T04" or "T11" or "D08" or "R03" or "R10"=>ModText.Get(key,GameLabels.Block),
            "F12" or "F14" or "F15" or "R05"=>ModText.Get(key,GameLabels.Gold),
            "F01"=>ModText.Get(key,GameLabels.Poison),
            "F02" or "F03"=>ModText.Get(key,GameLabels.Doom),
            "F04"=>ModText.Get(key,GameLabels.Summon),
            "F05"=>ModText.Get(key,GameLabels.Summon,GameLabels.Osty),
            "F06"=>ModText.Get(key,GameLabels.Channel,GameLabels.OrbNoun),
            "F07"=>ModText.Get(key,EffectName("ORB.LIGHTNING_ORB")),
            "F08"=>ModText.Get(key,EffectName("ORB.FROST_ORB"),GameLabels.Block),
            "F09"=>ModText.Get(key,GameLabels.Stars),
            "F10"=>ModText.Get(key,GameLabels.Forge),
            "T05"=>ModText.Get(key,GameLabels.Weak),
            _=>ModText.Get(key)
        };
    }
    private static string AwardCount(Accolade a)=>ModText.Get(
        a.Code[0]=='C' && a.Occurrences>a.Fights?"accolade.activations":"accolade.fights",a.Fights,a.Occurrences);

    private static string AwardResult(Accolade a)
    {
        if(a.Attendance)return AwardValue(a);
        if(a.Energy is {} energy)return ModText.Get("accolade.start",N(a.Amount),N(energy));
        string value=AwardValue(a);
        if(a.Total.HasValue)value+=" / "+N(a.Total.Value);
        string line=AwardMetric(a)+"  "+value;
        if(a.Absorbed is {} saved)line+="\n"+AbsorbedName(a)+"  "+N(saved);
        if(a.Prevented is {} prevented)line+="\n"+TeamPage.SupportName("equivalentBlock")+"  "+N(prevented);
        if(a.Percent.HasValue)line+="  ("+N(a.Percent.Value)+"%)";
        return line;
    }

    internal void AwardHint(Control target,Accolade a,bool signature=false,string? ownerName=null)
    {
        var lines=new List<string>();
        if(a.Peer.Length>0 && a.Battle!=null && overlay.selectedPlayer is {} id)
            lines.Add(RoomPage.RoomPlayerName(a.Battle.Players,id)+" "+PeerLabel(a));
        if(a.Held>0 && !a.Attendance)lines.Add(ModText.Get("accolade.held",a.Held,a.Active));
        if(!signature && a.PayoutRounds>0)lines.Add(ModText.Get("accolade.payoutRounds",a.PayoutRounds));
        if(!signature && a.Fights>0 && (overlay.Route.AggregateRange && a.Fights>1 || a.Code[0]=='C' && a.Occurrences>1))
            lines.Add(AwardCount(a));
        if(!signature)
        {
            if(a.Battle!=null)lines.Add(BattleLabel(a.Battle));
            else if(a.Floor.HasValue)lines.Add(RouteNavigation.FloorText(a.Floor.Value));
            if(a.Round>0)lines.Add(ModText.Get("damage.round",a.Round));
        }
        string title=string.IsNullOrEmpty(ownerName)?AwardName(a):ownerName+"  "+AwardName(a);
        ReportHints.SetResult(target,title,signature?AwardCount(a):AwardResult(a),
            string.Join("\n",lines),signature?"":AwardText(a,".flavor"),AwardRule(a));
    }

    internal Button AwardBadge(List<Accolade> items,Action? open,int width,bool signature=false,string? ownerName=null)
    {
        var award=items[0];
        var (symbol,tone)=award.Code switch
        {
            "C02"=>("donkey",ReportPalette.Accent),
            "C10" or "P01" or "P05" or "P19"=>("moon",ReportPalette.Muted),
            "C04" or "C15" or "R03" or "R10"=>("shield",ReportPalette.BlockFill),
            "C23" or "C26" or "C07" or "T07" or "R02"=>("bolt",ReportPalette.Sale),
            "C24" or "C25"=>("medal",ReportPalette.Sale),
            _=>award.Code[0] switch
            {
                'S'=>("shield",ReportPalette.BlockFill),
                'D' or 'T'=>("duo",ReportPalette.Sale),
                'O'=>("bolt",ReportPalette.Damage),
                'C'=>("crown",ReportPalette.Accent),
                _=>("medal",ReportPalette.Accent)
            }
        };
        bool small=width<=34;
        string label=AwardName(award);
        var badge=ActionButton(small?"":label,open);
        badge.Name="Award_"+award.Code;
        badge.AccessibilityName=label;
        badge.Icon=ReportIcons.Line(symbol);
        badge.ExpandIcon=true;
        badge.IconAlignment=small?HorizontalAlignment.Center:HorizontalAlignment.Left;
        badge.AddThemeConstantOverride("icon_max_width",18);
        badge.AddThemeConstantOverride("h_separation",4);
        badge.AddThemeFontSizeOverride("font_size",16);
        badge.ClipText=true;
        badge.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
        var ink=tone.Lerp(ReportPalette.Ink,.32f);
        float textWidth=overlay.panel.GetThemeFont("font").GetStringSize(label,fontSize:16).X;
        badge.CustomMinimumSize=new(small?width:Math.Min(width,MathF.Ceiling(textWidth)+42),28);
        badge.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        badge.SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin;
        foreach(string state in new[]{"normal","hover","pressed","focus"})
        {
            var plate=Plate(ReportPalette.Paper.Lerp(tone,(state=="normal" || open==null)?.12f:.25f),
                ReportPalette.Rule.Lerp(tone,.62f),8);
            plate.ContentMarginTop=plate.ContentMarginBottom=2;
            plate.ContentMarginLeft=plate.ContentMarginRight=small?4:7;
            badge.AddThemeStyleboxOverride(state,plate);
            badge.AddThemeColorOverride("icon_"+state+"_color",ink);
            badge.AddThemeColorOverride(state=="normal"?"font_color":"font_"+state+"_color",ReportPalette.Ink);
        }
        if(open==null)badge.FocusMode=Control.FocusModeEnum.None;
        else badge.MouseDefaultCursorShape=Control.CursorShape.PointingHand;
        AwardHint(badge,award,signature,ownerName);
        return badge;
    }

    internal Accolade? PlayerSignature(string owner,char? category=null)
    {
        if(!overlay.preferences.PlayerAccolades || accolades==null || overlay.page==Page.Acts)return null;
        var results=accolades;
        if(owner!=overlay.selectedPlayer && !otherOwners.TryGetValue(owner,out results))
            otherOwners[owner]=results=new(overlay.reports,owner,accoladeRange,overlay.History.viewedRoute??ModRuntime.Route,
                accoladeRooms,accoladeContext.Finished);
        return ReportAccolades.Signature(AllowedAwards(results.Players),overlay.Route.AggregateRange,category);
    }

    internal Button? PlayerBadge(string owner,int width,char? category=null)
    {
        var title=PlayerSignature(owner,category);
        return title==null?null:SignatureButton(owner,title,width);
    }

    internal Button SignatureButton(string owner,Accolade title,int width)=>AwardBadge([title],()=>
    {
        overlay.Navigation.RememberReport();
        if(owner!=overlay.selectedPlayer)overlay.Navigation.SelectPlayer(owner);
        awardCategory="players";
        focusedSeries=overlay.Route.AggregateRange?ReportAccolades.Series(title.Code):null;
        if(focusedSeries!=null)overlay.Navigation.RoomFolds()["awards.history."+focusedSeries]=true;
        overlay.Navigation.SetPage(Page.Accolades);
    },width,overlay.Route.AggregateRange,overlay.headerMembers.FirstOrDefault(p=>p.Id==owner)?.Name);

    internal Button? RelicBadge(string id,Action? select=null)
    {
        if(!overlay.preferences.RelicAccolades || accolades==null || !accolades.Relics.TryGetValue(id,out var awards))return null;
        var items=VisibleAwards(awards.Where(a=>!a.Attendance));
        return items.Count==0?null:AwardBadge(items,select,select==null?210:overlay.ReportWidth<1300?32:135);
    }

    internal Control? SourceBadge(ContributionPage.ContributionSource source,Action? select=null)
    {
        if(source.Card==null)return RelicBadge(source.Source.Id,select);
        if(!overlay.preferences.CardAccolades || accolades==null)return null;
        var items=VisibleAwards(accolades.ForCard(source.Card.Row).Where(a=>!a.Attendance));
        if(items.Count==0)return null;
        if(select!=null)return AwardBadge(items,select,overlay.ReportWidth<1450?32:136);
        var a=items[0];
        Action? action=a.Code is "C01" or "C03" or "C04" or "C05" or "C06" or "C07" or "C09" or "C12"
            or "C13" or "C14" or "C17" || a.ResourcePlay?()=>ShowAwardDetail(source,a):null;
        return AwardBadge([a],action,220);
    }


    internal void DrawAccoladesPage(VBoxContainer host,List<BattleReport> range,List<PlayerReport> roster)
    {
        if(accolades==null || overlay.selectedPlayer is not {} owner)
        {
            Text(host,ModText.Get(range.Any(b=>!b.Completed)?"accolade.pending":"accolade.empty"),true);
            return;
        }

        var results=accolades;
        var cards=overlay.preferences.CardAccolades?results.Cards.SelectMany(c=>AllowedAwards(c.Value)
            .GroupBy(a=>a.PlayedLevel??c.Key.Row.UpgradeLevel)
            .Select(g=>(Card:c.Key,Level:g.Key,Items:ReportAccolades.Highlights(g).ToList(),Records:g.ToList()))).ToList():[];
        var relics=overlay.preferences.RelicAccolades?results.Relics.Select(r=>(Id:r.Key,Items:VisibleAwards(r.Value)))
            .Where(r=>r.Items.Count>0).ToList():[];
        var player=overlay.preferences.PlayerAccolades?AllowedAwards(results.Players).ToList():[];
        var pairs=overlay.preferences.PairAccolades?VisibleAwards(results.Pairs):[];
        var tabs=new List<string>();
        if(cards.Count>0)tabs.Add("cards");
        if(player.Count>0)tabs.Add("players");
        if(pairs.Count>0)tabs.Add("pairs");
        if(relics.Count>0)tabs.Add("relics");
        if(tabs.Count==0){Text(host,ModText.Get("accolade.empty"),true);return;}
        var character=roster.Find(p=>p.Id==owner)?.CharacterId??"";
        if(!tabs.Contains(awardCategory))awardCategory=tabs[0];
        var menu=RoomPage.RoomMenu(overlay.Route.SubmenuHost(1220),"AccoladeGroups");
        foreach(string tab in tabs)
            RoomPage.RoomMenuButton(menu,"Accolades_"+tab,tab switch
            {
                "cards"=>ModText.Get("compare.cards"),"players"=>ModText.Get("compare.players"),
                "pairs"=>ModText.Get("accolade.duos"),_=>overlay.Navigation.PageName(Page.Relics)
            },tab==awardCategory,()=>
            {
                awardCategory=tab;
                focusedSeries=null;
                overlay.resetScroll=overlay.refreshRequested=true;
            });

        switch(awardCategory)
        {
            case "players":
                DrawPlayerAccolades(host,range,player,character);
                break;
            case "pairs":
                DrawAccoladeList(host,range,pairs,character);
                break;
            case "cards":
                foreach(var (card,level,awards,records) in cards.OrderBy(c=>c.Items[0].Attendance).ThenByDescending(c=>c.Items[0].Battle==null)
                    .ThenByDescending(c=>c.Items[0].Fights).ThenByDescending(c=>c.Items[0].ResourcePlay))
                {
                    var row=card.Row;
                    var evidence=records.FirstOrDefault(a=>a.Play.Length>0 && a.Battle!=null);
                    var original=evidence?.Battle?.Plays.Find(p=>p.PlayerId==owner && p.Id==evidence.Play);
                    var source=ContributionPage.CardSource(owner,card);
                    string title=level==row.UpgradeLevel?overlay.Contribution.ContributionName(range,source):
                        UtilityCardName(original?.Card,row.CardId,level);
                    AwardLink(host,title,RecordedCardArt(original?.Card??row,row.CardId),awards,range,
                        ()=>overlay.DeckLinks.FocusContributionCard(card,Page.Contributions),records,
                        $"award.card.{owner}.{level}.{ContributionPage.PlayDetailKey(source,Page.Contributions)}");
                }
                break;
            case "relics":
                foreach(var (id,awards) in relics.OrderBy(r=>r.Items[0].Attendance))
                    AwardLink(host,Display(range,owner,id),overlay.SourceIcon(id,true,character),awards,range,
                        ()=>overlay.Relic.OpenRelicDetails(owner,id));
                break;
        }
    }


    private void AwardLink(Container list,string name,Texture2D? icon,List<Accolade> awards,List<BattleReport> range,Action open,
        List<Accolade>? records=null,string key="")
    {
        var link=new ReportSelectionRow(name+"  "+string.Join(", ",awards.Select(AwardName)),false,false,open,horizontalPadding:8);
        var badges=new VBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        bool stack=overlay.ReportWidth<900;
        link.AddTitle(name,icon,iconSize:new(44,36),belowTitle:stack?badges:null);
        if(!stack)link.Content.AddChild(badges);
        ReportHints.Set(link.Action,name);
        Button? history=null;
        foreach(var award in awards)
        {
            var line=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
            badges.AddChild(line);
            var detail=records==null || !overlay.Route.AggregateRange?open:AwardOpen(award)??open;
            line.AddChild(AwardBadge([award],detail,overlay.ReportWidth<1100?150:205));
            if(award.Peer.Length>0 && award.Battle is {} battle)
            {
                var peer=battle.Players.Find(p=>p.Id==award.Peer);
                if(peer!=null && overlay.CharacterPortrait(peer.CharacterId) is {} face)
                {
                    var portrait=RoomPage.RoomImage("AwardRecipient",face,new(28,28));
                    line.AddChild(portrait);
                    AwardHint(portrait,award);
                }
                else line.AddChild(ReportNote(PeerLabel(award)));
            }
            line.AddChild(new Control {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,MouseFilter=Control.MouseFilterEnum.Ignore});
            if(award.PayoutRounds>0 && !stack)
                line.AddChild(ReportNote(ModText.Get(award.Occurrences>1?"accolade.bestRounds":"accolade.payoutRounds",award.PayoutRounds)));
            if(award.Fights>1 || records!=null && award.Fights>0 && award.Occurrences>1)
            {
                if(history==null && records!=null)
                {
                    history=ActionButton(AwardCount(award),clipText:false);
                    history.Flat=true;
                    history.AddThemeFontSizeOverride("font_size",16);
                    history.MouseDefaultCursorShape=Control.CursorShape.PointingHand;
                    ReportHints.Set(history,ModText.Get("accolade.history"));
                    line.AddChild(history);
                }
                else line.AddChild(ReportNote(AwardCount(award)));
            }
            AddAwardValue(line,range,award,detail);
        }
        if(history==null || records==null){list.AddChild(link.Root);return;}
        overlay.Section(list,key,name,body=>
        {
            foreach(var item in records.Where(a=>a.Battle!=null).OrderByDescending(a=>a.Battle!.Floor).ThenBy(a=>a.Round))
            {
                var action=overlay.Route.AggregateRange?AwardOpen(item)??open:open;
                var battle=item.Battle!;
                string when=item.Round>0?ModText.Get("damage.round",item.Round):"";
                if((item.Round==null || item.Code=="C26") && item.Play.Length>0 &&
                    battle.Plays.Find(p=>p.PlayerId==overlay.selectedPlayer && p.Id==item.Play)?.Round is int turn && turn>0)
                    when=ModText.Get("accolade.playedOn",turn);
                var detail=new ReportDetailRow(body,CardEventGroups.Join(overlay.Route.AggregateRange?BattleLabel(battle):"",
                    when,PeerLabel(item)),null,action);
                detail.Metrics.AddChild(AwardBadge([item],action,185));
                if(item.PayoutRounds>0 && !stack)
                    detail.Metrics.AddChild(ReportNote(ModText.Get("accolade.payoutRounds",item.PayoutRounds)));
                AddAwardValue(detail.Metrics,range,item,action);
            }
        },defaultOpen:false,viewState:overlay.Navigation.RoomFolds(),headerRight:link.Root,headerAction:history);
    }


    private static string AbsorbedName(Accolade award)=>award.Code=="D08"?ModText.Get("accolade.metric.prevent"):GameLabels.BlockAbsorbed;

    private void AddAwardValue(Container parent,List<BattleReport> range,Accolade award,Action? open)
    {
        var row=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
        parent.AddChild(row);
        string icon=TeamPage.SupportIconKey(AwardIcon(award.Metric),award.Incoming);
        var metrics=new List<(string,string,string)>{(icon,AwardMetric(award),AwardValue(award))};
        if(award.Absorbed is {} saved)metrics.Add(("blockAbsorbed",AbsorbedName(award),N(saved)));
        if(award.Energy is {} energy)metrics.Add(("energy",ModText.Get("accolade.metric.supplied"),N(energy)));
        if(award.Prevented is {} prevented)metrics.Add(("equivalentBlock",TeamPage.SupportName("equivalentBlock"),N(prevented)));
        CardDetails.AddMetricBadges(row,metrics,range,overlay.selectedPlayer??"",nodeName:"AccoladeValue",configureHint:target=>AwardHint(target,award),open:open);
    }

    private Action? AwardOpen(Accolade a)
    {
        if(a.Battle!=null && overlay.Route.stops.Find(s=>s.BattleId==a.Battle.Id) is {} stop)
            return ()=>
            {
                overlay.Navigation.RememberReport();
                if(!overlay.Route.AggregateRange){overlay.page=Page.Overview;overlay.Navigation.openPlayerStatistics=true;}
                overlay.Route.SelectStop(stop.Id);
                overlay.resetScroll=overlay.refreshRequested=true;
            };
        if(a.Floor is {} floor && a.Code is "F12" or "F15" &&
            overlay.Route.stops.Find(s=>s.Node.Floor==floor && s.Room.Shop!=null) is {} shop)
            return ()=>{overlay.Navigation.RememberReport();overlay.page=Page.Overview;overlay.Route.SelectStop(shop.Id);overlay.resetScroll=overlay.refreshRequested=true;};
        return null;
    }

    private void DrawAccoladeList(Container parent,List<BattleReport> range,List<Accolade> records,string character,bool showFloor=true)
    {
        foreach(var a in records)
        {
            var open=AwardOpen(a);
            var line=new HFlowContainer {Name="Accolade_"+a.Code,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
            line.AddThemeConstantOverride("h_separation",10);
            parent.AddChild(line);

            if(a.Peer.Length>0 && a.Battle!=null)
            {
                var pair=new HBoxContainer();
                line.AddChild(pair);
                if(overlay.CharacterPortrait(character) is {} face)pair.AddChild(RoomPage.RoomImage("Owner",face,new(28,28)));
                var peer=a.Battle.Players.Find(p=>p.Id==a.Peer);
                string detail=PeerLabel(a);
                if(peer!=null && overlay.CharacterPortrait(peer.CharacterId) is {} other)
                {
                    pair.AddChild(HudRankings.HudText(detail[..1],16));
                    pair.AddChild(RoomPage.RoomImage("Peer",other,new(28,28)));
                    pair.AddChild(HudRankings.HudText(RoomPage.RoomPlayerName(a.Battle.Players,a.Peer),16));
                }
                else pair.AddChild(HudRankings.HudText(detail,16));
                AwardHint(pair,a);
            }
            line.AddChild(AwardBadge([a],open,230));
            if(a.Fights>1)line.AddChild(ReportNote(AwardCount(a)));
            if(showFloor && overlay.Route.AggregateRange && (a.Battle?.Floor??a.Floor) is int at)line.AddChild(ReportNote(RouteNavigation.FloorText(at)));
            if(a.Round>0)line.AddChild(ReportNote(ModText.Get("damage.round",a.Round)));
            string measure=a.Code switch
            {
                "O04"=>ModText.Get("accolade.hit"),
                "O05"=>ModText.Get("accolade.playDamage"),
                "O09" or "O10"=>ModText.Get("accolade.roundDamage"),
                "O01" or "O02" or "O03"=>ModText.Get("accolade.fightDamage"),
                _=>AwardMetric(a)
            };
            line.AddChild(ReportNote(measure));
            AddAwardValue(line,range,a,open);

        }
    }

    private void ShowAwardDetail(ContributionPage.ContributionSource source,Accolade a)
    {
        var category=a.Code is "C09" or "C12" or "C13" or "C14"?Page.Damage:ContributionPage.MetricPage(a.Metric);
        overlay.Contribution.SelectAwardDetail(source,category,a);
        overlay.refreshRequested=true;
    }
}
