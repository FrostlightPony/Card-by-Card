using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// A passive can pay out on several hits. A single hit can also include many
// passives. Preserve both identities when following generated or replayed cards.
internal sealed record DarkChargePart(OrbActivationReport Passive,int Origin);

internal sealed class DarkOrbDamage
{
    private readonly List<OrbActivationReport> extra=[];
    private decimal? lastCharge;

    internal void Observe(OrbActivationReport passive)
    {
        if(passive.ChargeBefore!=lastCharge || !passive.Completed || passive.Charge<0)
            extra.Clear();
        lastCharge=passive.ChargeAfter;
        if(passive.Completed && passive.Trigger is {Source.Length:>0} && passive.Charge>0 &&
            passive.ChargeBefore is {} before && lastCharge-before==passive.Charge)
            extra.Add(passive);
    }

    internal IEnumerable<(HitReport Hit,DarkChargePart Part,decimal Amount,Contribution? Owner)> Payouts(OrbSettlement settlement)
    {
        if(extra.Count==0 || lastCharge is not {} charge || !settlement.Activation.Completed)yield break;
        decimal gained=extra.Sum(p=>p.Charge);
        if(gained>charge)yield break;
        foreach(var hit in settlement.Hits)
        {
            if(hit.PlayerId!=settlement.Orb.PlayerId || hit.Source!=settlement.Orb.ModelId ||
                hit.DamageOwners.Count!=0 || hit.AttributionStatus!="complete" || hit.Raw is not {} raw)continue;
            // Focus and other orb modifiers can be recorded as leading additions
            // instead of being included in Raw. Verify the observed charge first.
            decimal value=raw;
            foreach(var step in hit.Steps)
            {
                if(value==charge || step.Operation!="+")break;
                value+=step.Value;
            }
            if(value!=charge || HitIncrement.FromBase(hit,raw-gained,raw,allowCap:true) is not {} damage || damage<=0)continue;
            // Split the settled increment once. Preserve the rounding remainder.
            decimal remaining=damage;
            foreach(var passive in extra)
            {
                decimal amount=passive==extra[^1]?remaining:damage*passive.Charge/gained;
                remaining-=amount;
                if(passive.Trigger!.Origins is {Count:>0} owners)
                {
                    var shares=BattleLedger.Allocate(owners,amount);
                    for(int i=0;i<shares.Count;i++)
                        yield return (hit,new(passive,i),shares[i].Amount,shares[i]);
                }
                else yield return (hit,new(passive,0),amount,null);
            }
        }
    }
}
