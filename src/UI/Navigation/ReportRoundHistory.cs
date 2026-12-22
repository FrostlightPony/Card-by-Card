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
    private BattleReport? roundHeaderBattle;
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

    internal void UpdateRoundHistory(BattleReport? battle)
    {
        headerPotions.Visible=battle!=null && overlay.selectedPlayer!=null;
        if(!headerPotions.Visible) {roundHeaderBattle=null;return;}
        if(!ReferenceEquals(roundHeaderBattle,battle) || roundHeaderOwner!=overlay.selectedPlayer)roundHeaderRound=battle!.Completed?-1:0;
        roundHeaderBattle=battle;
        roundHeaderOwner=overlay.selectedPlayer!;
        var rounds=RoundStateProjection.Rounds(battle!);
        if(!headerRoundPicker.GetPopup().Visible)
        {
            rounds.Add(battle!.Completed?-1:0);
            if(battle.Completed && roundHeaderRound==0)roundHeaderRound=-1;
            roundHeaderRounds=rounds;
            headerRoundPicker.Clear();
            foreach(int round in rounds)
                ReportSortPicker.AddChoice(headerRoundPicker,round.ToString(),round<=0?ModText.Get(round==0?"roundState.currentRound":"roundState.ended"):ModText.Get("navigation.currentTurn",round),null);
            if(!rounds.Contains(roundHeaderRound))roundHeaderRound=rounds[0];
            headerRoundPicker.Select(rounds.IndexOf(roundHeaderRound));
        }
        ShowRoundHistory();
    }

    private void ShowRoundHistory()
    {
        if(roundHeaderBattle==null)return;
        int number=RoundStateProjection.Number(roundHeaderBattle,roundHeaderRound);
        var view=PotionProjection.ReadRound(roundHeaderBattle,roundHeaderOwner,roundHeaderRound);
        string roundHint=ModText.Get(roundHeaderRound==0?"roundState.current":roundHeaderRound==-1?"roundState.final":"roundState.start",number);
        if(view.Partial)roundHint+="\n"+ModText.Get("overview.includesBattlesRecordedFromMidCombat");
        remainingPotions.SetRecorded(view.Slots,roundHint,ModText.Get("potions.usedInRound",number),ModText.Get("potions.acquiredInRound",number),
            visibleSlots:overlay.ReportWidth<1050?2:overlay.ReportWidth<1350?4:9);
        potionInventoryMissing.Text=ModText.Get("potions.inventoryUnknown");
        potionInventoryMissing.Visible=view.Inventory==null;
        ReportHints.Set(potionInventoryMissing,roundHint+"\n"+ModText.Get("potions.inventoryUnknown"));
        ReportHints.Set(headerRoundPicker,roundHint);
        overlay.Overview.ShowVitals(RoundStateProjection.Vitals(roundHeaderBattle,roundHeaderOwner,roundHeaderRound));
    }
}
