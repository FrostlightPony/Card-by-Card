using System.Collections.Generic;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// A grant and its later absorption answer different questions. Keep both out
// of each other's totals and never count summon healing alongside Summon.
internal sealed class TeamProtection
{
    internal const string ActualKey="actualProtection";
    internal static bool ActualPart(string kind)=>kind is "prevented" or "equivalentBlock";
    internal decimal Granted {get;private set;}
    internal decimal Summoned {get;private set;}
    internal decimal Blocked {get;private set;}
    internal decimal Mitigated {get;private set;}
    internal decimal Actual=>Blocked+Mitigated;
    internal decimal Total=>Granted+Summoned+Mitigated;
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
                if(!e.IsRecorded || e.GiverId!=giver || !BlockContribution.TeamPart(e.Kind) && !ActualPart(e.Kind))continue;
                if(round!=0 && e.Round<=0)return null;
                if(round!=0 && e.Round!=round)continue;
                if(e.Kind=="prevented"){result.Blocked+=e.Amount;continue;}
                if(e.Kind=="block")result.Granted+=e.Amount;
                else if(e.Kind=="summon")result.Summoned+=e.Amount;
                else result.Mitigated+=e.Amount;
                result.ByRecipient[e.RecipientId]=result.ByRecipient.GetValueOrDefault(e.RecipientId)+e.Amount;
            }
        }
        return result;
    }
}
