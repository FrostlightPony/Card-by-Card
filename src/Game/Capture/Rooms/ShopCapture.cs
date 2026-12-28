using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class RoomCapture
{
    private static readonly ConditionalWeakTable<MapPointHistoryEntry,Dictionary<int,ShopSnapshot>> SeenShops=new();
    private sealed record ShopLocation(MapPointHistoryEntry Point,int Room);
    private static readonly ConditionalWeakTable<MerchantInventory,ShopLocation> ShopLocations=new();
    internal static readonly AsyncLocal<PendingPurchase?> Buying=new();
    // In 0.111 the merchant room owns its inventories. In 0.113 the synchronizer owns them.
    private static readonly PropertyInfo? RoomInventories=typeof(MerchantRoom).GetProperty("Inventories");
    private static readonly PropertyInfo? MerchantSync=typeof(RunManager).GetProperty("MerchantSynchronizer");
    private static readonly FieldInfo? SyncInventories=MerchantSync?.PropertyType.GetField("_inventories",BindingFlags.NonPublic|BindingFlags.Instance);
    private static readonly PropertyInfo? BlitzOffers=typeof(MerchantInventory).GetProperty("BlitzEntries");
    private static readonly PropertyInfo? MerchantEntryId=typeof(MerchantEntry).GetProperty("Id");

    private static IEnumerable<MerchantInventory> ShopInventories(MerchantRoom room) =>
        RoomInventories?.GetValue(room) as IEnumerable<MerchantInventory> ??
        (MerchantSync?.GetValue(RunManager.Instance) is {} sync ? SyncInventories?.GetValue(sync) as IEnumerable<MerchantInventory> : null) ?? [];
    internal sealed record PendingPurchase(MapPointHistoryEntry Point,int Room,MerchantInventory Inventory,
        MerchantEntry Entry,ShopOffer Item,ShopShelf Before,ShopVisit Visit)
    {
        public List<ShopPriceChange> Prices {get;}=new();
        public List<ShopPriceChange> SettledPrices {get;set;}=new();
        public MegaCrit.Sts2.Core.Models.RelicModel? FreeSource {get;init;}
        public MegaCrit.Sts2.Core.Models.RelicModel? Refill {get;set;}
        public int? Paid { get; set; }
        public bool Recorded { get; set; }
    }

    private static ShopSnapshot? SavedShop(MapPointHistoryEntry point,int room) =>
        SeenShops.TryGetValue(point,out var shops)?shops.GetValueOrDefault(room):null;

    private static void StoreVisit(MapPointHistoryEntry point,int room,ShopVisit visit)
    {
        var shops=SeenShops.GetOrCreateValue(point);
        var previous=shops.GetValueOrDefault(room);
        shops[room]=new ShopSnapshot {Visitors=(previous?.Visitors.Where(p=>p.PlayerId!=visit.PlayerId)
            ?? Enumerable.Empty<ShopVisit>()).Append(visit).ToList()};
    }

    private static IEnumerable<(string Slot,MerchantEntry Entry)> Slots(MerchantInventory inv)
    {
        IEnumerable<(string,MerchantEntry)> Rows<T>(string group,IEnumerable<T> entries) where T:MerchantEntry =>
            entries.Select((entry,i)=>(group+"/"+i,(MerchantEntry)entry));
        foreach(var row in Rows("character",inv.CharacterCardEntries)) yield return row;
        foreach(var row in Rows("colorless",inv.ColorlessCardEntries)) yield return row;
        foreach(var row in Rows("relic",inv.RelicEntries)) yield return row;
        foreach(var row in Rows("potion",inv.PotionEntries)) yield return row;
        if(inv.CardRemovalEntry!=null) yield return ("removal/0",inv.CardRemovalEntry);
        if(BlitzOffers?.GetValue(inv) is IEnumerable<MerchantEntry> blitz)
            foreach(var row in Rows("blitz",blitz))yield return row;
    }

    private static ShopShelf Shelf(MerchantInventory inventory,ShopShelf? last=null)
    {
        var owner=inventory.Player;
        var shelf=new ShopShelf {Gold=owner.Gold,Hp=owner.Creature.CurrentHp,MaxHp=owner.Creature.MaxHp,
            Potions=PotionCapture.ReadInventory(owner)};
        foreach(var (slot,entry) in Slots(inventory))
        {
            bool stocked=entry.IsStocked;
            var old=last?.Offers.Find(o=>o.Slot==slot);
            if(!stocked && old!=null) {shelf.Offers.Add(old with {Stocked=false});continue;}
            string kind="",id="",name="";
            int level=0;
            DeckCardSnapshot? face=null;
            if(entry is MerchantCardEntry c)
            {
                kind="card";
                if(stocked && c.CreationResult?.Card is {} card)
                {
                    face=DeckCapture.SnapshotCard(card,"");
                    id=face.CardId;name=face.Name;level=face.UpgradeLevel;
                }
            }
            else if(entry is MerchantRelicEntry r)
            {
                kind="relic";
                if(stocked && r.Model is {} relic) {id=SourceId(relic);name=relic.Title.GetFormattedText();}
            }
            else if(entry is MerchantPotionEntry p)
            {
                kind="potion";
                if(stocked && p.Model is {} potion) {id=SourceId(potion);name=potion.Title.GetFormattedText();}
            }
            else if(entry is MerchantCardRemovalEntry) kind="removal";
            else if(slot.StartsWith("blitz/",StringComparison.Ordinal))
            {
                kind="blitz";
                id=entry.GetType().GetProperty("MerchantEntryType")?.GetValue(entry)?.ToString()??"";
                name=(entry.GetType().GetProperty("Title")?.GetValue(entry) as LocString)?.GetFormattedText()??id;
            }
            else kind="other";
            var generation=old?.Generation??0;
            if(old!=null && stocked && (!old.Stocked || id!=old.ModelId || level!=old.UpgradeLevel)) generation++;
            shelf.Offers.Add(new ShopOffer {Slot=slot,NativeId=MerchantEntryId?.GetValue(entry) as uint?,Kind=kind,ModelId=id,Name=name,UpgradeLevel=level,Card=face,
                Stocked=stocked,Price=stocked?entry.Cost:0,OnSale=entry is MerchantCardEntry {IsOnSale:true},Generation=generation,
                RestockSource=old?.Generation==generation?old.RestockSource:"",RestockPlayer=old?.Generation==generation?old.RestockPlayer:"",
                Purchased=old?.Purchased==true && old.Generation==generation});
        }
        return shelf;
    }

    private static ShopVisit? BeginVisit(MerchantInventory inventory,out MapPointHistoryEntry? point,out int room)
    {
        var run=inventory.Player.RunState;
        point=run.CurrentMapPointHistoryEntry;
        room=(point?.Rooms.Count??0)-1;
        if(point==null || room<0 || !ReferenceEquals(RunManager.Instance.DebugOnlyGetState(),run)) return null;
        ShopLocations.AddOrUpdate(inventory,new ShopLocation(point,room));
        var playerId=PlayerId(inventory.Player);
        if(SavedShop(point,room)?.Visitors.Find(v=>v.PlayerId==playerId) is {} visit) return visit;
        // A restored native save may resume the last shelf or rewind the room.
        var saved=ModRuntime.Route.FirstOrDefault(n=>n.Id==RunRoute.NodeId(run.CurrentActIndex+1,run.TotalFloor));
        var previous=saved?.Rooms.ElementAtOrDefault(room)?.Shop;
        var old=previous?.Visitors.Find(v=>v.PlayerId==playerId);
        var first=Shelf(inventory,old?.Shelves.LastOrDefault());
        bool resume=old?.Shelves.LastOrDefault() is {} last && last.Gold==first.Gold &&
            last.Offers.Select(o=>(o.Slot,o.Stocked,o.ModelId,o.Price)).SequenceEqual(first.Offers.Select(o=>(o.Slot,o.Stocked,o.ModelId,o.Price)));
        visit=resume?old!:ShopTimeline.Begin(playerId,Shelf(inventory));
        var shops=SeenShops.GetOrCreateValue(point);
        if(!shops.ContainsKey(room) && previous!=null) shops[room]=previous;
        StoreVisit(point,room,visit);
        return visit;
    }

    [HarmonyPatch(typeof(MerchantRoom),nameof(MerchantRoom.Exit))]
    private static class ShopClosed
    {
        private static void Prefix(MerchantRoom __instance) => Observe(()=>
        {
            bool changed=false;
            foreach(var inv in ShopInventories(__instance))
            {
                if(!ShopLocations.TryGetValue(inv,out var location)) continue;
                var visit=SavedShop(location.Point,location.Room)?.Visitors.Find(v=>v.PlayerId==PlayerId(inv.Player));
                if(visit==null || visit.GoldOnExit==inv.Player.Gold) continue;
                StoreVisit(location.Point,location.Room,new ShopVisit {PlayerId=visit.PlayerId,GoldOnEntry=visit.GoldOnEntry,
                    GoldOnExit=inv.Player.Gold,Purchases=visit.Purchases,Shelves=visit.Shelves});
                changed=true;
            }
            if(changed) SyncRoute();
        });
    }

    internal static void OnRoomEntered()
    {
        Observe(()=>
        {
            var run=RunManager.Instance.DebugOnlyGetState();
            if(run!=null){RuleContributionCapture.ConfirmTravel(run);SettledRuleCapture.ConfirmRoomRules(run);}
            if(run?.CurrentRoom is MerchantRoom room)
                foreach(var inventory in ShopInventories(room))BeginVisit(inventory,out _,out _);
        });
        SyncRoute();
    }

    [HarmonyPatch]
    private static class ObservePurchase
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            var method=typeof(MerchantEntry).GetMethod("OnTryPurchaseUnsynchronized") ??
                AccessTools.Method(typeof(MerchantEntry),"OnTryPurchaseWrapper");
            yield return method;
            if(method.Name=="OnTryPurchaseWrapper")
                yield return AccessTools.DeclaredMethod(typeof(MerchantCardRemovalEntry),"OnTryPurchaseWrapper");
        }
        private static void Prefix(MerchantEntry __instance,MerchantInventory __0,bool __1,out PendingPurchase? __state)
        {
            __state=Buying.Value;
            Buying.Value=null;
            Observe(()=>
            {
                var visit=BeginVisit(__0,out var point,out var room);
                if(visit==null || point==null) return;
                var slot=Slots(__0).FirstOrDefault(s=>ReferenceEquals(s.Entry,__instance)).Slot;
                var before=Shelf(__0,visit.Shelves[^1]);
                if(before.Offers.Find(o=>o.Slot==slot && o.Stocked) is {} item)
                    Buying.Value=new(point,room,__0,__instance,item,before,visit) {FreeSource=__1?ResourceCapture.RoomEffectSource.Value as MegaCrit.Sts2.Core.Models.RelicModel:null};
            });
        }
        private static void Finalizer(PendingPurchase? __state) => Buying.Value=__state;
        private static void Postfix(Task<bool> __result)=>ObserveResult(__result,Buying.Value);

        private static async void ObserveResult(Task<bool> native,PendingPurchase? purchase)
        {
            bool success;
            try { success=await native; }
            catch { return; }
            if(purchase?.Recorded==true)return;
            // A previously compiled caller may inline InvokePurchaseCompleted.
            // The wrapper still reports success after the price hook has settled.
            if(success && purchase is {Paid:not null} p)
                Observe(()=>
                {
                    var run=p.Inventory.Player.RunState;
                    if(ReferenceEquals(run,RunIdentity.selectedRun) && ReferenceEquals(run.CurrentMapPointHistoryEntry,p.Point) &&
                        p.Room==p.Point.Rooms.Count-1 &&
                        ReferenceEquals(SavedShop(p.Point,p.Room)?.Visitors.Find(v=>v.PlayerId==p.Visit.PlayerId),p.Visit))
                        PurchaseComplete.Record(p);
                });
            SyncRoute();
        }
    }

    [HarmonyPatch(typeof(Hook),nameof(Hook.AfterItemPurchased))]
    private static class ActualPurchaseCost
    {
        private static void Prefix(MegaCrit.Sts2.Core.Entities.Players.Player __1,MerchantEntry __2,int __3)
        {
            if(Buying.Value is {} purchase && ReferenceEquals(purchase.Entry,__2) && ReferenceEquals(purchase.Inventory.Player,__1))
            {
                purchase.Paid=__3;
                if(purchase.Prices.Count>0 && purchase.Prices[^1].After==__3)
                    purchase.SettledPrices=new(purchase.Prices);
            }
        }
    }

    [HarmonyPatch(typeof(MerchantEntry),"InvokePurchaseCompleted")]
    private static class PurchaseComplete
    {
        private static void Postfix(MerchantEntry __instance)
        {
            if(Buying.Value is not {Recorded:false,Paid:not null} p || !ReferenceEquals(__instance,p.Entry)) return;
            Observe(()=>
            {
                Record(p);
                SyncRoute();
            });
        }

        internal static void Record(PendingPurchase p)
        {
            if(p.Recorded || p.Paid is not int paid)return;
            var after=Shelf(p.Inventory,p.Before);
            var visit=ShopTimeline.Complete(p.Visit,p.Before,p.Item,paid,after,
                p.Refill==null?"":SourceId(p.Refill),p.Refill==null?"":PlayerId(p.Refill.Owner));
            visit.Purchases[^1].PriceChanges=p.SettledPrices;
            if(p.FreeSource is {} source && paid==0 && p.Item.Price>0)
                visit.Purchases[^1].PriceChanges=[new(SourceId(source),PlayerId(source.Owner),p.Item.Price,0)];
            StoreVisit(p.Point,p.Room,visit);
            p.Recorded=true;
        }
    }
}
