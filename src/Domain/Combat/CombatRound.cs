using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace CombatStatistics.Core;

public sealed class CombatRound
{
    public int Number { get; set; }
    // Unlike sourced block entries, this is the amount consumed on the protected player.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool TracksAbsorption { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool Partial { get; set; }
    public Dictionary<string,RoundTotals> Players { get; set; } = new();
    // Missing player = not recorded. Null list entries are known empty slots.
    public Dictionary<string,List<PotionSnapshot?>> Potions { get; set; } = new();
    public Dictionary<string,PlayerVitals> Vitals { get; set; } = new();
    public Dictionary<string,PlayerVitals> StartingVitals { get; set; } = new();
    public Dictionary<string,List<PotionSnapshot?>> StartingPotions { get; set; } = new();
    public Dictionary<string,List<PotionSnapshot>> AcquiredPotions { get; set; } = new();
}

public sealed class RoundTotals
{
    internal static bool Available(BattleReport battle,int scope)=>scope==0?!battle.JoinedMidCombat:
        battle.Rounds?.Find(r=>r.Number==scope) is {Partial:false};

    public int Drawn { get; set; }
    public int Block { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int Absorbed { get; set; }
    public decimal Damage { get; set; }

    internal static RoundTotals? Read(BattleReport battle,string player,int number)
    {
        if(battle.Rounds is not {Count:>0} rounds)return null;
        if(number!=0)
        {
            var round=rounds.Find(r=>r.Number==number);
            return round==null || round.Partial?null:round.Players.GetValueOrDefault(player)??new();
        }
        if(battle.JoinedMidCombat)return null;
        var total=new RoundTotals();
        foreach(var round in rounds)
            if(round.Players.TryGetValue(player,out var row))
            {
                total.Drawn+=row.Drawn;
                total.Block+=row.Block;
                total.Absorbed+=row.Absorbed;
                total.Damage+=row.Damage;
            }
        return total;
    }
}

public sealed partial class BattleLedger
{
    private CombatRound? activeRound;

    internal int? CurrentRound=>activeRound?.Number;

    internal void StartRound(int number,bool partial=false)
    {
        if(number<1 || activeRound?.Number==number)return;
        Report.Rounds??=[];
        activeRound=Report.Rounds.Find(r=>r.Number==number);
        if(activeRound!=null)return;
        activeRound=new CombatRound {Number=number,Partial=partial,TracksAbsorption=true};
        Report.Rounds.Add(activeRound);
    }

    internal RoundTotals? RoundFor(string player)
    {
        if(activeRound==null || activeRound.Partial || player.Length==0 || CommandSource.IsAccount(player))return null;
        if(!activeRound.Players.TryGetValue(player,out var row))activeRound.Players[player]=row=new();
        return row;
    }
}
