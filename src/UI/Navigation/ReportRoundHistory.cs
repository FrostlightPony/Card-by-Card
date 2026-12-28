using System.Collections.Generic;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;

namespace CombatStatistics.UI;

internal sealed class RoundHistory(CombatReportOverlay overlay)
{
    private readonly HBoxContainer headerPotions=new() {Name="HeaderPotions",Visible=false,
        CustomMinimumSize=new Vector2(0,32),SizeFlagsVertical=Control.SizeFlags.Fill};
    private readonly OptionButton headerRoundPicker=ReportSortPicker.Create("HeaderRoundPicker",hud:true);
    private readonly ReportPotionBar remainingPotions=new("RemainingPotions",fillHeight:true,inspectable:true);
    private readonly Label potionInventoryMissing=new();
    private const int AfterCombat=-2;
    private BattleReport? roundHeaderBattle;
    private PotionProjection.RoundView? roomInventory;
    private PlayerVitals? roomVitals;
    private string roundHeaderOwner="";
    private int roundHeaderRound=1;
    private List<int> roundHeaderRounds=[];

    internal void InitializeRoundHistory(Container host)
    {
        host.AddChild(headerPotions);
        headerPotions.AddThemeConstantOverride("separation",6);
        headerPotions.AddChild(headerRoundPicker);
        headerPotions.AddChild(potionInventoryMissing);
        headerPotions.AddChild(remainingPotions.Root);
        headerRoundPicker.GetPopup().Theme=overlay.reportTheme;
        headerRoundPicker.ItemSelected+=i=>
        {
            if(i<0 || i>=roundHeaderRounds.Count)return;
            roundHeaderRound=roundHeaderRounds[(int)i];
            ShowRoundHistory();
        };
        overlay.BindTheme(()=>
        {
            foreach(var label in new[]{potionInventoryMissing})
            {
                label.AddThemeFontSizeOverride("font_size",16);
                label.AddThemeColorOverride("font_color",ReportPalette.Muted);
            }
            remainingPotions.RefreshStyle();
        });
    }

    internal void UpdateRoundHistory(BattleReport? battle,RouteRoomReport? room=null)
    {
        headerPotions.Visible=(battle!=null || room!=null) && overlay.selectedPlayer!=null;
        if(!headerPotions.Visible) {roundHeaderBattle=null;roomInventory=null;return;}
        bool reset=!ReferenceEquals(roundHeaderBattle,battle) || roundHeaderOwner!=overlay.selectedPlayer;
        bool hadRoomInventory=roomInventory!=null;
        roundHeaderBattle=battle;
        roundHeaderOwner=overlay.selectedPlayer!;
        int index=battle==null?overlay.Route.stops.FindIndex(s=>s.Room==room):-1;
        var previous=index>0?overlay.Route.stops[index-1].Room.PlayerPotions.GetValueOrDefault(roundHeaderOwner):null;
        roomInventory=PotionProjection.ReadRoom(room,roundHeaderOwner,battle,previous);
        roomVitals=room?.PlayerVitals.GetValueOrDefault(roundHeaderOwner);
        headerRoundPicker.Visible=battle!=null;
        if(battle==null)
        {
            ShowInventory(roomInventory!,acquired:ModText.Get("potions.acquiredInRoom"));
            return;
        }
        if(reset || !headerRoundPicker.GetPopup().Visible || hadRoomInventory!=(roomInventory!=null))
        {
            var rounds=RoundStateProjection.Rounds(battle);
            rounds.Add(battle.Completed?-1:0);
            if(roomInventory!=null)rounds.Add(AfterCombat);
            bool justRefilled=!hadRoomInventory && roomInventory!=null && roundHeaderRound==-1;
            if(reset || !rounds.Contains(roundHeaderRound) || justRefilled)
                roundHeaderRound=rounds[^1];
            roundHeaderRounds=rounds;
            headerRoundPicker.Clear();
            foreach(int round in rounds)
                ReportSortPicker.AddChoice(headerRoundPicker,round.ToString(),round switch
                {
                    AfterCombat=>ModText.Get("roundState.afterCombat"),
                    -1=>ModText.Get("roundState.ended"),
                    0=>ModText.Get("roundState.currentRound"),
                    _=>ModText.Get("navigation.currentTurn",round)
                },null);
            headerRoundPicker.Select(rounds.IndexOf(roundHeaderRound));
        }
        ShowRoundHistory();
    }

    private void ShowRoundHistory()
    {
        if(roundHeaderBattle==null)return;
        if(roundHeaderRound==AfterCombat && roomInventory!=null)
        {
            string hint=ModText.Get("roundState.afterCombatHint");
            ShowInventory(roomInventory,hint,acquired:ModText.Get("potions.acquiredAfterCombat"));
            ReportHints.Set(headerRoundPicker,hint);
            overlay.Overview.ShowVitals(roomVitals);
            return;
        }
        int number=RoundStateProjection.Number(roundHeaderBattle,roundHeaderRound);
        var view=PotionProjection.ReadRound(roundHeaderBattle,roundHeaderOwner,roundHeaderRound);
        string roundHint=ModText.Get(roundHeaderRound==0?"roundState.current":roundHeaderRound==-1?"roundState.final":"roundState.start",number);
        if(view.Partial)roundHint+="\n"+ModText.Get("overview.includesBattlesRecordedFromMidCombat");
        ShowInventory(view,roundHint,ModText.Get("potions.usedInRound",number),ModText.Get("potions.acquiredInRound",number));
        ReportHints.Set(headerRoundPicker,roundHint);
        overlay.Overview.ShowVitals(RoundStateProjection.Vitals(roundHeaderBattle,roundHeaderOwner,roundHeaderRound));
    }

    internal void ShowShopInventory(List<PotionSnapshot?>? inventory,ShopShelf? previous)=>
        ShowInventory(PotionProjection.InventoryView(inventory,previous?.Potions),acquired:ModText.Get("potions.acquiredAtPurchase"));

    private void ShowInventory(PotionProjection.RoundView view,string? hint=null,string? used=null,string? acquired=null)
    {
        remainingPotions.SetRecorded(view.Slots,hint,used,acquired,
            visibleSlots:overlay.ReportWidth<1050?2:overlay.ReportWidth<1350?4:9);
        potionInventoryMissing.Text=ModText.Get("potions.inventoryUnknown");
        potionInventoryMissing.Visible=view.Inventory==null;
        ReportHints.Set(potionInventoryMissing,hint??"");
    }
}
