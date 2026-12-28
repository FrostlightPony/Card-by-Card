using System;
using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Core;

// One native counter instance. Keep batches in arrival order so that crossing a
// threshold by more than one stack leaves the excess with the play that added it.
internal sealed class ReactionStacks
{
    private readonly Queue<Contribution> batches=new();
    private int total;

    internal void Credit(int before,int amount,Contribution? play)
    {
        Align(before);
        if(amount<=0)return;
        batches.Enqueue(Part(play,amount));
        total+=amount;
    }

    internal List<Contribution> Spend(int before,int amount)
    {
        Align(before);
        List<Contribution> used=[];
        while(amount>0 && batches.TryPeek(out var head))
        {
            int count=Math.Min(amount,(int)head.Amount);
            used.Add(Part(head,count));
            head.Amount-=count;
            if(head.Amount==0)batches.Dequeue();
            amount-=count;
            total-=count;
        }
        return used;
    }

    internal List<Contribution> Snapshot(int current)
    {
        Align(current);
        return batches.Select(p=>Part(p,p.Amount)).ToList();
    }

    private void Align(int before)
    {
        // A missing transition invalidates the ordering. Keep unknown weight in
        // the denominator instead of redistributing it among identifiable cards.
        if(before==total)return;
        batches.Clear();
        total=Math.Max(0,before);
        if(total>0)batches.Enqueue(Part(null,total));
    }

    private static Contribution Part(Contribution? play,decimal amount)=>new()
    {
        PlayerId=play?.PlayerId??"",Source=play?.Source??"",PlayId=play?.PlayId??"",Amount=amount
    };
}
