using System;
using System.Linq;

namespace CombatStatistics.UI;

internal static class DeckColumns
{
    // Keep the current text size and density. One unusually long title can be abbreviated.
    internal static (int[] Widths,int Gap) Fit(int[] titles,int budget,int columns,int minimum,bool compact)
    {
        int lower=compact?columns:Math.Max(2,(titles.Length+10)/11);
        for(;;columns--)
        {
            var widths=new int[columns];
            Array.Fill(widths,minimum);
            for(int i=0;i<titles.Length;i++)
                widths[i%columns]=Math.Max(widths[i%columns],titles[i]+2);

            int gap=minimum<124?6:columns==1?0:Math.Clamp((budget-widths.Sum())/(columns-1),8,12);
            int available=budget-gap*(columns-1),remaining=columns;
            // Reserve short columns first so a longer name can use the space left over.
            foreach(int i in Enumerable.Range(0,columns).OrderBy(i=>widths[i]))
            {
                widths[i]=Math.Min(widths[i],Math.Min(compact?152:250,available/remaining--));
                available-=widths[i];
            }
            if(columns<=lower || titles.Where((w,i)=>w>widths[i%columns]).Take(2).Count()<2)
                return (widths,gap);
        }
    }
}
