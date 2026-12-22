using CombatStatistics.Core;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Players;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class RoundStateCapture
{
    internal static bool CaptureRoundStart()
    {
        if(state==null || Current==null || Current.Report.Completed)return false;
        var round=Current.Report.Rounds?.Find(r=>r.Number==Current.CurrentRound);
        if(round==null || round.Partial || round.StartingVitals.Count>0)return false;
        CaptureRoundState();
        foreach(var pair in round.Vitals)round.StartingVitals[pair.Key]=pair.Value;
        foreach(var pair in round.Potions)round.StartingPotions[pair.Key]=pair.Value.ToList();
        return true;
    }

    internal static PlayerVitals ReadPlayerVitals(Player player)=>
        new(player.Creature.CurrentHp,player.Creature.MaxHp,player.Gold);

    internal static bool CaptureRoundVitals(string owner,PlayerVitals value)
    {
        if(Current==null || Current.Report.Completed || Current.CurrentRound is not {} number)return false;
        var round=Current.Report.Rounds?.Find(r=>r.Number==number);
        if(round==null || round.Vitals.TryGetValue(owner,out var before) && before==value)return false;
        round.Vitals[owner]=value;
        return true;
    }

    // Capture both resources at the same round boundary, before advancing the ledger.
    internal static bool CaptureRoundState()
    {
        bool changed=PotionCapture.CapturePotionInventory();
        if(state==null)return changed;
        foreach(var player in state.RunState.Players)
            changed|=CaptureRoundVitals(PlayerId(player),ReadPlayerVitals(player));
        return changed;
    }
}
