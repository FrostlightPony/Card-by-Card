using System.Collections.Generic;

namespace CombatStatistics.Core;

// Only proven additions to a particular card variable survive until settlement.
// Ownership is captured on write. The card can subsequently change hands.
internal sealed class CardValueHistory
{
    private readonly List<Contribution> parts=new();
    internal readonly record struct Write(string Field,decimal Amount,int Start,int Count);
    private List<Write>? writes;
    private List<CardGrowthStep>? steps;
    internal decimal Value { get; private set; }
    internal decimal Growth { get; private set; }

    internal void Add(decimal before,decimal after,IReadOnlyList<Contribution> owners,string effect="",string? step=null)
    {
        if(before!=Value || before<0 || after<=before)
        {
            parts.Clear();
            steps=null;
            writes=null;
            Growth=0;
        }
        Value=after;
        if(before<0 || after<=before)return;
        if(step!=null)
        {
            steps??=[];
            int i=steps.FindIndex(s=>s.Field==step && s.Amount==after-before);
            if(i<0)steps.Add(new(step,after-before,1));
            else steps[i]=steps[i] with {Count=steps[i].Count+1};
        }
        int start=parts.Count;
        foreach(var share in BattleLedger.Allocate(owners,after-before))
        {
            if(share.Amount<=0)continue;
            if(effect.Length>0)share.EffectSource=effect;
            parts.Add(share);
            Growth+=share.Amount;
        }
        if(step!=null && parts.Count>start)(writes??=[]).Add(new(step,after-before,start,parts.Count-start));
    }

    // An upgrade changes the underlying value. Previously earned growth stays
    // with its original providers and does not acquire the new growth rate.
    internal bool Rebase(decimal before,decimal after)
    {
        if(before!=Value || after<Growth)return false;
        steps=null;
        writes=null;
        Value=after;
        return true;
    }

    internal List<CardGrowthStep>? Steps()=>steps==null?null:[..steps];

    internal DamageModifier? Snapshot(decimal value) =>
        value==Value && Growth>0 && Growth<=value
            ? new DamageModifier {Additive=Growth,Owners=parts.ToArray(),GrowthWrites=writes?.ToArray()} : null;
}
