using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed record EnemyHealth(int Current,int Maximum,IReadOnlyList<HitReport> Hits)
{
    internal const string EnemyEffect="enemyEffect";

    // Older reports can contain an empty owner for the decimal division residue
    // of a stack payment. Require the recorded owners to cover this exact hit.
    private static decimal RoundingShare(HitReport hit)
    {
        if(hit.TotalStatusStacks==null || hit.DamageOwners.Count<2)return 0;
        decimal empty=0,known=0;
        foreach(var part in hit.DamageOwners)
            if(part.PlayerId.Length>0)known+=part.Amount;
            else if(part.Source.Length==0)empty+=part.Amount;
            else return 0;
        decimal actual=hit.HpLoss+hit.Blocked;
        return empty>0 && empty<EffectMetrics.RoundingTolerance && known>0 &&
            EffectMetrics.Uncovered(actual,known)==0?empty:0;
    }

    internal static IEnumerable<(string Source,bool Enemy,decimal Amount,bool MissingApplier)> Unattributed(
        BattleReport battle,IReadOnlyList<PlayerReport> players)
    {
        var confirmed=battle.Hits.Where(h=>h.EnemyEffect && h.PlayerId.Length==0 && h.DamageOwners.Count==0)
            .ToLookup(h=>h.Source);
        foreach(var group in battle.Entries.Where(e=>e.Metric=="damage" && !CommandSource.IsAccount(e.PlayerId) && !players.Any(p=>p.Id==e.PlayerId))
            .GroupBy(e=>e.Source))
        {
            decimal amount=group.Sum(e=>e.Amount);
            // The ledger books the unowned fraction with an empty provider.
            // Recover the effect from these same hits only when their payments
            // reconcile with the ledger. Never assign that fraction to a player.
            if(!SourceIdentity.Known(group.Key) && amount>0 && group.All(e=>e.PlayerId.Length==0))
            {
                var payments=battle.Hits.Where(h=>!h.EnemyEffect && h.TotalStatusStacks>0)
                    .SelectMany(h=>h.DamageOwners.Where(p=>p.PlayerId.Length==0 && p.Source==group.Key && p.Amount>0)
                        .Select(p=>(h.Source,p.Amount,Residual:RoundingShare(h)>0))).ToList();
                if(payments.Sum(p=>p.Amount)==amount)
                {
                    foreach(var status in payments.Where(p=>!p.Residual).GroupBy(p=>p.Source))
                        yield return (status.Key,false,status.Sum(p=>p.Amount),true);
                    continue;
                }
            }
            decimal enemy=Math.Min(group.Where(e=>e.PlayerId.Length==0).Sum(e=>e.Amount),
                confirmed[group.Key].Sum(h=>h.HpLoss+h.Blocked));
            if(enemy>0)yield return (group.Key,true,enemy,false);
            if(amount>enemy)yield return (group.Key,false,amount-enemy,false);
        }
    }

    internal static (int Current,int Maximum) Vitals(BattleReport battle)
        =>(battle.Enemies.Sum(e=>Math.Clamp(e.CurrentHp,0,Math.Max(0,e.MaxHp))),
            battle.Enemies.Sum(e=>e.ModelId==EnemyReport.TestSubject
                ?Forms(battle,e).Sum(f=>f.Maximum):Math.Max(0,e.MaxHp)));

    internal static EnemyHealth ForBattle(BattleReport battle)
    {
        // The encounter still owns hits whose old snapshots cannot identify a particular form.
        var targets=battle.Enemies.Select(e=>e.Id).ToHashSet();
        var (current,maximum)=Vitals(battle);
        return new(current,maximum,
            battle.Hits.Where(h=>targets.Contains(h.TargetId) && h.HpLoss>0).ToList());
    }

    internal static List<EnemyHealth> Forms(BattleReport battle,EnemyReport enemy)
    {
        var hits=battle.Hits.Where(h=>h.TargetId==enemy.Id).ToList();
        int maximum=Math.Max(0,enemy.MaxHp);
        int current=Math.Clamp(enemy.CurrentHp,0,maximum);
        if(enemy.ModelId==EnemyReport.TestSubject)
        {
            // Revive replaces this creature's maximum with the next form's scaled HP.
            // Older reports still have the previous forms' maxima on individual hits.
            var previous=hits.Where(h=>h.TargetHpAfter==0 && h.TargetMaxHp is >0)
                .Select(h=>h.TargetMaxHp!.Value).Concat(enemy.DefeatedFormMaxHp??[])
                .Where(hp=>hp<maximum).Distinct().Order().ToList();
            if(previous.Count>0)
            {
                var byMaximum=hits.ToLookup(h=>h.TargetMaxHp);
                var forms=previous.Select(hp=>new EnemyHealth(0,hp,byMaximum[hp].ToList())).ToList();
                forms.Add(new(current,maximum,byMaximum[maximum].ToList()));
                return forms;
            }
        }
        return [new(current,maximum,hits)];
    }

    // A rise from zero is not sufficient evidence of a new form. Use the
    // same validated HP boundaries as the individual enemy bars.
    internal static int? NewForm(IReadOnlyList<EnemyHealth> forms,EnemyHpChange change)
    {
        if(change.Before!=0 || change.After<=0 || change.After!=change.MaxHp)return null;
        for(int i=1;i<forms.Count;i++)
            if(forms[i].Maximum==change.MaxHp && forms[i-1].Maximum<change.MaxHp)return i+1;
        return null;
    }

    internal Dictionary<string,decimal> LossByPlayer()
    {
        var loss=new Dictionary<string,decimal>();
        foreach(var hit in Hits.Where(h=>h.HpLoss>0))
        {
            var shares=hit.DamageOwners.Where(o=>o.Amount>0).ToList();
            if(RoundingShare(hit)>0)shares.RemoveAll(o=>o.PlayerId.Length==0);
            decimal total=shares.Sum(o=>o.Amount);
            if(total==0) Add(hit.EnemyEffect && hit.PlayerId.Length==0?EnemyEffect:hit.PlayerId,hit.HpLoss);
            else foreach(var share in shares) Add(share.PlayerId,hit.HpLoss*share.Amount/total);
        }
        return loss;

        void Add(string owner,decimal amount)=>loss[owner]=loss.GetValueOrDefault(owner)+amount;
    }

}
