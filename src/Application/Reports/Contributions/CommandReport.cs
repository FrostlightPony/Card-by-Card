using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// References are evidence for navigation. Only ledger settlements enter the
// ranking, never a card's subsequent plays, or a second copy of the same hit.
internal sealed class CommandReport
{
    internal sealed record Item(int Floor,BattleReport? Battle,StatEntry Entry);
    internal readonly List<DeckContributions> Cards=[];
    internal readonly List<Item> Items=[];
    internal readonly List<(BattleReport Battle,CardChangeReport Change)> Changes=[];
    internal readonly List<(int Floor,CardChangeReport Change)> DeckChanges=[];
    internal readonly List<(BattleReport Battle,EnemyHpChange Change)> Health=[];
    internal readonly List<(BattleReport Battle,CommandHealthChange Change,string Recipient)> PlayerHealth=[];
    internal readonly List<(RouteRoomReport Room,CommandVisit Visit)> Visits=[];
    internal readonly List<(BattleReport Battle,CommandVisit End)> Endings=[];
    internal readonly List<(BattleReport Battle,CommandPowerChange Change)> Powers=[];
    internal CommandVisit? RunEnd;
    internal bool HasResults=>Cards.Count+Items.Count+Changes.Count+DeckChanges.Count+Health.Count+
        PlayerHealth.Count+Hits.Count+Powers.Count>0;
    internal readonly List<(BattleReport Battle,HitReport Hit,decimal Direct,decimal Extra)> Hits=[];
    internal readonly List<UtilityEffect> Effects=[];

    internal static CommandReport? Read(IEnumerable<BattleReport> battles,string issuer,
        IEnumerable<DeckContributions> cards,IEnumerable<(int Floor,RouteRoomReport Room)> rooms,CommandVisit? endOfRun=null)
    {
        string account=CommandSource.Account(issuer);
        var report=new CommandReport {RunEnd=endOfRun?.Issuer==issuer?endOfRun:null};
        report.Cards.AddRange(cards.Where(c=>c.Row.FromConsole && !c.Row.FamilyOnly));
        var source=new UtilitySource(issuer,CommandSource.Id);
        var shown=report.Cards.SelectMany(c=>c.Row.Visits.Select(v=>v.Face.CommandAction?.ExecutionId)
            .Append(c.Row.CommandAction?.ExecutionId)).OfType<string>().ToHashSet();
        bool Include(CardChangeReport c)=>c.PlayerId==account && !(c.Metric=="deckAdded" &&
            c.CommandAction?.ExecutionId is {} added && shown.Contains(added));
        foreach(var b in battles.Distinct())
        {
            if(b.CommandPowers!=null)report.Powers.AddRange(b.CommandPowers.Where(p=>p.Action.Issuer==issuer).Select(p=>(b,p)));
            if(b.CommandEnd is {} end && end.Issuer==issuer)report.Endings.Add((b,end));
            if(b.EnemyHpChanges!=null)
                report.Health.AddRange(b.EnemyHpChanges.Where(c=>c.CommandIssuer==issuer).Select(c=>(b,c)));
            foreach(var p in b.Players)
                if(p.Life?.Commands is {} health)
                    report.PlayerHealth.AddRange(health.Where(c=>c.Issuer==issuer).Select(c=>(b,c,p.Id)));
            report.Changes.AddRange(b.CardChanges.Where(Include).Select(c=>(b,c)));
            foreach(var e in b.Entries.Where(e=>e.PlayerId==account))
            {
                if(e.Metric is "assist" or "receivedAssist" or "triggeredDamage" or "damage" or "bonus")continue;
                report.Items.Add(new(b.Floor,b,e));
                report.Effects.Add(new(b,source,e.Source,EffectMetrics.ResultMetric(e.Metric),e.Amount,e.Trigger,
                    e.TriggerPlayerId,e.PlayId,e.TriggerPlayId,Timing:e.Timing,AppliedByRound:e.AppliedByRound,RecipientId:e.RecipientId));
            }
            foreach(var hit in b.Hits)
            {
                decimal direct=hit.PlayerId==account?hit.Blocked+hit.HpLoss:
                    hit.DamageOwners.Where(c=>c.PlayerId==account).Sum(c=>c.Amount);
                decimal extra=hit.Contributions.Where(c=>c.PlayerId==account && c.Amount>0).Sum(c=>c.Amount);
                if(direct>0 || extra>0)report.Hits.Add((b,hit,direct,extra));
            }
        }
        foreach(var (floor,room) in rooms.DistinctBy(r=>r.Room))
        {
            if(room.CommandAct is {} act && act.Issuer==issuer)report.Visits.Add((room,act));
            if(room.CommandVisit is {} visit && visit.Issuer==issuer)report.Visits.Add((room,visit));
            if(room.CommandEffects!=null)
                report.Items.AddRange(room.CommandEffects.Where(e=>e.PlayerId==account).Select(e=>new Item(floor,null,e)));
            report.DeckChanges.AddRange(room.CardChanges.Where(Include).Select(c=>(floor,c)));
        }
        return report.HasResults || report.Visits.Count+report.Endings.Count>0 || report.RunEnd!=null?report:null;
    }
}
