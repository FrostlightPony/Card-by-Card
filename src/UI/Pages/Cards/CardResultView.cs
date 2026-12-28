using CombatStatistics.Core;
using Godot;

namespace CombatStatistics.UI;

internal sealed partial class CardDetails
{
    // Choice candidates and recorded results share the reward card renderer.
    // Only a real recorded choice supplies selected=true.
    internal static VBoxContainer DrawCardResult(HFlowContainer shelf,DeckCardSnapshot card,bool selected=false,Button? open=null)
    {
        return RoomPage.DrawOffer(shelf,new ShopOffer {Slot=shelf.GetChildCount().ToString(),Kind="card",
            ModelId=card.CardId,Name=card.Name,UpgradeLevel=card.UpgradeLevel,Card=card},
            132,selected,showPrice:false,icon:open==null?null:MetricPresentation.RecordedCardArt(card,card.CardId),
            tileAction:open,compactCard:open!=null);
    }

    internal static VBoxContainer DrawCardTransition(HFlowContainer shelf,DeckCardSnapshot? before,DeckCardSnapshot after)
    {
        if(before==null)return DrawCardResult(shelf,after);
        // Keep each before/after pair together when the outer shelf wraps.
        var group=new VBoxContainer {CustomMinimumSize=new Vector2(308,0)};
        shelf.AddChild(group);
        var pair=OverviewPage.RewardShelf(group,"CardTransition");
        pair.AddThemeConstantOverride("h_separation",4);
        DrawCardResult(pair,before);
        pair.AddChild(new Label {Text="→",SizeFlagsVertical=Control.SizeFlags.ShrinkCenter});
        return DrawCardResult(pair,after);
    }
}
