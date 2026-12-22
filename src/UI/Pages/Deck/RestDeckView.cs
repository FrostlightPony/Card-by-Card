using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

internal sealed partial class DeckNavigation
{
    // The entry deck stores faces and counts, not individual run IDs. Only replace
    // the original offer shelf when the complete offer fits that recorded deck.
    internal bool DrawRestDeck(VBoxContainer host,RoomEntryDeck deck,RouteNavigation.RouteStop stop,string owner,float width)
    {
        var entries=deck.Cards.Where(c=>c.Count>0).GroupBy(c=>CardIdentity.Definition(c.Face))
            .ToDictionary(g=>g.Key,g=>new RoomDeckCard(g.First().Face,g.Sum(c=>c.Count)));
        var actions=(stop.Room.RestActions.GetValueOrDefault(owner)??[]).Where(a=>a.Cards.Count>0).ToList();
        var available=actions.SelectMany(a=>a.Cards).ToLookup(c=>CardIdentity.Definition(c.Before));
        bool projected=actions.Count==1 && available.All(g=>entries.TryGetValue(g.Key,out var e) && g.Count()<=e.Count &&
            (e.Count>1 || g.All(c=>e.Face.FloorAddedToDeck==null || c.Before.FloorAddedToDeck==null ||
                e.Face.FloorAddedToDeck==c.Before.FloorAddedToDeck)));
        int total=entries.Values.Sum(e=>e.Count);
        string key="restDeck:"+stop.Id+":"+owner;
        var state=overlay.Navigation.RoomFolds();
        bool filtered=projected && state.GetValueOrDefault(key);
        void Filter(bool only)
        {
            state[key]=only;
            overlay.refreshRequested=true;
        }

        host.AddThemeConstantOverride("separation",10);
        var menu=RoomPage.RoomMenu(host,"RestDeckMenu");
        var heading=HudRankings.HudText(ModText.Get("restDeck.title"),22);
        heading.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        menu.AddChild(heading);
        if(projected)
        {
            RoomPage.RoomMenuButton(menu,"RestDeckAll",ModText.Get("restDeck.all",total),!filtered,()=>Filter(false));
            RoomPage.RoomMenuButton(menu,"RestDeckEligible",ModText.Get("restDeck.eligible",actions[0].Cards.Count),filtered,()=>Filter(true));
        }
        else menu.AddChild(ReportNote(GameLabels.CardCount(total)));
        AddRestDeckTools(menu);

        bool compact=overlay.preferences.CompactRestDeck;
        bool merged=overlay.preferences.MergeDeckCards;
        int columns=width>=630?3:2;
        float tileWidth=compact?Math.Max(MathF.Floor((width-12*columns)/columns),134):OverviewPage.RewardTileWidth(width);
        var shelf=OverviewPage.RewardShelf(host,"RestEntryCards");
        var preview=OverviewPage.RewardShelf(host,"RestCardPreview");
        preview.Visible=false;
        Button? current=null;
        void Preview(Button button,ShopOffer offer)
        {
            bool open=current!=button;
            if(current!=null)
            {
                current.SetPressedNoSignal(false);
                RestCardHint(current);
            }
            current=open?button:null;
            foreach(var child in preview.GetChildren())
            {
                preview.RemoveChild(child);
                child.QueueFree();
            }
            preview.Visible=open;
            if(!open)return;
            button.SetPressedNoSignal(true);
            RestCardHint(button);
            RoomPage.DrawOffer(preview,offer,196,false,showPrice:false);
            var close=ActionButton(ModText.Get("restDeck.close"),()=>Preview(button,offer),clipText:false);
            close.SizeFlagsVertical=Control.SizeFlags.ShrinkBegin;
            preview.AddChild(close);
        }
        foreach(var (definition,entry) in entries)
        {
            var offered=available[definition];
            int eligible=projected?offered.Count():0;
            int shown=filtered?eligible:entry.Count;
            if(shown==0)continue;
            int chosen=projected?offered.Count(c=>c.After!=null):0;
            bool ambiguous=chosen>0 && chosen<entry.Count;
            string picked=ambiguous?ModText.Get("restDeck.some",chosen,entry.Count):ModText.Get("restDeck.picked");
            var face=entry.Face;
            if(ambiguous && !merged)
            {
                // Do not mark a particular copy as selected in the expanded grid.
                var row=new ReportDetailRow(host,UtilityCardName(face,face.CardId,face.UpgradeLevel),RecordedCardArt(face,face.CardId));
                CardDetails.AddMetricBadges(row.Metrics,[("cardUpgraded",ModText.Get("restDeck.picked"),picked)],[],owner);
                host.MoveChild(row.Metrics.GetParent(),shelf.GetIndex());
            }
            for(int i=0;i<(merged?1:shown);i++)
            {
                bool selected=chosen>0 && (merged || !ambiguous);
                var offer=new ShopOffer {Slot=shelf.GetChildCount().ToString(),Kind="card",
                    ModelId=face.CardId,Name=face.Name,UpgradeLevel=face.UpgradeLevel,Card=face};
                string status=merged && shown>1?"×"+shown:"";
                if(compact)
                {
                    string marker=selected?ambiguous?$"✓ {chosen}/{entry.Count}":"✓ "+status:status;
                    var button=RestDeckButton(shelf,tileWidth,face,marker,selected,projected && eligible==0);
                    button.Pressed+=()=>Preview(button,offer);
                    continue;
                }
                var tile=RoomPage.DrawOffer(shelf,offer,tileWidth,selected,showPrice:false);
                if(projected && eligible==0)
                {
                    var frame=Plate(ReportPalette.ButtonFace,ReportPalette.Rule,7);
                    frame.ContentMarginLeft=frame.ContentMarginRight=4;
                    frame.ContentMarginTop=frame.ContentMarginBottom=3;
                    tile.GetParent<PanelContainer>().AddThemeStyleboxOverride("panel",frame);
                    tile.Modulate=new Color(1,1,1,.8f);
                }
                if(selected)status=ambiguous?picked:(status.Length>0?status+"  ":"")+picked;
                if(status.Length==0)continue;
                var badge=RoomPage.ShelfText(status,16);
                badge.AutowrapMode=TextServer.AutowrapMode.WordSmart;
                if(selected)badge.AddThemeColorOverride("font_color",ReportPalette.Accent);
                tile.AddChild(badge);
            }
        }
        return projected;
    }

