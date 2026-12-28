using System;
using System.Collections.Generic;

namespace CombatStatistics.Core;

internal sealed record CostAdjustment<T>(T Source,int Before,int After)
{
    // Undo the most recent increases or reductions first. Only the surviving delta is payable.
    internal static void Add(List<CostAdjustment<T>> steps,T source,int before,int after)
    {
        if(before==after)return;
        if(steps.Count>0 && steps[^1].After!=before)steps.Clear();
        while(steps.Count>0 && Math.Sign(after-before)!=Math.Sign(steps[^1].After-steps[^1].Before))
        {
            var prior=steps[^1];
            steps.RemoveAt(steps.Count-1);
            if(Math.Abs(after-before)<Math.Abs(prior.After-prior.Before))
            {
                steps.Add(prior with {After=after});
                return;
            }
            before=prior.Before;
            if(before==after)return;
        }
        steps.Add(new(source,before,after));
    }
}
