using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace CombatStatistics.Core;

public sealed class ShopSnapshot
{
    public List<ShopVisit> Visitors { get; set; } = new();
}

public sealed class ShopVisit
{
    public string PlayerId { get; set; } = "";
    public int? GoldOnEntry { get; set; }
    public int? GoldOnExit { get; set; }
    public List<ShopShelf> Shelves { get; set; } = new();
    public List<ShopPurchase> Purchases { get; set; } = new();
    [JsonIgnore] public List<ShopOffer> Offers => Shelves.Count>0?Shelves[0].Offers:new();
}

public sealed class ShopShelf
{
    public int Gold { get; set; }
    public int? Hp { get; set; }
    public int? MaxHp { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<PotionSnapshot?>? Potions { get; set; }
    public List<ShopOffer> Offers { get; set; } = new();
}

public record ShopOffer
{
    public DeckCardSnapshot? Card { get; set; }
    public string Slot { get; init; } = "";
    public uint? NativeId { get; init; }
    public string Kind { get; init; } = "";
    public string ModelId { get; init; } = "";
    public string Name { get; init; } = "";
    public int UpgradeLevel { get; init; }
    public int Price { get; init; }
    public int Generation { get; init; }
    public bool OnSale { get; init; }
    public bool Stocked { get; init; }
    public bool Purchased { get; init; }
    public string RestockSource { get; init; } = "";
    public string RestockPlayer { get; init; } = "";
}

public sealed record ShopPriceChange(string Source,string PlayerId,int Before,int After);

public sealed record ShopPurchase : ShopOffer
{
    public List<ShopPriceChange> PriceChanges { get; set; } = new();
    public int BeforeGold { get; init; }
    public int AfterGold { get; init; }
}

public static class ShopTimeline
{
    public static ShopVisit Begin(string player,ShopShelf first) => new() { PlayerId=player,GoldOnEntry=first.Gold,
        GoldOnExit=first.Gold,Shelves=new(){first} };

    // Keep the sold generation visible in old shelves. A new item in the same native
    // slot always gets a new generation, even when The Courier rolls the same model.
    public static ShopVisit Complete(ShopVisit visit,ShopShelf before,ShopOffer item,int paid,ShopShelf after,string restockSource="",string restockPlayer="")
    {
        var last=visit.Shelves[^1];
        var previous=last.Offers.ToDictionary(o=>o.Slot,StringComparer.Ordinal);
        var purchase=new ShopPurchase { Slot=item.Slot,NativeId=item.NativeId,Kind=item.Kind,ModelId=item.ModelId,
            Name=item.Name,Card=item.Card,UpgradeLevel=item.UpgradeLevel,Generation=item.Generation,Price=paid,Purchased=true,
            RestockSource=item.RestockSource,RestockPlayer=item.RestockPlayer,OnSale=item.OnSale,BeforeGold=before.Gold,AfterGold=after.Gold };
        ShopShelf Highlight(ShopShelf shelf) => new() {Gold=shelf.Gold,Hp=shelf.Hp,MaxHp=shelf.MaxHp,Potions=shelf.Potions,Offers=shelf.Offers.Select(o=>
            o.Slot==item.Slot && o.Generation==item.Generation?o with {Purchased=true}:o).ToList()};
        var shelves=visit.Shelves.Take(visit.Shelves.Count-1).Select(Highlight).Append(Highlight(before)).ToList();
        // A discard before buying the next item must not rewrite the previous inventory.
        shelves[^1].Potions=last.Potions;
        var next=new ShopShelf {Gold=after.Gold,Hp=after.Hp,MaxHp=after.MaxHp,Potions=after.Potions};
        foreach(var offer in after.Offers)
        {
            previous.TryGetValue(offer.Slot,out var prior);
            if(offer.Slot==item.Slot)
                next.Offers.Add(offer.Stocked?offer with {Generation=item.Generation+1,Purchased=false,RestockSource=restockSource,RestockPlayer=restockPlayer}:
                    item with {Stocked=false,Purchased=true});
            else if(!offer.Stocked && prior!=null) next.Offers.Add(prior with {Stocked=false});
            else next.Offers.Add(offer);
        }
        if(!next.Offers.Any(o=>o.Slot==item.Slot)) next.Offers.Add(item with {Stocked=false,Purchased=true});
        shelves.Add(next);
        return new ShopVisit {PlayerId=visit.PlayerId,GoldOnEntry=visit.GoldOnEntry,GoldOnExit=after.Gold,
            Shelves=shelves,Purchases=visit.Purchases.Append(purchase).ToList()};
    }
}