    private static void RestCardHint(Button button)
    {
        string action=ModText.Get(button.ButtonPressed?"restDeck.close":"restDeck.preview");
        ReportHints.Set(button,(action+"\n"+ReportInspection.InspectHint(button)).TrimEnd());
    }

    private static Button RestDeckButton(HFlowContainer shelf,float width,DeckCardSnapshot face,string marker,bool upgraded,bool locked)
    {
        string title=UtilityCardName(face,face.CardId,face.UpgradeLevel);
        var button=new Button {Name="RestDeckCard_"+shelf.GetChildCount(),ToggleMode=true,
            CustomMinimumSize=new Vector2(width,44),AccessibilityName=title+" "+marker,ClipContents=true};
        shelf.AddChild(button);
        button.SetMeta("purchased",upgraded);
        if(upgraded)
        {
            var chosen=Plate(ReportPalette.Selected,ReportPalette.GoldLine,6);
            chosen.SetBorderWidthAll(2);
            button.AddThemeStyleboxOverride("normal",chosen);
        }
        var line=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        button.AddChild(line);
        line.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        line.OffsetLeft=7;
        line.OffsetRight=-7;
        line.AddThemeConstantOverride("separation",6);
        if(RecordedCardArt(face,face.CardId) is {} art)
            line.AddChild(RoomPage.RoomImage("RestDeckPortrait",art,new Vector2(35,28)));
        var name=HudRankings.HudText(title,17,true);
        name.AddThemeColorOverride("font_color",locked?ReportPalette.Muted:ReportPalette.Ink);
        line.AddChild(name);
        if(marker.Length>0)
        {
            var status=HudRankings.HudText(marker,16);
            status.AddThemeColorOverride("font_color",upgraded?ReportPalette.Accent:ReportPalette.Muted);
            line.AddChild(status);
        }
        ReportInspection.BindSourceInspection(button,face.CardId,face);
        RestCardHint(button);
        return button;
    }
}
