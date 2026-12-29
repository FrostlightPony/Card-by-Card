using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

public sealed partial class CombatReportOverlay
{
    private readonly HBoxContainer rateMode=new() {SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
    private readonly Label rateModeLabel=new() {Name="TurnRateModeLabel",MouseFilter=Control.MouseFilterEnum.Ignore};
    private readonly Label perTurnLabel=new() {Name="PerTurnLabel",MouseFilter=Control.MouseFilterEnum.Ignore};
    private ReportSwitch rateSwitch=null!;
    internal bool rateRangeIncomplete;

    internal Control CreateRateSwitch()
    {
        rateMode.AddThemeConstantOverride("separation",6);
        rateModeLabel.AddThemeFontSizeOverride("font_size",18);
        perTurnLabel.AddThemeFontSizeOverride("font_size",18);
        rateMode.AddChild(rateModeLabel);
        rateSwitch=new ReportSwitch("TurnRateSwitch",preferences.ShowTurnRates,ChangeRateMode);
        rateMode.AddChild(rateSwitch.Button);
        rateMode.AddChild(perTurnLabel);
        BindTheme(StyleRateSwitch);
        return rateMode;
    }

    private void StyleRateSwitch()
    {
        rateModeLabel.AddThemeColorOverride("font_color",preferences.ShowTurnRates?ReportPalette.Muted:ReportPalette.Ink);
        perTurnLabel.AddThemeColorOverride("font_color",preferences.ShowTurnRates?ReportPalette.Ink:ReportPalette.Muted);
    }

    private void ChangeRateMode(bool enabled)
    {
        if(enabled!=preferences.ShowTurnRates)
        {
            preferences.ShowTurnRates=enabled;
            Hud.InvalidateHud();
            ModRuntime.SavePreferences(preferences);
            refreshRequested=true;
        }
        RefreshRateSwitch(true);
    }

    internal void RefreshRateSwitch(bool visible)
    {
        rateMode.Visible=visible;
        if(!visible)return;
        bool perTurn=preferences.ShowTurnRates;
        rateSwitch.Set(perTurn,true);
        rateModeLabel.Text=ModText.Get("rates.total");
        perTurnLabel.Text=ModText.Get("rates.perTurn");
        rateSwitch.Button.AccessibilityName=perTurnLabel.Text;
        ReportHints.Set(rateSwitch.Button,ModText.Get(perTurn?"rates.showTotal":"rates.showPerTurn"));
        StyleRateSwitch();
    }

    private void UpdateTeamDamage(List<BattleReport> battles,decimal damage,bool visible,bool missingBattles)
    {
        headerTotals.Visible=visible;
        if(!visible)return;
        string scopeName=scope==Scope.Run?ModText.Get("rates.fullRun"):Route.GroupSelected?
            RouteNavigation.ActText(Route.selectedEncounterGroup!.Act)+"  "+Route.selectedEncounterGroup.Caption:
            scope==Scope.Rooms?Route.RangeCaption:Route.ActSelected?RouteNavigation.ActText(Route.shownFilterAct):battles.LastOrDefault() is {} battle?
            ModText.Get("rates.battle")+ModelLabel("ENCOUNTER",battle.EncounterId,battle.Name):ModText.Get("common.battle");
        int? turns=preferences.ShowTurnRates && !missingBattles?reports.TeamTurns(battles):null;
        damageUnit.Visible=turns is >0;
        damageUnit.Text=ModText.Get("rates.turn");
        damageValue.Text=preferences.ShowTurnRates?RateNumber("damage",damage,turns):N(damage);
        damageValue.AddThemeColorOverride("font_color",preferences.ShowTurnRates && turns is not >0
            ?ReportPalette.Ink:ReportPalette.Accent);
        damageValue.AddThemeConstantOverride("outline_size",preferences.ShowTurnRates && turns is not >0?0:5);
        string hint=scopeName+"  "+ModText.Get("rates.teamDamage")+" "+N(damage);
        if(preferences.ShowTurnRates)
        {
            if(turns is >0)hint+="\n"+RateText("damage",damage,turns);
            hint+="\n"+RateHint(turns,true);
        }
        ReportMetricBadge.SetValue(damageValue,damageValue.Text,hint,
            preferences.ShowTurnRates?RateBasis(ModText.Get("rates.teamDamage"),"damage",damage,turns):null);
    }

    internal int? CardTurns(List<BattleReport> battles,DeckCardRow card)
        =>rateRangeIncomplete?null:reports.CardTurns(battles,selectedPlayer!,[card]);

    internal bool UseChartTurnRates(string axis,string metric)
    {
        if(!preferences.ShowTurnRates || axis!="rooms")return false;
        string kind=GeneratedOutcomes.OriginalMetric(metric)??metric;
        return kind is "hpLost" or "draw" or "energy" or ContributionTrend.TotalDamage or ContributionTrend.IndirectDamage || EffectMetrics.IsAppliedStacks(kind) ||
            DeckContributions.IsDamage(kind) || ContributionPage.MetricPage(kind)==Page.Block;
    }

    internal int? ChartTurns(BattleReport? battle,string owner,DeckCardRow? card=null)
    {
        if(battle==null || !battle.Players.Any(p=>p.Id==owner))return null;
        return card==null?reports.TeamTurns([battle]):reports.CardTurns([battle],owner,[card]);
    }

    private static string RateNumber(string metric,decimal value,int? turns) => turns is >0
        ?UtilityAmount(metric,value/turns.Value):"—";

    internal static string RateText(string metric,decimal value,int? turns) => turns is >0
        ?RateNumber(metric,value,turns)+" "+ModText.Get("rates.turn"):"—";

    internal static string RateBasis(string name,string metric,decimal amount,int? turns,bool team=false,bool temporary=false,bool relic=false) =>
        name+" "+UtilityAmount(metric,amount)+"\n"+RateHint(turns,team,relic)+
        (temporary && turns is >0?"\n"+ModText.Get("rates.temporaryTurns"):"");

    internal static string RateHint(int? turns,bool team=false,bool relic=false) => turns switch
    {
        null=>ModText.Get("rates.thisRangeLacksCompleteEligibleTurnRecords"),
        0=>ModText.Get("rates.noEligibleTurns"),
        _ when relic=>ModText.Get("rates.relicTurns")+turns,
        _=>ModText.Get("rates.eligibleTurns")+turns+
            (team?ModText.Get("rates.atLeastOneTeammateAlive"):"")
    };
}
