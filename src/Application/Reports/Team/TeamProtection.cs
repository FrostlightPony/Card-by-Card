using System.Collections.Generic;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// Only settled protection for other players. Granted Block is not a third outcome.
internal sealed class TeamProtection
{
    internal decimal Blocked {get;private set;}
    internal decimal Mitigated {get;private set;}
    internal decimal Total=>Blocked+Mitigated;
    internal Dictionary<string,decimal> ByRecipient {get;}=new();

    internal static TeamProtection? For(IEnumerable<BattleReport> battles,string giver,int round=0)
    {
        var result=new TeamProtection();
        foreach(var battle in battles)
        {
            if(battle.TeamSupportCaptureVersion<TeamSupportHistory.RequiredVersion("prevented") ||
                !RoundTotals.Available(battle,round))return null;
            foreach(var e in battle.TeamSupport)
            {
                if(!e.IsRecorded || e.GiverId!=giver || e.Kind is not ("prevented" or "equivalentBlock"))continue;
                if(round!=0 && e.Round<=0)return null;
                if(round!=0 && e.Round!=round)continue;
                if(e.Kind=="prevented")result.Blocked+=e.Amount;
                else result.Mitigated+=e.Amount;
                result.ByRecipient[e.RecipientId]=result.ByRecipient.GetValueOrDefault(e.RecipientId)+e.Amount;
            }
        }
        return result;
    }
}
