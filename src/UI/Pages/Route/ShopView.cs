using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class RoomPage
{
    internal readonly Dictionary<(string Run,string Room,string Player),int> shopSteps=new();

    private bool DrawShop(VBoxContainer host,RouteNavigation.RouteStop stop,List<PlayerReport> players)
    {
        if(stop.Room.Shop is not {} snapshot)return false;
        var visit=overlay.selectedPlayer==null?snapshot.Visitors.FirstOrDefault():snapshot.Visitors.Find(v=>v.PlayerId==overlay.selectedPlayer);
        if(visit==null || visit.Shelves.Count==0)return false;
        var key=(overlay.History.viewedArchive?.RunKey??ModRuntime.SelectedRunKey,stop.Id,visit.PlayerId);
        int latest=visit.Shelves.Count-1;
        int shopStep=Math.Clamp(shopSteps.GetValueOrDefault(key,latest),0,latest);
        var steps=RoomMenu(host,"ShopSteps");
        for(int i=0;i<visit.Shelves.Count;i++)
        {
            int index=i;
            RoomMenuButton(steps,"ShopStep_"+i,i==0?ModText.Get("shop.onEntry"):ModText.Get("shop.afterPurchaseFormat", i),
                i==shopStep,()=>
                {
                    if(index==latest)shopSteps.Remove(key);
                    else shopSteps[key]=index;
                    overlay.refreshRequested=true;
                });
        }
        var shelf=visit.Shelves[shopStep];
        var inventory=shopStep==latest?stop.Room.PlayerPotions.GetValueOrDefault(visit.PlayerId)??shelf.Potions:shelf.Potions;
        overlay.RoundHistory.ShowShopInventory(inventory,shopStep>0?visit.Shelves[shopStep-1]:null);
        if(shelf.Hp is int hp && shelf.MaxHp is int maxHp)
        {
            overlay.Overview.ShowVitals(new(hp,maxHp,shelf.Gold));
        }
        string gold=shopStep>0 && visit.Purchases.ElementAtOrDefault(shopStep-1) is {} payment
            ? payment.BeforeGold+"  →  "+payment.AfterGold
            : visit.GoldOnEntry.HasValue && visit.GoldOnExit.HasValue && visit.GoldOnExit!=visit.GoldOnEntry
                ? ModText.Get("shop.entryAndExitGold", visit.GoldOnEntry, visit.GoldOnExit) : shelf.Gold.ToString();
        var summary=new Label {Name="ShopGold",Text=GameLabels.Gold+"  "+gold};
        summary.AddThemeColorOverride("font_color",ReportPalette.Accent);
        summary.AddThemeFontSizeOverride("font_size",24);
        var balance=new HBoxContainer {Alignment=BoxContainer.AlignmentMode.Center};
        balance.AddThemeConstantOverride("separation",4);
        steps.AddChild(balance);
        if(ShopGoldTexture() is {} balanceIcon)
            balance.AddChild(RoomImage("BalanceGoldIcon",balanceIcon,new Vector2(32,32)));
        balance.AddChild(summary);
        var stock=new PanelContainer {Name="ShopStock",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        stock.SetMeta("step",shopStep);
        stock.AddThemeStyleboxOverride("panel",new StyleBoxEmpty());
        host.AddChild(stock);
        var layout=new VBoxContainer { SizeFlagsHorizontal=Control.SizeFlags.ExpandFill };
        layout.AddThemeConstantOverride("separation",16);
        stock.AddChild(layout);
        float available=Math.Max(75,overlay.ReportWidth-136);
        int columns=Math.Max(1,(int)((available+12)/(203+12)));
        float width=Math.Min(220,MathF.Floor((available-(columns-1)*12)/columns));
        string character=players.Find(p=>p.Id==visit.PlayerId)?.CharacterId??"";
        void AddOffers(string name,IEnumerable<ShopOffer> offers)
        {
            if(!offers.Any())return;
            var line=new HFlowContainer {Name=name,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
            line.AddThemeConstantOverride("h_separation",12);
            line.AddThemeConstantOverride("v_separation",10);
            layout.AddChild(line);
            foreach(var offer in offers)
            {
                var receipt=visit.Purchases.Find(p=>p.Slot==offer.Slot && p.Generation==offer.Generation);
                DrawOffer(line,receipt??offer,width,receipt!=null,character:character);
            }
        }
        AddOffers("ShopCards",shelf.Offers.Where(o=>o.Kind=="card"));
        AddOffers("ShopGoods",shelf.Offers.Where(o=>o.Kind!="card"));
        return true;
    }

    internal static HFlowContainer RoomMenu(VBoxContainer host,string name)
    {
        var menu=new HFlowContainer {Name=name};
        menu.AddThemeConstantOverride("h_separation",8);
        host.AddChild(menu);
        return menu;
    }

    internal static Button RoomMenuButton(Container menu,string name,string label,bool selected,Action choose)
    {
        var button=ActionButton(label,choose);
        button.Name=name;
        button.ToggleMode=true;
        button.ClipText=false;
        button.SetPressedNoSignal(selected);
        menu.AddChild(button);
        return button;
    }

    internal static TextureRect RoomImage(string name,Texture2D texture,Vector2 size) => new() {Name=name,Texture=texture,
        CustomMinimumSize=size,MouseFilter=Control.MouseFilterEnum.Ignore,ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered};

    // The native merchant card, relic and potion prices use the same colored
    // atlas sprite as the top bar, without any color override or shader.
    internal static Texture2D? ShopGoldTexture() => UiTexture(OverviewPage.GoldIcon);

    internal static AbstractModel? RoomModel(string id)
    {
        int split=id.IndexOfAny(['.',':']);
        if(split<=0 || split+1>=id.Length)return null;
        return ModelDb.GetByIdOrNull<AbstractModel>(new ModelId(id[..split],id[(split+1)..]));
    }

    internal static string ItemDescription(string id,bool eventOption=false)
    {
        try
        {
            var label=RoomModel(id) switch
            {
                RelicModel relic=>eventOption?relic.DynamicEventDescription:relic.DynamicDescription,
                PotionModel potion=>potion.DynamicDescription,
                _=>null
            };
            return label?.Exists()==true?DescriptionText(label.GetFormattedText()):"";
        }
        catch(Exception e){GD.PushWarning("[CombatStatistics] Item description "+id+": "+e.Message);return "";}
    }

    internal static Texture2D? ItemTexture(string kind,string id,string character="",bool compact=false)
    {
        try
        {
            if(id=="RELIC.YUMMY_COOKIE" && character.Length>0)
            {
                // The canonical relic picks a random face. The game chooses the
                // acquired face from the owner's character.
                string face=character switch
                {
                    "CHARACTER.SILENT"=>"silent","CHARACTER.REGENT"=>"regent","CHARACTER.NECROBINDER"=>"necro",
                    "CHARACTER.DEFECT"=>"defect","CHARACTER.FOOL"=>"fool",_=>"ironclad"
                };
                var cookie=UiTexture("images/atlases/relic_atlas.sprites/yummy_cookie_"+face+".tres");
                if(cookie!=null)return cookie;
            }
            var art=kind=="removal"?UiTexture("images/rooms/merchant_room/card_removal_00.png"):RoomModel(id) switch
            {
                CardModel card when GameCard(card)=>card.Portrait, RelicModel relic=>relic.Icon,
                EnchantmentModel enchantment=>enchantment.Icon,
                PotionModel potion=>compact?potion.Image:potion.LargeImage,
                _=>null
            };
            return GodotObject.IsInstanceValid(art)?art:null;
        }
        catch(Exception e){GD.PushWarning("[CombatStatistics] Room artwork "+id+": "+e.Message);return null;}
    }

    internal static VBoxContainer DrawOffer(HFlowContainer line,ShopOffer offer,float width,bool bought,
        bool showPrice=true,string status="",Texture2D? icon=null,string note="",string character="",bool textOption=false,OfferProvider? provider=null,IReadOnlyList<OfferProvider>? generation=null,
        Button? tileAction=null,bool compactCard=false)
    {
        var tile=new PanelContainer {Name="Offer_"+offer.Slot.Replace('/','_'),CustomMinimumSize=new Vector2(width,0),
            SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
        tile.SetMeta("offer_slot",offer.Slot);
        tile.SetMeta("offer_generation",offer.Generation);
        tile.SetMeta("purchased",bought);
        tile.SetMeta("price",offer.Price);
        var frame=Plate(bought?ReportPalette.Selected:textOption?ReportPalette.ButtonFace:Colors.Transparent,bought?ReportPalette.GoldLine:Colors.Transparent,7);
        frame.SetBorderWidthAll(bought?3:0);
        frame.ContentMarginLeft=frame.ContentMarginRight=textOption?12:4;
        frame.ContentMarginTop=frame.ContentMarginBottom=textOption?8:3;
        tile.AddThemeStyleboxOverride("panel",frame);
        line.AddChild(tile);
        var column=new VBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        column.AddThemeConstantOverride("separation",0);
        tile.AddChild(column);
        string effect=offer.Kind is "relic" or "potion" || offer.ModelId.StartsWith("RELIC.",StringComparison.Ordinal)
            ?ItemDescription(offer.ModelId):"";
        void SetHint(string caption,string action="")
        {
            Control target=tileAction??(Control)tile;
            target.AccessibilityName=caption;
            target.AccessibilityDescription=status;
            if(tileAction!=null)
            {
                if(tileAction.ToggleMode)action=ModText.Get(tileAction.ButtonPressed?"choice.collapse":"choice.expand");
                tileAction.Flat=true;
                tileAction.MouseDefaultCursorShape=Control.CursorShape.PointingHand;
                var blank=new StyleBoxEmpty();
                foreach(string style in new[]{"normal","pressed","hover","hover_pressed"})
                    tileAction.AddThemeStyleboxOverride(style,blank);
                tile.AddChild(tileAction);
            }
            if(action.Length>0 || tileAction!=null)
            {
                var background=frame.BgColor;
                target.MouseEntered+=()=>frame.BgColor=bought?background.Lerp(ReportPalette.Hover,.4f):ReportPalette.Hover;
                target.MouseExited+=()=>frame.BgColor=background;
            }
            if(effect.Length>0 && effect!=caption)
                ReportHints.SetDetails(target,[new(effect,ItemTexture(offer.Kind,offer.ModelId,character))],action);
            else ReportHints.Set(target,action);
        }
        if(tileAction?.ToggleMode==true)status=(tileAction.ButtonPressed?"▾ ":"▸ ")+status;
        if(textOption)
        {
            tile.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            tile.SizeFlagsVertical=Control.SizeFlags.Fill;
            column.AddThemeConstantOverride("separation",5);
            var heading=new HBoxContainer();
            column.AddChild(heading);
            Text(heading,offer.Name).AddThemeFontSizeOverride("font_size",19);
            if(status.Length>0)
            {
                var state=ShelfText(status,15);
                state.AddThemeColorOverride("font_color",bought?ReportPalette.Accent:ReportPalette.Muted);
                heading.AddChild(state);
            }
            if(note.Length>0)Text(column,note).AddThemeFontSizeOverride("font_size",16);
            SetHint(offer.Name);
            return column;
        }
        bool isCard=offer.Kind=="card";
        var saved=offer.Card??(isCard?new DeckCardSnapshot{CardId=offer.ModelId,Name=offer.Name,UpgradeLevel=offer.UpgradeLevel}:null);
        string title=offer.Kind=="choice"?offer.Name:isCard?UtilityCardName(saved,offer.ModelId,offer.UpgradeLevel):
            offer.Kind=="removal"?GameLabels.NativeTerm("merchant_room", "MERCHANT.cardRemovalService.title"):ModelLabel(offer.Kind.ToUpperInvariant(),offer.ModelId,offer.Name);
        var size=new Vector2(width-8,isCard && !compactCard?(width-8)*1.35f:Math.Min(78,width*.70f));
        var face=new Control {Name="Face",Size=size,CustomMinimumSize=size,ClipContents=true,MouseFilter=Control.MouseFilterEnum.Ignore};
        column.AddChild(face);
        if(offer.Kind=="choice" && icon==null)face.Hide();
        bool native=false;
        bool unknownMadScience=offer.ModelId=="CARD.MAD_SCIENCE" && string.IsNullOrEmpty(saved?.NativeCardJson);
        if(isCard && !compactCard && saved!=null && saved.CardId==offer.ModelId && !unknownMadScience)
        {
            try
            {
                var restored=NativeCardFace.Restore(saved);
                unknownMadScience=offer.ModelId=="CARD.MAD_SCIENCE" && restored==null;
                if(restored is {HasKnownPortrait:true})
                {
                    var preview=restored.Create(face);
                    face.Resized+=()=>NativeCardFace.Fit(preview,face.Size);
                    if(saved.UpgradeLevel>=0)ReportInspection.BindCardInspection(tile,tile,()=>restored,()=>saved);
                    title=preview.Model?.Title??title;
                    native=true;
                }
            }
            catch(Exception e){GD.PushWarning("[CombatStatistics] Shop card "+offer.ModelId+": "+e.Message);}
        }
        if(!native)
        {
            if(unknownMadScience)face.Hide();
            else if((icon??(isCard?RecordedCardArt(saved,offer.ModelId):ItemTexture(offer.Kind,offer.ModelId,character))) is {} image)
            {
                var itemArt=RoomImage("ItemArt",image,Vector2.Zero);
                face.AddChild(itemArt);
                itemArt.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                if(isCard)face.CustomMinimumSize=new(size.X,size.X*.74f);
            }
            else if(isCard)face.Hide();
            var caption=ShelfText(tileAction is {ToggleMode:false}?title+"  ›":title,16);
            caption.AutowrapMode=TextServer.AutowrapMode.WordSmart;
            column.AddChild(caption);
            if(isCard && !compactCard && !unknownMadScience && saved is {DescriptionText.Length:>0})
            {
                effect=CardDescriptionText(saved.DescriptionText);
                var description=ShelfText(effect,15);
                description.AutowrapMode=TextServer.AutowrapMode.WordSmart;
                description.MaxLinesVisible=4;
                description.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
                column.AddChild(description);
            }
            if(unknownMadScience)column.AddChild(ShelfText(ModText.Get("common.cardVariantUnavailable"),16));
        }
        if(offer.RestockSource.Length>0)provider=new(offer.RestockSource,offer.RestockPlayer,"restock");
        foreach(var cause in (generation??[]).Append(provider).OfType<OfferProvider>().Distinct())
        {
            var row=new HBoxContainer {Alignment=BoxContainer.AlignmentMode.Center};
            column.AddChild(row);
            ReportMetricBadge.Add(row,cause.Metric=="restock"?"RestockSource":"OfferSource",RoomContributions.IsCard(cause.Source)?
                RecordedCardArt(null,cause.Source):ItemTexture("relic",cause.Source,character),
                "×1",18,ModelLabel(RoomContributions.IsCard(cause.Source)?"CARD":"RELIC",cause.Source,cause.Source)+"\n"+MetricName(cause.Metric));
        }
        if(showPrice && (offer.Stocked || bought))
        {
            var priceLine=new HBoxContainer {Alignment=BoxContainer.AlignmentMode.Center};
            priceLine.AddThemeConstantOverride("separation",4);
            column.AddChild(priceLine);
            var coin=ShopGoldTexture();
            if(offer is ShopPurchase {PriceChanges.Count:>0} receipt)
            {
                int original=receipt.PriceChanges[0].Before;
                var changes=receipt.PriceChanges.Select(s=>new ReportHints.Detail(ModelLabel("RELIC",s.Source,s.Source),
                    ItemTexture("relic",s.Source,character),s.Before+" → "+s.After,s.After>s.Before)).ToList();
                void ShowChanges(Control target)=>ReportHints.SetDetails(target,changes);
                string hint=ModText.Get("shop.settledPrice",original,receipt.Price);
                ReportMetricBadge.Add(priceLine,"OriginalPrice",coin,N(original),18,hint,configureHint:ShowChanges);
                priceLine.AddChild(ShelfText("→",18));
                ReportMetricBadge.Add(priceLine,"Price",coin,N(receipt.Price),18,hint,configureHint:ShowChanges);
                if(original!=receipt.Price)
                {
                    var savings=new HBoxContainer {Alignment=BoxContainer.AlignmentMode.Center};
                    column.AddChild(savings);
                    string metric=original>receipt.Price?"shopSaved":"shopSurcharge";
                    CardDetails.AddMetricBadges(savings,[(metric,MetricName(metric),(original>receipt.Price?"−":"+")+N(Math.Abs(original-receipt.Price)))],[],"",
                        nodeName:"ShopSavings",configureHint:ShowChanges);
                }
            }
            else
            {
                if(coin!=null)priceLine.AddChild(RoomImage("GoldIcon",coin,new Vector2(27,27)));
                var price=ShelfText(N(offer.Price),20);
                price.Name="Price";
                price.AddThemeColorOverride("font_color",offer.OnSale?ReportPalette.Sale:ReportPalette.Accent);
                priceLine.AddChild(price);
            }
        }
        if(status.Length>0)column.AddChild(ShelfText(status,16));
        if(note.Length>0)
        {
            var detail=ShelfText(note,16);
            detail.AutowrapMode=TextServer.AutowrapMode.WordSmart;
            column.AddChild(detail);
        }
        if(!isCard || compactCard)ReportInspection.BindSourceInspection(tileAction??(Control)tile,offer.ModelId,saved,tile:tile,art:icon);
        else if(!native && saved is {ExternalModel:true} or {DescriptionText.Length:>0})
            ReportInspection.BindSourceInspection(tile,offer.ModelId,saved);
        SetHint(title,ReportInspection.InspectHint(tile));
        return column;
    }

    internal static Label ShelfText(string caption,int size)
    {
        var label=new Label {Text=caption,HorizontalAlignment=HorizontalAlignment.Center,MouseFilter=Control.MouseFilterEnum.Ignore};
        label.AddThemeFontSizeOverride("font_size",size);
        label.AddThemeColorOverride("font_color",ReportPalette.Ink);
        return label;
    }
}
